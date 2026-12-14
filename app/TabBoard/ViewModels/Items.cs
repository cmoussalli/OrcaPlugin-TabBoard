using CommunityToolkit.Mvvm.ComponentModel;
using TabBoard.Core.Protocol;

namespace TabBoard.ViewModels;

/// <summary>Rows the dashboard lists. Each refreshes in place from a new model and recomputes its
/// relative times when the dashboard's clock ticks.</summary>
public abstract partial class TimedItem : ObservableObject
{
    public abstract void RefreshTime();
}

public sealed partial class AgentItem : TimedItem, IKeyed<AgentInfo>
{
    public AgentItem(AgentInfo model) => Update(model);

    public AgentInfo Model { get; private set; } = new();
    public string Key => Model.Key;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial string AgentName { get; set; } = "";
    [ObservableProperty] public partial string StateLabel { get; set; } = "";
    [ObservableProperty] public partial Color StateColor { get; set; } = Palette.Muted;
    [ObservableProperty] public partial Color StateSoft { get; set; } = Palette.Surface2;
    [ObservableProperty] public partial string Detail { get; set; } = "";
    [ObservableProperty] public partial bool HasDetail { get; set; }
    [ObservableProperty] public partial string Ago { get; set; } = "";
    [ObservableProperty] public partial bool NeedsPerson { get; set; }
    /// <summary>The agent's first letter, for its avatar.</summary>
    [ObservableProperty] public partial string Initial { get; set; } = "";

    public void Update(AgentInfo model)
    {
        Model = model;
        Initial = (model.Agent is { Length: > 0 } a ? a[..1] : "A").ToUpperInvariant();
        Title = model.Title ?? model.Task ?? model.Agent ?? "Agent";
        Subtitle = string.Join(" · ", new[] { model.WorkspaceName, model.Repo }.Where(s => !string.IsNullOrEmpty(s)).Distinct());
        AgentName = (model.Agent ?? (model.Kind == "chat" ? "chat" : "agent")) + (model.Kind == "chat" ? " · chat" : "");
        StateLabel = Format.StateLabel(model.State);
        (StateColor, StateSoft) = Palette.ForAgentState(model.State);
        Detail = model.Task is { Length: > 0 } task && task != Title ? task : model.LastMessage ?? "";
        HasDetail = Detail.Length > 0;
        NeedsPerson = model.NeedsPerson;
        RefreshTime();
    }

    public override void RefreshTime() => Ago = Format.Ago(Model.StateStartedAt ?? Model.UpdatedAt);
}

public sealed partial class WorkspaceItem : TimedItem, IKeyed<WorkspaceInfo>
{
    public WorkspaceItem(WorkspaceInfo model) => Update(model);

    public WorkspaceInfo Model { get; private set; } = new();
    public string Key => Model.Id;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial string StateLabel { get; set; } = "";
    [ObservableProperty] public partial Color StateColor { get; set; } = Palette.Muted;
    [ObservableProperty] public partial Color StateSoft { get; set; } = Palette.Surface2;
    [ObservableProperty] public partial string Terminals { get; set; } = "";
    [ObservableProperty] public partial bool Unread { get; set; }
    [ObservableProperty] public partial string Ago { get; set; } = "";

    public void Update(WorkspaceInfo model)
    {
        Model = model;
        Name = model.Name;
        Subtitle = string.Join(" · ", new[] { model.Project, model.Branch }.Where(s => !string.IsNullOrEmpty(s)).Distinct());
        StateLabel = Format.WorkspaceStateLabel(model.State);
        (StateColor, StateSoft) = Palette.ForWorkspaceState(model.State);
        Terminals = model.TerminalCount switch { 0 => "", 1 => "1 terminal", var n => $"{n} terminals" };
        Unread = model.Unread;
        RefreshTime();
    }

    public override void RefreshTime() => Ago = Format.Ago(Model.LastActivityAt);
}

public sealed partial class AutomationItem : TimedItem, IKeyed<AutomationInfo>
{
    public AutomationItem(AutomationInfo model) => Update(model);

