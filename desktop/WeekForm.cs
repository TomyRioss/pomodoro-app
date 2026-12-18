using System.Drawing.Drawing2D;
using System.Globalization;
using static Pomodoro.MainForm;

namespace Pomodoro;

/// One week at a glance: what was done on past days, today live, and the plan for the days ahead.
sealed class WeekForm : Form
{
    static readonly CultureInfo En = CultureInfo.InvariantCulture;

    readonly AppState S;
    readonly History history;
    readonly Action<DayOfWeek, bool> setCustom;
    DateTime weekStart, selected; // weekStart is a Monday

    readonly Font dayFont = new("Segoe UI", 7.5f, FontStyle.Bold);
    readonly Font numberFont = new("Segoe UI", 14f, FontStyle.Bold);
    readonly Font smallFont = new("Segoe UI", 8f);
    readonly Font monoSmall = new("Consolas", 8.5f);

    readonly Panel scroll = new ScrollPanel { Dock = DockStyle.Fill, AutoScroll = true };
    readonly Button btnPrev, btnNext, btnToday, btnPlan;
    readonly Label lblWeek = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = TextDark };
    readonly Label lblError = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 8f), ForeColor = ColorTranslator.FromHtml("#C0392B") };
    readonly DayStrip strip = new();
    readonly Panel card = new();
    readonly Label lblDay = new() { AutoSize = true, Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = TextDark };
    readonly Label lblKind = new() { AutoSize = true, Font = new Font("Segoe UI", 8f), ForeColor = Muted };
    readonly StatsBar stats = new();
    readonly TaskListView taskList = new();

    int D(double v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public WeekForm(AppState state, History history, Action<DayOfWeek, bool> setCustom, Action commit)
    {
        S = state;
        this.history = history;
        this.setCustom = setCustom;

        AutoScaleMode = AutoScaleMode.None;
        Text = "Pomodoro - Week";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        ClientSize = new Size(D(940), Math.Min(D(720), Screen.PrimaryScreen!.WorkingArea.Height - D(60)));
        MinimumSize = new Size(Width, D(300));
        MaximumSize = new Size(Width, 10000); // fixed width, free height, like the main window

        btnPrev = MakeButton("", new Font("Segoe MDL2 Assets", 9f));
        btnNext = MakeButton("", new Font("Segoe MDL2 Assets", 9f));
        btnToday = MakeButton("This week", smallFont);
        btnPlan = MakeButton("", smallFont);
        btnPrev.AccessibleName = "Previous week";
        btnNext.AccessibleName = "Next week";
        foreach (var b in new[] { btnPrev, btnNext, btnToday, btnPlan })
        {
            b.BackColor = Color.White;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
        }

        Color bg = Blend(Color.White, ColorTranslator.FromHtml("#C0392B"), 0.333);
        scroll.BackColor = bg;
        card.BackColor = taskList.BackColor = Blend(bg, Color.White, 0.8);
        strip.DrawDay = DrawDay;
        card.Controls.AddRange(new Control[] { lblDay, lblKind, btnPlan, stats, taskList });
        scroll.Controls.AddRange(new Control[] { btnPrev, lblWeek, btnNext, btnToday, lblError, strip, card });
        Controls.Add(scroll);

        btnPrev.Click += (_, _) => GoTo(selected.AddDays(-7));
        btnNext.Click += (_, _) => GoTo(selected.AddDays(7));
        btnToday.Click += (_, _) => GoTo(Today);
        btnPlan.Click += (_, _) => TogglePlan();
        strip.DayClick += i => GoTo(weekStart.AddDays(i));
        taskList.Changed += commit; // saves and refreshes both windows
        taskList.HeightChanged += LayoutAll;

        GoTo(Today);
        LayoutAll();
    }

    protected override void Dispose(bool disposing)
    {
        // Fonts created inline for this window and its labels and arrow buttons: a control does not dispose its Font.
        var owned = disposing ? new[] { Font, lblWeek.Font, lblError.Font, lblDay.Font, lblKind.Font, btnPrev.Font, btnNext.Font } : null;
        if (disposing) foreach (var f in new[] { dayFont, numberFont, smallFont, monoSmall }) f.Dispose();
        base.Dispose(disposing);
        if (owned != null) foreach (var f in owned) f.Dispose();
    }

    DateTime Today => AppState.ParseDay(S.ResetDay == "" ? AppState.DayOf(DateTime.UtcNow) : S.ResetDay);

    /// Past days: the archived record, or null. Today: the live one.
    DayRecord? RecordFor(DateTime day)
    {
        var key = AppState.DayKey(day);
        return day == Today ? S.Today : S.Unarchived.Find(d => d.Date == key) ?? history.Find(key);
    }

    List<TaskItem> TasksFor(DateTime day) =>
        day >= Today ? S.ListFor(day.DayOfWeek) : RecordFor(day)?.Tasks ?? new();

    void GoTo(DateTime day)
    {
        if (day != selected) taskList.ClearInput(); // text typed for one day must not end up in another
        selected = day;
        weekStart = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        RefreshView();
        LayoutAll();
    }

    void TogglePlan()
    {
        var day = selected.DayOfWeek;
        bool custom = S.IsCustom(day);
        if (custom && MessageBox.Show(this,
                $"Go back to the base list on {day}s?\n\nThe custom {day} list will be deleted." +
                (day == Today.DayOfWeek ? "\nToday's progress is kept only for tasks that are also in the base list." : ""),
                "Pomodoro", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        setCustom(day, !custom);
    }

    /// Called on every change in the main window too, so today stays live.
    public void RefreshView()
    {
        if (IsDisposed) return;
        var end = weekStart.AddDays(6);
        lblWeek.Text = $"{weekStart.ToString("MMM d", En)} - {end.ToString(end.Month == weekStart.Month ? "d, yyyy" : "MMM d, yyyy", En)}";
        strip.Invalidate();

        bool past = selected < Today, today = selected == Today, custom = S.IsCustom(selected.DayOfWeek);
        var tasks = TasksFor(selected);
        var record = past || today ? RecordFor(selected) : null;
        lblDay.Text = selected.ToString("dddd, MMMM d", En);
        lblKind.Text = past ? (record == null ? "No record for this day" : "Past day")
            : (today ? "Today, " : "Planned, ") + (custom ? $"custom list for every {selected.DayOfWeek}" : "base list");
        btnPlan.Visible = !past;
        btnPlan.Text = custom ? "Back to base list" : $"Customize {selected.DayOfWeek}s";

        string count = $"{tasks.Count(t => t.Done)}/{tasks.Count}";
        if (record != null) stats.Set(StatsBar.DayItems(record).Prepend(("TASKS", count)).ToArray());
        else if (past) stats.Set();
        else stats.Set(("TASKS", $"{tasks.Count}"), ("PLANNED", StatsBar.Time(tasks.Sum(t => t.EstimatedMinutes * 60.0))));

        var mode = past ? ListMode.Tracker
            : (today ? ListMode.Tracker : ListMode.PlanView) | (custom ? ListMode.Edit : 0);
        taskList.Bind(tasks, mode, past && record == null ? "The app did not record this day" : "No tasks");

        if (lblError.Text != (history.Error ?? ""))
        {
            lblError.Text = history.Error ?? "";
            LayoutAll();
        }
    }

    void LayoutAll()
    {
        int W = D(892), x0 = D(16), y = D(14) + scroll.AutoScrollPosition.Y;
        btnPrev.Bounds = new Rectangle(x0, y, D(34), D(28));
        btnNext.Bounds = new Rectangle(btnPrev.Right + D(6), y, D(34), D(28));
        btnToday.Bounds = new Rectangle(x0 + W - D(90), y, D(90), D(28));
        lblWeek.Bounds = new Rectangle(x0 + D(100), y, W - D(200), D(28));
        y += D(40);
        lblError.Visible = lblError.Text.Length > 0;
        if (lblError.Visible) { lblError.Bounds = new Rectangle(x0, y, W, D(20)); y += D(26); }
        strip.Bounds = new Rectangle(x0, y, W, D(118));
        y += strip.Height + D(14);

        int cy = D(14);
        lblDay.Location = new Point(D(14), cy);
        btnPlan.Bounds = new Rectangle(W - D(16) - D(160), cy + D(2), D(160), D(30));
        cy += lblDay.Height;
        lblKind.Location = new Point(D(15), cy);
        cy += lblKind.Height + D(10);
        stats.Bounds = new Rectangle(D(16), cy, W - D(32), D(38));
        cy += D(50);
        taskList.SetBounds(D(16), cy, W - D(32), taskList.Height);
        taskList.Arrange();
        card.Bounds = new Rectangle(x0, y, W, taskList.Bottom + D(14));
        y += card.Height + D(16);
        scroll.AutoScrollMinSize = new Size(0, y - scroll.AutoScrollPosition.Y);
    }

    void DrawDay(Graphics g, Rectangle r, int index)
    {
        var day = weekStart.AddDays(index);
        bool past = day < Today, today = day == Today;
        var record = past || today ? RecordFor(day) : null;
        var tasks = TasksFor(day);
        bool allDone = record != null && tasks.Count > 0 && tasks.All(t => t.Done);

        using (var path = RoundRect(r, D(8)))
        using (var fill = new SolidBrush(allDone ? Blend(Color.White, Green, 0.3) : past && record == null ? Color.FromArgb(246, 238, 236) : Color.FromArgb(252, 252, 252)))
        using (var pen = new Pen(day == selected ? TextDark : Color.FromArgb(228, 228, 228), day == selected ? Math.Max(2, D(2)) : 1))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        int x = r.X + D(9), w = r.Width - D(18), y = r.Y + D(8);
        const TextFormatFlags Left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        const TextFormatFlags Right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, day.ToString("ddd", En).ToUpperInvariant(), dayFont, new Rectangle(x, y, w, D(14)), Muted, Left);
        if (today)
        {
            var tag = new Rectangle(r.Right - D(9) - D(44), y - D(1), D(44), D(16));
            using (var b = new SolidBrush(Red)) g.FillRectangle(b, tag);
            TextRenderer.DrawText(g, "TODAY", dayFont, tag, TextDark, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else if (!past && S.IsCustom(day.DayOfWeek))
            TextRenderer.DrawText(g, "Custom", smallFont, new Rectangle(x, y, w, D(14)), Muted, Right);
        y += D(16);
        TextRenderer.DrawText(g, day.Day.ToString(En), numberFont, new Rectangle(x, y, w, D(28)), TextDark, Left);
        y += D(32);

        void Line(string caption, string value)
        {
            var line = new Rectangle(x, y, w, D(17));
            TextRenderer.DrawText(g, caption, smallFont, line, Muted, Left);
            TextRenderer.DrawText(g, value, monoSmall, line, TextDark, Right);
            y += D(18);
        }
        if (record != null)
        {
            Line("Tasks", $"{tasks.Count(t => t.Done)}/{tasks.Count}");
            Line("Worked", StatsBar.Time(record.WorkedSeconds));
            Line("Paused", StatsBar.Time(record.PausedSeconds));
        }
        else if (past) Line("No record", "");
        else
        {
            Line("Tasks", $"{tasks.Count}");
            Line("Planned", StatsBar.Time(tasks.Sum(t => t.EstimatedMinutes * 60.0)));
        }
    }

    /// Stays where the user left it: a plain Panel jumps to whatever control takes the focus.
    sealed class ScrollPanel : Panel
    {
        protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
    }

    /// Seven clickable day cells.
    sealed class DayStrip : Control
    {
        public Action<Graphics, Rectangle, int>? DrawDay;
        public event Action<int>? DayClick;

        public DayStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Cursor = Cursors.Hand;
        }

        Rectangle Cell(int i)
        {
            int gap = (int)Math.Round(8 * DeviceDpi / 96.0), w = (Width - 6 * gap) / 7;
            return new Rectangle(i * (w + gap) + 1, 1, w - 2, Height - 3);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < 7; i++) DrawDay?.Invoke(e.Graphics, Cell(i), i);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            for (int i = 0; i < 7; i++)
                if (e.Button == MouseButtons.Left && Cell(i).Contains(e.Location)) { DayClick?.Invoke(i); return; }
        }
    }
}
