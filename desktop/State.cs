using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

public class TaskItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public int EstimatedMinutes { get; set; } = 25;
    public bool Done { get; set; }
    public int WorkedSeconds { get; set; }
    public List<TaskItem> Subs { get; set; } = new();
    public HashSet<DayOfWeek> OffDays { get; set; } = new(); // weekdays it is hidden on. Empty = every day
    public int EveryDays { get; set; } // 0 = weekday mode (OffDays). >=2 = every N days from EveryFrom
    public string EveryFrom { get; set; } = ""; // "yyyy-MM-dd"

    /// Start date of the fixed every-N-days calendar; null when the task follows OffDays.
    DateTime? IntervalStart() =>
        EveryDays >= 2 && DateTime.TryParseExact(EveryFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    public bool OnDay(DateTime day)
    {
        if (IntervalStart() is not { } start) return !OffDays.Contains(day.DayOfWeek);
        return day.Date >= start && (day.Date - start).Days % EveryDays == 0;
    }

    /// First day >= from on which the task is due; null if never.
    public DateTime? NextDay(DateTime from)
    {
        var day = from.Date;
        if (IntervalStart() is { } start)
        {
            if (day <= start) return start;
            int rest = (day - start).Days % EveryDays;
            if (rest == 0) return day;
            int wait = EveryDays - rest;
            return wait <= (DateTime.MaxValue.Date - day).Days ? day.AddDays(wait) : null;
        }
        for (int i = 0; i < 7 && i <= (DateTime.MaxValue.Date - day).Days; i++)
            if (OnDay(day.AddDays(i))) return day.AddDays(i);
        return null;
    }

    public string RepeatText(DateTime today)
    {
        var inv = CultureInfo.InvariantCulture;
        if (IntervalStart() != null)
        {
            string every = $"Every {EveryDays} days";
            if (NextDay(today) is not { } next) return every;
            int wait = (next - today.Date).Days;
            if (wait == 0) return every + " · today";
            return every + " · next " + next.ToString(wait <= 6 ? "ddd" : "MMM d", inv);
        }
        var on = Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7)).Where(d => !OffDays.Contains(d)).ToList(); // Monday first
        bool weekend(DayOfWeek d) => d is DayOfWeek.Saturday or DayOfWeek.Sunday;
        if (on.Count == 7) return "Every day";
        if (on.Count == 0) return "Never";
        if (on.Count == 5 && !on.Any(weekend)) return "Weekdays";
        if (on.Count == 2 && on.All(weekend)) return "Weekends";
        return string.Join(", ", on.Select(d => inv.DateTimeFormat.GetAbbreviatedDayName(d)));
    }

    [JsonIgnore] public int RemainingSeconds => Math.Max(0, EstimatedMinutes * 60 - WorkedSeconds);

    /// Seconds really worked: WorkedSeconds of a block counts subblocks ticked by hand as fully worked.
    [JsonIgnore] public int RealWorkedSeconds => Leaves().Sum(l => l.WorkedSeconds);

    /// Units that receive work time: the subblocks, or the task itself when it has none.
    public IEnumerable<TaskItem> Leaves() => Subs.Count > 0 ? Subs : new[] { this };

    public TaskItem Snapshot()
    {
        var c = (TaskItem)MemberwiseClone();
        c.Subs = Subs.Select(s => s.Snapshot()).ToList();
        c.OffDays = new(OffDays);
        return c;
    }

    /// A block with subblocks takes its minutes, progress and done state from them.
    public void Recalc()
    {
        if (Subs.Count == 0) return;
        EstimatedMinutes = Subs.Sum(s => s.EstimatedMinutes);
        WorkedSeconds = Subs.Sum(s => s.Done ? s.EstimatedMinutes * 60 : s.WorkedSeconds);
        Done = Subs.All(s => s.Done);
    }
}

public partial class AppState
{
    public int WorkDuration { get; set; } = 25;
    public int BreakDuration { get; set; } = 5;
    public string Mode { get; set; } = "work";
    public bool IsRunning { get; set; }
    public bool IsPendingTransition { get; set; }
    public int SecondsLeft { get; set; } = 25 * 60;
    public int WorkPhaseSeconds { get; set; } = 25 * 60;
    public DateTime? DeadlineUtc { get; set; } // absolute end time: survives app close / reboot
    public bool PendingWork { get; set; }
    public string? CurrentLeafId { get; set; } // block the running work phase was sized for
    public bool SkipBreak { get; set; } // a subblock just finished: next phase is the next sibling, no break
    public bool FreeMode { get; set; } // work phases use WorkDuration and feed no task: time is logged at the end
    public int FreeSeconds { get; set; } // free work not yet logged on a task
    public List<long> Sessions { get; set; } = new();
    public List<TaskItem> Tasks { get; set; } = new(); // the only list. ActiveTasks() filters it to today
    public string ResetDay { get; set; } = "";
    public DayRecord? TodayRecord { get; set; } // missing in files saved before day tracking
    [JsonIgnore] public DayRecord Today { get => TodayRecord ??= new() { Date = ResetDay }; private set => TodayRecord = value; }
    public DateTime? AccountedUtc { get; set; } // time is accounted for up to here
    public List<DayRecord> Unarchived { get; set; } = new(); // closed days not yet in history.json. Normally empty
    public string Tone { get; set; } = "sharp";
    public string? QuoteText { get; set; }
    public string? QuoteAuthor { get; set; }
    public DateTime? QuoteFetchedUtc { get; set; }

    static readonly string FilePath = Path.Combine(Store.Dir, "state.json");
    static readonly string BackupPath = FilePath + ".bak";

    public static AppState Load()
    {
        AppState s = new();
        try
        {
            if (File.Exists(FilePath)) s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath)) ?? new();
        }
        catch
        {
            try { File.Copy(FilePath, FilePath + ".bad", true); } catch { } // keep corrupt file for recovery
            try { s = JsonSerializer.Deserialize<AppState>(File.ReadAllText(BackupPath)) ?? new(); } // power cut: fall back to previous save
            catch { }
        }
        s.WorkDuration = Math.Max(1, s.WorkDuration);
        s.BreakDuration = Math.Max(1, s.BreakDuration);
        if (s.Mode != "break") s.Mode = "work";
        foreach (var t in s.Tasks) t.Recalc();
        if (!DateTime.TryParseExact(s.ResetDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) s.ResetDay = "";
        if (s.TodayRecord == null) // first run after the upgrade: start from the progress already made
        {
            double worked = s.Tasks.Sum(t => (double)t.RealWorkedSeconds);
            s.TodayRecord = new DayRecord { Date = s.ResetDay, WorkedSeconds = worked, Started = worked > 0 };
        }
        return s;
    }

    public bool Save() => Store.Write(FilePath, this);
}
