<p align="center">
  <img src="assets/branding/cyberlaunch-logo.svg" width="128" height="128" alt="Cyber Launch Logo">
</p>

<h1 align="center">Cyber Launch</h1>

<p align="center">
  <a href="https://github.com/msbluesnow/CyberLaunch/releases/latest">
    <img src="https://img.shields.io/github/v/release/msbluesnow/CyberLaunch?color=00E5FF&label=Release" alt="Latest Release">
  </a>
  <a href="https://github.com/msbluesnow/CyberLaunch/releases">
    <img src="https://img.shields.io/github/downloads/msbluesnow/CyberLaunch/total?color=0078D4&label=Downloads" alt="Total Downloads">
  </a>
  <a href="https://github.com/msbluesnow/CyberLaunch/actions/workflows/ci.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/msbluesnow/CyberLaunch/ci.yml?label=CI" alt="CI Status">
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-00E5FF.svg" alt="License: MIT">
  </a>
  <a href="#installation">
    <img src="https://img.shields.io/badge/Platform-Windows%2011%20x64-0078D4.svg" alt="Platform: Windows 11 x64">
  </a>
  <a href="#building-from-source">
    <img src="https://img.shields.io/badge/.NET%208-Self--Contained-512BD4.svg" alt="Runtime: Self-Contained .NET 8">
  </a>
</p>

<p align="center">
  Also available in <a href="README.ru.md">Russian (README.ru.md)</a>.
</p>

**Cyber Launch** is a lightweight, open-source radial pie-menu launcher and hybrid quick-search palette for **Windows 11**, engineered for instant response, adaptive geometric layouts, mixed-DPI multi-monitor accuracy, and **zero idle CPU/GPU overhead**.

