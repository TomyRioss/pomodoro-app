using System.Globalization;

namespace Pomodoro;

[Flags]
public enum Advanced { None = 0, Progress = 1, PhaseDone = 2, DayChanged = 4 }

/// Timer and day logic without UI. Everything is measured with timestamps, never by counting ticks.
public partial class AppState
{
    const int ResetHour = 4; // tasks reset daily at 4am local time

    /// The app ticks 4 times a second. A longer hole means the machine slept (or the clock jumped): not a pause.
    static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(30);

    bool live; // false until the first Advance: time with the app closed is never a pause

    // ---------- days ----------

    public static string DayKey(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateTime ParseDay(string day) => DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static string DayOf(DateTime utc) => DayKey(utc.ToLocalTime().AddHours(-ResetHour));
    static DateTime DayEndUtc(string day) => DateTime.SpecifyKind(ParseDay(day).AddDays(1).AddHours(ResetHour), DateTimeKind.Local).ToUniversalTime();

    // ---------- lists ----------

    public DayOfWeek TodayWeekday => ParseDay(ResetDay == "" ? DayOf(DateTime.UtcNow) : ResetDay).DayOfWeek;

    /// Always a new list: adding to it or removing from it does not change Tasks.
    public List<TaskItem> ListFor(DayOfWeek d) => Tasks.Where(t => t.OnDay(d)).ToList();

    /// The tasks that show up today.
    public List<TaskItem> ActiveTasks() => ListFor(TodayWeekday);

    public TaskItem? NextLeaf() => ActiveTasks().SelectMany(t => t.Leaves()).FirstOrDefault(t => !t.Done);
    public TaskItem? ParentOf(TaskItem? x) => x == null ? null : ActiveTasks().FirstOrDefault(t => t.Subs.Contains(x));

    /// After the list changes, chaining without a break only holds if the next leaf is still a sibling of the finished current one.
    internal void RecheckSkipBreak()
    {
        if (!SkipBreak) return;
        var cur = ActiveTasks().SelectMany(t => t.Leaves()).FirstOrDefault(t => t.Id == CurrentLeafId);
        var parent = ParentOf(cur);
        var next = NextLeaf();
        SkipBreak = cur is { Done: true } && parent != null && next != null && parent.Subs.Contains(next);
    }

    // ---------- time ----------

    /// Accounts for everything that happened up to now, splitting at 4am so each part lands on its own day.
    public Advanced Advance(DateTime now)
    {
        var r = Advanced.None;
        if (AccountedUtc is not DateTime last || last > now) AccountedUtc = last = now; // first run, or clock moved back
        bool countPause = live && now - last <= MaxGap;
        live = true;

        string today = DayOf(now);
        if (ResetDay == "") { StartDay(today); r |= Advanced.DayChanged; }
        // Clock or time zone moved back (by any amount, e.g. a CMOS reset): stay on the current day; it rolls over once the clock is right.
        while (string.CompareOrdinal(today, ResetDay) > 0)
        {
            var end = DayEndUtc(ResetDay);
            if (AccountedUtc is DateTime acc && end < acc) end = acc; // time zone moved east: the day already ended, never rewind the timer
            r |= AdvanceWithinDay(end, countPause) | Advanced.DayChanged;
            CloseDay();
            string next = IsRunning ? DayOf(end) : today; // days with the app closed get no record
            if (string.CompareOrdinal(next, ResetDay) <= 0) next = DayKey(ParseDay(ResetDay).AddDays(1));
            StartDay(next);
        }
        return r | AdvanceWithinDay(now, countPause);
    }

    Advanced AdvanceWithinDay(DateTime t, bool countPause)
    {
        var r = Advanced.None;
        if (IsRunning && DeadlineUtc is DateTime deadline)
        {
            int remaining = Math.Max(0, (int)Math.Ceiling((deadline - t).TotalSeconds));
            if (remaining > SecondsLeft) // clock moved back: keep the time left instead of working those seconds twice
            {
                remaining = SecondsLeft;
                DeadlineUtc = t.AddSeconds(remaining);
            }
            int elapsed = SecondsLeft - remaining;
            if (elapsed > 0)
            {
                SecondsLeft = remaining;
                Today.Started = true;
                if (Mode == "work")
                {
                    Today.WorkedSeconds += elapsed;
                    if (FreeMode) FreeSeconds += elapsed; else ApplyWork(elapsed);
                }
                else Today.BreakSeconds += elapsed;
                r |= Advanced.Progress;
            }
            if (remaining > 0) { AccountedUtc = t; return r; }
            CompletePhase();
            r |= Advanced.PhaseDone;
            if (deadline > AccountedUtc) AccountedUtc = deadline; // from here on it waits for the user
        }
        if (AccountedUtc is DateTime from && t > from)
        {
            if (countPause && Today.Started && NextLeaf() != null) Today.PausedSeconds += (t - from).TotalSeconds;
            AccountedUtc = t;
        }
        return r;
    }

    void CompletePhase()
    {
        IsRunning = false;
        DeadlineUtc = null;
        IsPendingTransition = true;
        if (Mode == "work")
        {
            PendingWork = true;
            var cur = ActiveTasks().SelectMany(t => t.Leaves()).FirstOrDefault(t => t.Id == CurrentLeafId);
            var parent = ParentOf(cur);
            var next = NextLeaf();
            SkipBreak = cur is { Done: true } && parent != null && next != null && parent.Subs.Contains(next);
        }
        else if (PendingWork)
        {
            PendingWork = false;
            Sessions.Add(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
    }

    /// Spends worked seconds on the block the phase was started for, then on pending leaves (subblocks, or tasks without any)
    /// top -> bottom, completing each one that reaches 0.
    void ApplyWork(int seconds)
    {
        int left = seconds;
        var cur = ActiveTasks().SelectMany(t => t.Leaves()).FirstOrDefault(l => l.Id == CurrentLeafId && !l.Done);
        if (cur != null) left -= Spend(cur, left);
        foreach (var t in ActiveTasks())
        {
            foreach (var l in t.Leaves())
                if (!l.Done && left > 0) left -= Spend(l, left);
            t.Recalc();
        }
    }

    /// Puts the unlogged free seconds on an existing leaf, or on a new task (done) named newName.
    public void LogFree(TaskItem? leaf, string newName)
    {
        if (FreeSeconds <= 0) return;
        if (leaf != null)
        {
            leaf.WorkedSeconds += FreeSeconds;
            leaf.Done |= leaf.WorkedSeconds >= leaf.EstimatedMinutes * 60;
            ParentOf(leaf)?.Recalc();
        }
        else if (newName.Length > 0)
            Tasks.Add(new TaskItem
            {
                Name = newName, EstimatedMinutes = Math.Max(1, (int)Math.Ceiling(FreeSeconds / 60.0)),
                WorkedSeconds = FreeSeconds, Done = true,
            });
        FreeSeconds = 0;
    }

    static int Spend(TaskItem l, int left)
    {
        int spent = Math.Min(left, l.RemainingSeconds);
        l.WorkedSeconds += spent;
        l.Done = l.WorkedSeconds >= l.EstimatedMinutes * 60;
        return spent;
    }

    /// Clears a task's progress (and its subblocks'). The day's worked time keeps what was really worked.
    public void ResetTask(TaskItem t)
    {
        t.Done = false; t.WorkedSeconds = 0;
        foreach (var s in t.Subs) { s.Done = false; s.WorkedSeconds = 0; }
        t.Recalc();
        ParentOf(t)?.Recalc();
    }

    /// The leaf that starting t works on: t itself, or its first pending subblock. Null when all of it is done.
    public TaskItem? StartLeafOf(TaskItem t) =>
        t.Subs.Count == 0 ? (t.Done ? null : t) : t.Subs.FirstOrDefault(s => !s.Done);

    /// Takes the snapshot before progress is cleared. It waits in state.json until history.json has it.
    void CloseDay()
    {
        Today.Date = ResetDay;
        var active = ActiveTasks();
        Today.Tasks = Tasks.Where(t => active.Contains(t) || t.Done || t.RealWorkedSeconds > 0).Select(t => t.Snapshot()).ToList();
        if (Today.Tasks.Count > 0 || Today.Total > 0) Unarchived.Add(Today);
    }

    void StartDay(string day)
    {
        ResetDay = day;
        Today = new DayRecord { Date = day };
        foreach (var t in Tasks)
        {
            t.Done = false; t.WorkedSeconds = 0;
            foreach (var s in t.Subs) { s.Done = false; s.WorkedSeconds = 0; }
            t.Recalc();
        }
        if (!ActiveTasks().SelectMany(t => t.Leaves()).Any(l => l.Id == CurrentLeafId)) CurrentLeafId = null;
        RecheckSkipBreak();
    }
}