    public AutomationInfo Model { get; private set; } = new();
    public string Key => Model.Id;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial string Next { get; set; } = "";
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial Color DotColor { get; set; } = Palette.Muted;

    public void Update(AutomationInfo model)
    {
        Model = model;
        Name = model.Name;
        Subtitle = $"{Format.Schedule(model.Schedule)} · {model.Agent}";
        Enabled = model.Enabled;
        DotColor = model.Enabled ? Palette.Success : Palette.Faint;
        RefreshTime();
    }

    public override void RefreshTime() =>
        Next = !Model.Enabled ? "Paused" : Model.NextRunAt is { } next ? $"Next {Format.In(next)}" : "";
}

public sealed partial class RunItem : TimedItem, IKeyed<AutomationRunInfo>
{
    public RunItem(AutomationRunInfo model) => Update(model);

    public AutomationRunInfo Model { get; private set; } = new();
    public string Key => Model.Id;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Status { get; set; } = "";
    [ObservableProperty] public partial Color StatusColor { get; set; } = Palette.Muted;
    [ObservableProperty] public partial string Ago { get; set; } = "";

    public void Update(AutomationRunInfo model)
    {
        Model = model;
        Title = model.AutomationName ?? "Automation";
        Status = model.Status;
        StatusColor = model.Status.ToLowerInvariant() switch
        {
            var s when s.Contains("fail") || s.Contains("error") => Palette.Danger,
            var s when s.Contains("run") || s.Contains("start") => Palette.AccentText,
            var s when s.Contains("succe") || s.Contains("done") || s.Contains("complete") => Palette.Success,
            _ => Palette.Muted,
        };
        RefreshTime();
    }

    public override void RefreshTime() => Ago = Format.Ago(Model.StartedAt);
}

public sealed partial class ActivityRow : TimedItem
{
    public ActivityRow(ActivityItem model)
    {
        Model = model;
        Dot = Palette.ForTone(model.Tone);
        RefreshTime();
    }

    public ActivityItem Model { get; }
    public string Title => Model.Title;
    public string Detail => Model.Detail ?? "";
    public bool HasDetail => !string.IsNullOrEmpty(Model.Detail);
    public Color Dot { get; }

    [ObservableProperty] public partial string Ago { get; set; } = "";

    public override void RefreshTime() => Ago = Format.Ago(Model.At);
}

public sealed partial class BotItem : ObservableObject, IKeyed<BotInfo>
{
    public BotItem(BotInfo model) => Update(model);

    public BotInfo Model { get; private set; } = new();
    public string Key => Model.Id;

    [ObservableProperty] public partial string Name { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial Color DotColor { get; set; } = Palette.Muted;

    public void Update(BotInfo model)
    {
        Model = model;
        Name = model.Name;
        Subtitle = string.Join(" · ", new[] { model.Paused ? "paused" : model.Agent, model.ChatCount == 1 ? "1 chat" : $"{model.ChatCount} chats" }.Where(s => !string.IsNullOrEmpty(s)));
        DotColor = model.Paused ? Palette.Faint : Palette.Success;
    }
}

public sealed partial class SessionItem : TimedItem, IKeyed<SessionInfo>
{
    public SessionItem(SessionInfo model) => Update(model);

    public SessionInfo Model { get; private set; } = new();
    public string Key => Model.SessionId;

    [ObservableProperty] public partial string Title { get; set; } = "";
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial bool Running { get; set; }
    [ObservableProperty] public partial string Ago { get; set; } = "";

    public void Update(SessionInfo model)
    {
        Model = model;
        Title = string.IsNullOrWhiteSpace(model.Title) ? "Untitled session" : model.Title;
        Subtitle = $"{model.Agent} · {model.MessageCount} msgs · {Format.Tokens(model.TotalTokens)}";
        Running = model.Running;
        RefreshTime();
    }

    public override void RefreshTime() => Ago = Format.Ago(Model.UpdatedAt);
}
