# Cyber Launch

[![License: MIT](https://img.shields.io/badge/License-MIT-00E5FF.svg)](LICENSE)
[![Platform: Windows 11 x64](https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D4.svg)](#installation)
[![Runtime: Self-Contained .NET 8](https://img.shields.io/badge/.NET%208-Self--Contained-512BD4.svg)](#building-from-source)

**[Русская версия (README.ru.md)](README.ru.md)**

**Cyber Launch** is a lightweight, open-source radial pie-menu launcher for **Windows 11**, engineered for instant response, deep parametric customization, mixed-DPI multi-monitor accuracy, and **zero idle CPU/GPU overhead**.

Everything runs **100% locally** with human-readable JSON configuration under `%LOCALAPPDATA%\CyberLaunch\` — zero telemetry, zero background cloud services.

---

## Key Features

- **Zero Idle CPU & GPU**: Strictly event-driven Win32/WPF lifecycle — `< 0.2%` CPU and `0%` GPU when the overlay is hidden (no background render loops or active timers).
- **Safe `Win`-Key Interception & Multi-Hotkeys**: Single tap of `Win` opens the launcher while preserving all Windows system chords (`Win+D`, `Win+E`, `Win+R`, `Win+L`, `Win+Tab`, `Win+Shift+S`, etc.). You can also disable the `Win` hook completely and bind multiple custom global hotkeys or mouse side buttons at once.
- **Parametric Layouts & Shapes**:
  - Topologies: **Radial Wheel**, **Edge Arc**, and **Edge Bar** (anchored to any screen edge).
  - Item shapes: **Sector**, **Circle**, **Rounded Square**, **Hexagon**, and **Pill**.
  - 4–12 configurable slices per level with unlimited nested **submenus**, launching apps (`.exe`/`.lnk`/UWP), folders, URLs, system commands (Lock, Sleep, Task Manager, Windows Settings, Run, Restart Explorer), or keyboard shortcuts.
- **Mixed-DPI Multi-Monitor Support (PerMonitorV2)**: Works cleanly across monitors with different DPI scales (e.g., 150% + 125% + 100%) in **Cursor Monitor**, **Pinned Monitor**, or **All Monitors** mode.
- **Instant Zero-Animation Mode (`0 ms`)**: One toggle disables overlay open/close animations, Windows DWM transitions, submenu transitions, hover shifts, and Studio animations for immediate raw responsiveness.
- **Cyber Launch Studio**: Live interactive preview with drag-and-drop onto slices, one-click **Add from Windows Taskbar** (open & pinned apps), built-in & custom layout/theme presets, and instant auto-save.
- **Cross-PC Portable Profile Transfer**: Export and import profiles with automatic `%USERPROFILE%`/`%LOCALAPPDATA%` path remapping, embedded custom icons, and an automatic post-import validation report.
- **Extensible JSON Localization**: Ships with English (`en`) and Russian (`ru`) and supports adding any language via a plain JSON file without rebuilding.

---

## Installation

Both release packages are **self-contained for Windows 11 x64** — the `.NET 8 Windows Desktop` runtime is bundled inside, so no separate runtime download is required.

### Option 1: Native Windows Installer (`.msi`) — Recommended
1. Download `CyberLaunch-<version>-win-x64.msi` from the Releases page.
2. Double-click the `.msi` file and follow the wizard.
   - **Per-user installation**: installs to `%LOCALAPPDATA%\Programs\CyberLaunch` with **no UAC administrator prompt**.
   - Creates a **Start Menu** shortcut (`Cyber Launch`) and a standard entry in **Windows Settings → Apps → Installed apps**.
   - Supports clean in-place upgrades (automatically closes a running instance before upgrading or uninstalling) and removes the `CyberLaunch` auto-start registry entry on uninstall.

### Option 2: Portable Archive (`.zip`)
1. Download `CyberLaunch-<version>-win-x64-portable.zip`.
2. Extract it to any folder you prefer.
3. Run `CyberLaunch.App.exe`.

> Check `SHA256SUMS.txt` alongside the release downloads to verify file integrity with `Get-FileHash <file> -Algorithm SHA256`.

---

## Activation & Multi-Hotkeys

Configure triggers in **Studio → Triggers**:

- **Single `Win` key tap**: Opens/closes the wheel while letting every `Win+*` shortcut pass through untouched. Turning this toggle off completely unhooks the low-level keyboard hook (`WH_KEYBOARD_LL`).
- **Multiple Custom Global Hotkeys**: Record and activate as many global shortcuts simultaneously as you want (for example, `Alt+Q`, `Ctrl+Shift+A`, or `F12`). Conflict detection warns you if Windows or another application already owns a combination.
- **Mouse Side Button**: Optionally trigger the wheel with `XButton1` (Back) or `XButton2` (Forward).
- **Selection Modes**:
  - **Hover + Click**: Move to a slice and click to launch.
  - **Flick + Release**: Quick directional flick with mouse/key release.
  - **Hover Dwell**: Automatically trigger after a configurable dwell delay.
  - Center deadzone cancels without launching.

---

## Zero-Animation Mode (`0 ms`)

If you prefer instantaneous UI response with zero visual latency:

1. Open **Studio → Appearance**.
2. Enable **Disable all animations (instant 0 ms)**.

When enabled, Cyber Launch disables:
- Overlay open/close fade and scale animations
- Windows DWM window transition animations
- Submenu switch transitions
- Slice hover-shift motion
- Settings Studio UI transitions

---

## Cyber Launch Studio Overview

Right-click the system tray icon and choose **Settings Studio** (or click an empty `+ Add` slot):

| Tab | What You Can Configure |
| --- | --- |
| **Wheel** | Add/remove/reorder 4–12 slices, convert slices into nested submenus, drag-and-drop apps/folders directly onto the live preview, pick open or pinned apps via **+ From Taskbar...**, set custom arguments, working directory, and custom `.png`/`.ico` icons. |
| **Layout** | Switch between **Radial Wheel**, **Edge Arc**, and **Edge Bar**; pick item shapes (`Sector`, `Circle`, `Square`, `Hexagon`, `Pill`); adjust wheel radius, item size, gaps, corner radius, edge anchor, center deadzone, and save custom layout presets. |
| **Appearance** | Pick or save color themes, toggle **Disable all animations (instant 0 ms)**, choose label mode (`Icon + Text`, `Icons Only`, `On Hover`), tune neon glow, screen backdrop dimming, surface opacity, border thickness, and typography. |
| **Triggers** | Configure `Win` key interception, multiple custom global hotkeys, mouse side button, selection mode, multi-monitor mode (`CursorMonitor`, `PinnedMonitor`, `AllMonitors`), placement (`At cursor` / `Center of monitor`), and cursor warping. |
| **System** | Switch UI language (`Auto` or any installed JSON locale), toggle **Start with Windows**, export/import cross-PC portable profiles, open `%LOCALAPPDATA%\CyberLaunch\`, view log files, or reset to factory defaults. |

All changes apply immediately to the live preview and save atomically to `%LOCALAPPDATA%\CyberLaunch\config.json`.

---

## Cross-PC Portable Profile Transfer

Moving your entire wheel setup, themes, layouts, and custom icons to another Windows PC takes two clicks:

1. On your source PC, open **Studio → System** and click **Export Profile...** to save a `.json` profile bundle.
   - User-specific paths are normalized into portable environment tokens (`%USERPROFILE%`, `%LOCALAPPDATA%`, `%APPDATA%`, etc.).
   - Custom slice icons are embedded directly inside the bundle.
2. On your destination PC, open **Studio → System** and click **Import Profile...**.
   - Compatible settings, remapped user paths, and embedded icons are applied immediately.
   - A **Profile Import Report** summarizes how many slices are ready, how many paths were remapped, and highlights any missing applications, disconnected pinned monitors, or conflicting hotkeys so you can relink them in seconds.

---

## Adding Custom JSON Languages (`locales/`)

Cyber Launch discovers languages dynamically from JSON files — no compilation required:

1. Open **Studio → System → Open Locales Folder** (this opens `%LOCALAPPDATA%\CyberLaunch\locales\`), or inspect the bundled `locales\en.json` next to `CyberLaunch.App.exe`.
2. Copy `en.json` to `<language-code>.json` (for example, `de.json` or `ja.json`).
3. Update the `meta` block and translate the entries under `strings`:
   ```json
   {
     "meta": {
       "code": "de",
       "nativeName": "Deutsch",
       "englishName": "German",
       "version": "1.0.0"
     },
     "strings": {
       "common.ok": "OK",
       "common.cancel": "Abbrechen"
     }
   }
   ```
   Any keys omitted from a custom locale automatically fall back to English (`en.json`).
4. Click **Reload** in **Studio → System** and select your new language from the dropdown.

---

## Building from Source

### Prerequisites
- **Windows 11 x64**
- **.NET 8 SDK** (`8.0.301` or newer)
- Internet access on first build to restore NuGet packages (including `WixToolset.Sdk` for building the `.msi` installer)

### Build & Test (Windows PowerShell)
```powershell
dotnet build CyberLaunch.sln -c Release
dotnet test CyberLaunch.sln -c Release --no-build
```

### Build Release Artifacts (`.msi` + Portable `.zip` + `SHA256SUMS.txt`)
```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1 -Version 1.0.0
```
Optional flags:
- `-SkipTests` — skip running `dotnet test` during packaging
- `-OutputDir <path>` — override the output folder (default: `artifacts\release`)

### Idle CPU Verification Gate
```powershell
powershell -ExecutionPolicy Bypass -File scripts/verify-idle-cpu.ps1
```

---

## Project Architecture & Documentation

- `src/CyberLaunch.Core` — Pure domain models, layout geometry, hotkey parsing, localization, portable profile serialization (zero UI/Win32 dependencies).
- `src/CyberLaunch.Platform` — Win32 P/Invoke (`WH_KEYBOARD_LL`, global hotkeys, mouse hook, PerMonitorV2 monitor/DPI queries, icon extraction, taskbar discovery, auto-start).
- `src/CyberLaunch.App` — WPF radial overlay, backdrop dimmer, Cyber Launch Studio, tray controller, and JSON locales.
- `installer/CyberLaunch.Installer` — WiX Toolset v5 SDK-style per-user MSI installer.
- `tests/CyberLaunch.Tests` — Automated unit tests.

Additional project docs: [AGENTS.md](AGENTS.md), [docs/SPEC.md](docs/SPEC.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

---

## License

Released under the [MIT License](LICENSE). Copyright (c) 2026 Cyber Launch Contributors.
