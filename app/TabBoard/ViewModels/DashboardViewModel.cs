using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TabBoard.Core.Client;
using TabBoard.Core.Protocol;
using TabBoard.Services;

namespace TabBoard.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    /// <summary>Agents Orca can start, as `orca agent installed` names them. A safe default list.</summary>
    public static readonly string[] LaunchableAgents = ["claude", "codex", "opencode", "copilot", "cursor", "gemini"];
    private const int ActivityShown = 80;
    private const int FinishedShown = 8;

    private readonly ConnectionService _connection;
    private readonly ActionRunner _actions;
    private readonly Dialogs _dialogs;
    private readonly CompletedWorkspaces _completed = new();
    private IDispatcherTimer? _clock;
    private bool _visible;

    public DashboardViewModel(ConnectionService connection, ActionRunner actions, Dialogs dialogs)
    {
        _connection = connection;
        _actions = actions;
        _dialogs = dialogs;
        Client.State.Changed += name => MainThread.BeginInvokeOnMainThread(() => Apply(name));
        Client.StatusChanged += _ => MainThread.BeginInvokeOnMainThread(ApplyStatus);
    }

    private TabBoardClient Client => _connection.Client;

    public ObservableCollection<AgentItem> NeedsYou { get; } = [];
    public ObservableCollection<AgentItem> Working { get; } = [];
    public ObservableCollection<AgentItem> Finished { get; } = [];
    public ObservableCollection<WorkspaceItem> Workspaces { get; } = [];
    /// <summary>Finished workspaces, kept until swiped away.</summary>
    public ObservableCollection<WorkspaceItem> Completed { get; } = [];
    public ObservableCollection<AutomationItem> Automations { get; } = [];
    public ObservableCollection<RunItem> Runs { get; } = [];
    public ObservableCollection<ActivityRow> Activity { get; } = [];
    public ObservableCollection<BotItem> Bots { get; } = [];
    public ObservableCollection<SessionItem> Sessions { get; } = [];

    [ObservableProperty] public partial string ServerName { get; set; } = "";
    [ObservableProperty] public partial string StatusText { get; set; } = "";
    [ObservableProperty] public partial Color StatusColor { get; set; } = Palette.Muted;
    [ObservableProperty] public partial string? Banner { get; set; }
    [ObservableProperty] public partial string Clock { get; set; } = "";
    [ObservableProperty] public partial string DateText { get; set; } = "";
    [ObservableProperty] public partial string CpuText { get; set; } = "–";
    [ObservableProperty] public partial string MemText { get; set; } = "–";
    [ObservableProperty] public partial double CpuValue { get; set; }
    [ObservableProperty] public partial double MemValue { get; set; }
    [ObservableProperty] public partial int NeedsCount { get; set; }
    [ObservableProperty] public partial int WorkingCount { get; set; }
    [ObservableProperty] public partial int WorkspaceCount { get; set; }
    [ObservableProperty] public partial int AutomationCount { get; set; }
    [ObservableProperty] public partial string WorkspaceLabel { get; set; } = "Workspaces";
    [ObservableProperty] public partial string AutomationLabel { get; set; } = "Automations";
    [ObservableProperty] public partial int CompletedCount { get; set; }
    [ObservableProperty] public partial bool HasCompleted { get; set; }
    [ObservableProperty] public partial int FinishedCount { get; set; }
    [ObservableProperty] public partial bool NobodyWaiting { get; set; } = true;
    [ObservableProperty] public partial bool HasBots { get; set; }
    [ObservableProperty] public partial bool HasRuns { get; set; }

    public void OnAppearing()
    {
        _visible = true;
        Apply("*");
        ApplyStatus();
        RefreshClock();
        _clock ??= CreateClock();
        _clock.Start();
        DeviceDisplay.Current.KeepScreenOn = true; // A dashboard that sleeps is not a dashboard.
    }

    public void OnDisappearing()
    {
        _visible = false;
        _clock?.Stop();
        DeviceDisplay.Current.KeepScreenOn = false;
    }

    private IDispatcherTimer CreateClock()
    {
        var timer = Application.Current!.Dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(5);
        timer.Tick += (_, _) =>
        {
            RefreshClock();
            RefreshTimes();
        };
        return timer;
    }

    private void RefreshClock()
    {
        var now = DateTime.Now;
        Clock = now.ToString("HH:mm");
        DateText = now.ToString("ddd d MMM");
    }

    private void RefreshTimes()
    {
        foreach (var list in new IEnumerable<TimedItem>[] { NeedsYou, Working, Finished, Workspaces, Completed, Automations, Runs, Activity, Sessions })
            foreach (var item in list) item.RefreshTime();
    }

    private void ApplyStatus()
    {
        (StatusText, StatusColor) = Client.Status switch
        {
            ConnectionStatus.Connected => ("Live", Palette.Success),
            ConnectionStatus.Reconnecting => ("Reconnecting…", Palette.Warning),
            ConnectionStatus.Connecting => ("Connecting…", Palette.Warning),
            _ => ("Offline", Palette.Danger),
        };
        Banner = Client.Status == ConnectionStatus.Connected ? null : Client.LastError;
        if (Client.Status == ConnectionStatus.Disconnected && _visible && Client.LastError is not null)
        {
            // Revoked or unpaired: back to the PC list, which explains and offers to pair again.
            _ = Shell.Current.GoToAsync("//connect");
        }
    }

    private void Apply(string section)
    {
        var s = Client.State;
        var all = section == "*";
        if (all || section == "server") ServerName = s.Server?.ServerName ?? Client.Pairing?.ServerName ?? "";
        if (all || section == "machine") ApplyMachine(s.Machine);
        if (all || section == "agents") ApplyAgents(s.Agents);
        if (all || section == "workspaces" || section == "server") ApplyWorkspaces(s.Workspaces, s.Server?.ServerId);
        if (all || section == "automations")
        {
            var ordered = s.Automations.OrderByDescending(a => a.Enabled).ThenBy(a => a.NextRunAt ?? long.MaxValue).ToList();
            CollectionSync.Sync(Automations, ordered, a => a.Id, a => new AutomationItem(a));
            AutomationCount = ordered.Count(a => a.Enabled);
            AutomationLabel = AutomationCount == 1 ? "Automation" : "Automations";
        }
        if (all || section == "automationRuns" || section == "automations")
        {
            // Fall back to the automation list when a run arrived without its name.
            var names = s.Automations.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().Name);
            var runs = s.AutomationRuns.Take(6)
                .Select(r => r.AutomationName is null && r.AutomationId is { } id && names.TryGetValue(id, out var n) ? r with { AutomationName = n } : r)
                .ToList();
            CollectionSync.Sync(Runs, runs, r => r.Id, r => new RunItem(r));
            HasRuns = Runs.Count > 0;
        }
        if (all || section == "bots")
        {
            CollectionSync.Sync(Bots, s.Bots, b => b.Id, b => new BotItem(b));
            HasBots = Bots.Count > 0;
        }
        if (all || section == "sessions")
        {
            CollectionSync.Sync(Sessions, s.Sessions.Where(x => !x.Running).Take(8).ToList(), x => x.SessionId, x => new SessionItem(x));
        }
        if (all) ResetActivity(s.Activity);
        else if (section == "activity") PrependActivity(s.Activity);
    }

    private void ApplyWorkspaces(IReadOnlyList<WorkspaceInfo> workspaces, string? serverId)
    {
        serverId ??= Client.Pairing?.ServerId;
        if (serverId is null) return; // Not known yet: wait for the server section.
        _completed.Use(serverId);
        _completed.Observe(workspaces);

        var ordered = workspaces
            .Where(w => !_completed.Contains(w.Id))
            .Where(w => w.State is not null and not "inactive" || w.TerminalCount > 0)
            .OrderBy(w => w.State switch { "permission" => 0, "working" => 1, "active" => 2, "done" => 3, _ => 4 })
            .ThenByDescending(w => w.LastActivityAt ?? 0)
            .ToList();
        CollectionSync.Sync(Workspaces, ordered, w => w.Id, w => new WorkspaceItem(w));
        WorkspaceCount = ordered.Count;
        WorkspaceLabel = ordered.Count == 1 ? "Workspace" : "Workspaces";

        CollectionSync.Sync(Completed, _completed.List(), w => w.Id, w => new WorkspaceItem(w));
        CompletedCount = Completed.Count;
        HasCompleted = Completed.Count > 0;
    }

    private void ApplyMachine(MachineInfo? m)
    {
        if (m is null) return;
        CpuValue = m.CpuPercent / 100.0;
        CpuText = $"{m.CpuPercent}%";
        MemValue = m.MemTotalBytes > 0 ? (double)m.MemUsedBytes / m.MemTotalBytes : 0;
        MemText = $"{Format.Bytes(m.MemUsedBytes)} of {Format.Bytes(m.MemTotalBytes)}";
    }

    private void ApplyAgents(IReadOnlyList<AgentInfo> agents)
    {
        var needs = agents.Where(a => a.NeedsPerson).OrderBy(a => a.StateStartedAt ?? a.UpdatedAt ?? 0).ToList();
        var working = agents.Where(a => a.State == AgentStates.Working).OrderByDescending(a => a.StateStartedAt ?? a.UpdatedAt ?? 0).ToList();
        var finished = agents.Where(a => a.State == AgentStates.Done)
            .OrderByDescending(a => a.UpdatedAt ?? a.StateStartedAt ?? 0)
            .Take(FinishedShown).ToList();
        CollectionSync.Sync(NeedsYou, needs, a => a.Key, a => new AgentItem(a));
        CollectionSync.Sync(Working, working, a => a.Key, a => new AgentItem(a));
        CollectionSync.Sync(Finished, finished, a => a.Key, a => new AgentItem(a));
        NeedsCount = needs.Count;
        WorkingCount = working.Count;
        FinishedCount = finished.Count;
        NobodyWaiting = needs.Count == 0;
    }

    private void ResetActivity(IReadOnlyList<ActivityItem> items)
    {
        Activity.Clear();
        foreach (var item in items.Take(ActivityShown)) Activity.Add(new ActivityRow(item));
    }

    /// <summary>New items arrive at the top; inserting keeps the feed from jumping.</summary>
    private void PrependActivity(IReadOnlyList<ActivityItem> items)
    {
        var newest = Activity.Count > 0 ? Activity[0].Model.Id : null;
        var fresh = items.TakeWhile(i => i.Id != newest).Take(ActivityShown).ToList();
        for (var i = fresh.Count - 1; i >= 0; i--) Activity.Insert(0, new ActivityRow(fresh[i]));
        while (Activity.Count > ActivityShown) Activity.RemoveAt(Activity.Count - 1);
    }

    // ---- Commands --------------------------------------------------------------------------------

    [RelayCommand]
    private Task OpenAgent(AgentItem agent) =>
        Shell.Current.GoToAsync("agent", new Dictionary<string, object> { ["key"] = agent.Key });

    [RelayCommand]
    private async Task ShowOnPc(AgentItem agent)
    {
        var m = agent.Model;
        if (m.TerminalId is { } terminalId)
            await _actions.RunAsync(Wire.Actions.TerminalFocus, new JsonObject { ["terminalId"] = terminalId }, "Show on the PC?", $"Orca brings \"{agent.Title}\" to the front.", "Show");
        else if (m.WorkspaceId is { } workspaceId)
            await _actions.RunAsync(Wire.Actions.WorkspaceOpen, new JsonObject { ["workspaceId"] = workspaceId }, "Show on the PC?", $"Orca opens {m.WorkspaceName ?? "its workspace"}.", "Show");
    }

    [RelayCommand]
    private Task WorkspaceTapped(WorkspaceItem workspace) =>
        // Tapping a workspace shows it on the PC straight away: no chooser, no confirmation.
        _actions.RunAsync(Wire.Actions.WorkspaceOpen, new JsonObject { ["workspaceId"] = workspace.Key }, null, "", "");

    /// <summary>Swiped left: the completed workspace leaves the board.</summary>
    public void DismissCompleted(WorkspaceItem workspace)
    {
        _completed.Dismiss(workspace.Key);
        ApplyWorkspaces(Client.State.Workspaces, Client.State.Server?.ServerId);
    }

    /// <summary>Launch-an-agent flow, formerly behind the workspace tap chooser. Not wired to any control yet.</summary>
    [RelayCommand]
    private async Task LaunchAgentInWorkspace(WorkspaceItem workspace)
    {
        var agent = await _dialogs.ChooseAsync($"Agent for {workspace.Name}", LaunchableAgents);
        if (agent is null or "Cancel") return;
        var prompt = await _dialogs.PromptAsync($"Launch {agent}", "What should it do? (optional)", "Next", "Leave empty to just open it", 8000);
        if (prompt is null) return;
        var p = new JsonObject { ["workspaceId"] = workspace.Key, ["agent"] = agent };
        if (!string.IsNullOrWhiteSpace(prompt)) p["prompt"] = prompt;
        await _actions.RunAsync(Wire.Actions.AgentLaunch, p, $"Launch {agent}?", $"In {workspace.Name}" + (string.IsNullOrWhiteSpace(prompt) ? "." : $":\n\n{prompt}"), "Launch");
    }

    [RelayCommand]
    private async Task RunAutomation(AutomationItem automation)
    {
        var result = await _actions.RunAsync(Wire.Actions.AutomationRun, new JsonObject { ["automationId"] = automation.Key },
            $"Run \"{automation.Name}\" now?", $"{automation.Model.Agent} starts with this prompt:\n\n{automation.Model.Prompt}", "Run now");
        if (result is { Ok: true }) await _dialogs.AlertAsync("Started", $"\"{automation.Name}\" is running on the PC.");
    }

    [RelayCommand]
    private async Task ResumeSession(SessionItem session)
    {
        var m = session.Model;
        var workspaceId = m.WorkspaceId ?? Workspaces.FirstOrDefault()?.Key;
        if (workspaceId is null)
        {
            await _dialogs.AlertAsync("Can't resume", "This session has no workspace Orca can resume it in.");
            return;
        }
        await _actions.RunAsync(Wire.Actions.AgentResume, new JsonObject { ["workspaceId"] = workspaceId, ["agent"] = m.Agent, ["sessionId"] = m.SessionId },
            "Resume this session?", $"{m.Agent}: {session.Title}", "Resume");
    }

    [RelayCommand]
    private async Task Disconnect()
    {
        var choice = await _dialogs.ChooseAsync(ServerName, "Switch PC", "Reconnect now");
        if (choice == "Switch PC")
        {
            await _connection.DisconnectAsync(forgetLast: true);
            await Shell.Current.GoToAsync("//connect");
        }
        else if (choice == "Reconnect now" && Client.Pairing is { } p)
        {
            try
            {
                await _connection.ConnectAsync(new(p.Host, p.Port, p.ServerId, p.ServerName));
            }
            catch (Exception ex)
            {
                await _dialogs.AlertAsync("Still offline", ex.Message);
            }
        }
    }
}
