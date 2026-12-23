using System.Drawing.Drawing2D;
using System.Globalization;

namespace Pomodoro;

/// Popup that edits when a task repeats. Every change is applied at once.
sealed class RepeatPopup : Form
{
    enum Mode { EveryDay, Weekdays, Interval }

    static readonly DayOfWeek[] Days =
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

    readonly TaskItem task;
    readonly DateTime today;
    readonly Action changed;
    readonly int dpi;

    readonly Font baseFont = new("Segoe UI", 9f);
    readonly Font boldFont = new("Segoe UI", 8.5f, FontStyle.Bold);
    readonly Font smallFont = new("Segoe UI", 8f);

    readonly Chip[] modeChips;
    readonly Chip[] dayChips;
    readonly Panel everyPanel = new(), daysPanel = new(), intervalPanel = new();
    readonly NumericUpDown num = new() { Minimum = 2, Maximum = 365, TextAlign = HorizontalAlignment.Center };
    readonly DateTimePicker from = new() { Format = DateTimePickerFormat.Custom, CustomFormat = "yyyy-MM-dd" };
    readonly Label footer = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };

    Mode mode;
    bool calendarOpen;

    int D(double v) => (int)Math.Round(v * dpi / 96.0);

    /// anchor is in client coordinates of owner.
    public static void Open(Control owner, Rectangle anchor, TaskItem task, DateTime today, Action changed)
    {
        var popup = new RepeatPopup(task, today.Date, changed, owner.DeviceDpi);
        var a = owner.RectangleToScreen(anchor);
        var area = Screen.FromRectangle(a).WorkingArea;
        int gap = popup.D(4);
        int x = Math.Clamp(a.Right - popup.Width, area.Left, Math.Max(area.Left, area.Right - popup.Width));
        int y = a.Bottom + gap;
        if (y + popup.Height > area.Bottom) y = a.Top - gap - popup.Height;
        popup.Location = new Point(x, Math.Max(area.Top, y));
        popup.Show(owner.FindForm()!);
    }

    RepeatPopup(TaskItem task, DateTime today, Action changed, int dpi)
    {
        this.task = task;
        this.today = today;
        this.changed = changed;
        this.dpi = dpi;

        Text = "Repeat";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        BackColor = Color.White;
        ForeColor = MainForm.TextDark;
        Font = baseFont;
        ClientSize = new Size(D(308), D(164));

        bool hasFrom = DateTime.TryParseExact(task.EveryFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start);
        mode = task.EveryDays >= 2 && hasFrom ? Mode.Interval : task.OffDays.Count > 0 ? Mode.Weekdays : Mode.EveryDay;

        int pad = D(14), inner = ClientSize.Width - 2 * pad;

        modeChips = new[] { "Every day", "Days of week", "Every N days" }.Select((t, i) => NewChip(t)).ToArray();
        for (int i = 0; i < modeChips.Length; i++)
        {
            var m = (Mode)i;
            int x = pad + (inner + D(4)) * i / 3, right = pad + (inner + D(4)) * (i + 1) / 3 - D(4);
            modeChips[i].Bounds = new Rectangle(x, pad, right - x, D(30));
            modeChips[i].Click += (_, _) => SetMode(m);
        }
        Controls.AddRange(modeChips);

        foreach (var p in new[] { everyPanel, daysPanel, intervalPanel }) p.Bounds = new Rectangle(pad, D(52), inner, D(68));

        everyPanel.Controls.Add(new Label
        {
            Text = "Shows up every single day.", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = MainForm.Muted, Bounds = new Rectangle(0, 0, inner, D(68)),
        });

        dayChips = Days.Select(d => NewChip(CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(d)[..2])).ToArray();
        for (int i = 0; i < dayChips.Length; i++)
        {
            var day = Days[i];
            int x = (inner + D(4)) * i / 7, right = (inner + D(4)) * (i + 1) / 7 - D(4);
            dayChips[i].Bounds = new Rectangle(x, D(16), right - x, D(36));
            dayChips[i].AccessibleName = CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day);
            dayChips[i].Click += (_, _) =>
            {
                if (!task.OffDays.Remove(day)) task.OffDays.Add(day);
                Applied();
            };
        }
        daysPanel.Controls.AddRange(dayChips);

        Label Caption(string text, int x, int y, int w) => new()
        {
            Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = MainForm.Muted, Bounds = new Rectangle(x, y, w, D(26)),
        };
        num.Value = Math.Clamp(task.EveryDays, 2, 365);
        num.AccessibleName = "Repeat every N days";
        num.Bounds = new Rectangle(D(70), D(6), D(64), D(26));
        from.Value = hasFrom && start >= from.MinDate && start <= from.MaxDate ? start : today;
        from.AccessibleName = "Starting";
        from.Bounds = new Rectangle(D(70), D(38), D(140), D(26));
        var every = Caption("Every", 0, D(4), D(68));
        var starting = Caption("Starting", 0, D(37), D(68));
        intervalPanel.Controls.AddRange(new Control[] { every, num, Caption("days", D(142), D(4), D(50)), starting, from });
        Controls.AddRange(new Control[] { everyPanel, daysPanel, intervalPanel });

        var sep = new Panel { BackColor = Color.FromArgb(230, 230, 230), Bounds = new Rectangle(pad, D(127), inner, 1) };
        footer.Font = smallFont;
        footer.ForeColor = MainForm.Muted;
        footer.Bounds = new Rectangle(pad, D(132), inner, D(24));
        Controls.AddRange(new Control[] { sep, footer });

        num.ValueChanged += (_, _) => SetEvery((int)num.Value);
        // Typed digits apply at once; ValueChanged alone waits until the box loses focus.
        num.TextChanged += (_, _) =>
        {
            if (int.TryParse(num.Text, out int n) && n >= num.Minimum && n <= num.Maximum) SetEvery(n);
        };
        from.ValueChanged += (_, _) =>
        {
            task.EveryFrom = Iso(from.Value);
            Applied();
        };
        from.DropDown += (_, _) => calendarOpen = true;
        from.CloseUp += (_, _) => { calendarOpen = false; CloseIfInactive(); };

        Sync();
    }

    static string Iso(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    Chip NewChip(string text) => new(D(6)) { Text = text, Font = boldFont };

    void SetMode(Mode next)
    {
        if (next == mode) return;
        mode = next;
        if (next == Mode.Interval) // OffDays is kept for when the user comes back to weekdays
        {
            task.EveryDays = (int)num.Value;
            task.EveryFrom = Iso(from.Value);
        }
        else
        {
            task.EveryDays = 0;
            if (next == Mode.EveryDay) task.OffDays.Clear();
        }
        Applied();
    }

    void SetEvery(int n)
    {
        if (mode != Mode.Interval || task.EveryDays == n) return;
        task.EveryDays = n;
        Applied();
    }

    void Applied()
    {
        Sync();
        changed();
    }

    void Sync()
    {
        for (int i = 0; i < modeChips.Length; i++) modeChips[i].Selected = i == (int)mode;
        for (int i = 0; i < dayChips.Length; i++) dayChips[i].Selected = !task.OffDays.Contains(Days[i]);
        everyPanel.Visible = mode == Mode.EveryDay;
        daysPanel.Visible = mode == Mode.Weekdays;
        intervalPanel.Visible = mode == Mode.Interval;

        var next = new List<string>();
        string format = task.EveryDays > 7 ? "MMM d" : "ddd d"; // long intervals cross months
        for (var d = task.NextDay(today); d != null && next.Count < 4; d = task.NextDay(d.Value.AddDays(1)))
            next.Add(d.Value.ToString(format, CultureInfo.InvariantCulture));
        footer.Text = next.Count > 0 ? "Next: " + string.Join(", ", next) : "Next: never";
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        modeChips[(int)mode].Focus();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        CloseIfInactive();
    }

    // Deferred: the new active window is only known once the message is processed.
    void CloseIfInactive()
    {
        if (!IsHandleCreated || Disposing || IsDisposed) return;
        BeginInvoke(() => { if (!IsDisposed && !calendarOpen && ActiveForm != this) Close(); });
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !calendarOpen) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Color.FromArgb(210, 210, 210));
        e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { baseFont.Dispose(); boldFont.Dispose(); smallFont.Dispose(); }
    }

    /// Rounded toggle button with hover, selected and keyboard focus states.
    sealed class Chip : Button
    {
        static readonly Color Idle = ColorTranslator.FromHtml("#f1efeb");
        readonly int radius;
        bool selected, hover;

        public Chip(int radius)
        {
            this.radius = radius;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            set
            {
                selected = value;
                AccessibleDescription = value ? "Selected" : "Not selected";
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = selected ? MainForm.Red : Idle;
            if (hover) fill = MainForm.Blend(fill, selected ? Color.Black : MainForm.Red, selected ? 0.08 : 0.3);
            using (var path = MainForm.RoundRect(r, radius))
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (Focused && ShowFocusCues)
            {
                using var ring = MainForm.RoundRect(Rectangle.Inflate(r, -2, -2), radius - 2);
                using var pen = new Pen(MainForm.TextDark);
                g.DrawPath(pen, ring);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, selected ? MainForm.TextDark : MainForm.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}
