using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TabBoard.Core.Protocol;

namespace TabBoard.Core.Discovery;

/// <summary>A PC whose TabBoard plugin was heard on the LAN.</summary>
public sealed record DiscoveredServer(string ServerId, string Name, string Host, int Port, string[] Addresses, DateTimeOffset LastSeen);

/// <summary>
/// Listens for the UDP beacons TabBoard plugins broadcast. On Android the app must hold a Wi-Fi
/// multicast lock while this runs, or the radio drops broadcasts to save power.
/// </summary>
public sealed class BeaconListener : IDisposable
{
    private readonly Dictionary<string, DiscoveredServer> _servers = [];
    private readonly object _gate = new();
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    /// <summary>A new PC, or a known one that changed name, address or port. Background thread.</summary>
    public event Action<DiscoveredServer>? Discovered;

    public IReadOnlyList<DiscoveredServer> Servers
    {
        get { lock (_gate) return _servers.Values.ToList(); }
    }

    public bool IsRunning => _udp is not null;

    public void Start(int port = Wire.DiscoveryPort)
    {
        if (_udp is not null) return;
        var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.EnableBroadcast = true;
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));
        _udp = udp;
        _cts = new CancellationTokenSource();
        _ = ListenAsync(udp, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _udp?.Dispose();
        _udp = null;
    }

    public void Dispose() => Stop();

    private async Task ListenAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult packet;
            try
            {
                packet = await udp.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }

            var server = Parse(packet.Buffer, packet.RemoteEndPoint.Address.ToString(), DateTimeOffset.UtcNow);
            if (server is null) continue;
            bool changed;
            lock (_gate)
            {
                changed = !_servers.TryGetValue(server.ServerId, out var known)
                    || known.Host != server.Host || known.Port != server.Port || known.Name != server.Name;
                _servers[server.ServerId] = server;
            }
            if (changed) Discovered?.Invoke(server);
        }
    }

    /// <summary>Reads one beacon; the sender's address is the one to use, it is on our network.</summary>
    public static DiscoveredServer? Parse(byte[] payload, string senderAddress, DateTimeOffset seenAt)
    {
        try
        {
            var beacon = JsonSerializer.Deserialize<Beacon>(Encoding.UTF8.GetString(payload), Wire.Json);
            if (beacon is null || beacon.Svc != "tabboard" || string.IsNullOrEmpty(beacon.ServerId) || beacon.Port is <= 0 or > 65535)
                return null;
            return new DiscoveredServer(beacon.ServerId, beacon.Name, senderAddress, beacon.Port, beacon.Addresses, seenAt);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
