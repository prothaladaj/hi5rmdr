# ⏱ hi5Rmdr

**Lightweight Windows system tray application for monitoring 5-hour service timeouts with visual alerts.**

![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
![Windows](https://img.shields.io/badge/platform-Windows-0078D6?logo=windows)
![License](https://img.shields.io/badge/license-MIT-green)
![Dependencies](https://img.shields.io/badge/dependencies-0-brightgreen)

---

## ✨ Features

- **🎯 Zero External Dependencies** — Pure .NET 8 WPF + WinForms interop
- **📌 Always-on-top Widget** — Compact 56px floating circle with clock/progress ring
- **🎨 6-Phase Color System** — Colors evolve as timeout approaches, fully customizable
- **🔔 Blink & Alert** — Widget blinks and shows alert text when time expires
- **📂 Hover-to-Expand** — Mouse over reveals timer list + inline add-timer form
- **🖥️ System Tray** — Tray icon with tooltip and context menu
- **⚙️ Settings Window** — Color pickers (system ColorDialog), timer management
- **💾 Auto-Persist** — JSON files, atomic writes, survives restarts
- **🔊 Sound Alerts** — System sounds on expiry

## 🕐 Phase System

Default 6-phase configuration for a 5-hour timer:

Phases are matched by remaining time: the phase with the smallest threshold that is still ≥ the remaining time wins.

| Phase | Activates when remaining ≤ | Foreground | Background | Effect |
|-------|----------------------------|------------|------------|--------|
| **Normal** | 5h | White | Light Gray | Steady |
| **Approaching** | 1h | White | Dark Gray | Steady |
| **Warning** | 30 min | Light Green | Dark Gray | Steady |
| **Urgent** | 15 min | Green | Dark Gray | Steady |
| **Critical** | 2 min | Green | Dark Gray | Blinking pulse |
| **Final** | 30 s | Green | White | Alternating blink |

All colors, thresholds, and blink modes are editable in Settings.

## 🖱️ Widget Behavior

| Action | Result |
|--------|--------|
| **Hover** | Panel slides out showing all timers + add form |
| **Leave** | Panel collapses back to circle |
| **Drag** | Move the widget anywhere on screen |
| **Double-click** | Opens Settings window |
| **Timer expires** | Widget expands, blinks, shows "czas usługi {name} minął" alert |
| **Click alert** | Acknowledges and dismisses |

## 🚀 Build & Run

```bash
# Prerequisites: .NET 8 SDK

# Dev
dotnet run --project src/hi5Rmdr

# Publish (small single-file EXE, framework-dependent)
dotnet publish src/hi5Rmdr -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true -p:PublishTrimmed=true

# Publish (standalone, no runtime needed)
dotnet publish src/hi5Rmdr -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:PublishTrimmed=true -p:PublishReadyToRun=true
```

## 🏗️ Architecture

**Zero NuGet packages** — everything built with .NET 8 built-in APIs:
- Tray icon: `System.Windows.Forms.NotifyIcon`
- Color picker: `System.Windows.Forms.ColorDialog`
- Persistence: `System.Text.Json`
- Sound: `System.Media.SystemSounds`
- Icon: Generated via GDI+ at runtime

### Patterns

| Pattern | Application |
|---------|-------------|
| MVVM | Hand-rolled `ViewModelBase` + `RelayCommand` (~50 LOC) |
| Observer | `INotifyPropertyChanged`, events for expiry detection |
| Command | `RelayCommand` with `CommandManager` integration |
| Repository | `IPersistenceService` → `JsonPersistenceService` |
| State | Phase-based color resolution from sorted thresholds |
| Composition Root | Manual DI in `App.xaml.cs` |

### Data Storage

```
%LOCALAPPDATA%\hi5rmdr\
├── timers.json     # Timer state
└── settings.json   # Phase colors & preferences
```

## 📄 License

[MIT](LICENSE)
