using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TabBoard.Core.Client;
using TabBoard.Core.Discovery;
using TabBoard.Core.Protocol;
using TabBoard.Core.Transport;
using TabBoard.Services;

namespace TabBoard.ViewModels;

public sealed record PcItem(string ServerId, string Name, string Host, int Port, string Note, bool Paired, bool Online = false)
{
    public string Address => $"{Host}:{Port}";
    public Color NoteColor => Online ? Palette.Success : Palette.Faint;
    public Color NoteSoft => Online ? Palette.SuccessSoft : Palette.Surface2;
}

/// <summary>Pick a PC: the ones paired before, the ones heard on the network, or an address.</summary>
public sealed partial class ConnectViewModel : ObservableObject
{
    private static bool _triedAutoConnect;
    private readonly ConnectionService _connection;
    private readonly DiscoveryService _discovery;
    private readonly Dialogs _dialogs;

    public ConnectViewModel(ConnectionService connection, DiscoveryService discovery, Dialogs dialogs)
    {
        _connection = connection;
        _discovery = discovery;
        _dialogs = dialogs;
    }

    public ObservableCollection<PcItem> Paired { get; } = [];
    public ObservableCollection<PcItem> Found { get; } = [];

    [ObservableProperty] public partial string Host { get; set; } = "";
    [ObservableProperty] public partial string Port { get; set; } = Wire.DefaultPort.ToString();
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial string? Busy { get; set; }
    [ObservableProperty] public partial bool HasPaired { get; set; }
    [ObservableProperty] public partial bool NothingFound { get; set; } = true;

    public async Task OnAppearingAsync()
    {
        _discovery.Discovered += OnDiscovered;
        _discovery.Acquire();
        await LoadPairedAsync();
        RebuildFound();
        if (_connection.Client.LastError is { } reason && _connection.Client.Status == ConnectionStatus.Disconnected) Error = reason;

        if (!_triedAutoConnect)
        {
            _triedAutoConnect = true;
            await RunConnectAsync("Reconnecting to the last PC…", async () =>
            {
                if (await _connection.ReconnectLastAsync()) await Shell.Current.GoToAsync("//dashboard");
            });
        }
    }

    public void OnDisappearing()
    {
        _discovery.Discovered -= OnDiscovered;
        _discovery.Release();
    }

    private async Task LoadPairedAsync()
    {
        var records = await _connection.Store.ListAsync();
        Paired.Clear();
        foreach (var r in records)
        {
            var seen = _discovery.Servers.FirstOrDefault(s => s.ServerId == r.ServerId);
            var note = seen is not null ? "On this network" : r.LastConnectedAt is { } last ? $"Last connected {last.LocalDateTime:g}" : "Paired";
            Paired.Add(new PcItem(r.ServerId, r.ServerName, seen?.Host ?? r.Host, seen?.Port ?? r.Port, note, true, seen is not null));
        }
        HasPaired = Paired.Count > 0;
    }

    private void OnDiscovered(DiscoveredServer server) => MainThread.BeginInvokeOnMainThread(async () =>
    {
        RebuildFound();
        if (Paired.Any(p => p.ServerId == server.ServerId)) await LoadPairedAsync();
    });

    private void RebuildFound()
    {
        var paired = Paired.Select(p => p.ServerId).ToHashSet();
        Found.Clear();
        foreach (var s in _discovery.Servers.Where(s => !paired.Contains(s.ServerId)).OrderBy(s => s.Name))
            Found.Add(new PcItem(s.ServerId, s.Name, s.Host, s.Port, "Ready to pair", false, true));
        NothingFound = Found.Count == 0;
    }

    [RelayCommand]
    private Task Connect(PcItem pc) => ConnectToAsync(new ServerEndpoint(pc.Host, pc.Port, pc.ServerId, pc.Name));

    [RelayCommand]
    private Task ConnectManual()
    {
        if (string.IsNullOrWhiteSpace(Host) || !int.TryParse(Port, out var port) || port is < 1 or > 65535)
        {
            Error = "Enter the PC's address and port, as Orca's TabBoard panel shows them.";
            return Task.CompletedTask;
        }
        return ConnectToAsync(new ServerEndpoint(Host.Trim(), port));
    }

    [RelayCommand]
    private async Task Forget(PcItem pc)
    {
        if (!await _dialogs.ConfirmAsync($"Forget {pc.Name}?", "This tablet will need a new pairing code to connect again. Remove it from Orca's TabBoard panel too.", "Forget")) return;
        await _connection.Store.RemoveAsync(pc.ServerId);
        await LoadPairedAsync();
        RebuildFound();
    }

    private Task ConnectToAsync(ServerEndpoint endpoint) => RunConnectAsync($"Connecting to {endpoint.Name ?? endpoint.Host}…", async () =>
    {
        string? code = null;
        while (true)
        {
            try
            {
                await _connection.ConnectAsync(endpoint, code);
                await Shell.Current.GoToAsync("//dashboard");
                return;
            }
            catch (TabBoardException ex) when (ex.Code is "needs_pairing" or "pairing_failed" or "auth_failed")
            {
                var name = ex.ServerName ?? endpoint.Name ?? endpoint.Host;
                var message = ex.Code == "pairing_failed"
                    ? "That code didn't match. Check the code in Orca's TabBoard panel and try again."
                    : $"In Orca on {name}, open the TabBoard panel, press \"Pair a tablet\", and enter the 6-digit code here.";
                code = await _dialogs.PromptAsync($"Pair with {name}", message, "Pair", "123 456", 7, Keyboard.Numeric);
                if (string.IsNullOrWhiteSpace(code)) return;
            }
        }
    });

    private async Task RunConnectAsync(string busy, Func<Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        Busy = busy;
        Error = null;
        try
        {
            await work();
        }
        catch (TabBoardException ex)
        {
            Error = ex.Code switch
            {
                "unreachable" => $"{ex.Message}. Check that the tablet is on the same Wi-Fi, TabBoard is enabled in Orca, and the PC's firewall allows the port.",
                "pairing_closed" => "Pairing isn't open on the PC. In Orca's TabBoard panel press \"Pair a tablet\" first, then try again.",
                "too_many_devices" => "Too many tablets are paired with that PC. Remove one in Orca's TabBoard panel.",
                "unsupported_version" => ex.Message,
                _ => ex.Message,
            };
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
            Busy = null;
            await LoadPairedAsync();
            RebuildFound();
        }
    }
}
