using System.Drawing.Drawing2D;
using System.Media;
using static Pomodoro.MainForm;

namespace Pomodoro;

/// What a TaskListView lets the user do with its list.
[Flags]
enum ListMode
{
    PlanView = 0, // a future day, read only: names and minutes
    Edit = 1,     // add, rename, reorder, delete
    Tick = 2,     // mark as done by hand
    Done = 4,     // show what is done
    Worked = 8,   // show worked / estimated instead of left / estimated
    Run = 16,     // start / pause and reset icons on each row (main window only)
    Live = Edit | Tick | Done,
    Tracker = Done | Worked,
}

/// Task list with its add row, inline rename and drag to reorder. Shared by the main window and the Week window.
sealed class TaskListView : Panel
{
    readonly Font iconFont = new("Segoe MDL2 Assets", 10f);
    readonly Font monoSmall = new("Consolas", 8.5f);
    readonly TextBox txtTask = new() { PlaceholderText = "Add a task..." };
    readonly NumericUpDown numTaskMin = new() { Minimum = 1, Maximum = 999, Value = 25, TextAlign = HorizontalAlignment.Center };
    readonly Button btnAdd;
    readonly ListBox lstTasks = new() { DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.None, IntegralHeight = false, SelectionMode = SelectionMode.None, AllowDrop = true };
    readonly Label lblNoTasks = new() { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Muted, Font = new Font("Segoe UI", 8f) };
    readonly TextBox txtRename = new() { Visible = false };
    readonly NumericUpDown numRename = new() { Minimum = 1, Maximum = 999, TextAlign = HorizontalAlignment.Center, Visible = false };

    List<TaskItem> list = new();
    ListMode mode = ListMode.Live;
    // Flat view of the list: each task followed by its subblocks. Parent is null for top-level rows.
    readonly List<(TaskItem Item, TaskItem? Parent)> rows = new();
    TaskItem? addParent; // when set, the top input adds a subblock to this task
    TaskItem? editItem, dragItem;
    int dragIndex = -1, editRow = -1;
    Point dragStart;

    /// The user edited the list.
    public event Action? Changed;
    /// The number of rows or the mode changed, so Height did too.
    public event Action? HeightChanged;
    /// The user clicked the start / pause or reset icon of a row.
    public event Action<TaskItem>? StartClicked, ResetClicked;
    /// True when the row's task (or one of its subs, for a parent) is the running leaf.
    public Func<TaskItem, bool>? IsRunningTask;

    bool Editable => mode.HasFlag(ListMode.Edit);
    bool CanTick => mode.HasFlag(ListMode.Tick);
    bool ShowsDone => mode.HasFlag(ListMode.Done);
    bool CanRun => mode.HasFlag(ListMode.Run);
    bool Running(TaskItem t) => CanRun && IsRunningTask?.Invoke(t) == true;

    /// Redraws the rows, e.g. when the running task changes.
    public void Redraw() => lstTasks.Invalidate();

    int D(double v) => (int)Math.Round(v * DeviceDpi / 96.0);

