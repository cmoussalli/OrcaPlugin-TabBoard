using TabBoard.Core.Discovery;

namespace TabBoard.Services;

/// <summary>Listens for TabBoard beacons; on Android it holds a Wi-Fi multicast lock meanwhile.</summary>
public sealed partial class DiscoveryService : IDisposable
{
    private readonly BeaconListener _listener = new();
    private int _users;

    public event Action<DiscoveredServer>? Discovered
    {
        add => _listener.Discovered += value;
        remove => _listener.Discovered -= value;
    }

    public IReadOnlyList<DiscoveredServer> Servers => _listener.Servers;

    /// <summary>Reference counted: the connect page and a live connection both keep it running.</summary>
    public void Acquire()
    {
        if (Interlocked.Increment(ref _users) != 1) return;
        try
        {
            AcquirePlatformLock();
            _listener.Start();
        }
        catch (Exception ex)
        {
            // Port busy or no Wi-Fi: discovery is a convenience, typing the address still works.
            System.Diagnostics.Debug.WriteLine($"TabBoard discovery unavailable: {ex.Message}");
        }
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref _users) != 0) return;
        _listener.Stop();
        ReleasePlatformLock();
    }

    public void Dispose()
    {
        _listener.Dispose();
        ReleasePlatformLock();
    }

    partial void AcquirePlatformLock();
    partial void ReleasePlatformLock();
}
