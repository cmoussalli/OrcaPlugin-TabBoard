namespace TabBoard.Core.Protocol;

// The dashboard sections the TabBoard plugin sends. Mirrors plugin/src/wire.ts (protocol v1);
// keep both in step. JSON is camelCase; unknown fields are ignored so newer plugins stay readable.

public sealed record ServerInfo
{
    public string ServerId { get; init; } = "";
    public string ServerName { get; init; } = "";
    public string Platform { get; init; } = "";
    public string HostApi { get; init; } = "";
    public string PluginVersion { get; init; } = "";
    public bool ActionsAllowed { get; init; }
    public long StartedAt { get; init; }
}

public sealed record MachineInfo
{
    public int CpuPercent { get; init; }
    public long MemUsedBytes { get; init; }
    public long MemTotalBytes { get; init; }
    public long UptimeSeconds { get; init; }
    public int Cores { get; init; }
}

public sealed record ProjectInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "git";
    public string? HostId { get; init; }
    public string Path { get; init; } = "";
    public bool Hidden { get; init; }
}

public sealed record WorkspaceInfo
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "worktree";
    public string Name { get; init; } = "";
    public string? Project { get; init; }
    public string? ProjectId { get; init; }
    public string Path { get; init; } = "";
    public string? Branch { get; init; }
    public string? HostId { get; init; }
    /// <summary>working, permission, done, active, inactive, or null.</summary>
    public string? State { get; init; }
    public bool Unread { get; init; }
    public int TerminalCount { get; init; }
    public long? LastActivityAt { get; init; }
}

public static class AgentStates
{
    public const string Working = "working";
    public const string Blocked = "blocked";
    public const string Waiting = "waiting";
    public const string Done = "done";

    public static bool NeedsPerson(string state) => state is Blocked or Waiting;
}

public sealed record AgentInfo
{
    public string Key { get; init; } = "";
    /// <summary>terminal or chat.</summary>
    public string Kind { get; init; } = "terminal";
    public string? Agent { get; init; }
    public string? Title { get; init; }
    public string State { get; init; } = AgentStates.Done;
    public long? StateStartedAt { get; init; }
    public string? WorkspaceId { get; init; }
    public string? WorkspaceName { get; init; }
    public string? Repo { get; init; }
    public string? TerminalId { get; init; }
    public string? PaneKey { get; init; }
    public string? SessionId { get; init; }
    public string? Task { get; init; }
    public string? LastMessage { get; init; }
    public long? UpdatedAt { get; init; }

    public bool NeedsPerson => AgentStates.NeedsPerson(State);
}

public sealed record AutomationInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Agent { get; init; } = "";
    public string Prompt { get; init; } = "";
    public string? ProjectId { get; init; }
    public string? WorkspaceId { get; init; }
    public string? Schedule { get; init; }
    public string Timezone { get; init; } = "";
    public bool Enabled { get; init; }
    public long? NextRunAt { get; init; }
    public long? LastRunAt { get; init; }
}

public sealed record AutomationRunInfo
{
    public string Id { get; init; } = "";
    public string? AutomationId { get; init; }
    public string? AutomationName { get; init; }
    public string Status { get; init; } = "";
    public long? StartedAt { get; init; }
    public long? FinishedAt { get; init; }
}

public sealed record SessionInfo
{
    public string SessionId { get; init; } = "";
    public string Agent { get; init; } = "";
    public string Title { get; init; } = "";
    public string? WorkspaceId { get; init; }
    public string? Branch { get; init; }
    public long UpdatedAt { get; init; }
    public int MessageCount { get; init; }
    public long TotalTokens { get; init; }
    public bool Running { get; init; }
}

public sealed record BotInfo
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Agent { get; init; }
    public bool Paused { get; init; }
    public string? Specialty { get; init; }
    public int ChatCount { get; init; }
}

public sealed record OrchestrationRunInfo
{
    public string Id { get; init; } = "";
    public string Objective { get; init; } = "";
    public bool Legacy { get; init; }
}

public sealed record ActivityItem
{
    public string Id { get; init; } = "";
    public long At { get; init; }
    /// <summary>agent.state, agent.tool, workspace.created, workspace.removed, automation.run, action.</summary>
    public string Kind { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Detail { get; init; }
    public string? WorkspaceId { get; init; }
    public string? AgentKey { get; init; }
    /// <summary>neutral, accent, success, warning, danger.</summary>
    public string Tone { get; init; } = "neutral";
}

/// <summary>The UDP beacon a TabBoard plugin broadcasts on <see cref="Wire.DiscoveryPort"/>.</summary>
public sealed record Beacon
{
    public string Svc { get; init; } = "";
    public int V { get; init; }
    public string ServerId { get; init; } = "";
    public string Name { get; init; } = "";
    public int Port { get; init; }
    public string[] Addresses { get; init; } = [];
}

public sealed record ActionResult(bool Ok, System.Text.Json.JsonElement? Data, string? ErrorCode, string? ErrorMessage);
