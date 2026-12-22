using System.Drawing.Drawing2D;
using System.Media;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pomodoro;

sealed partial class MainForm
{
    // ---------- timer engine ----------

    const int PausedSaveMs = 15000; // paused time changes constantly: save it now and then, not every second

    void Tick()
    {
        var r = S.Advance(DateTime.UtcNow);
        if (r.HasFlag(Advanced.PhaseDone)) { alarm.Start(); ShowPending(); }
        if (r.HasFlag(Advanced.DayChanged)) RefreshPending();
        bool archived = ArchiveDays();
        if (r != Advanced.None || archived) Commit();
        else if (UpdateStats())
        {
            if (Environment.TickCount64 - lastSaveTick >= PausedSaveMs) Commit();
            else week?.RefreshView();
        }
    }

    /// Moves closed days to history.json. Until that works they stay in state.json and it retries every minute.
    bool ArchiveDays()
    {
        if (S.Unarchived.Count == 0 || Environment.TickCount64 < nextArchiveTick) return false;
        if (history.Archive(S.Unarchived))
        {
            S.Unarchived.Clear();
            archiveErrorShown = false;
            return true;
        }
        nextArchiveTick = Environment.TickCount64 + 60000;
        if (!archiveErrorShown) tray.ShowBalloonTip(4000, "Pomodoro", "Could not save the day to history. It is kept and will be retried.", ToolTipIcon.Error);
        archiveErrorShown = true;
        return false;
    }

    /// Gives a weekday its own list, or sends it back to the base list. Called from the Week window.
    void SetCustomDay(DayOfWeek day, bool custom)
    {
        Tick();
        if (custom) S.Customize(day); else S.BackToBase(day); // both drop SkipBreak unless the next leaf is still a sibling
        RefreshPending();
        Commit();
    }

    /// The open dialog may name a block from the list that was just replaced.
    void RefreshPending()
    {
        if (pendingDlg == null) return;
        HidePending();
        ShowPending();
    }

    /// The block chosen with Start keeps the next work phase until it is done; then the first pending one.
    int NextWorkSeconds()
    {
        if (S.FreeMode) { S.CurrentLeafId = null; return S.WorkPhaseSeconds = S.WorkDuration * 60; }
        var chosen = S.ActiveTasks().SelectMany(t => t.Leaves()).FirstOrDefault(l => l.Id == S.CurrentLeafId && !l.Done);
        var next = chosen ?? S.NextLeaf();
        S.CurrentLeafId = next?.Id;
        int mins = next != null ? Math.Max(1, (int)Math.Ceiling(next.RemainingSeconds / 60.0)) : S.WorkDuration;
        S.WorkPhaseSeconds = mins * 60;
        return mins * 60;
    }

    void ConfirmTransition()
    {
        Tick(); // account for the time up to this click
        if (!S.IsPendingTransition) return;
        alarm.Stop(); previewing = false;
        HidePending();
        S.IsPendingTransition = false;
        bool chain = S.Mode == "work" && S.SkipBreak; // subblock done: go straight to the next one
        S.SkipBreak = false;
        if (!chain) S.Mode = S.Mode == "work" ? "break" : "work";
        int secs = S.Mode == "work" ? NextWorkSeconds() : S.BreakDuration * 60;
        S.SecondsLeft = secs;
        S.DeadlineUtc = DateTime.UtcNow.AddSeconds(secs);
        S.IsRunning = true;
        Commit();
    }

    bool NeedsFreeLog => S.FreeMode && S.Mode == "work" && S.FreeSeconds > 0;

    /// Asks where the free time goes and logs it. Modal; reentrant calls are ignored.
    void AskFreeLog()
    {
        if (askingFreeLog || S.FreeSeconds <= 0) return;
        askingFreeLog = true;
        using (var dlg = new FreeLogDialog(S, S.FreeSeconds, D))
            if (dlg.ShowDialog(this) == DialogResult.OK) S.LogFree(dlg.Selected, dlg.NewName);
        askingFreeLog = false;
        Commit();
    }

    void ToggleFreeMode()
    {
        Tick();
        if (S.FreeSeconds > 0) AskFreeLog();
        S.FreeMode = !S.FreeMode;
        Reset();
    }

