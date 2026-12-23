// "Every N days" repeat on TaskItem. Called from Program.cs.
using System.Globalization;
using System.Text.Json;
using Pomodoro;

static class RepeatChecks
{
    public static void Run(Action<string, bool> check)
    {
        static DateTime D(int y, int m, int d) => new(y, m, d);
        static TaskItem Every(int n, string from, params DayOfWeek[] off) => new() { EveryDays = n, EveryFrom = from, OffDays = off.ToHashSet() };
        static TaskItem Off(params DayOfWeek[] off) => new() { OffDays = off.ToHashSet() };
        // the days of December 2026 (first..last) the task falls on
        static string Dec(TaskItem t, int first, int last) =>
            string.Join(",", Enumerable.Range(first, last - first + 1).Where(d => t.OnDay(new DateTime(2026, 12, d))));

        // 2026-12-07 is a Monday, 2026-12-22 a Tuesday
        var today = D(2026, 12, 22);

        // fixed calendar, every other day: the weekdays alternate between weeks
        var alt = Every(2, "2026-12-07");
        check("every 2 days: Mon Wed Fri Sun the first week", Dec(alt, 7, 13) == "7,9,11,13");
        check("every 2 days: Tue Thu Sat the next one", Dec(alt, 14, 20) == "15,17,19");
        check("every 2 days: back to Monday the third week", alt.OnDay(D(2026, 12, 21)));
        check("never before the start", Dec(alt, 1, 6) == "" && !alt.OnDay(D(2026, 12, 5)));

        var month = Every(3, "2026-11-28");
        check("crosses the month", month.OnDay(D(2026, 11, 28)) && month.OnDay(D(2026, 12, 1)) && month.OnDay(D(2026, 12, 4))
            && !month.OnDay(D(2026, 11, 30)) && !month.OnDay(D(2026, 12, 2)));
        var year = Every(5, "2026-12-29");
        check("crosses the year", year.OnDay(D(2027, 1, 3)) && year.OnDay(D(2027, 1, 8)) && !year.OnDay(D(2027, 1, 1)));

        check("interval mode ignores off days", Every(2, "2026-12-22", DayOfWeek.Tuesday).OnDay(today));

        // OffDays is used when the interval cannot be
        foreach (var bad in new[] { "", "garbage", "2026-13-01", "22/12/2026" })
        {
            var t = Every(2, bad, DayOfWeek.Tuesday);
            check($"EveryFrom '{bad}' falls back to off days", !t.OnDay(today) && t.OnDay(D(2026, 12, 23)) && t.OnDay(D(2026, 12, 24)));
        }
        foreach (var n in new[] { 0, 1 })
        {
            var t = Every(n, "2026-12-23", DayOfWeek.Tuesday);
            check($"EveryDays {n} uses off days", !t.OnDay(today) && t.OnDay(D(2026, 12, 21)) && t.OnDay(D(2026, 12, 23)));
        }
        check("off days by date", !Off(DayOfWeek.Tuesday).OnDay(today) && Off(DayOfWeek.Tuesday).OnDay(D(2026, 12, 23)));

        // NextDay
        var all = Enum.GetValues<DayOfWeek>();
        check("next day: never is null", Off(all).NextDay(today) == null);
        check("next day: today counts", Off().NextDay(today) == today && Every(2, "2026-12-22").NextDay(today) == today);
        check("next day: off days", Off(all.Where(d => d != DayOfWeek.Thursday).ToArray()).NextDay(today) == D(2026, 12, 24));
        check("next day: inside the interval", Every(2, "2026-12-07").NextDay(today) == D(2026, 12, 23));
        check("next day: start in the future", Every(3, "2027-03-01").NextDay(today) == D(2027, 3, 1));
        var yearly = Every(365, "2026-01-10");
        check("next day: every 365 days", yearly.NextDay(today) == D(2027, 1, 10) && yearly.NextDay(D(2027, 1, 11)) == D(2028, 1, 10));

        // RepeatText: invariant even on a Spanish system
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("es-AR");
        try
        {
            void Text(TaskItem t, string expected, DateTime? on = null)
            {
                var got = t.RepeatText(on ?? today);
                check($"repeat text '{expected}' (got '{got}')", got == expected);
            }
            Text(Off(), "Every day");
            Text(Off(all), "Never");
            Text(Off(DayOfWeek.Saturday, DayOfWeek.Sunday), "Weekdays");
            Text(Off(DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday), "Weekends");
            Text(Off(DayOfWeek.Tuesday, DayOfWeek.Thursday, DayOfWeek.Saturday, DayOfWeek.Sunday), "Mon, Wed, Fri");
            Text(Off(DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday), "Mon, Sun"); // Monday first
            Text(Every(2, "2026-12-22"), "Every 2 days · today");
            Text(Every(2, "2026-12-07"), "Every 2 days · next Wed");
            Text(Every(2, "2026-12-24"), "Every 2 days · next Thu");
            Text(Every(7, "2026-12-21"), "Every 7 days · next Mon"); // 6 days away
            Text(Every(8, "2026-12-21"), "Every 8 days · next Dec 29"); // 7 days away
            Text(Every(10, "2026-12-25"), "Every 10 days · next Jan 4", D(2026, 12, 26));
        }
        finally { CultureInfo.CurrentCulture = culture; }

        // saved files
        var old = JsonSerializer.Deserialize<TaskItem>("""{"Name":"old","EstimatedMinutes":25,"OffDays":[2]}""")!;
        check("old JSON loads without the new fields", old is { Name: "old", EveryDays: 0, EveryFrom: "" } && !old.OnDay(today) && old.OnDay(D(2026, 12, 23)));
        var saved = Every(3, "2026-12-22", DayOfWeek.Friday);
        saved.Subs.Add(Every(4, "2026-12-23"));
        var back = JsonSerializer.Deserialize<TaskItem>(JsonSerializer.Serialize(saved))!;
        check("JSON round trip", back is { EveryDays: 3, EveryFrom: "2026-12-22" } && back.OffDays.SetEquals(new[] { DayOfWeek.Friday })
            && back.Subs is [{ EveryDays: 4, EveryFrom: "2026-12-23" }]);

        var snap = saved.Snapshot();
        saved.EveryDays = 0; saved.EveryFrom = ""; saved.Subs[0].EveryDays = 0; saved.OffDays.Clear();
        check("snapshot keeps the repeat fields", snap is { EveryDays: 3, EveryFrom: "2026-12-22" } && snap.OffDays.Count == 1
            && snap.Subs is [{ EveryDays: 4, EveryFrom: "2026-12-23" }]);
    }
}
