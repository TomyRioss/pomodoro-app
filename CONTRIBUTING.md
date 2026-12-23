# Contributing to Pomodoro App

Thanks for your interest in contributing. This document explains how to get started.

## Getting Started

### Prerequisites

- Windows
- .NET 9 SDK

### Local Setup

```bash
git clone https://github.com/TomyRioss/pomodoro-app.git
cd pomodoro-app
dotnet run --project desktop/Pomodoro.csproj
```

The app keeps its data in `%APPDATA%\Pomodoro`. To test without touching your real data, set `POMODORO_DATA_DIR` to an empty folder before running it (PowerShell):

```powershell
$env:POMODORO_DATA_DIR = "$env:TEMP\pomodoro-dev"
dotnet run --project desktop/Pomodoro.csproj
```

## How to Contribute

### Reporting Bugs

Open a [Bug Report issue](https://github.com/TomyRioss/pomodoro-app/issues/new?template=bug_report.md). Include steps to reproduce, expected vs actual behavior, and your environment.

### Suggesting Features

Open a [Feature Request issue](https://github.com/TomyRioss/pomodoro-app/issues/new?template=feature_request.md). Describe the problem it solves and your proposed solution.

### Submitting Pull Requests

1. Fork the repository
2. Create a branch: `git checkout -b feat/your-feature` or `fix/your-bug`
3. Make your changes following the guidelines below
4. Run `dotnet build desktop/Pomodoro.csproj` — must pass with zero errors
5. Run `dotnet run --project desktop/SelfCheck` — every check must pass
6. Push and open a PR against `main`

## Code Guidelines

| Rule | Detail |
|------|--------|
| **UI** | WinForms built in code (no designer files). UI text in English |
| **Styling** | Reuse the palette and helpers in `MainForm` (`Red`, `Green`, `Muted`, `TextDark`, `Blend`, `RoundRect`, `MakeButton`). Segoe UI for text |
| **Scaling** | Wrap pixel sizes in `D()` so the layout follows the screen DPI |
| **Files** | Max 500 lines per file. Modularize if needed (e.g. `partial class`) |
| **Dependencies** | .NET only, no extra NuGet packages |
| **Errors** | Handle expected failures. Tell the user when saving fails or history is damaged (tray balloon) and log details with `Debug.WriteLine` |
| **Data** | Save through `Store.Write`. Existing `state.json` and `history.json` files must keep loading |
| **C#** | Nullable reference types enabled. No new warnings |

## Project Structure

```
desktop/
  Pomodoro.csproj    # WinForms app, .NET 9
  Program.cs         # Entry point, single instance
  MainForm.cs        # Main window, layout, tray icon, palette
  MainForm.Engine.cs # Timer ticks, phase transitions, day archiving
  State.cs           # Tasks and app state (load/save)
  State.Engine.cs    # Time accounting and day logic (no UI)
  Store.cs           # Data folder and crash-safe JSON writes
  History.cs         # Past days record
  TaskListView.cs    # Task list control
  RepeatPopup.cs     # Popup to choose when a task repeats
  WeekForm.cs        # Week view
  FreeLog.cs         # Dialog to log free time
  Controls.cs        # Progress ring, stats bar, transition dialog
  Alarm.cs           # Alarm sounds
  SelfCheck/         # Console checks for the day logic
```

## Commit Format

Follow [Conventional Commits](https://www.conventionalcommits.org/):

```
feat(component): add X
fix(timer): resolve Y
chore: update deps
docs: update README
```

## Questions

Email **tomyrios2006@gmail.com**.
