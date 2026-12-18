using System.Drawing.Drawing2D;
using System.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "PomodoroDesktop_SingleInstance" + Store.InstanceSuffix, out bool first);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "PomodoroDesktop_Show" + Store.InstanceSuffix);
        if (!first) { showEvent.Set(); return; } // already running: bring it to front

        ApplicationConfiguration.Initialize();
        var form = new MainForm();
        new Thread(() =>
        {
            while (showEvent.WaitOne())
                try { form.BeginInvoke(new Action(form.ShowFromTray)); } catch { return; }
        }) { IsBackground = true }.Start();
        Application.Run(form);
    }
}

