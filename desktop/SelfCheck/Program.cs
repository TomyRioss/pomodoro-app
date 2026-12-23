// Checks the day logic without UI:  dotnet run --project desktop/SelfCheck [-- path\to\an\old\state.json]
// Works in its own temp folder; never reads or writes the real data folder.
using System.Text.Json;
using Pomodoro;

var dir = Path.Combine(Path.GetTempPath(), "pomodoro-selfcheck-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
Environment.SetEnvironmentVariable("POMODORO_DATA_DIR", dir); // before anything touches Store
int passed = 0, failed = 0;

void Check(string what, bool ok)
{
    if (ok) passed++; else failed++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
}
void Near(string what, double expected, double actual) => Check($"{what} = {expected} (got {actual:0.###})", Math.Abs(expected - actual) < 0.01);

// Local wall-clock time on Tuesday 2026-12-15 (or another day) as UTC.
static DateTime At(int h, int m = 0, int s = 0, int day = 15) => new DateTime(2026, 12, day, h, m, s, DateTimeKind.Local).ToUniversalTime();
static TaskItem Item(string name, int mins, params TaskItem[] subs)
{
    var t = new TaskItem { Name = name, EstimatedMinutes = mins, Subs = subs.ToList() };
    t.Recalc();
    return t;
}
static AppState New(DateTime now, params TaskItem[] tasks)
{
    var s = new AppState { Tasks = tasks.ToList(), ResetDay = AppState.DayOf(now) };
    s.Advance(now);
    return s;
}
static void Start(AppState s, DateTime now) { s.Advance(now); s.IsRunning = true; s.DeadlineUtc = now.AddSeconds(s.SecondsLeft); }
static void Pause(AppState s, DateTime now) { s.Advance(now); s.IsRunning = false; s.DeadlineUtc = null; }
static void Run(AppState s, DateTime from, DateTime to) // ticks like the app does
{
    for (var t = from; t < to; t = t.AddSeconds(1)) s.Advance(t);
    s.Advance(to);
}

try
{
    Console.WriteLine("-- time accounting");
    var s = New(At(10), Item("A", 60), Item("B", 60));
    Run(s, At(10), At(10, 5));
    Near("nothing counts before the first Start", 0, s.Today.Total);
    Start(s, At(10, 5)); Run(s, At(10, 5), At(10, 15)); Pause(s, At(10, 15));
    Near("worked", 600, s.Today.WorkedSeconds);
    Run(s, At(10, 15), At(10, 18));
    Near("paused", 180, s.Today.PausedSeconds);
    s.Advance(At(12)); // no ticks for almost two hours
    Near("machine sleep during a pause is not counted", 180, s.Today.PausedSeconds);
    s.Advance(At(11));
    Near("clock moved back adds nothing", 180, s.Today.PausedSeconds);
    Start(s, At(11)); Run(s, At(11), At(11, 20));
    Near("worked up to the end of the phase", 1500, s.Today.WorkedSeconds);
    Near("waiting for confirmation is paused", 180 + 300, s.Today.PausedSeconds);
    Check("phase is pending", s.IsPendingTransition && !s.IsRunning);
    s.IsPendingTransition = false; s.Mode = "break"; s.SecondsLeft = 300;
    Start(s, At(11, 20)); Run(s, At(11, 20), At(11, 25));
    Near("break is tracked apart", 300, s.Today.BreakSeconds);
    Near("break is not paused", 480, s.Today.PausedSeconds);
    s.IsPendingTransition = false; s.Mode = "work"; s.SecondsLeft = 1500;
    foreach (var t in s.Tasks) t.Done = true;
    Near("ticking by hand adds no worked time", 1500, s.Today.WorkedSeconds);
    Run(s, At(11, 25), At(11, 40));
    Near("no pause once everything is done", 480, s.Today.PausedSeconds);

    s = New(At(10), Item("A", 60));
    Start(s, At(10)); Run(s, At(10), At(10, 10));
    s.Advance(At(9, 40)); // clock back half an hour while running
    Run(s, At(9, 40), At(9, 45));
    Near("clock moved back while running: only real time", 900, s.Today.WorkedSeconds);
    Near("time left follows", 600, s.SecondsLeft);

    s = New(At(10), Item("A", 60));
    Start(s, At(10)); Run(s, At(10), At(10, 1)); s.Save();
    s = AppState.Load();
    s.Advance(At(13));
    Near("work continues with the app closed", 1500, s.Today.WorkedSeconds);
    Near("waiting with the app closed is not paused", 0, s.Today.PausedSeconds);

    Console.WriteLine("-- 4am split");
    s = New(At(3, 50), Item("A", 5), Item("B", 60));
    string day1 = s.ResetDay;
    Start(s, At(3, 50)); Run(s, At(3, 50), At(4, 5));
    Check("3:50am belongs to the day before", day1 == "2026-12-14" && s.ResetDay == "2026-12-15");
    Near("old day worked", 600, s.Unarchived.Single().WorkedSeconds);
    Near("new day worked", 300, s.Today.WorkedSeconds);
    Check("snapshot taken before the reset", s.Unarchived[0].Tasks[0].Done && s.Unarchived[0].Tasks[1].WorkedSeconds == 300);
    Check("new day's list starts clean", s.Tasks[0].WorkedSeconds == 300 && s.Tasks[1].WorkedSeconds == 0);
    s = New(At(3, 50), Item("A", 60));
    Start(s, At(3, 50)); Run(s, At(3, 50), At(3, 51)); s.Save();
    s = AppState.Load();
    s.Advance(At(9, 0, 0, 17)); // reopened two days later: catch-up crosses 4am on its own
    Near("catch-up: old day", 600, s.Unarchived.First(d => d.Date == "2026-12-14").WorkedSeconds);
    Near("catch-up: next day", 900, s.Unarchived.First(d => d.Date == "2026-12-15").WorkedSeconds);
    Check("catch-up: days with the app closed get no record", s.Unarchived.Count == 2 && s.ResetDay == "2026-12-17" && s.Today.Total == 0);
    s = New(At(3, 50), Item("A", 60));
    Start(s, At(3, 50)); Run(s, At(3, 50), At(3, 55)); Pause(s, At(3, 55)); Run(s, At(3, 55), At(4, 5));
    Near("pause: old day", 300, s.Unarchived.Single().PausedSeconds);
    Near("pause: waits for the new day's first Start", 0, s.Today.PausedSeconds);
    s = New(At(3, 50), Item("A", 60));
    s.Mode = "break"; s.SecondsLeft = 600;
    Start(s, At(3, 55)); Run(s, At(3, 55), At(4, 5));
    Near("break: old day", 300, s.Unarchived.Single().BreakSeconds);
    Near("break: new day", 300, s.Today.BreakSeconds);
    Check("break: no work or pause on either day", s.Unarchived[0].WorkedSeconds == 0 && s.Unarchived[0].PausedSeconds == 0 && s.Today.WorkedSeconds == 0 && s.Today.PausedSeconds == 0);

    Console.WriteLine("-- clock and time zone");
    static double AllWorked(AppState s) => s.Today.WorkedSeconds + s.Unarchived.Sum(d => d.WorkedSeconds);
    s = New(At(10), Item("A", 60));
    Start(s, At(10)); Run(s, At(10), At(10, 1));
    var east = At(6, 0, 0, 16); // zone moved east: time accounted past the end of 2026-12-15
    s.AccountedUtc = east; s.DeadlineUtc = east.AddSeconds(s.SecondsLeft);
    s.Advance(east.AddSeconds(10));
    Check("zone east: phase not completed", s.IsRunning && !s.IsPendingTransition && s.SecondsLeft > 0);
    Check($"zone east: no more work than real time (got {AllWorked(s):0.###})", AllWorked(s) <= 60 + 10 + 0.01);
    Check("zone east: day still rolls over", s.ResetDay == "2026-12-16" && s.Unarchived.Count == 1 && s.Unarchived[0].Date == "2026-12-15");

    s = New(At(10), Item("A", 60), Item("B", 60));
    Start(s, At(10)); Run(s, At(10), At(10, 10)); Pause(s, At(10, 10));
    s.Advance(At(10, 0, 0, 10)); // clock 5 days back
    Check("clock 5 days back: stays on the current day", s.ResetDay == "2026-12-15");
    Check("clock 5 days back: tasks keep their progress", s.Tasks[0].WorkedSeconds == 600 && s.Today.WorkedSeconds == 600);
    Check("clock 5 days back: nothing unarchived", s.Unarchived.Count == 0);
    s.Advance(At(10, 20)); // clock right again
    Start(s, At(10, 20)); Run(s, At(10, 20), At(10, 25)); Pause(s, At(10, 25));
    Check("clock right again: the day continues", s.ResetDay == "2026-12-15" && s.Unarchived.Count == 0 && s.Tasks[0].WorkedSeconds == 900);
    Near("clock right again: worked", 900, s.Today.WorkedSeconds);
    s.Advance(At(9, 0, 0, 16));
    Check("clock right again: rolls over normally", s.ResetDay == "2026-12-16" && s.Unarchived.Count == 1 && s.Unarchived[0] is { Date: "2026-12-15", WorkedSeconds: 900 } && s.Tasks[0].WorkedSeconds == 0);
    s = New(At(10), Item("A", 60));
    Start(s, At(10)); Run(s, At(10), At(10, 10)); Pause(s, At(10, 10));
    s.Advance(At(10, 0, 0, 14)); // clock exactly 1 day back
    Check("clock 1 day back: stays on the current day", s.ResetDay == "2026-12-15" && s.Tasks[0].WorkedSeconds == 600 && s.Unarchived.Count == 0);

    Console.WriteLine("-- days per task");
    static TaskItem Off(TaskItem t, params DayOfWeek[] days) { t.OffDays = days.ToHashSet(); return t; }
    static string Names(List<TaskItem> l) => string.Join(",", l.Select(t => t.Name));
    static DateTime Day(DayOfWeek d) => new DateTime(2026, 12, 14).AddDays(((int)d + 6) % 7); // week of Monday 2026-12-14
    s = New(At(10), Off(Item("A", 60), DayOfWeek.Tuesday), Item("B", 60), Off(Item("P", 0, Item("S1", 30)), DayOfWeek.Wednesday));
    var (off, on) = (s.Tasks[0], s.Tasks[1]);
    Check("no off days = every day", Enum.GetValues<DayOfWeek>().All(d => on.OnDay(Day(d))) && on.OffDays.Count == 0);
    Check("off day", !off.OnDay(Day(DayOfWeek.Tuesday)) && off.OnDay(Day(DayOfWeek.Wednesday)));
    Check("ListFor filters by day, keeping order", Names(s.ListFor(Day(DayOfWeek.Tuesday))) == "B,P" && Names(s.ListFor(Day(DayOfWeek.Wednesday))) == "A,B" && Names(s.ListFor(Day(DayOfWeek.Monday))) == "A,B,P");
    Check("today's list is ListFor(today)", Names(s.ActiveTasks()) == "B,P");
    Check("ListFor is always a new list with the same tasks", s.ListFor(Day(DayOfWeek.Monday)) != s.Tasks && s.ListFor(Day(DayOfWeek.Monday)) != s.ListFor(Day(DayOfWeek.Monday)) && s.ListFor(Day(DayOfWeek.Monday))[0] == off);
    s.CurrentLeafId = off.Id;
    Check("next block skips the task off today", s.NextLeaf() == on);
    Start(s, At(10)); Run(s, At(10), At(10, 1)); Pause(s, At(10, 1));
    Check($"task off today gets no time, even as current block (A {off.WorkedSeconds}s, B {on.WorkedSeconds}s)", off is { Done: false, WorkedSeconds: 0 } && on.WorkedSeconds == 60);
    s.Save(); s = AppState.Load();
    Check("off days survive save and load", s.Tasks[0].OffDays.SetEquals(new[] { DayOfWeek.Tuesday }) && s.Tasks[1].OffDays.Count == 0 && s.Tasks[2].OffDays.SetEquals(new[] { DayOfWeek.Wednesday }));
    s.Advance(At(10, 0, 0, 16));
    Check("day record has only that day's tasks", s.Unarchived.Count == 1 && Names(s.Unarchived[0].Tasks) == "B,P");
    Check("next day: its own tasks, progress cleared", Names(s.ActiveTasks()) == "A,B" && s.Tasks.Count == 3 && s.Tasks.All(t => !t.Done && t.RealWorkedSeconds == 0));
    s = New(At(10), Off(Item("A", 60), DayOfWeek.Tuesday), Item("B", 60));
    s.Tasks[1].Done = true;
    Start(s, At(10)); Run(s, At(10), At(10, 1)); Pause(s, At(10, 1)); Run(s, At(10, 1), At(10, 2));
    Check("only off tasks pending: no block, no pause", s.NextLeaf() == null && s.Today.PausedSeconds == 0 && s.Tasks[0].WorkedSeconds == 0);

    Console.WriteLine("-- every N days");
    s = New(At(3, 50, 0, 16), Item("E", 60), Item("B", 60)); // still Tuesday 2026-12-15
    var ev = s.Tasks[0];
    ev.EveryDays = 2; ev.EveryFrom = "2026-12-15";
    s.CurrentLeafId = ev.Id;
    Check("every 2 days: shows on its start day", s.ResetDay == "2026-12-15" && Names(s.ActiveTasks()) == "E,B");
    s.Advance(At(4, 1, 0, 16));
    Check("every 2 days: gone after 4am", s.ResetDay == "2026-12-16" && Names(s.ActiveTasks()) == "B" && s.CurrentLeafId == null);
    s.CurrentLeafId = ev.Id;
    Start(s, At(10, 0, 0, 16)); Run(s, At(10, 0, 0, 16), At(10, 1, 0, 16)); Pause(s, At(10, 1, 0, 16));
    Check($"every 2 days: no time on an off day (E {ev.WorkedSeconds}s, B {s.Tasks[1].WorkedSeconds}s)", ev is { Done: false, WorkedSeconds: 0 } && s.Tasks[1].WorkedSeconds == 60);
    s.Save(); s = AppState.Load();
    Check("every 2 days: survives save and load", s.Tasks[0] is { EveryDays: 2, EveryFrom: "2026-12-15" } && s.Tasks[1] is { EveryDays: 0, EveryFrom: "" } && Names(s.ActiveTasks()) == "B");
    s.Advance(At(3, 59, 0, 17));
    Check("every 2 days: still hidden before 4am", s.ResetDay == "2026-12-16" && Names(s.ActiveTasks()) == "B");
    s.Advance(At(4, 1, 0, 17));
    Check("every 2 days: back after 4am", s.ResetDay == "2026-12-17" && Names(s.ActiveTasks()) == "E,B");
    Check("every 2 days: day record includes it on its day", Names(s.Unarchived.Single(d => d.Date == "2026-12-15").Tasks) == "E,B");
    Check("every 2 days: day record excludes it on the off day", Names(s.Unarchived.Single(d => d.Date == "2026-12-16").Tasks) == "B");

    RepeatChecks.Run(Check);

    Console.WriteLine("-- log free time");
    s = New(At(10), Off(Item("A", 60), DayOfWeek.Tuesday), Item("B", 60));
    s.FreeSeconds = 90;
    s.LogFree(null, "Free");
    Check("new task goes to Tasks and shows today", Names(s.Tasks) == "A,B,Free" && Names(s.ActiveTasks()) == "B,Free" && s.FreeSeconds == 0);
    Check("new task is done, with the free time, every day", s.Tasks[^1] is { Done: true, WorkedSeconds: 90, EstimatedMinutes: 2 } && s.Tasks[^1].OffDays.Count == 0);
    s.FreeSeconds = 30;
    s.LogFree(s.Tasks[1], "");
    Check("free time on an existing task", s.Tasks[1].WorkedSeconds == 30 && s.Tasks.Count == 3 && s.FreeSeconds == 0);

    Console.WriteLine("-- skip break");
    static TaskItem Block() => Item("A", 0, Item("A1", 1), Item("A2", 30));
    s = New(At(10), Block(), Item("X", 60));
    var blk = s.Tasks[0];
    s.CurrentLeafId = blk.Subs[0].Id; s.SecondsLeft = 60;
    Start(s, At(10)); Run(s, At(10), At(10, 1));
    Check("A1 done, A2 next: skip the break", s.IsPendingTransition && blk.Subs[0].Done && s.SkipBreak);
    Run(s, At(10, 1), At(10, 2));
    Check("sibling, no switch: skip stays", s.SkipBreak);
    blk.OffDays.Add(DayOfWeek.Tuesday);
    s.RecheckSkipBreak();
    Check("block turned off today: no skip", Names(s.ActiveTasks()) == "X" && !s.SkipBreak);
    s = New(At(3, 50), Off(Block(), DayOfWeek.Tuesday), Item("X", 60)); // on Monday, off on Tuesday
    blk = s.Tasks[0];
    s.CurrentLeafId = blk.Subs[0].Id; s.SecondsLeft = 60;
    Start(s, At(3, 50)); Run(s, At(3, 50), At(3, 51));
    Check("before 4am: skip the break", s.IsPendingTransition && s.SkipBreak);
    Run(s, At(3, 51), At(4, 1));
    Check("4am rollover, block off that day: no skip", s.ResetDay == "2026-12-15" && Names(s.ActiveTasks()) == "X" && !s.SkipBreak && s.CurrentLeafId == null);

    Console.WriteLine("-- off tasks: rollover, subblocks, back on, day record");
    s = New(At(3, 50), Item("A", 5), Item("P", 0, Item("S1", 5), Item("S2", 30)), Item("B", 60), Item("C", 10));
    var (oa, op, oc) = (s.Tasks[0], s.Tasks[1], s.Tasks[3]);
    Start(s, At(3, 50)); Run(s, At(3, 50), At(3, 59)); Pause(s, At(3, 59));
    foreach (var t in new[] { oa, op, oc }) Off(t, DayOfWeek.Monday, DayOfWeek.Tuesday);
    Check("before 4am: off task and off subblock have progress", oa is { Done: true, WorkedSeconds: 300 } && op.Subs[0].WorkedSeconds == 240);
    s.Advance(At(4, 1));
    Check("4am rollover resets off task and off subblocks too", s.ResetDay == "2026-12-15"
        && new[] { oa, op, op.Subs[0], op.Subs[1] }.All(t => !t.Done && t.WorkedSeconds == 0) && op.RealWorkedSeconds == 0);
    var offRec = s.Unarchived.Single();
    Check($"day record: off tasks with work in, without work out (got {Names(offRec.Tasks)})", Names(offRec.Tasks) == "A,P,B");
    Check("day record: off task and subblock keep their progress", offRec.Tasks[0] is { Done: true, WorkedSeconds: 300 } && offRec.Tasks[1].Subs[0].WorkedSeconds == 240);

    s = New(At(10), Item("P", 0, Item("S1", 30), Item("S2", 30)), Item("B", 60));
    var (fp, fb) = (s.Tasks[0], s.Tasks[1]);
    s.CurrentLeafId = fp.Subs[0].Id;
    Check("parent on: next is its first subblock", s.NextLeaf() == fp.Subs[0]);
    Off(fp, DayOfWeek.Tuesday);
    Check("parent off: next skips its subblocks", s.NextLeaf() == fb);
    Start(s, At(10)); Run(s, At(10), At(10, 1)); Pause(s, At(10, 1));
    Check("parent off: subblocks get no time", fp.Subs.All(x => x.WorkedSeconds == 0) && fb.WorkedSeconds == 60);

    s = New(At(10), Item("A", 60), Item("P", 0, Item("S1", 1), Item("S2", 30)), Item("B", 60));
    var (ra, rq) = (s.Tasks[0], s.Tasks[1]);
    ra.WorkedSeconds = 120;
    rq.Subs[0].WorkedSeconds = 60; rq.Subs[0].Done = true; rq.Subs[1].WorkedSeconds = 90; rq.Recalc();
    Off(ra, DayOfWeek.Tuesday); Off(rq, DayOfWeek.Tuesday);
    Start(s, At(10)); Run(s, At(10), At(10, 1)); Pause(s, At(10, 1));
    ra.OffDays.Clear(); rq.OffDays.Clear();
    Check("back on: task and subblocks keep their progress", ra.WorkedSeconds == 120 && rq.Subs[0] is { Done: true, WorkedSeconds: 60 } && rq.Subs[1].WorkedSeconds == 90 && rq.RealWorkedSeconds == 150);
    Check("back on: it is next again", s.NextLeaf() == ra);

    Console.WriteLine("-- start any task, reset");
    s = New(At(10), Item("A", 10), Item("B", 10), Item("C", 10));
    var (ta, tb, tc) = (s.Tasks[0], s.Tasks[1], s.Tasks[2]);
    s.CurrentLeafId = tc.Id; s.SecondsLeft = tc.RemainingSeconds; // phase sized to C
    Start(s, At(10)); Run(s, At(10), At(10, 1));
    Check($"started C: C gets the work (C {tc.WorkedSeconds}s, A {ta.WorkedSeconds}s)", tc.WorkedSeconds == 60 && ta.WorkedSeconds == 0 && tb.WorkedSeconds == 0);
    s = New(At(10), Item("A", 10), Item("B", 10), Item("C", 1));
    (ta, tb, tc) = (s.Tasks[0], s.Tasks[1], s.Tasks[2]);
    s.CurrentLeafId = tc.Id; s.SecondsLeft = 180;
    Start(s, At(10)); Run(s, At(10), At(10, 3));
    Check($"C finished, leftover top to bottom (C {tc.WorkedSeconds}s, A {ta.WorkedSeconds}s, B {tb.WorkedSeconds}s)", tc is { Done: true, WorkedSeconds: 60 } && ta.WorkedSeconds == 120 && tb.WorkedSeconds == 0);
    s = New(At(10), Item("P", 0, Item("S1", 1), Item("S2", 1)));
    var rp = s.Tasks[0];
    s.SecondsLeft = 120;
    Start(s, At(10)); Run(s, At(10), At(10, 2));
    Check("both subblocks done, block done", rp.Done && rp.Subs.All(x => x.Done));
    double workedBefore = s.Today.WorkedSeconds;
    s.ResetTask(rp.Subs[0]);
    Check($"reset subblock: cleared (done {rp.Subs[0].Done}, {rp.Subs[0].WorkedSeconds}s)", rp.Subs[0] is { Done: false, WorkedSeconds: 0 });
    Check($"reset subblock: block not done ({rp.WorkedSeconds}s)", !rp.Done && rp.WorkedSeconds == 60 && rp.Subs[1].Done);
    Near("reset subblock: day's worked time kept", workedBefore, s.Today.WorkedSeconds);
    var sp = Item("P", 0, Item("S1", 1), Item("S2", 30));
    sp.Subs[0].Done = true; sp.Recalc();
    s = New(At(10), sp, Item("D", 10));
    Check("start a block: first undone subblock", s.StartLeafOf(sp) == sp.Subs[1]);
    var allDone = Item("Q", 0, Item("Q1", 1), Item("Q2", 1));
    foreach (var x in allDone.Subs) x.Done = true;
    allDone.Recalc();
    s.Tasks.Add(allDone);
    Check("start an all-done block: nothing", s.StartLeafOf(allDone) == null);
    s.Tasks[1].Done = true;
    Check("start a done task: nothing", s.StartLeafOf(s.Tasks[1]) == null);
    s = New(At(10), Item("A", 10), Item("B", 10));
    ta = s.Tasks[0];
    s.CurrentLeafId = ta.Id; s.SecondsLeft = ta.RemainingSeconds;
    Start(s, At(10)); Run(s, At(10), At(10, 1));
    s.ResetTask(ta); // while it runs
    Run(s, At(10, 1), At(10, 2)); Pause(s, At(10, 2)); Run(s, At(10, 2), At(10, 3));
    Check($"reset running task: no negatives (A {ta.WorkedSeconds}s, left {s.SecondsLeft}s, remaining {ta.RemainingSeconds}s)",
        ta.WorkedSeconds >= 0 && ta.RemainingSeconds >= 0 && s.SecondsLeft >= 0 && s.Today.WorkedSeconds >= 0 && s.Today.PausedSeconds >= 0 && s.Tasks.All(t => t.WorkedSeconds >= 0));
    Check($"reset running task: work after the reset still goes to it (A {ta.WorkedSeconds}s, B {s.Tasks[1].WorkedSeconds}s)", ta.WorkedSeconds == 60 && s.Tasks[1].WorkedSeconds == 0);
    Near("reset running task: day's worked time keeps counting", 120, s.Today.WorkedSeconds);

    Console.WriteLine("-- history");
    var file = Path.Combine(dir, "h", "history.json");
    var h = new History(file);
    var rec = new DayRecord { Date = "2026-12-14", WorkedSeconds = 100, Tasks = { Item("A", 5) } };
    Check("archive", h.Archive(new[] { rec }) && h.Archive(new[] { rec }));
    h.Archive(new[] { new DayRecord { Date = "2026-12-13", WorkedSeconds = 5 }, new DayRecord { Date = "2026-12-14", WorkedSeconds = 1 } });
    h = new History(file);
    Check("same date twice keeps one, the fuller", h.Days.Count == 2 && h.Find("2026-12-14") is { WorkedSeconds: 100, Tasks.Count: 1 } && h.Days[0].Date == "2026-12-13");
    File.WriteAllBytes(file, new byte[50]);
    h = new History(file);
    Check("corrupt file: backup used, bad copy kept, error reported", h.Find("2026-12-14") != null && File.Exists(file + ".bad") && h.Error != null);
    using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        h = new History(file);
        Check("locked file: archive refuses instead of overwriting", !h.Archive(new[] { rec }) && h.Error != null);
    }
    File.Delete(file); File.Delete(file + ".bak");
    Directory.CreateDirectory(file); // makes every write fail
    h = new History(file);
    s = New(At(10), Item("A", 60)); Start(s, At(10)); Run(s, At(10), At(10, 1)); Pause(s, At(10, 1));
    s.Advance(At(10, 0, 0, 16));
    Check("failed write reports failure", !h.Archive(s.Unarchived));
    s.Save(); s = AppState.Load();
    Check("the day waits in state.json", s.Unarchived.Single() is { Date: "2026-12-15", WorkedSeconds: 60 });
    Directory.Delete(file);
    Check("and is archived on retry", h.Archive(s.Unarchived) && new History(file).Find("2026-12-15")?.WorkedSeconds == 60);
    var trackFile = Path.Combine(dir, "h2", "history.json");
    s = New(At(10), Item("A", 1), Item("P", 0, Item("S1", 1), Item("S2", 30)), Item("B", 30));
    Start(s, At(10)); Run(s, At(10), At(10, 3)); Pause(s, At(10, 3));
    s.Tasks[2].Done = true; // ticked by hand
    s.Advance(At(10, 0, 0, 16));
    Check("tracker: archive succeeds", new History(trackFile).Archive(s.Unarchived));
    var back = new History(trackFile).Find("2026-12-15");
    Check("tracker: day read back with its tasks", back is { WorkedSeconds: 180, Tasks.Count: 3 } && back.Tasks.Select(t => t.Name).SequenceEqual(new[] { "A", "P", "B" }));
    Check("tracker: done count 2/3", back != null && back.Tasks.Count(t => t.Done) == 2);
    Check("tracker: task A done, 60s worked", back?.Tasks[0] is { Done: true, WorkedSeconds: 60 });
    Check("tracker: block P not done, subblocks 60s done + 60s pending", back?.Tasks[1] is { Done: false, RealWorkedSeconds: 120, Subs.Count: 2 }
        && back.Tasks[1].Subs[0] is { Name: "S1", Done: true, WorkedSeconds: 60 } && back.Tasks[1].Subs[1] is { Name: "S2", Done: false, WorkedSeconds: 60 });
    Check("tracker: task B ticked by hand, 0s worked", back?.Tasks[2] is { Done: true, WorkedSeconds: 0 });
    Check("tracker: live list was reset, the record was not", s.Tasks.All(t => !t.Done && t.RealWorkedSeconds == 0) && s.Unarchived[0].Tasks[0].Done);

    Console.WriteLine("-- old state.json");
    string old = args.Length > 0 ? File.ReadAllText(args[0]) : """
        {"WorkDuration":25,"BreakDuration":5,"Mode":"work","IsRunning":false,"IsPendingTransition":false,"SecondsLeft":7183,"WorkPhaseSeconds":7200,
        "DeadlineUtc":null,"PendingWork":false,"CurrentLeafId":"m","SkipBreak":false,"Sessions":[1796065402000,1796076651944],
        "Tasks":[{"Id":"c","Name":"Chino","EstimatedMinutes":60,"Done":true,"WorkedSeconds":3600,"Subs":[
        {"Id":"r","Name":"Repaso","EstimatedMinutes":15,"Done":true,"WorkedSeconds":766,"Subs":[]},{"Id":"e","Name":"Estudio","EstimatedMinutes":45,"Done":true,"WorkedSeconds":2670,"Subs":[]}]},
        {"Id":"m","Name":"Marketing","EstimatedMinutes":120,"Done":false,"WorkedSeconds":17,"Subs":[]}],
        "ResetDay":"2026-12-15","Tone":"sharp","QuoteText":"q","QuoteAuthor":"a","QuoteFetchedUtc":"2026-12-15T09:26:07.3735512Z"}
        """;
    static string NoOffDays(string json) => new[] { "\"OffDays\":[]", "\"EveryDays\":0", "\"EveryFrom\":\"\"" } // fields old files lack, at their defaults
        .Aggregate(json, (j, f) => j.Replace("," + f, "").Replace(f + ",", ""));
    old = NoOffDays(old);
    File.WriteAllText(Path.Combine(dir, "state.json"), old);
    s = AppState.Load();
    using (var before = JsonDocument.Parse(old))
    using (var after = JsonDocument.Parse(NoOffDays(JsonSerializer.Serialize(s))))
        foreach (var p in before.RootElement.EnumerateObject())
            Check($"{p.Name} unchanged", after.RootElement.TryGetProperty(p.Name, out var v) && JsonElement.DeepEquals(p.Value, v));
    double leaves = s.Tasks.SelectMany(t => t.Leaves()).Sum(l => l.WorkedSeconds);
    Near("today's worked time seeded from the blocks", leaves, s.Today.WorkedSeconds);
    Check("seed is not empty", leaves > 0 && s.Today.Started);
    s.Save();
    Near("and not seeded twice", leaves, AppState.Load().Today.WorkedSeconds);

    Console.WriteLine("-- old state.json reopened 3 days later");
    File.WriteAllText(Path.Combine(dir, "state.json"), old);
    s = AppState.Load();
    string lastDay = s.ResetDay;
    double seeded = s.Today.WorkedSeconds;
    var reopen = DateTime.SpecifyKind(AppState.ParseDay(lastDay).AddDays(3).AddHours(10), DateTimeKind.Local).ToUniversalTime();
    using var oldDoc = JsonDocument.Parse(old);
    var oldTasks = oldDoc.RootElement.GetProperty("Tasks");
    bool SameAsOld(List<TaskItem> l) => JsonElement.DeepEquals(oldTasks, JsonDocument.Parse(NoOffDays(JsonSerializer.Serialize(l))).RootElement);
    var ids = s.Tasks.SelectMany(t => t.Subs.Prepend(t)).Select(t => t.Id).ToList();
    s.Advance(reopen);
    Check("upgrade: moves to today", s.ResetDay == AppState.DayOf(reopen) && s.ResetDay == AppState.DayKey(AppState.ParseDay(lastDay).AddDays(3)));
    Check($"upgrade: one record, for {lastDay} only (days unused get none)", s.Unarchived.Count == 1 && s.Unarchived[0].Date == lastDay);
    Near("upgrade: last day keeps its worked time", seeded, s.Unarchived[0].WorkedSeconds);
    Check("upgrade: last day's snapshot = the old tasks exactly", SameAsOld(s.Unarchived[0].Tasks));
    Check("upgrade: same tasks today, progress cleared", s.Tasks.SelectMany(t => t.Subs.Prepend(t)).Select(t => t.Id).SequenceEqual(ids)
        && s.Tasks.All(t => !t.Done && t.RealWorkedSeconds == 0 && t.Subs.All(x => !x.Done)) && s.Today.Total == 0);
    s.Save(); s = AppState.Load();
    Check("upgrade: record survives save and load", s.Unarchived.Count == 1 && SameAsOld(s.Unarchived[0].Tasks));
    var upFile = Path.Combine(dir, "h3", "history.json");
    h = new History(upFile);
    Check("upgrade: archived", h.Archive(s.Unarchived));
    s.Unarchived.Clear(); s.Save(); // what the app does after a successful archive
    s = AppState.Load();
    s.Advance(reopen.AddHours(1)); // reopened again the same day
    Check("upgrade: nothing new to archive on the same day", s.Unarchived.Count == 0);
    Check("upgrade: archiving again does not duplicate", new History(upFile).Archive(new[] { new DayRecord { Date = lastDay } }));
    var upHist = new History(upFile);
    Check("upgrade: history has exactly that day", upHist.Days.Count == 1 && upHist.Days[0].Date == lastDay);
    Check("upgrade: history keeps the tasks and worked time", upHist.Days[0] is { } d0 && SameAsOld(d0.Tasks) && Math.Abs(d0.WorkedSeconds - seeded) < 0.01);
}
finally { Directory.Delete(dir, true); }

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
