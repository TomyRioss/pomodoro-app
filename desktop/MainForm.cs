using System.Drawing.Drawing2D;
using System.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

sealed partial class MainForm : Form
{
    internal static readonly Color Red = ColorTranslator.FromHtml("#E8A0A0");
    internal static readonly Color Green = ColorTranslator.FromHtml("#A8D5A2");
    static readonly Color RedBg = ColorTranslator.FromHtml("#C0392B");
    public static readonly Color TextDark = ColorTranslator.FromHtml("#1a1a1a");
    internal static readonly Color Muted = ColorTranslator.FromHtml("#737373");
    const int MaxSessionDots = 8;

    readonly AppState S = AppState.Load();
    readonly History history = new();
    readonly Alarm alarm = new();
    readonly System.Windows.Forms.Timer ticker = new() { Interval = 250 };
    readonly NotifyIcon tray = new();
    ToolStripItem trayStart = null!;
    TransitionDialog? pendingDlg;
    WeekForm? week;
    string? drawnRunningLeaf; // running leaf the task list was last drawn for
    bool askingFreeLog, exiting, trayHintShown, settingsOpen, previewing, saveErrorShown, archiveErrorShown, quoteFailed;
    long lastSaveTick, nextArchiveTick; // Environment.TickCount64

    readonly Font iconFont = new("Segoe MDL2 Assets", 10f);
    readonly Font headerFont = new("Segoe UI", 8f, FontStyle.Bold);
    readonly Font monoSmall = new("Consolas", 8.5f);
    readonly Font hintFont = new("Segoe UI", 8f);

