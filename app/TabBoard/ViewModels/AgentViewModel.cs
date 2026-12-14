using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TabBoard.Core.Client;
using TabBoard.Core.Protocol;
using TabBoard.Services;

namespace TabBoard.ViewModels;

/// <summary>One agent: what it is doing, the tail of its terminal, and a reply box when it waits.</summary>
public sealed partial class AgentViewModel : ObservableObject, IQueryAttributable
{
    public static readonly string[] QuickReplies = ["yes", "no", "continue", "1", "2"];

    private readonly ConnectionService _connection;
    private readonly ActionRunner _actions;
    private IDispatcherTimer? _poll;
    private string _key = "";

    public AgentViewModel(ConnectionService connection, ActionRunner actions)
    {
        _connection = connection;
        _actions = actions;
        Client.State.Changed += name =>
        {
            if (name is "agents" or "*") MainThread.BeginInvokeOnMainThread(Refresh);
        };
    }

    private TabBoardClient Client => _connection.Client;

    public AgentItem? Agent { get; private set; }

    [ObservableProperty] public partial bool Gone { get; set; }
    [ObservableProperty] public partial bool HasTerminal { get; set; }
    [ObservableProperty] public partial string Terminal { get; set; } = "";
    [ObservableProperty] public partial bool CanReply { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial string Reply { get; set; } = "";
    [ObservableProperty] public partial string ReplyHint { get; set; } = "";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _key = query.TryGetValue("key", out var key) ? key as string ?? "" : "";
        Agent = null;
        Terminal = "";
        Reply = "";
        Refresh();
    }

    public void OnAppearing()
    {
        Refresh();
        _ = ReadTerminal();
        if (_poll is null)
        {
            _poll = Application.Current!.Dispatcher.CreateTimer();
            _poll.Interval = TimeSpan.FromSeconds(4);
            _poll.Tick += (_, _) => _ = ReadTerminal();
        }
        _poll.Start();
    }

    public void OnDisappearing() => _poll?.Stop();

    private void Refresh()
    {
        var model = Client.State.Agents.FirstOrDefault(a => a.Key == _key);
        Gone = model is null && Agent is not null;
        if (model is null) return;
        if (Agent is null)
        {
            Agent = new AgentItem(model);
            OnPropertyChanged(nameof(Agent));
        }
        else
        {
            Agent.Update(model);
        }
        HasTerminal = model.TerminalId is not null;
        CanReply = model.NeedsPerson;
        ReplyHint = model.NeedsPerson
            ? model.Kind == "chat" ? "Sent to the chat as your next message." : "Typed into its terminal, then Enter."
            : "Replies open up when the agent waits for you.";
    }

    private async Task ReadTerminal()
    {
        if (Agent?.Model.TerminalId is not { } terminalId || Client.Status != ConnectionStatus.Connected) return;
        var result = await Client.RunActionAsync(Wire.Actions.TerminalRead, new JsonObject { ["terminalId"] = terminalId, ["maxLines"] = 200 });
        if (!result.Ok || result.Data is not { } data || !data.TryGetProperty("lines", out var lines)) return;
        // Trailing blank lines are the empty prompt area of a TUI: drop them.
        var text = string.Join('\n', lines.EnumerateArray().Select(l => l.GetString() ?? "")).TrimEnd();
        if (text != Terminal) Terminal = text;
    }

    [RelayCommand]
    private void Quick(string text) => Reply = text;

    [RelayCommand]
    private async Task Send()
    {
        if (Agent is null || string.IsNullOrWhiteSpace(Reply)) return;
        IsBusy = true;
        try
        {
            var result = await _actions.RunAsync(Wire.Actions.AgentReply, new JsonObject { ["agentKey"] = Agent.Key, ["text"] = Reply },
                "Send this reply?", $"To \"{Agent.Title}\":\n\n{Reply}", "Send");
            if (result is { Ok: true })
            {
                Reply = "";
                await Task.Delay(600);
                await ReadTerminal();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ShowOnPc()
    {
        if (Agent?.Model is not { } m) return;
        if (m.TerminalId is { } terminalId)
            await _actions.RunAsync(Wire.Actions.TerminalFocus, new JsonObject { ["terminalId"] = terminalId }, "Show on the PC?", $"Orca brings \"{Agent.Title}\" to the front.", "Show");
        else if (m.WorkspaceId is { } workspaceId)
            await _actions.RunAsync(Wire.Actions.WorkspaceOpen, new JsonObject { ["workspaceId"] = workspaceId }, "Show on the PC?", $"Orca opens {m.WorkspaceName ?? "its workspace"}.", "Show");
    }

    [RelayCommand]
    private Task Close() => Shell.Current.GoToAsync("..");
}
