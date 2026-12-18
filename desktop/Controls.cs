using System.Drawing.Drawing2D;
using System.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

sealed class Ring : Control
{
    public double Progress;
    public Color Accent;
    static readonly Color RingBg = ColorTranslator.FromHtml("#e8e5e0");
    static readonly Color Inner = ColorTranslator.FromHtml("#faf9f7");

    public Ring()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var b = new SolidBrush(RingBg)) g.FillEllipse(b, r);
        if (Progress > 0)
            using (var b = new SolidBrush(Accent)) g.FillPie(b, r.X, r.Y, r.Width, r.Height, -90f, (float)(Progress * 360));
        float pad = Width * 10f / 240f;
        var inner = RectangleF.Inflate(r, -pad, -pad);
        using (var b = new SolidBrush(Inner)) g.FillEllipse(b, inner);
        TextRenderer.DrawText(g, Text, Font, Rectangle.Round(inner), MainForm.TextDark,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// Row of small captions with a value under each.
sealed class StatsBar : Control
{
    readonly Font captionFont = new("Segoe UI", 7f, FontStyle.Bold);
    readonly Font valueFont = new("Consolas", 10.5f, FontStyle.Bold);
    (string Caption, string Value)[] items = Array.Empty<(string, string)>();

    public StatsBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        TabStop = false;
    }

    public static string Time(double seconds)
    {
        int s = (int)seconds;
        return s >= 3600 ? $"{s / 3600}h {s / 60 % 60:00}m" : s >= 60 ? $"{s / 60}m" : $"{s}s";
    }

    public static (string, string)[] DayItems(DayRecord d) =>
        new[] { ("WORKED", Time(d.WorkedSeconds)), ("PAUSED", Time(d.PausedSeconds)), ("BREAK", Time(d.BreakSeconds)) };

    /// Returns false, without repainting, when nothing changed.
    public bool Set(params (string Caption, string Value)[] next)
    {
        if (items.SequenceEqual(next)) return false;
        items = next;
        AccessibleName = string.Join(", ", items.Select(i => $"{i.Caption} {i.Value}"));
        Invalidate();
        return true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        for (int i = 0; i < items.Length; i++)
        {
            int x = Width * i / items.Length, w = Width * (i + 1) / items.Length - x, split = Height * 2 / 5;
            const TextFormatFlags Flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics, items[i].Caption, captionFont, new Rectangle(x, 0, w, split), MainForm.Muted, Flags);
            TextRenderer.DrawText(e.Graphics, items[i].Value, valueFont, new Rectangle(x, split, w, Height - split), MainForm.TextDark, Flags);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { captionFont.Dispose(); valueFont.Dispose(); }
        base.Dispose(disposing);
    }
}

sealed class TransitionDialog : Form
{
    readonly Action onConfirm;

    public TransitionDialog(string title, string buttonText, Color accent, Action onConfirm, Func<double, int> D)
    {
        this.onConfirm = onConfirm;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.White;
        ClientSize = new Size(D(300), D(170));

        var lbl = new Label
        {
            Text = title, AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = MainForm.TextDark,
            Bounds = new Rectangle(D(16), D(20), D(268), D(36)),
        };
        var btn = new Button
        {
            Text = buttonText, FlatStyle = FlatStyle.Flat, BackColor = accent, ForeColor = MainForm.TextDark,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Cursor = Cursors.Hand, TabStop = false,
            Bounds = new Rectangle(D(30), D(70), D(240), D(44)),
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.Click += (_, _) => onConfirm();
        var hint = new Label
        {
            Text = "or press Space", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8f), ForeColor = Color.FromArgb(170, 170, 170),
            Bounds = new Rectangle(D(16), D(126), D(268), D(24)),
        };
        Controls.AddRange(new Control[] { lbl, btn, hint });
    }

    // Appear on top without stealing focus: a Space typed in another app must not confirm.
    protected override bool ShowWithoutActivation => true;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Space) { onConfirm(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var p = new Pen(Color.FromArgb(210, 210, 210));
        e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }
}