Everything runs **100% locally** with human-readable JSON configuration under `%LOCALAPPDATA%\CyberLaunch\` — zero telemetry, zero background cloud services.

---

## Visual Showcase

<table>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshots/overlay-circular-6.png" alt="Circular Wheel (6 slices)" width="100%"><br>
      <sub><b>Circular Wheel</b> — classic radial pie menu with per-slice accents</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshots/overlay-poly-6.png" alt="Adaptive N-Gon Hexagonal Honeycomb" width="100%"><br>
      <sub><b>Adaptive N-Gon (6 slices)</b> — Hexagonal Honeycomb with hex hub</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshots/overlay-poly-8.png" alt="Adaptive N-Gon 3x3 Square Grid" width="100%"><br>
      <sub><b>Adaptive N-Gon (8 slices)</b> — 3×3 Square Grid in Neon Violet</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshots/search-apps.png" alt="Zero-Idle Hybrid Quick Search" width="100%"><br>
      <sub><b>Hybrid Quick Search</b> — instant apps, wheel, system &amp; Everything IPC</sub>
    </td>
  </tr>
  <tr>
    <td align="center" width="50%">
      <img src="assets/screenshots/studio-wheel.png" alt="Cyber Launch Studio — Wheel" width="100%"><br>
      <sub><b>Cyber Launch Studio (Wheel)</b> — live preview, drag &amp; drop, taskbar import</sub>
    </td>
    <td align="center" width="50%">
      <img src="assets/screenshots/studio-layout.png" alt="Cyber Launch Studio — Layout" width="100%"><br>
      <sub><b>Cyber Launch Studio (Layout)</b> — 2-mode adaptive geometry &amp; spacing</sub>
    </td>
  </tr>
</table>

---

## Key Features

- **Zero Idle CPU & GPU**: Strictly event-driven Win32/WPF lifecycle — `< 0.2%` CPU and `0%` GPU when the overlay is hidden (no background render loops or active timers).
- **2-Mode Adaptive Geometry Engine**: Switch between the classic **Circular Wheel** (`CircularWheel`) and **Adaptive N-Gon** (`AdaptivePolygon`, 3–12 slices) that automatically tessellates into triangles, square grids, hexagonal honeycombs, cyber rectangles, and regular polygons — morphing dynamically per submenu with a matching polygonal center hub and adjustable corner rounding (`0` sharp to soft).
- **Zero-Idle Hybrid Quick Search**: Click the center **Main** hub (or use dedicated search hotkeys) to open unified search across installed apps, wheel slices, and system commands (`0 ms`) plus files/folders via local **Everything IPC** (`< 5 ms`, `0 MiB` extra RAM, no UAC) or **Windows Search `SystemIndex`**, complete with `All | Apps | Files` filter tabs (`Tab`), universal auto-correction across all installed Windows keyboard layouts, and local history of the last 5 launches.
- **Safe `Win`-Key Interception & Multi-Hotkeys**: Single tap of `Win` opens the launcher while preserving all Windows system chords (`Win+D`, `Win+E`, `Win+R`, `Win+L`, `Win+Tab`, `Win+Shift+S`, etc.). You can also disable the `Win` hook completely and bind multiple custom global hotkeys or mouse side buttons at once.
- **Per-Slice Customization & Power Actions**: Assign individual slice accent colors, choose from **12 built-in crisp vector icons** (or custom `.png`/`.ico` icons), reorder slices with live **Drag & Drop**, run any slice elevated via **`Shift+Click`**, and jump straight into Studio editing via **`Ctrl+Click`**.
- **Mixed-DPI Multi-Monitor Support (PerMonitorV2)**: Works cleanly across monitors with different DPI scales (e.g., 150% + 125% + 100%) in **Cursor Monitor**, **Pinned Monitor**, or **All Monitors** mode.
- **Instant Zero-Animation Mode (`0 ms`)**: One toggle disables overlay open/close animations, Windows DWM transitions, submenu transitions, hover shifts, and Studio animations for immediate raw responsiveness.
- **Cyber Launch Studio**: Live interactive preview with drag-and-drop onto slices, live drag-to-reorder slices, one-click **Add from Windows Taskbar** (open & pinned apps), built-in & custom layout/theme presets, and instant auto-save.
- **Cross-PC Portable Profile Transfer**: Export and import profiles with automatic `%USERPROFILE%`/`%LOCALAPPDATA%` path remapping, embedded custom icons, and an automatic post-import validation report.
- **Extensible JSON Localization**: Ships with English (`en`) and Russian (`ru`) and supports adding any language via a plain JSON file without rebuilding.

---

## 2-Mode Adaptive Geometry Engine

Configure wheel geometry in **Studio → Layout**:

1. **Circular Wheel (`CircularWheel`)** — Classic circular pie wheel divided evenly into 3–12 radial sectors with configurable angular gap, corner rounding, wheel radius, center deadzone, and rotation (`-180°` to `180°`).
2. **Adaptive N-Gon (`AdaptivePolygon`, 3–12 slices)** — Automatically chooses an optimal geometric tessellation for the active slice count, paired with a **matching polygonal center hub**:

| Slice Count | Automatic Tessellation | Tile Geometry |
| :---: | --- | --- |
| **3** | Equilateral Triangle | 3 interlocking triangle shields |
| **4** | `2×2` Square | 4 quadrant tiles |
| **5** | Regular Pentagon | 5 pentagon shields |
| **6** | Hexagonal Honeycomb | 6 regular hexagons around a hex hub |
| **8** | `3×3` Square Grid | 8 square tiles around a square center hub |
| **10** | `4×3` Cyber Rectangle | 10 square tiles around a center hub |
| **12** | `4×4` Square Frame | 12 square perimeter tiles |
| **7, 9, 11** | Regular N-Gon | 7, 9, or 11 regular polygon trapezoid tiles |

### Adaptive Geometry & Slice Highlights
- **Per-Submenu Dynamic Morphing**: Every submenu level automatically morphs to match its own slice count (for example, a 6-slice Hexagonal Honeycomb root menu opening a 4-slice `2×2` Square submenu or an 8-slice `3×3` Square Grid submenu).
- **Adjustable Corner Rounding (`0`–`24 DIP`)**: Keep `0` for razor-sharp cyber edges or dial up smooth rounded corners across both `CircularWheel` and `AdaptivePolygon`.
- **Per-Slice Accents & 12 Built-In Vector Icons**: Override the theme accent color per slice (`AccentOverride`) and pick from 12 curated vector icons (`Folder`, `Code`, `Games`, `Browsers`, `Media`, `System`, `Tools`, `Work`, `Chat`, `Terminal`, `Security`, `Favorites`) alongside automatic app icons or custom `.png`/`.ico` files.
- **Direct Wheel Power Actions**:
  - **`Shift+Click`**: Launch the slice target **as Administrator** (elevated).
  - **`Ctrl+Click`**: Open **Cyber Launch Studio** focused directly on that slice for instant editing.
  - **Live Drag & Drop**: Drag slices directly on the Studio preview canvas to reorder them, or drop `.exe`/`.lnk`/folders from Explorer onto any slice.
  - **Optional `1–9` Shortcut Badges**: Toggle numeric badges on slices in **Studio → Appearance** (number keys `1–9` stay active even when badges are hidden).

---

## Zero-Idle Hybrid Quick Search

Cyber Launch v1.2.0 upgrades the zero-idle-CPU command and file search palette configured in **Studio → Triggers**:

- **Click Center `Main` Hub to Search**: At root level, clicking the center **Main** hub (with a subtle `Search` hover cue) immediately opens Quick Search — no extra tiny hub button clutter. You can still configure optional Search global hotkeys or open from tray → **Quick Search...**.
- **Unified Search + Filter Tabs (`All` | `Apps` | `Files`)**:
  - Typing searches **both** **installed apps / wheel slices / system commands (`0 ms`)** and **files & folders (`>= 2` characters)** together, with apps ranked on top and files right below.
  - Switch filter tabs at any time by clicking **`All` | `Apps` | `Files`**, pressing **`Tab`**, or typing `/` (default file prefix) to force file search.
  - **Primary Provider — Everything IPC (`WM_COPYDATA`)**: Queries a running local [Everything](https://www.voidtools.com/) instance directly in **`< 5 ms`** with **`0 MiB` extra RAM** and **no UAC prompt**.
  - **Optional Fallback — Windows Search `SystemIndex`**: When Everything is not running, Cyber Launch falls back to the built-in Windows Search index.
- **Universal Keyboard-Layout Auto-Correction**: Mistyped queries (e.g., typing Russian characters on English layout or vice versa) are dynamically remapped across **all keyboard layouts installed in Windows** (`GetKeyboardLayoutList` / `ToUnicodeEx`) for both apps and file search.
- **Recent Search History**: When opening Search with an empty query, see up to **5 recently launched items** stored locally in `%LOCALAPPDATA%\CyberLaunch\search-history.json`, complete with a one-click **Clear** button and a toggle in **Studio → Triggers**.
- **Keyboard Shortcuts & Pinning**:
  - `Enter` — Open selected item
  - `Tab` — Cycle filter (`All → Apps → Files`)
  - `Shift+Enter` — Run selected item **as Administrator**
  - `Ctrl+Enter` — Open containing folder in File Explorer
  - `+` button — **Pin directly to your Cyber Launch wheel**
  - `Esc` — First clears non-empty query; second press closes Quick Search

---

## Installation

Both release packages are **self-contained for Windows 11 x64** — the `.NET 8 Windows Desktop` runtime is bundled inside, so no separate runtime download is required.

### Option 1: Native Windows Installer (`.msi`) — Recommended
1. Download `CyberLaunch-1.2.2-win-x64.msi` from the **[Latest GitHub Release](https://github.com/msbluesnow/CyberLaunch/releases/latest)**.
2. Double-click the `.msi` file and follow the wizard.
   - **Per-user installation**: installs to `%LOCALAPPDATA%\Programs\CyberLaunch` with **no UAC administrator prompt**.
   - Creates a **Start Menu** shortcut (`Cyber Launch`) and a standard entry in **Windows Settings → Apps → Installed apps**.
   - **Seamless in-place upgrades**: installing `CyberLaunch-1.2.2-win-x64.msi` over an existing `v1.0.0`/`v1.1.0`/`v1.2.0`/`v1.2.1` installation automatically closes the running instance, upgrades binaries in place, and **preserves all user settings** in `%LOCALAPPDATA%\CyberLaunch\` (and removes the `CyberLaunch` auto-start registry entry on full uninstall).

### Option 2: Portable Archive (`.zip`)
1. Download `CyberLaunch-1.2.2-win-x64-portable.zip` from **[Releases](https://github.com/msbluesnow/CyberLaunch/releases/latest)**.
2. Extract it to any folder you prefer.
3. Run `CyberLaunch.App.exe`.

> Check `SHA256SUMS.txt` alongside the release downloads to verify file integrity with `Get-FileHash <file> -Algorithm SHA256`.

---

## Activation & Multi-Hotkeys

Configure triggers in **Studio → Triggers**:

- **Single `Win` key tap**: Opens/closes the wheel while letting every `Win+*` shortcut pass through untouched. Turning this toggle off completely unhooks the low-level keyboard hook (`WH_KEYBOARD_LL`).
- **Multiple Custom Global Hotkeys**: Record and activate as many global shortcuts simultaneously as you want (for example, `Alt+Q`, `Ctrl+Shift+A`, or `F12`). Conflict detection warns you if Windows or another application already owns a combination.
- **Dedicated Search Global Hotkeys**: Bind separate shortcuts to jump straight into Quick Search.
- **Mouse Side Button**: Optionally trigger the wheel with `XButton1` (Back) or `XButton2` (Forward).
- **Selection Modes**:
  - **Hover + Click**: Move to a slice and click to launch (`Shift+Click` for Admin, `Ctrl+Click` to edit in Studio).
  - **Flick + Release**: Quick directional flick with mouse/key release.
  - **Hover Dwell**: Automatically trigger after a configurable dwell delay.
  - Center deadzone cancels without launching (clicking the magnifying glass opens Quick Search).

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

Right-click the system tray icon and choose **Settings Studio** (or `Ctrl+Click` any slice on the live wheel, or click an empty `+ Add` slot):

| Tab | What You Can Configure |
| --- | --- |
| **Wheel** | Add/remove/reorder **3–12 slices**, drag slices to reorder or drop items directly into **Submenus** / back onto **Center** or **Breadcrumbs** (Wheel tab only), drop external apps/folders onto slices, pick open or pinned apps via **+ From Taskbar...**, set per-slice accent colors, choose from **12 built-in vector icons** or custom `.png`/`.ico` icons, and configure launch arguments / working directory. |
| **Layout** | Switch between **Circular Wheel** and **Adaptive N-Gon** (with live active-pattern preview), adjust wheel radius, sector/tile gap, corner rounding (`0` sharp to soft), wheel rotation (`-180°..180°` + quick snap chips), center deadzone radius, and save custom layout presets. |
| **Appearance** | Pick or save color themes, toggle **Disable all animations (instant 0 ms)**, toggle **1–9 shortcut numbers on slices**, choose label mode (`Icon + Text`, `Icons Only`, `On Hover`), tune neon glow, screen backdrop dimming, surface opacity, border thickness, and typography. |
| **Triggers** | Configure `Win` key interception, multiple custom wheel hotkeys, **Quick Search** (dedicated Search hotkeys, `/` or space file prefix, Everything IPC status & toggle, Windows Search fallback, max results), mouse side button, selection mode, multi-monitor mode (`CursorMonitor`, `PinnedMonitor`, `AllMonitors`), placement (`At cursor` / `Center of monitor`), and cursor warping. |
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
       "version": "1.2.2"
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
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1 -Version 1.2.2
```
Produces:
- `artifacts\release\CyberLaunch-1.2.2-win-x64.msi`
- `artifacts\release\CyberLaunch-1.2.2-win-x64-portable.zip`
- `artifacts\release\SHA256SUMS.txt`

