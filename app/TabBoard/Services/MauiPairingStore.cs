using System.Text.Json;
using TabBoard.Core.Client;

namespace TabBoard.Services;

/// <summary>
/// Pairings on the tablet: names and addresses in Preferences, each device token in SecureStorage
/// (Android Keystore-backed), so a backup of the app's preferences never holds a token.
/// </summary>
public sealed class MauiPairingStore : IPairingStore
{
    private const string IndexKey = "pairings";
    private static string TokenKey(string serverId) => $"token:{serverId}";

    private sealed record Entry(string ServerId, string ServerName, string Host, int Port, DateTimeOffset PairedAt, DateTimeOffset? LastConnectedAt);

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<PairingRecord>> ListAsync()
    {
        var list = new List<PairingRecord>();
        foreach (var entry in ReadIndex())
        {
            var token = await SecureStorage.Default.GetAsync(TokenKey(entry.ServerId));
            if (token is null) continue; // Token lost (app data cleared): treat as unpaired.
            list.Add(ToRecord(entry, token));
        }
        return list.OrderByDescending(r => r.LastConnectedAt ?? r.PairedAt).ToList();
    }

    public async Task<PairingRecord?> GetAsync(string serverId)
    {
        var entry = ReadIndex().FirstOrDefault(e => e.ServerId == serverId);
        if (entry is null) return null;
        var token = await SecureStorage.Default.GetAsync(TokenKey(serverId));
        return token is null ? null : ToRecord(entry, token);
    }

    public async Task SaveAsync(PairingRecord record)
    {
        await _gate.WaitAsync();
        try
        {
            await SecureStorage.Default.SetAsync(TokenKey(record.ServerId), record.Token);
            var index = ReadIndex().Where(e => e.ServerId != record.ServerId).ToList();
            index.Add(new Entry(record.ServerId, record.ServerName, record.Host, record.Port, record.PairedAt, record.LastConnectedAt));
            Preferences.Default.Set(IndexKey, JsonSerializer.Serialize(index));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveAsync(string serverId)
    {
        await _gate.WaitAsync();
        try
        {
            SecureStorage.Default.Remove(TokenKey(serverId));
            var index = ReadIndex().Where(e => e.ServerId != serverId).ToList();
            Preferences.Default.Set(IndexKey, JsonSerializer.Serialize(index));
        }
        finally
        {
            _gate.Release();
        }
    }

    private static List<Entry> ReadIndex()
    {
        var json = Preferences.Default.Get(IndexKey, "");
        if (string.IsNullOrEmpty(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<Entry>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static PairingRecord ToRecord(Entry e, string token) => new()
    {
        ServerId = e.ServerId,
        ServerName = e.ServerName,
        Host = e.Host,
        Port = e.Port,
        Token = token,
        PairedAt = e.PairedAt,
        LastConnectedAt = e.LastConnectedAt,
    };
}