    readonly Panel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };
    readonly Panel cardTimer = new(), cardTasks = new(), cardSessions = new();
    readonly Label badge = new() { AutoSize = true, Font = new Font("Segoe UI", 8f, FontStyle.Bold), ForeColor = TextDark };
    readonly Ring ring = new() { Font = new Font("Consolas", 40f, FontStyle.Bold) };
    readonly Button btnStart, btnReset, btnSkip, btnPreview, btnSessReset;
    readonly Panel sep1 = new() { BackColor = Color.FromArgb(225, 225, 225) };
    readonly Panel sepQuote = new() { BackColor = Color.FromArgb(200, 200, 200) };
    readonly Label btnSettings = new() { AutoSize = true, Text = "⚙ Settings", Font = new Font("Segoe UI", 8.5f), ForeColor = Muted, Cursor = Cursors.Hand };
    readonly Label btnWeek = new() { AutoSize = true, Text = "Week", Font = new Font("Segoe UI", 8.5f), ForeColor = Muted, Cursor = Cursors.Hand };
    readonly Label btnFree = new() { AutoSize = true, Text = "Libre", Font = new Font("Segoe UI", 8.5f), ForeColor = Muted, Cursor = Cursors.Hand };
    readonly StatsBar stats = new();
    readonly Panel settingsPanel = new();
    readonly NumericUpDown numWork = new() { Minimum = 1, Maximum = 999, TextAlign = HorizontalAlignment.Center };
    readonly NumericUpDown numBreak = new() { Minimum = 1, Maximum = 999, TextAlign = HorizontalAlignment.Center };
    readonly ComboBox cboTone = new() { DropDownStyle = ComboBoxStyle.DropDownList };

    readonly Label lblTasks = new() { AutoSize = true, Text = "TASKS" };
    readonly Label lblTaskCount = new() { AutoSize = true };
    readonly TaskListView taskList = new();

    readonly Label lblSessions = new() { AutoSize = true, Text = "SESSIONS" };
    readonly Label lblSessCount = new() { AutoSize = true };
    readonly Panel sessPanel = new();
    readonly Label lblQuote = new() { AutoSize = true, TextAlign = ContentAlignment.MiddleCenter };

    int D(double v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        Text = "Pomodoro";
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        int w = D(470);
        ClientSize = new Size(w, Math.Min(D(880), Screen.PrimaryScreen!.WorkingArea.Height - D(60)));
        MinimumSize = new Size(Width, D(300));
        MaximumSize = new Size(Width, 10000); // fixed width, free height
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.SetValue(sessPanel, true);

        btnStart = MakeButton("Start", new Font("Segoe UI", 9.5f, FontStyle.Bold));
        btnReset = MakeButton("", iconFont);
        btnSkip = MakeButton("", iconFont);
        btnPreview = MakeButton("", iconFont);
        btnSessReset = MakeButton("", new Font("Segoe MDL2 Assets", 8f));
        btnReset.BackColor = Color.White; btnReset.FlatAppearance.BorderSize = 1; btnReset.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
        btnSkip.BackColor = Color.Transparent;
        btnPreview.BackColor = Color.White; btnPreview.FlatAppearance.BorderSize = 1; btnPreview.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
        btnSessReset.ForeColor = Muted; btnSessReset.BackColor = Color.Transparent;

        foreach (var l in new[] { lblTasks, lblSessions }) { l.Font = headerFont; l.ForeColor = Muted; }
        foreach (var l in new[] { lblTaskCount, lblSessCount }) { l.Font = monoSmall; l.ForeColor = Muted; }
        lblQuote.Font = new Font("Segoe UI", 8f, FontStyle.Italic); lblQuote.ForeColor = Muted;

        BuildSettings();

        cardTimer.Controls.AddRange(new Control[] { badge, ring, btnStart, btnReset, btnSkip, stats, sep1, btnSettings, btnWeek, btnFree, settingsPanel });
        cardTasks.Controls.AddRange(new Control[] { lblTasks, lblTaskCount, taskList });
        cardSessions.Controls.AddRange(new Control[] { lblSessions, lblSessCount, btnSessReset, sessPanel });
        scroll.Controls.AddRange(new Control[] { cardTimer, cardTasks, cardSessions, sepQuote, lblQuote });
        Controls.Add(scroll);

        btnStart.Click += (_, _) => StartPause();
        btnReset.Click += (_, _) => Reset();
        btnSkip.Click += (_, _) => SkipToNext();
        btnSettings.Click += (_, _) => { settingsOpen = !settingsOpen; LayoutAll(); };
        btnWeek.Click += (_, _) => ShowWeek();
        btnFree.Click += (_, _) => ToggleFreeMode();
        btnSessReset.Click += (_, _) => { S.Sessions.Clear(); Commit(); };
        sessPanel.Paint += PaintSessions;
        sessPanel.MouseClick += ClickSessions;
        taskList.Changed += Commit;
        taskList.HeightChanged += LayoutAll;
        taskList.StartClicked += StartTask;
        taskList.ResetClicked += ResetTaskClicked;
        taskList.IsRunningTask = t => S.IsRunning && S.Mode == "work" && (t.Id == S.CurrentLeafId || t.Subs.Any(s => s.Id == S.CurrentLeafId));

        alarm.Tone = S.Tone;
        ticker.Tick += (_, _) => Tick();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowFromTray());
        trayStart = menu.Items.Add("Start", null, (_, _) => StartPause());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApp());
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = "Pomodoro";
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        tray.Visible = true;

        ApplyColors();
        UpdateUI();
        RefreshTasks();
        LayoutAll();
    }

    internal static Button MakeButton(string text, Font font)
    {
        var b = new Button { Text = text, Font = font, FlatStyle = FlatStyle.Flat, TabStop = false, Cursor = Cursors.Hand, ForeColor = TextDark, UseVisualStyleBackColor = false };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    void BuildSettings()
    {
        numWork.Value = S.WorkDuration;
        numBreak.Value = S.BreakDuration;
        foreach (var (k, label) in Alarm.Tones) cboTone.Items.Add(label);
        cboTone.SelectedIndex = Math.Max(0, Array.FindIndex(Alarm.Tones, t => t.Key == S.Tone));

        Label Small(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI", 8f, t == "min" ? FontStyle.Regular : FontStyle.Bold), ForeColor = Muted };
        var lw = Small("WORK"); var mw = Small("min"); var lb = Small("BREAK"); var mb = Small("min");
        var vol = new Label { Text = "", AutoSize = true, Font = iconFont, ForeColor = Muted };
        settingsPanel.Controls.AddRange(new Control[] { lw, numWork, mw, lb, numBreak, mb, vol, cboTone, btnPreview });

        int y1 = D(10);
        lw.Location = new Point(D(52), y1 + D(4)); numWork.Bounds = new Rectangle(D(96), y1, D(56), D(24)); mw.Location = new Point(D(156), y1 + D(4));
        lb.Location = new Point(D(214), y1 + D(4)); numBreak.Bounds = new Rectangle(D(264), y1, D(56), D(24)); mb.Location = new Point(D(324), y1 + D(4));
        int y2 = D(48);
        vol.Location = new Point(D(118), y2 + D(4)); cboTone.Bounds = new Rectangle(D(142), y2, D(100), D(24)); btnPreview.Bounds = new Rectangle(D(250), y2, D(36), cboTone.Height);

        numWork.ValueChanged += (_, _) => { S.WorkDuration = (int)numWork.Value; Reset(); };
        numBreak.ValueChanged += (_, _) => { S.BreakDuration = (int)numBreak.Value; Commit(); };
        cboTone.SelectedIndexChanged += (_, _) =>
        {
            alarm.Stop(); previewing = false;
            S.Tone = Alarm.Tones[cboTone.SelectedIndex].Key; alarm.Tone = S.Tone;
            Commit();
        };
        btnPreview.Click += (_, _) =>
        {
            if (previewing) alarm.Stop(); else alarm.Start();
            previewing = !previewing;
            UpdateUI();
        };
    }

    // ---------- UI ----------

    void Commit()
    {
        bool saved = S.Save();
        lastSaveTick = Environment.TickCount64;
        if (!saved && !saveErrorShown)
            tray.ShowBalloonTip(4000, "Pomodoro", "Could not save progress to disk.", ToolTipIcon.Error);
        saveErrorShown = !saved;
        UpdateUI();
        RefreshTasks();
        week?.RefreshView();
    }

    void RefreshTasks()
    {
        var tasks = S.ActiveTasks();
        var day = S.TodayWeekday;
        lblTasks.Text = S.IsCustom(day) ? $"{day.ToString().ToUpperInvariant()} TASKS" : "TASKS";
        taskList.Bind(tasks, ListMode.Live | ListMode.Run, "No tasks yet, add one above");
        lblTaskCount.Text = tasks.Count > 0 ? $"{tasks.Count(t => t.Done)}/{tasks.Count}" : "";
        lblTaskCount.Left = cardTasks.Width - D(16) - lblTaskCount.Width;
    }

    /// True when a shown value changed.
    bool UpdateStats() => stats.Set(StatsBar.DayItems(S.Today));

    void ShowWeek()
    {
        if (week == null || week.IsDisposed) week = new WeekForm(S, history, SetCustomDay, Commit) { Icon = Icon };
        week.Show();
        if (week.WindowState == FormWindowState.Minimized) week.WindowState = FormWindowState.Normal;
        week.Activate();
    }

    void UpdateUI()
    {
        ApplyColors();
        UpdateStats();
        bool work = S.Mode == "work";
        Color accent = work ? Red : Green;
        int shown = work && S.FreeMode ? S.WorkPhaseSeconds - S.SecondsLeft : S.SecondsLeft; // free mode: stopwatch, counts up
        string mmss = $"{shown / 60:00}:{shown % 60:00}";

        badge.Text = !work ? "  BREAK  " : S.FreeMode ? "  LIBRE  " : "  FOCUS  ";
        btnFree.Text = S.FreeMode ? "● Libre" : "Libre";
        btnFree.ForeColor = S.FreeMode ? TextDark : Muted;
        if (btnFree.Font.Bold != S.FreeMode) btnFree.Font = new Font(btnFree.Font, S.FreeMode ? FontStyle.Bold : FontStyle.Regular);
        badge.BackColor = accent;
        badge.Left = (cardTimer.Width - badge.Width) / 2;

        int total = work ? S.WorkPhaseSeconds : S.BreakDuration * 60;
        ring.Text = mmss;
        ring.Accent = accent;
        ring.Progress = total > 0 ? Math.Clamp(1 - (double)S.SecondsLeft / total, 0, 1) : 0;
        ring.Invalidate();

        btnStart.Text = S.IsRunning ? "Pause" : "Start";
        btnStart.BackColor = accent;
        btnPreview.Text = previewing ? "" : "";

        Text = $"{mmss} - Pomodoro";
        string trayText = $"{mmss} - {(work ? "Focus" : "Break")}{(S.IsRunning ? "" : " (paused)")}";
        if (tray.Text != trayText) tray.Text = trayText;
        trayStart.Text = S.IsRunning ? "Pause" : "Start";

        int count = S.Sessions.Count;
        lblSessCount.Text = count > 0 ? $"{count} completed" : "";
        btnSessReset.Visible = count > 0;
        btnSessReset.Left = cardSessions.Width - D(16) - btnSessReset.Width;
        lblSessCount.Left = btnSessReset.Left - D(6) - lblSessCount.Width;
        sessPanel.Invalidate();

        string? runningLeaf = S.IsRunning && work ? S.CurrentLeafId : null;
        if (runningLeaf != drawnRunningLeaf) { drawnRunningLeaf = runningLeaf; taskList.Redraw(); }

        lblQuote.Text = S.QuoteText != null ? $"“{S.QuoteText}”\n- {S.QuoteAuthor}" : quoteFailed ? "Could not load quote." : "";
        lblQuote.Left = (scroll.ClientSize.Width - lblQuote.Width) / 2;
    }

    void ApplyColors()
    {
        bool work = S.Mode == "work";
        Color bg = work ? Blend(Color.White, RedBg, 0.333) : Blend(Color.White, Green, 0.333);
        if (scroll.BackColor == bg) return;
        Color card = Blend(bg, Color.White, 0.8);
        scroll.BackColor = bg;
        foreach (var c in new Control[] { cardTimer, cardTasks, cardSessions, taskList }) c.BackColor = card;
    }

    void LayoutAll()
    {
        int W = D(420), x0 = D(16);
        int y = D(16) + scroll.AutoScrollPosition.Y;

        int ty = D(16);
        badge.Location = new Point((W - badge.Width) / 2, ty); ty += badge.Height + D(16);
        ring.Bounds = new Rectangle((W - D(240)) / 2, ty, D(240), D(240)); ty += D(240) + D(20);
        int bw = D(120), sw = D(38), gap = D(12), bx = (W - (bw + 2 * (sw + gap))) / 2;
        btnStart.Bounds = new Rectangle(bx, ty, bw, D(40));
        btnReset.Bounds = new Rectangle(bx + bw + gap, ty + D(1), sw, sw);
        btnSkip.Bounds = new Rectangle(bx + bw + gap + sw + gap, ty + D(1), sw, sw);
        ty += D(54);
        stats.Bounds = new Rectangle(D(16), ty, W - D(32), D(38)); ty += D(46);
        sep1.Bounds = new Rectangle(D(16), ty, W - D(32), 1); ty += D(10);
        btnSettings.Location = new Point((W - btnSettings.Width - D(24) - btnWeek.Width - D(24) - btnFree.Width) / 2, ty);
        btnWeek.Location = new Point(btnSettings.Right + D(24), ty);
        btnFree.Location = new Point(btnWeek.Right + D(24), ty); ty += btnSettings.Height + D(8);
        settingsPanel.Visible = settingsOpen;
        if (settingsOpen) { settingsPanel.Bounds = new Rectangle(0, ty, W, D(84)); ty += D(84); }
        cardTimer.Bounds = new Rectangle(x0, y, W, ty + D(8));
        y += cardTimer.Height + D(16);

        lblTasks.Location = new Point(D(16), D(18));
        lblTaskCount.Location = new Point(W - D(16) - lblTaskCount.Width, D(18));
        taskList.SetBounds(D(16), D(44), W - D(32), taskList.Height);
        taskList.Arrange();
        int th = taskList.Bottom + D(14);
        cardTasks.Bounds = new Rectangle(x0, y, W, th);
        y += cardTasks.Height + D(16);

        lblSessions.Location = new Point(D(16), D(18));
        btnSessReset.Bounds = new Rectangle(W - D(16) - D(22), D(14), D(22), D(22));
        lblSessCount.Location = new Point(btnSessReset.Left - D(6) - lblSessCount.Width, D(18));
        sessPanel.Bounds = new Rectangle(D(16), D(44), W - D(32), D(32));
        cardSessions.Bounds = new Rectangle(x0, y, W, D(90));
        y += cardSessions.Height + D(16);

        sepQuote.Bounds = new Rectangle(x0, y, W, 1);
        y += D(12);
        lblQuote.MaximumSize = new Size(W - D(16), 0);
        lblQuote.Location = new Point((scroll.ClientSize.Width - lblQuote.Width) / 2, y);
        y += lblQuote.Height + D(24);
        scroll.AutoScrollMinSize = new Size(0, y - scroll.AutoScrollPosition.Y);
    }

    void ShowPending()
    {
        if (pendingDlg != null) return;
        if (NeedsFreeLog) // free session ended: log it, then go to the break
        {
            if (!askingFreeLog) BeginInvoke(() => { AskFreeLog(); ConfirmTransition(); });
            return;
        }
        bool work = S.Mode == "work";
        var nextBlock = work && S.SkipBreak ? S.NextLeaf() : null; // subblock finished: announce the next one
        string nextName = nextBlock?.Name ?? "";
        if (nextName.Length > 22) nextName = nextName[..21] + "…";
        pendingDlg = new TransitionDialog(
            nextBlock != null ? $"Next: {nextName}" : work ? "Focus session complete!" : "Break time over!",
            nextBlock != null ? "Start next block" : work ? "Start Break" : "Start Work",
            nextBlock != null || !work ? Red : Green,
            ConfirmTransition, D);
        var area = Screen.FromControl(this).WorkingArea;
        pendingDlg.Location = Visible && WindowState == FormWindowState.Normal
            ? new Point(Left + (Width - pendingDlg.Width) / 2, Top + D(180))
            : new Point(area.Left + (area.Width - pendingDlg.Width) / 2, area.Top + (area.Height - pendingDlg.Height) / 2);
        pendingDlg.Show(); // unowned: stays visible even if the main window is in the tray or minimized
    }

    void HidePending()
    {
        pendingDlg?.Close();
        pendingDlg = null;
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    void ExitApp()
    {
        exiting = true;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Space && ActiveControl is not (TextBoxBase or NumericUpDown or ComboBox))
        {
            StartPause();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        bool wasPending = S.IsPendingTransition;
        Tick(); // catch up time elapsed while the app was closed
        if (wasPending && S.IsPendingTransition) { alarm.Start(); ShowPending(); }
        if (history.Error != null) tray.ShowBalloonTip(4000, "Pomodoro", history.Error, ToolTipIcon.Error);
        ticker.Start();
        LayoutAll();
        await LoadQuoteAsync();
    }

    async Task LoadQuoteAsync()
    {
        if (S.QuoteText == null || S.QuoteFetchedUtc is not DateTime ts || DateTime.UtcNow - ts >= TimeSpan.FromHours(6))
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                using var doc = JsonDocument.Parse(await http.GetStringAsync("https://zenquotes.io/api/random"));
                var q = doc.RootElement[0];
                S.QuoteText = q.GetProperty("q").GetString();
                S.QuoteAuthor = q.GetProperty("a").GetString();
                S.QuoteFetchedUtc = DateTime.UtcNow;
                S.Save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Quote fetch failed: {ex}");
                quoteFailed = S.QuoteText == null; // keep the cached quote, if any
            }
        }
        UpdateUI();
        LayoutAll();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // keep running in the system tray
            Hide();
            if (!trayHintShown)
            {
                trayHintShown = true;
                tray.ShowBalloonTip(3000, "Pomodoro", "Still running in the system tray. Right-click the icon to exit.", ToolTipIcon.Info);
            }
            return;
        }
        Tick();
        S.Save();
        tray.Visible = false;
        base.OnFormClosing(e);
    }

    internal static Color Blend(Color a, Color b, double t) => Color.FromArgb(
        (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

    internal static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
