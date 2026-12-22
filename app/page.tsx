"use client";
import { useEffect, useState, useCallback, useRef } from "react";
import { useAlarm } from "@/hooks/useAlarm";
import { useTimer } from "@/hooks/useTimer";
import { useTasks } from "@/hooks/useTasks";
import { TimerDisplay } from "@/components/TimerDisplay";
import { TimerControls } from "@/components/TimerControls";
import { TimerConfig } from "@/components/TimerConfig";
import { TaskList } from "@/components/TaskList";
import { MotivationalQuote } from "@/components/MotivationalQuote";
import { SessionCounter } from "@/components/SessionCounter";
import { Separator } from "@/components/ui/separator";
import { FreeLogForm } from "@/components/FreeLogForm";

const RED_BG = "#C0392B";
const RED = "#E8A0A0";
const GREEN = "#A8D5A2";

export default function Home() {
  const [sessions, setSessions] = useState<number[]>([]);
  const pendingWorkRef = useRef(false);

  const onPhaseComplete = useCallback((phase: "work" | "break") => {
    if (phase === "work") {
      pendingWorkRef.current = true;
    } else if (phase === "break" && pendingWorkRef.current) {
      pendingWorkRef.current = false;
      setSessions((prev) => [...prev, Date.now()]);
    }
  }, []);

  const deleteSession = useCallback((id: number) => {
    setSessions((prev) => prev.filter((s) => s !== id));
  }, []);

  const resetSessions = useCallback(() => setSessions([]), []);

  const { tasks, addTask, toggleTask, removeTask, renameTask, reorderTasks, addWorkedSeconds, getNextTaskMinutes, logFreeWork } = useTasks();
  // Free mode: timer runs with configured duration, no task linked; time is logged at the end.
  const [freeMode, setFreeMode] = useState(false);
  const [freeSeconds, setFreeSeconds] = useState(0);
  const [askLog, setAskLog] = useState(false);
  const freeModeRef = useRef(false);
  freeModeRef.current = freeMode;
  const getNextWorkMinutes = useCallback(
    () => (freeModeRef.current ? null : getNextTaskMinutes()),
    [getNextTaskMinutes],
  );
  const { startAlarm, stopAlarm, previewTone, tone, setTone } = useAlarm();
  const {
    secondsLeft,
    mode,
    isRunning,
    isPendingTransition,
    workDuration,
    breakDuration,
    workPhaseSeconds,
    start,
    pause,
    reset,
    confirmTransition,
    skipToNext,
    setWorkDuration,
    setBreakDuration,
  } = useTimer({ startAlarm, stopAlarm, onPhaseComplete, getNextWorkMinutes });

  // Spend elapsed work seconds on pending tasks, top to bottom.
  const lastSecondsRef = useRef(secondsLeft);
  useEffect(() => {
    const elapsed = lastSecondsRef.current - secondsLeft;
    lastSecondsRef.current = secondsLeft;
    if (mode !== "work" || !isRunning || elapsed <= 0) return;
    if (freeMode) setFreeSeconds((s) => s + elapsed);
    else addWorkedSeconds(elapsed);
  }, [secondsLeft, mode, isRunning, addWorkedSeconds, freeMode]);

  const toggleFreeMode = useCallback(() => {
    setFreeMode((f) => !f);
    setFreeSeconds(0);
    reset();
  }, [reset]);

  const needsLog = freeMode && mode === "work" && freeSeconds > 0 && (isPendingTransition || askLog);

  const handleSkip = useCallback(() => {
    if (freeMode && mode === "work" && freeSeconds > 0) { pause(); setAskLog(true); }
    else skipToNext();
  }, [freeMode, mode, freeSeconds, pause, skipToNext]);

  const saveFreeLog = useCallback((taskId: string | null, name: string) => {
    logFreeWork(taskId, name, freeSeconds);
    setFreeSeconds(0);
    if (askLog) { setAskLog(false); skipToNext(); }
    else confirmTransition();
  }, [logFreeWork, freeSeconds, askLog, skipToNext, confirmTransition]);

  const totalSeconds = mode === "work" ? workPhaseSeconds : breakDuration * 60;
  const nextMode = mode === "work" ? "break" : "work";
  const nextAccent = nextMode === "break" ? GREEN : RED;
  const nextLabel = nextMode === "break" ? "Start Break" : "Start Work";

  useEffect(() => {
    const mins = Math.floor(secondsLeft / 60).toString().padStart(2, "0");
    const secs = (secondsLeft % 60).toString().padStart(2, "0");
    document.title = `${mins}:${secs} — Pomodoro`;
  }, [secondsLeft]);

  useEffect(() => {
    if (!isPendingTransition || needsLog) return;
    const handler = (e: KeyboardEvent) => {
      if (e.code === "Space") { e.preventDefault(); confirmTransition(); }
    };
    window.addEventListener("keydown", handler);
    return () => window.removeEventListener("keydown", handler);
  }, [isPendingTransition, confirmTransition, needsLog]);

  useEffect(() => {
    if (isPendingTransition || askLog) return;
    const handler = (e: KeyboardEvent) => {
      if (e.code === "Space" && (e.target as HTMLElement).tagName !== "INPUT") {
        e.preventDefault();
        isRunning ? pause() : start();
      }
    };
    window.addEventListener("keydown", handler);
    return () => window.removeEventListener("keydown", handler);
  }, [isPendingTransition, askLog, isRunning, start, pause]);

  return (
    <main
      className="min-h-screen transition-colors duration-700 px-4 py-10"
      style={{ background: mode === "work" ? `${RED_BG}55` : `${GREEN}55` }}
    >
      {needsLog && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 backdrop-blur-sm">
          <div className="flex flex-col items-center gap-4 px-6 py-8 rounded-2xl bg-white shadow-xl max-w-xs w-full mx-4">
            <span className="text-lg font-bold text-center text-[#1a1a1a]">Sesión libre terminada</span>
            <FreeLogForm tasks={tasks} seconds={freeSeconds} onSave={saveFreeLog} />
          </div>
        </div>
      )}

      {isPendingTransition && !needsLog && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 backdrop-blur-sm">
          <div className="flex flex-col items-center gap-5 px-10 py-8 rounded-2xl bg-white shadow-xl max-w-xs w-full mx-4">
            <span className="text-lg font-bold text-center text-[#1a1a1a]">
              {mode === "work" ? "Focus session complete!" : "Break time over!"}
            </span>
            <button
              onClick={confirmTransition}
              className="w-full py-3 rounded-xl font-semibold text-sm transition-all active:scale-95"
              style={{ background: nextAccent, color: "#1a1a1a", border: "none" }}
            >
              {nextLabel}
            </button>
            <span className="text-xs text-[#aaa]">
              or press <kbd className="bg-[#f0f0f0] px-1.5 py-0.5 rounded font-mono text-[10px]">Space</kbd>
            </span>
          </div>
        </div>
      )}

      <div className="max-w-md mx-auto flex flex-col gap-4">
        <div className="rounded-2xl bg-white/80 backdrop-blur-sm shadow-sm border border-white/60 px-6 py-4">
          <TimerDisplay secondsLeft={secondsLeft} totalSeconds={totalSeconds} mode={mode} />
          <TimerControls
            isRunning={isRunning}
            onStart={start}
            onPause={pause}
            onReset={reset}
            onSkip={handleSkip}
            mode={mode}
          />
          <div className="flex justify-center pb-2">
            <button
              onClick={toggleFreeMode}
              className={`px-4 py-1 rounded-full text-xs font-semibold border transition-all ${freeMode ? "bg-[#1a1a1a] text-white border-[#1a1a1a]" : "bg-transparent text-[#555] border-border"}`}
            >
              Libre {freeMode ? "· activo" : ""}
            </button>
          </div>
          <TimerConfig
            workDuration={workDuration}
            breakDuration={breakDuration}
            onSetWork={setWorkDuration}
            onSetBreak={setBreakDuration}
            tone={tone}
            onSetTone={setTone}
            onPreviewTone={startAlarm}
            onStopTone={stopAlarm}
          />
        </div>

        <div className="rounded-2xl bg-white/80 backdrop-blur-sm shadow-sm border border-white/60 px-6 py-5">
          <TaskList
            tasks={tasks}
            onAdd={addTask}
            onToggle={toggleTask}
            onRemove={removeTask}
            onRename={renameTask}
            onReorder={reorderTasks}
          />
        </div>

        <div className="rounded-2xl bg-white/80 backdrop-blur-sm shadow-sm border border-white/60 px-6 py-5">
          <SessionCounter
            sessions={sessions}
            onDelete={deleteSession}
            onReset={resetSessions}
          />
        </div>

        <Separator className="opacity-30" />
        <MotivationalQuote />
      </div>
    </main>
  );
}
