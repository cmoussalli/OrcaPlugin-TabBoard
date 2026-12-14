using Android.Content;
using Android.Net.Wifi;

namespace TabBoard.Services;

public sealed partial class DiscoveryService
{
    private WifiManager.MulticastLock? _multicastLock;

    // Without this lock most Android Wi-Fi chips drop broadcast packets to save power.
    partial void AcquirePlatformLock()
    {
        if (_multicastLock is { IsHeld: true }) return;
        var wifi = (WifiManager?)Android.App.Application.Context.GetSystemService(Context.WifiService);
        _multicastLock = wifi?.CreateMulticastLock("tabboard-discovery");
        _multicastLock?.SetReferenceCounted(false);
        _multicastLock?.Acquire();
    }

    partial void ReleasePlatformLock()
    {
        if (_multicastLock is { IsHeld: true }) _multicastLock.Release();
        _multicastLock = null;
    }
}
