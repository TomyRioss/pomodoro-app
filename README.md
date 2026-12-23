# Pomodoro App

A focused, minimal Pomodoro timer for Windows, built with WinForms on .NET 9. Designed to keep you in flow — no accounts, no cloud sync.

[![License: MIT](https://img.shields.io/badge/License-MIT-red.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-9-512BD4)](https://dotnet.microsoft.com)
[![Windows](https://img.shields.io/badge/platform-Windows-0078D6)](#getting-started)
[![Contributions Welcome](https://img.shields.io/badge/contributions-welcome-brightgreen)](CONTRIBUTING.md)

---

## Vision

Most productivity tools add friction. Pomodoro App does the opposite — it gets out of your way. The timer is the hero. Everything else (tasks, sessions, quotes) sits below it.

The project is built on three principles:

- **Accuracy first** — time is measured with timestamps, not by counting ticks, so a running phase keeps its end time even if you close the app or reboot
- **Local by default** — no account, your data stays on your PC. The only network request is the motivational quote
- **Open and extensible** — MIT licensed, easy to fork and customize

---

## Features

- **Work / Break modes** — color change, circular progress ring and an alarm on phase completion
- **Customizable durations** — work and break minutes (defaults 25 / 5)
- **Alarm tones** — Sharp, Gentle, Bell, Pulse, with preview
- **Task list** — estimated minutes, subblocks, rename, drag to reorder, per-task start and reset
- **Task repetition** — choose on which days each task shows up (see below)
- **Free mode** (`Libre`) — the timer counts up; you then log the time on an existing block or a new task
- **Week view** — past days, today live and the plan for the days ahead
- **Day tracking** — worked, paused and break time; the day resets at 4:00 local time
- **Session counter** — completed work + break cycles
- **Motivational quotes** — from [zenquotes.io](https://zenquotes.io), cached for 6 hours
- **System tray** — closing the window keeps the app running; exit from the tray icon menu

---

## Task Repetition

Set per task in the Week window, under **Edit weekly plan**:

| Mode | The task shows up |
|------|-------------------|
| Every day | Daily (default) |
| Days of week | Only on the weekdays you select |
| Every N days | Every N days (2 to 365), counted from a starting date |

The "every N days" calendar is fixed: skipping a day does not move the following dates.

---

## Data

Everything is stored as JSON in `%APPDATA%\Pomodoro`:

| File | Content |
|------|---------|
| `state.json` | Tasks, timer and settings |
| `history.json` | Past days |

The previous save of each file is kept as `.bak`, and a damaged file is copied to `.bad`. Set the `POMODORO_DATA_DIR` environment variable to use another folder.

---

## Tech Stack

| Layer | Technology |
|-------|-----------|
| Platform | Windows |
| Framework | .NET 9 (WinForms) |
| Language | C# |
| Storage | JSON files (`System.Text.Json`) |

---

## Getting Started

### Prerequisites

- Windows
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)

### Run

```bash
git clone https://github.com/TomyRioss/pomodoro-app.git
cd pomodoro-app
dotnet run --project desktop/Pomodoro.csproj
```

### Build

```bash
dotnet build desktop/Pomodoro.csproj -c Release
```

### Publish

```bash
dotnet publish desktop/Pomodoro.csproj -c Release -o publish
```

Run `publish/Pomodoro.exe`. The PC needs the .NET 9 Desktop Runtime.

### SelfCheck

Checks the timer, day and history logic without UI, in a temporary data folder:

```bash
dotnet run --project desktop/SelfCheck
```

---

## Project Structure

```
desktop/
  Program.cs            # Entry point, single instance
  MainForm.cs           # Main window and tray icon
  MainForm.Engine.cs    # Timer actions (start, pause, skip, free mode)
  State.cs              # Tasks, repetition and saved state
  State.Engine.cs       # Time accounting and day rollover
  History.cs            # Past days
  Store.cs              # Data folder and crash-safe JSON writes
  TaskListView.cs       # Task list
  RepeatPopup.cs        # Task repetition picker
  WeekForm.cs           # Week window
  FreeLog.cs            # Free session logging dialog
  Controls.cs           # Progress ring, stats bar, transition dialog
  Alarm.cs              # Alarm tone synthesis
  SelfCheck/            # Logic checks
```

---

## Keyboard Shortcuts

| Key | Action |
|-----|--------|
| `Space` | Start / Pause timer |
| `Space` | Confirm phase transition |

---

## Contributing

Contributions are welcome. Please read [CONTRIBUTING.md](CONTRIBUTING.md) before submitting a PR.

- [Report a bug](https://github.com/TomyRioss/pomodoro-app/issues/new?template=bug_report.md)
- [Request a feature](https://github.com/TomyRioss/pomodoro-app/issues/new?template=feature_request.md)
- [Read the contribution guide](CONTRIBUTING.md)

---

## License

[MIT](LICENSE) — free to use, fork, and modify.

---

## Author

**TomyRioss** — [GitHub](https://github.com/TomyRioss)
