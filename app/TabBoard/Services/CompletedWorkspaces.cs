using System.Text.Json;
using TabBoard.Core.Protocol;

namespace TabBoard.Services;

/// <summary>
/// Workspaces that finished, remembered per PC until the person swipes them away. A workspace
/// counts as completed when Orca reports it done, or when it was busy (working or waiting on the
/// person) and then went idle, inactive or vanished from the list. It leaves the completed list
/// only when dismissed, or when it gets busy again. Kept in Preferences so a restart keeps them.
/// </summary>
public sealed class CompletedWorkspaces
{
    private sealed record Entry(WorkspaceInfo Snapshot, long CompletedAt);

    private sealed class Saved
    {
        public Dictionary<string, Entry> Completed { get; set; } = [];
        public HashSet<string> Dismissed { get; set; } = [];
        public Dictionary<string, WorkspaceInfo> Busy { get; set; } = [];
    }

    private string? _serverId;
    private Saved _s = new();
    private string _lastSaved = "";

    private static string Key(string serverId) => $"completed:{serverId}";
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public bool Contains(string workspaceId) => _s.Completed.ContainsKey(workspaceId);

    /// <summary>Switches to the given PC's list, loading it if needed.</summary>
    public void Use(string serverId)
    {
        if (_serverId == serverId) return;
        _serverId = serverId;
        _lastSaved = Preferences.Default.Get(Key(serverId), "");
        try
        {
            _s = string.IsNullOrEmpty(_lastSaved) ? new() : JsonSerializer.Deserialize<Saved>(_lastSaved) ?? new();
        }
        catch (JsonException)
        {
            _s = new();
        }
    }

    /// <summary>Folds the PC's current workspace list into the completed list.</summary>
    public void Observe(IReadOnlyList<WorkspaceInfo> live)
    {
        var liveIds = new HashSet<string>();
        foreach (var w in live)
        {
            liveIds.Add(w.Id);
            switch (w.State)
            {
                case "working" or "permission":
                    // Busy again: it is not completed any more, and its next finish shows again.
                    _s.Busy[w.Id] = w;
                    _s.Completed.Remove(w.Id);
                    _s.Dismissed.Remove(w.Id);
                    break;
                case "done":
                    _s.Busy.Remove(w.Id);
                    if (!_s.Dismissed.Contains(w.Id))
                        _s.Completed[w.Id] = new(w, _s.Completed.TryGetValue(w.Id, out var e) ? e.CompletedAt : w.LastActivityAt ?? Now);
                    break;
                default:
                    if (_s.Busy.Remove(w.Id))
                    {
                        if (!_s.Dismissed.Contains(w.Id)) _s.Completed[w.Id] = new(w with { State = "done" }, Now);
                    }
                    else if (_s.Completed.TryGetValue(w.Id, out var c))
                    {
                        _s.Completed[w.Id] = c with { Snapshot = w with { State = "done" } }; // Keep names fresh.
                    }
                    break;
            }
        }

        // Busy workspaces that vanished (closed, removed) finished too.
        foreach (var id in _s.Busy.Keys.Where(id => !liveIds.Contains(id)).ToList())
        {
            var last = _s.Busy[id];
            _s.Busy.Remove(id);
            if (!_s.Dismissed.Contains(id)) _s.Completed[id] = new(last with { State = "done" }, Now);
        }
        _s.Dismissed.IntersectWith(liveIds);
        Save();
    }

    /// <summary>Completed workspaces, newest first, each dated by when it finished.</summary>
    public IReadOnlyList<WorkspaceInfo> List() =>
        _s.Completed.Values
            .OrderByDescending(e => e.CompletedAt)
            .Select(e => e.Snapshot with { State = "done", LastActivityAt = e.CompletedAt })
            .ToList();

    public void Dismiss(string workspaceId)
    {
        if (!_s.Completed.Remove(workspaceId)) return;
        _s.Dismissed.Add(workspaceId);
        Save();
    }

    private void Save()
    {
        if (_serverId is null) return;
        var json = JsonSerializer.Serialize(_s);
        if (json == _lastSaved) return;
        _lastSaved = json;
        Preferences.Default.Set(Key(_serverId), json);
    }
}
