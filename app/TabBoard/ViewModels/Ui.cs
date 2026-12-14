using System.Collections.ObjectModel;
using TabBoard.Core.Protocol;

namespace TabBoard.ViewModels;

/// <summary>Colours from Resources/Styles/Colors.xaml, for view models that pick a colour per state.</summary>
public static class Palette
{
    public static readonly Color Text = Color.FromArgb("#F4F4F5");
    public static readonly Color Muted = Color.FromArgb("#8A8A90");
    public static readonly Color Faint = Color.FromArgb("#55555B");
    public static readonly Color Surface = Color.FromArgb("#111113");
    public static readonly Color Surface2 = Color.FromArgb("#1C1C1F");
    public static readonly Color Surface3 = Color.FromArgb("#2A2A2E");
    public static readonly Color Accent = Color.FromArgb("#3E6AE1");
    public static readonly Color AccentText = Color.FromArgb("#7FA0FF");
    public static readonly Color Success = Color.FromArgb("#30D158");
    public static readonly Color Warning = Color.FromArgb("#FFB020");
    public static readonly Color Danger = Color.FromArgb("#E82127");
    public static readonly Color AccentSoft = Color.FromArgb("#0E1830");
    public static readonly Color SuccessSoft = Color.FromArgb("#0A2213");
    public static readonly Color WarningSoft = Color.FromArgb("#241A04");
    public static readonly Color DangerSoft = Color.FromArgb("#2A0809");

    public static (Color Fore, Color Soft) ForAgentState(string state) => state switch
    {
        AgentStates.Working => (AccentText, AccentSoft),
        AgentStates.Blocked or AgentStates.Waiting => (Warning, WarningSoft),
        _ => (Success, SuccessSoft),
    };

    public static (Color Fore, Color Soft) ForWorkspaceState(string? state) => state switch
    {
        "working" => (AccentText, AccentSoft),
        "permission" => (Warning, WarningSoft),
        "done" => (Success, SuccessSoft),
        "active" => (Text, Surface2),
        _ => (Muted, Surface2),
    };

    public static Color ForTone(string tone) => tone switch
    {
        "accent" => AccentText,
        "success" => Success,
        "warning" => Warning,
        "danger" => Danger,
        _ => Faint,
    };
}

public static class Format
{
    public static DateTimeOffset? FromMs(long? ms) => ms is > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value) : null;

    /// <summary>"now", "4m", "2h", "3d": how long ago.</summary>
    public static string Ago(long? ms)
    {
        if (FromMs(ms) is not { } at) return "";
        var span = DateTimeOffset.UtcNow - at;
        if (span.TotalSeconds < 45) return "now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h";
        return $"{(int)span.TotalDays}d";
    }

    /// <summary>"in 5m", "in 7h", "in 2d", or "due" when past.</summary>
    public static string In(long? ms)
    {
        if (FromMs(ms) is not { } at) return "";
        var span = at - DateTimeOffset.UtcNow;
        if (span.TotalSeconds <= 30) return "due";
        if (span.TotalMinutes < 60) return $"in {Math.Max(1, (int)span.TotalMinutes)}m";
        if (span.TotalHours < 24) return $"in {(int)span.TotalHours}h";
        return $"in {(int)span.TotalDays}d";
    }

    public static string Bytes(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        _ => $"{bytes / 1024.0:0} KB",
    };

    public static string Tokens(long tokens) => tokens switch
    {
        >= 1_000_000 => $"{tokens / 1_000_000.0:0.#}M tokens",
        >= 1_000 => $"{tokens / 1_000.0:0}k tokens",
        _ => $"{tokens} tokens",
    };

    public static string StateLabel(string state) => state switch
    {
        AgentStates.Working => "Working",
        AgentStates.Blocked => "Blocked",
        AgentStates.Waiting => "Waiting",
        _ => "Done",
    };

    public static string WorkspaceStateLabel(string? state) => state switch
    {
        "working" => "Working",
        "permission" => "Needs you",
        "done" => "Done",
        "active" => "Active",
        _ => "Idle",
    };

    /// <summary>A cron expression in words, for the few shapes automations use most.</summary>
    public static string Schedule(string? cron)
    {
        if (string.IsNullOrWhiteSpace(cron)) return "Manual";
        var p = cron.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 5) return cron;
        string Time() => int.TryParse(p[1], out var h) && int.TryParse(p[0], out var m) ? $"{h:00}:{m:00}" : $"{p[1]}:{p[0]}";
        string[] days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
        if (p[2] == "*" && p[3] == "*" && p[4] == "*") return p[1] == "*" ? (p[0] == "*" ? "Every minute" : $"Hourly at :{p[0].PadLeft(2, '0')}") : $"Daily {Time()}";
        if (p[2] == "*" && p[3] == "*" && int.TryParse(p[4], out var d) && d is >= 0 and <= 7) return $"{days[d % 7]} {Time()}";
        if (p[2] == "*" && p[3] == "*" && p[4] == "1-5") return $"Weekdays {Time()}";
        return cron;
    }
}

public interface IKeyed<TModel>
{
    string Key { get; }
    void Update(TModel model);
}

public static class CollectionSync
{
    /// <summary>
    /// Makes <paramref name="target"/> match <paramref name="models"/> in order, reusing rows by
    /// key so lists update in place instead of flashing on every refresh.
    /// </summary>
    public static void Sync<TModel, TItem>(ObservableCollection<TItem> target, IReadOnlyList<TModel> models, Func<TModel, string> key, Func<TModel, TItem> create)
        where TItem : IKeyed<TModel>
    {
        var wanted = new HashSet<string>(models.Select(key));
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i].Key)) target.RemoveAt(i);
        }
        for (var i = 0; i < models.Count; i++)
        {
            var model = models[i];
            var k = key(model);
            var existing = -1;
            for (var j = i; j < target.Count; j++)
            {
                if (target[j].Key == k) { existing = j; break; }
            }
            if (existing < 0)
            {
                target.Insert(i, create(model));
                continue;
            }
            if (existing != i) target.Move(existing, i);
            target[i].Update(model);
        }
        while (target.Count > models.Count) target.RemoveAt(target.Count - 1);
    }
}