    void SkipToNext()
    {
        Tick();
        if (NeedsFreeLog) { S.IsRunning = false; S.DeadlineUtc = null; AskFreeLog(); }
        alarm.Stop(); previewing = false;
        HidePending();
        S.IsPendingTransition = false;
        S.SkipBreak = false;
        S.IsRunning = false;
        S.DeadlineUtc = null;
        S.Mode = S.Mode == "work" ? "break" : "work";
        S.SecondsLeft = S.Mode == "work" ? NextWorkSeconds() : S.BreakDuration * 60;
        Commit();
    }

    void StartPause()
    {
        if (S.IsPendingTransition) { ConfirmTransition(); return; }
        bool wasRunning = S.IsRunning;
        Tick();
        if (wasRunning)
        {
            if (!S.IsRunning) return; // phase finished during catch-up
            S.IsRunning = false;
            S.DeadlineUtc = null;
        }
        else
        {
            // fresh work phase: size the timer to the next block and mark it as the current one
            if (S.Mode == "work" && S.SecondsLeft == S.WorkPhaseSeconds)
                S.SecondsLeft = NextWorkSeconds();
            S.DeadlineUtc = DateTime.UtcNow.AddSeconds(S.SecondsLeft);
            S.IsRunning = true;
        }
        Commit();
    }

    /// Start button of a task row: works on that task now. On the task already in progress it pauses or resumes.
    void StartTask(TaskItem t)
    {
        Tick();
        // same rule as the row's running state: the task or one of its subs is the current block
        bool isActive = S.CurrentLeafId != null && (t.Id == S.CurrentLeafId || t.Subs.Any(s => s.Id == S.CurrentLeafId));
        bool midPhase = S.IsRunning || (S.SecondsLeft > 0 && S.SecondsLeft < S.WorkPhaseSeconds);
        if (isActive && S.Mode == "work" && !S.IsPendingTransition && midPhase)
        {
            StartPause();
            return;
        }
        var leaf = S.StartLeafOf(t);
        if (leaf == null) { SystemSounds.Beep.Play(); return; }
        if (S.FreeMode) // working on a task ends free mode
        {
            if (S.FreeSeconds > 0) { S.IsRunning = false; S.DeadlineUtc = null; AskFreeLog(); }
            S.FreeMode = false;
            leaf = S.StartLeafOf(t);
            if (leaf == null) { Commit(); return; }
        }
        alarm.Stop(); previewing = false;
        HidePending();
        S.IsPendingTransition = false;
        S.SkipBreak = false;
        S.Mode = "work";
        S.CurrentLeafId = leaf.Id;
        int secs = Math.Max(1, (int)Math.Ceiling(leaf.RemainingSeconds / 60.0)) * 60;
        S.WorkPhaseSeconds = S.SecondsLeft = secs;
        S.DeadlineUtc = DateTime.UtcNow.AddSeconds(secs);
        S.IsRunning = true;
        Commit();
    }

    /// Reset button of a task row: clears its progress. Time already worked today stays counted.
    void ResetTaskClicked(TaskItem t)
    {
        Tick();
        S.ResetTask(t);
        S.RecheckSkipBreak();
        RefreshPending();
        Commit();
    }

    void Reset()
    {
        Tick();
        alarm.Stop(); previewing = false;
        HidePending();
        S.IsRunning = false;
        S.IsPendingTransition = false;
        S.SkipBreak = false;
        S.CurrentLeafId = null;
        S.DeadlineUtc = null;
        S.Mode = "work";
        S.SecondsLeft = S.WorkPhaseSeconds = S.WorkDuration * 60;
        Commit();
    }

    // ---------- sessions ----------

    void PaintSessions(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        int count = S.Sessions.Count;
        if (count == 0)
        {
            TextRenderer.DrawText(g, "Complete a full work + break cycle to earn a session.", hintFont, sessPanel.ClientRectangle, Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak);
            return;
        }
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = D(24), step = D(30), shown = Math.Min(MaxSessionDots, count);
        using (var b = new SolidBrush(Red))
            for (int i = 0; i < shown; i++) g.FillEllipse(b, i * step, (sessPanel.Height - d) / 2, d, d);
        if (count > MaxSessionDots)
            TextRenderer.DrawText(g, $"+{count - MaxSessionDots} more", monoSmall, new Rectangle(shown * step, 0, D(100), sessPanel.Height), Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }

    void ClickSessions(object? sender, MouseEventArgs e)
    {
        int step = D(30), i = e.X / step;
        if (i < Math.Min(MaxSessionDots, S.Sessions.Count) && e.X - i * step <= D(24)) { S.Sessions.RemoveAt(i); Commit(); }
    }

}
