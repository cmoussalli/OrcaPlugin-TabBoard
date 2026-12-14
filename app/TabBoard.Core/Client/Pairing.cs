namespace TabBoard.Core.Client;

/// <summary>What this tablet keeps for one paired PC. <see cref="Token"/> is a secret.</summary>
public sealed record PairingRecord
{
    public required string ServerId { get; init; }
    public required string ServerName { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required string Token { get; init; }
    public DateTimeOffset PairedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastConnectedAt { get; init; }
}

/// <summary>Stores pairings; the app keeps tokens in the platform's secure storage.</summary>
public interface IPairingStore
{
    Task<IReadOnlyList<PairingRecord>> ListAsync();
    Task<PairingRecord?> GetAsync(string serverId);
    Task SaveAsync(PairingRecord record);
    Task RemoveAsync(string serverId);
}

/// <summary>This tablet as the plugin knows it: a random id kept for the install, and a name.</summary>
public sealed record DeviceIdentity(string DeviceId, string DeviceName);

/// <summary>In-memory store, for tests.</summary>
public sealed class MemoryPairingStore : IPairingStore
{
    private readonly Dictionary<string, PairingRecord> _records = [];

    public Task<IReadOnlyList<PairingRecord>> ListAsync() =>
        Task.FromResult<IReadOnlyList<PairingRecord>>(_records.Values.ToList());

    public Task<PairingRecord?> GetAsync(string serverId) =>
        Task.FromResult(_records.GetValueOrDefault(serverId));

    public Task SaveAsync(PairingRecord record)
    {
        _records[record.ServerId] = record;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string serverId)
    {
        _records.Remove(serverId);
        return Task.CompletedTask;
    }
}