    public TaskListView()
    {
        btnAdd = MakeButton("", iconFont);
        btnAdd.BackColor = Red;
        lstTasks.ItemHeight = Math.Min(255, D(42));
        Controls.AddRange(new Control[] { txtRename, numRename, txtTask, numTaskMin, btnAdd, lstTasks, lblNoTasks });

        btnAdd.Click += (_, _) => AddTask();
        txtTask.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddTask(); }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; SetAddParent(null); }
        };
        WireList();
        WireRename();
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        lstTasks.BackColor = BackColor;
    }

    protected override void Dispose(bool disposing)
    {
        var noTasksFont = disposing ? lblNoTasks.Font : null; // created inline; a Label does not dispose its Font
        if (disposing) { iconFont.Dispose(); monoSmall.Dispose(); }
        base.Dispose(disposing);
        noTasksFont?.Dispose();
    }

    /// Shows a list and redraws it. Edits in progress are dropped if what they point at is no longer there.
    public void Bind(List<TaskItem> tasks, ListMode newMode, string emptyText)
    {
        int oldCount = rows.Count;
        bool modeChanged = mode != newMode;
        bool switched = list != tasks || modeChanged;
        list = tasks;
        mode = newMode;
        lblNoTasks.Text = emptyText;
        rows.Clear();
        foreach (var t in list)
        {
            rows.Add((t, null));
            foreach (var s in t.Subs) rows.Add((s, t));
        }
        if (editItem != null && (switched || editRow >= rows.Count || rows[editRow].Item != editItem)) EndRename();
        if (addParent != null && (switched || !list.Contains(addParent))) SetAddParent(null);
        if (lstTasks.Items.Count != rows.Count)
        {
            lstTasks.BeginUpdate();
            lstTasks.Items.Clear();
            foreach (var r in rows) lstTasks.Items.Add(r.Item.Id);
            lstTasks.EndUpdate();
        }
        lstTasks.Invalidate();
        if (rows.Count != oldCount || modeChanged) { Arrange(); HeightChanged?.Invoke(); }
    }

    public void ClearInput()
    {
        SetAddParent(null);
        txtTask.Clear();
        numTaskMin.Value = 25;
    }

    /// Places the children for the current width and sets Height to fit every row.
    public void Arrange()
    {
        int W = Width, ly = 0;
        txtTask.Visible = numTaskMin.Visible = btnAdd.Visible = Editable;
        if (Editable)
        {
            int fh = txtTask.Height;
            btnAdd.Bounds = new Rectangle(W - D(40), 0, D(40), fh);
            numTaskMin.Bounds = new Rectangle(btnAdd.Left - D(8) - D(60), 0, D(60), fh);
            txtTask.Bounds = new Rectangle(0, 0, numTaskMin.Left - D(8), fh);
            ly = fh + D(10);
        }
        bool any = rows.Count > 0;
        lstTasks.Bounds = new Rectangle(0, ly, W, Math.Max(1, rows.Count * lstTasks.ItemHeight));
        lstTasks.Visible = any;
        lblNoTasks.Bounds = new Rectangle(0, ly, W, D(40));
        lblNoTasks.Visible = !any;
        Height = any ? lstTasks.Bottom : lblNoTasks.Bottom;
    }

    void SetAddParent(TaskItem? t)
    {
        addParent = t;
        txtTask.PlaceholderText = t == null ? "Add a task..." : $"Add subblock to {t.Name}...";
        lstTasks.Invalidate();
        if (t != null) txtTask.Focus();
    }

    void AddTask()
    {
        var name = txtTask.Text.Trim();
        if (name.Length == 0) return;
        var item = new TaskItem { Name = name, EstimatedMinutes = (int)numTaskMin.Value };
        if (addParent != null && list.Contains(addParent))
        {
            addParent.Subs.Add(item);
            addParent.Recalc();
        }
        else list.Add(item);
        ClearInput();
        Changed?.Invoke();
    }

    static void ToggleDone(TaskItem t, TaskItem? parent)
    {
        bool v = !t.Done;
        t.Done = v;
        foreach (var s in t.Subs) s.Done = v;
        t.Recalc();
        parent?.Recalc();
    }

    const int SubIndent = 22;
    Rectangle RowRect(Rectangle b, bool sub)
    {
        var r = new Rectangle(b.X, b.Y + D(2), b.Width - 1, b.Height - D(5));
        return sub ? new Rectangle(r.X + D(SubIndent), r.Y, r.Width - D(SubIndent), r.Height) : r;
    }
    Rectangle ItemRect(int i) => RowRect(lstTasks.GetItemRectangle(i), IsSub(i));
    bool IsSub(int i) => rows[i].Parent != null;

    // What the mode does not allow gets no width, so it is neither drawn nor clickable.
    (Rectangle grip, Rectangle check, Rectangle name, Rectangle mins, Rectangle edit, Rectangle del, Rectangle add, Rectangle start, Rectangle reset) Zones(Rectangle r, bool sub)
    {
        int y = r.Y, h = r.Height;
        bool ed = Editable;
        var grip = sub || !ed ? new Rectangle(r.X, y, 0, h) : new Rectangle(r.X + D(6), y, D(16), h);
        var check = new Rectangle(grip.Right + D(sub || !ed ? 8 : 4), y, ShowsDone ? D(22) : 0, h);
        var del = ed ? new Rectangle(r.Right - D(28), y, D(22), h) : new Rectangle(r.Right - D(6), y, 0, h);
        var edit = ed ? new Rectangle(del.X - D(24), y, D(22), h) : del;
        var add = sub || !ed ? new Rectangle(edit.X, y, 0, h) : new Rectangle(edit.X - D(24), y, D(22), h);
        bool run = CanRun;
        var reset = run ? new Rectangle(add.X - D(24), y, D(22), h) : new Rectangle(add.X, y, 0, h);
        var start = run ? new Rectangle(reset.X - D(24), y, D(22), h) : reset;
        var mins = new Rectangle(start.X - D(66), y, D(62), h);
        var name = new Rectangle(check.Right + D(6), y, mins.X - check.Right - D(10), h);
        return (grip, check, name, mins, edit, del, add, start, reset);
    }

    int RowAt(Point p)
    {
        int i = lstTasks.IndexFromPoint(p);
        return i >= 0 && i < rows.Count ? i : -1;
    }

    void WireList()
    {
        lstTasks.DrawItem += DrawTask;
        lstTasks.MouseDown += (_, e) =>
        {
            int i = RowAt(e.Location);
            dragIndex = i >= 0 && e.Button == MouseButtons.Left && Zones(ItemRect(i), IsSub(i)).grip.Contains(e.Location) ? i : -1;
            dragStart = e.Location;
        };
        lstTasks.MouseMove += (_, e) =>
        {
            int i = RowAt(e.Location);
            var cursor = Cursors.Default;
            if (i >= 0)
            {
                var z = Zones(ItemRect(i), IsSub(i));
                if (z.grip.Contains(e.Location)) cursor = Cursors.SizeAll;
                else if ((CanTick && z.check.Contains(e.Location)) || z.add.Contains(e.Location) || z.start.Contains(e.Location) || z.reset.Contains(e.Location) || z.edit.Contains(e.Location) || z.del.Contains(e.Location)) cursor = Cursors.Hand;
            }
            lstTasks.Cursor = cursor;
            if (dragIndex >= 0 && dragIndex < rows.Count && e.Button == MouseButtons.Left && Math.Abs(e.Y - dragStart.Y) > D(4))
            {
                int from = dragIndex;
                dragIndex = -1;
                dragItem = rows[from].Item;
                lstTasks.DoDragDrop(from, DragDropEffects.Move);
                dragItem = null;
            }
        };
        lstTasks.MouseUp += (_, _) => dragIndex = -1;
        lstTasks.MouseClick += (_, e) =>
        {
            int i = RowAt(e.Location);
            if (i < 0 || e.Button != MouseButtons.Left) return;
            var (item, parent) = rows[i];
            var z = Zones(ItemRect(i), parent != null);
            if (z.check.Contains(e.Location)) { if (CanTick) { ToggleDone(item, parent); Changed?.Invoke(); } }
            else if (z.start.Contains(e.Location)) StartClicked?.Invoke(item);
            else if (z.reset.Contains(e.Location)) ResetClicked?.Invoke(item);
            else if (z.add.Contains(e.Location)) SetAddParent(addParent == item ? null : item);
            else if (z.edit.Contains(e.Location)) BeginRename(i);
            else if (z.del.Contains(e.Location))
            {
                EndRename();
                if (parent == null) { if (addParent == item) SetAddParent(null); list.Remove(item); }
                else { parent.Subs.Remove(item); parent.Recalc(); }
                Changed?.Invoke();
            }
        };
        // dragItem is only set by this list, so rows cannot be dropped on another window's list
        lstTasks.DragOver += (_, e) => e.Effect = dragItem != null ? DragDropEffects.Move : DragDropEffects.None;
        lstTasks.DragDrop += (_, e) =>
        {
            if (dragItem == null || rows.Count == 0) return;
            int from = list.IndexOf(dragItem);
            int row = RowAt(lstTasks.PointToClient(new Point(e.X, e.Y)));
            var target = rows[row < 0 ? rows.Count - 1 : row];
            int to = list.IndexOf(target.Parent ?? target.Item);
            if (from < 0 || to == from) return;
            EndRename();
            var t = list[from];
            list.RemoveAt(from);
            list.Insert(to, t);
            Changed?.Invoke();
        };
        lstTasks.MouseWheel += (_, e) =>
        {
            for (Control? c = Parent; c != null; c = c.Parent)
                if (c is ScrollableControl { AutoScroll: true } s) { s.AutoScrollPosition = new Point(0, -s.AutoScrollPosition.Y - e.Delta); return; }
        };
    }

    void WireRename()
    {
        KeyEventHandler onKey = (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                var name = txtRename.Text.Trim();
                if (name.Length == 0) { SystemSounds.Beep.Play(); return; } // task name cannot be empty
                var item = editItem;
                int mins = (int)numRename.Value;
                EndRename();
                int i = rows.FindIndex(r => r.Item == item);
                if (item == null || i < 0) return;
                item.Name = name;
                if (item.Subs.Count == 0) item.EstimatedMinutes = mins; // blocks with subblocks sum their subs
                rows[i].Parent?.Recalc();
                Changed?.Invoke();
            }
            else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndRename(); }
        };
        txtRename.KeyDown += onKey;
        numRename.KeyDown += onKey;
        // end editing only when focus leaves both fields
        EventHandler onLeave = (_, _) =>
        {
            if (IsHandleCreated && !Disposing) BeginInvoke(() => { if (!txtRename.Focused && !numRename.ContainsFocus) EndRename(); });
        };
        txtRename.Leave += onLeave;
        numRename.Leave += onLeave;
    }

    void BeginRename(int i)
    {
        var r = ItemRect(i);
        var z = Zones(r, IsSub(i));
        var item = editItem = rows[i].Item;
        editRow = i;
        bool editMins = item.Subs.Count == 0;
        int top = lstTasks.Top + r.Y + (r.Height - txtRename.Height) / 2;
        txtRename.Text = item.Name;
        txtRename.Bounds = new Rectangle(lstTasks.Left + z.name.X, top, z.name.Width + (editMins ? 0 : z.mins.Width), txtRename.Height);
        txtRename.Visible = true;
        txtRename.BringToFront();
        numRename.Visible = editMins;
        if (editMins)
        {
            numRename.Value = Math.Clamp(item.EstimatedMinutes, 1, 999);
            numRename.Bounds = new Rectangle(lstTasks.Left + z.mins.X, top, z.mins.Width, txtRename.Height);
            numRename.BringToFront();
        }
        txtRename.Focus();
        txtRename.SelectAll();
    }

    void EndRename()
    {
        editItem = null;
        numRename.Visible = false;
        if (txtRename.Visible) { txtRename.Visible = false; lstTasks.Focus(); }
    }

    void DrawTask(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using (var bg = new SolidBrush(lstTasks.BackColor)) g.FillRectangle(bg, e.Bounds);
        if (e.Index < 0 || e.Index >= rows.Count) return;
        var (t, parent) = rows[e.Index];
        bool sub = parent != null, done = ShowsDone && t.Done, running = Running(t);
        var RunRed = ColorTranslator.FromHtml("#C0392B");
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = RowRect(e.Bounds, sub);
        var z = Zones(r, sub);

        using (var path = RoundRect(r, D(8)))
        using (var fill = new SolidBrush(done ? Blend(Color.White, Green, 0.2) : Color.FromArgb(252, 252, 252)))
        using (var pen = new Pen(running ? RunRed : t == addParent ? Red : done ? Blend(Color.White, Green, 0.53) : Color.FromArgb(228, 228, 228), running ? Math.Max(1.5f, D(1.5)) : 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }

        if (z.grip.Width > 0)
            using (var dot = new SolidBrush(Muted))
            {
                int ds = Math.Max(2, D(2)), cx = z.grip.X + z.grip.Width / 2, cy = z.grip.Y + z.grip.Height / 2;
                for (int col = 0; col < 2; col++)
                    for (int row = -1; row <= 1; row++)
                        g.FillEllipse(dot, cx - D(3) + col * D(5), cy + row * D(5) - ds / 2, ds, ds);
            }

        int cd = D(15);
        var c = new Rectangle(z.check.X + (z.check.Width - cd) / 2, z.check.Y + (z.check.Height - cd) / 2, cd, cd);
        if (done)
        {
            using var b = new SolidBrush(ColorTranslator.FromHtml("#4a8a45"));
            g.FillEllipse(b, c);
            using var p = new Pen(Color.White, Math.Max(1.5f, D(1.6)));
            g.DrawLines(p, new[] { new Point(c.X + cd * 3 / 12, c.Y + cd * 6 / 12), new Point(c.X + cd * 5 / 12, c.Y + cd * 8 / 12), new Point(c.X + cd * 9 / 12, c.Y + cd * 4 / 12) });
        }
        else if (ShowsDone)
        {
            using var p = new Pen(Color.FromArgb(170, 170, 170), Math.Max(1.5f, D(1.5)));
            g.DrawEllipse(p, c);
        }

        using (var nameFont = new Font(Font, done ? FontStyle.Strikeout : FontStyle.Regular))
            TextRenderer.DrawText(g, t.Name, nameFont, z.name, done ? ColorTranslator.FromHtml("#6b7280") : TextDark,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        string mins = mode.HasFlag(ListMode.Worked) ? $"{t.RealWorkedSeconds / 60}/{t.EstimatedMinutes}m"
            : ShowsDone && t.WorkedSeconds > 0 && !t.Done ? $"{(int)Math.Ceiling(t.RemainingSeconds / 60.0)}/{t.EstimatedMinutes}m"
            : $"{t.EstimatedMinutes}m";
        TextRenderer.DrawText(g, mins, monoSmall, z.mins, Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
        const TextFormatFlags Centered = TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
        if (CanRun)
        {
            TextRenderer.DrawText(g, running ? "\uE769" : "\uE768", iconFont, z.start, running ? RunRed : Muted, Centered);
            TextRenderer.DrawText(g, "\uE72C", iconFont, z.reset, Muted, Centered);
        }
        if (!Editable) return;
        if (!sub) TextRenderer.DrawText(g, "", iconFont, z.add, t == addParent ? TextDark : Muted, Centered);
        TextRenderer.DrawText(g, "", iconFont, z.edit, Muted, Centered);
        TextRenderer.DrawText(g, "", iconFont, z.del, Muted, Centered);
    }
}
