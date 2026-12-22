namespace Pomodoro;

/// Asks what a free session was spent on: an existing block (selector) or a new task (text).
sealed class FreeLogDialog : Form
{
    const string NewOption = "Nueva tarea…";
    readonly ComboBox cbo = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox txt = new() { PlaceholderText = "Nombre de la tarea" };
    readonly Button btn;
    readonly List<TaskItem> leaves;

    public TaskItem? Selected => cbo.SelectedIndex > 0 ? leaves[cbo.SelectedIndex - 1] : null;
    public string NewName => txt.Text.Trim();

    public FreeLogDialog(AppState s, int seconds, Func<double, int> D)
    {
        Text = "Sesión libre terminada";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ControlBox = false; // must be answered: the time is logged here
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        BackColor = Color.White;
        ClientSize = new Size(D(300), D(190));

        leaves = s.ActiveTasks().SelectMany(t => t.Leaves()).ToList();
        cbo.Items.Add(NewOption);
        foreach (var l in leaves)
        {
            var parent = s.ParentOf(l);
            cbo.Items.Add(parent != null ? $"{parent.Name} / {l.Name}" : l.Name);
        }
        cbo.SelectedIndex = 0;

        var lbl = new Label
        {
            Text = $"Tiempo libre: {StatsBar.Time(seconds)}. ¿Qué hiciste?", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = MainForm.TextDark,
            Bounds = new Rectangle(D(16), D(12), D(268), D(30)),
        };
        cbo.Bounds = new Rectangle(D(30), D(50), D(240), D(24));
        txt.Bounds = new Rectangle(D(30), D(84), D(240), D(24));
        btn = MainForm.MakeButton("Guardar y continuar", new Font("Segoe UI", 9.5f, FontStyle.Bold));
        btn.BackColor = MainForm.Red;
        btn.Bounds = new Rectangle(D(30), D(124), D(240), D(44));
        btn.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        AcceptButton = btn;

        cbo.SelectedIndexChanged += (_, _) => Sync();
        txt.TextChanged += (_, _) => Sync();
        Controls.AddRange(new Control[] { lbl, cbo, txt, btn });
        Sync();
    }

    void Sync()
    {
        txt.Visible = cbo.SelectedIndex == 0;
        btn.Enabled = cbo.SelectedIndex > 0 || NewName.Length > 0;
    }
}
