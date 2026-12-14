using TabBoard.Core.Client;
using TabBoard.Core.Discovery;
using TabBoard.Core.Transport;

namespace TabBoard.Services;

/// <summary>The app's one connection to a PC, plus the glue around it: remembering the last PC,
/// following it to a new address seen by discovery, and catching up after the app sleeps.</summary>
public sealed class ConnectionService
{
    private const string LastServerKey = "lastServerId";
    private readonly DiscoveryService _discovery;
    private bool _holdingDiscovery;

    public ConnectionService(IPairingStore store, DeviceIdentity identity, DiscoveryService discovery)
    {
        Store = store;
        _discovery = discovery;
        // Wi-Fi today; a Bluetooth transport (phase 2) slots in here behind the same interface.
        Client = new TabBoardClient(() => new WebSocketTransport(), store, identity);
        Client.StatusChanged += OnStatusChanged;
        _discovery.Discovered += OnDiscovered;
    }

    public TabBoardClient Client { get; }
    public IPairingStore Store { get; }

    public string? LastServerId
    {
        get => Preferences.Default.Get<string?>(LastServerKey, null);
        private set => Preferences.Default.Set(LastServerKey, value);
    }

    public async Task ConnectAsync(ServerEndpoint endpoint, string? pairingCode = null, CancellationToken cancellationToken = default)
    {
        await Client.ConnectAsync(endpoint, pairingCode, cancellationToken);
        LastServerId = Client.Pairing?.ServerId;
    }

    /// <summary>Connects to the PC used last time, if it is still paired. False when there is none.</summary>
    public async Task<bool> ReconnectLastAsync(CancellationToken cancellationToken = default)
    {
        if (LastServerId is not { } id || await Store.GetAsync(id) is not { } pairing) return false;
        // Prefer the address discovery heard most recently: DHCP may have moved the PC.
        var seen = _discovery.Servers.FirstOrDefault(s => s.ServerId == id);
        var endpoint = seen is not null
            ? new ServerEndpoint(seen.Host, seen.Port, id, pairing.ServerName)
            : new ServerEndpoint(pairing.Host, pairing.Port, id, pairing.ServerName);
        await ConnectAsync(endpoint, null, cancellationToken);
        return true;
    }

    public async Task DisconnectAsync(bool forgetLast)
    {
        if (forgetLast) LastServerId = null;
        await Client.DisconnectAsync();
    }

    /// <summary>Called when the app comes back to the foreground.</summary>
    public Task ResumeAsync() => Client.Status == ConnectionStatus.Connected ? Client.ResyncAsync() : Task.CompletedTask;

    private void OnStatusChanged(ConnectionStatus status)
    {
        // While linked (or relinking), keep listening so a PC that changes address can be followed.
        lock (_discovery)
        {
            if (status == ConnectionStatus.Connected && !_holdingDiscovery)
            {
                _holdingDiscovery = true;
                _discovery.Acquire();
            }
            else if (status == ConnectionStatus.Disconnected && _holdingDiscovery)
            {
                _holdingDiscovery = false;
                _discovery.Release();
            }
        }
    }

    private void OnDiscovered(DiscoveredServer server)
    {
        if (Client.Pairing?.ServerId == server.ServerId) Client.UpdateAddress(server.Host, server.Port);
    }
}