Optional flags:
- `-Version <semver>` — release version (default: `1.2.2`)
- `-SkipTests` — skip running `dotnet test` during packaging
- `-OutputDir <path>` — override the output folder (default: `artifacts\release`)

### Idle CPU Verification Gate
```powershell
powershell -ExecutionPolicy Bypass -File scripts/verify-idle-cpu.ps1
```

---

## Project Architecture & Documentation

- `src/CyberLaunch.Core` — Pure domain models, 2-mode adaptive geometry engine, search ranking & contracts, hotkey parsing, localization, portable profile serialization (zero UI/Win32 dependencies).
- `src/CyberLaunch.Platform` — Win32 P/Invoke (`WH_KEYBOARD_LL`, global hotkeys, mouse hook, PerMonitorV2 monitor/DPI queries, icon extraction, taskbar discovery, installed app discovery, Everything IPC & Windows Search providers, auto-start).
- `src/CyberLaunch.App` — WPF adaptive radial overlay, Quick Search palette, backdrop dimmer, Cyber Launch Studio, tray controller, and JSON locales.
- `installer/CyberLaunch.Installer` — WiX Toolset v5 SDK-style per-user MSI installer with in-place major upgrade support.
- `tests/CyberLaunch.Tests` — Automated unit tests.

Additional documentation & project resources: [CHANGELOG.md](CHANGELOG.md), [CONTRIBUTING.md](CONTRIBUTING.md), [SECURITY.md](SECURITY.md), [AGENTS.md](AGENTS.md), [docs/SPEC.md](docs/SPEC.md), [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

---

## License

Released under the [MIT License](LICENSE). Copyright (c) 2026 Cyber Launch Contributors.
