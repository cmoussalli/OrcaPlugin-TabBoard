using System.Text.Json;
using TabBoard.Core.Protocol;

namespace TabBoard.Core.Client;

/// <summary>
/// The latest copy of every section the plugin sent. Updated on the client's receive thread;
/// <see cref="Changed"/> fires there too, so UI code must marshal to its own thread.
/// </summary>
public sealed class DashboardState
{
    public const int ActivityLimit = 200;

    public ServerInfo? Server { get; private set; }
    public MachineInfo? Machine { get; private set; }
    public IReadOnlyList<ProjectInfo> Projects { get; private set; } = [];
    public IReadOnlyList<WorkspaceInfo> Workspaces { get; private set; } = [];
    public IReadOnlyList<AgentInfo> Agents { get; private set; } = [];
    public IReadOnlyList<AutomationInfo> Automations { get; private set; } = [];
    public IReadOnlyList<AutomationRunInfo> AutomationRuns { get; private set; } = [];
    public IReadOnlyList<SessionInfo> Sessions { get; private set; } = [];
    public IReadOnlyList<BotInfo> Bots { get; private set; } = [];
    public IReadOnlyList<OrchestrationRunInfo> Orchestration { get; private set; } = [];
    public IReadOnlyList<ActivityItem> Activity { get; private set; } = [];
    public long Revision { get; private set; }

    /// <summary>A section changed; the argument is its wire name (e.g. "agents"). "*" after a snapshot.</summary>
    public event Action<string>? Changed;

    public void ApplySnapshot(long rev, JsonElement sections)
    {
        if (sections.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in sections.EnumerateObject())
            {
                ApplyCore(property.Name, property.Value);
            }
        }
        Revision = rev;
        Changed?.Invoke("*");
    }

    public void ApplySection(string name, long rev, JsonElement data)
    {
        if (!ApplyCore(name, data)) return;
        Revision = rev;
        Changed?.Invoke(name);
    }

    public void AddActivity(ActivityItem item)
    {
        var list = new List<ActivityItem>(Activity.Count + 1) { item };
        list.AddRange(Activity.Take(ActivityLimit - 1));
        Activity = list;
        Changed?.Invoke("activity");
    }

    public void Clear()
    {
        Server = null;
        Machine = null;
        Projects = [];
        Workspaces = [];
        Agents = [];
        Automations = [];
        AutomationRuns = [];
        Sessions = [];
        Bots = [];
        Orchestration = [];
        Activity = [];
        Revision = 0;
        Changed?.Invoke("*");
    }

    /// <summary>Stores one section; false for a name this app does not know (a newer plugin).</summary>
    private bool ApplyCore(string name, JsonElement data)
    {
        switch (name)
        {
            case "server": Server = data.Deserialize<ServerInfo>(Wire.Json); return true;
            case "machine": Machine = data.Deserialize<MachineInfo>(Wire.Json); return true;
            case "projects": Projects = List<ProjectInfo>(data); return true;
            case "workspaces": Workspaces = List<WorkspaceInfo>(data); return true;
            case "agents": Agents = List<AgentInfo>(data); return true;
            case "automations": Automations = List<AutomationInfo>(data); return true;
            case "automationRuns": AutomationRuns = List<AutomationRunInfo>(data); return true;
            case "sessions": Sessions = List<SessionInfo>(data); return true;
            case "bots": Bots = List<BotInfo>(data); return true;
            case "orchestration": Orchestration = List<OrchestrationRunInfo>(data); return true;
            case "activity": Activity = List<ActivityItem>(data).Take(ActivityLimit).ToList(); return true;
            default: return false;
        }
    }

    private static IReadOnlyList<T> List<T>(JsonElement data) =>
        data.ValueKind == JsonValueKind.Array ? data.Deserialize<List<T>>(Wire.Json) ?? [] : [];
}
