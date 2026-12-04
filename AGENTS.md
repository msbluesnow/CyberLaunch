# Cyber Launch — Workspace Rules for Antigravity & Swarm Agents

## 1. Project Overview
**Cyber Launch** is a lightweight, open-source radial pie-menu launcher and optional custom taskbar for Windows 11.
- Primary trigger: single tap of the `Win` (`LWin`) key opens a circular wheel of pinned applications, folders, and nested submenus (with hover highlight, click/flick/dwell selection, and center deadzone cancel).
- Multi-monitor modes: active cursor monitor (default), pinned monitor chosen by the user, or mirrored across all connected monitors simultaneously.
- Optional module: customizable edge-docked taskbar (`AppBar`) with pinned apps, running windows, clock, and quick launcher trigger.

Read `docs/SPEC.md`, `docs/ARCHITECTURE.md`, and `docs/SWARM_PLAYBOOK.md` before planning or writing code.

## 2. Target Environment & Toolchains
- **OS & Shell**: Windows 11 x64 (`AMD64`). Terminal commands run in **Windows PowerShell 5.1** (do NOT use `&&` or `||`; use `;` and check `$LASTEXITCODE`; use PowerShell cmdlets instead of POSIX utilities).
- **Reference Hardware**: 8 logical CPU cores, **3 monitors with mixed DPI** (`144 DPI / 150%` + `120 DPI / 125%`), dual GPUs (`NVIDIA GeForce RTX 4070 @ 164 Hz` + `AMD Radeon @ 100 Hz`). Every UI/overlay feature MUST handle mixed-DPI multi-monitor coordinates cleanly.
- **Installed Toolchains**:
  - `.NET SDK`: `8.0.301` (`dotnet`) — **Recommended default stack: .NET 8 + WPF + Win32 P/Invoke** (unless the user explicitly selects another stack at kickoff).
  - `Rust`: `rustc` / `cargo 1.98.1`
  - `Node.js`: `v24.11.0` / `npm 11.6.1`
  - `Python`: `3.14.6`
  - `Git`: `2.45.1`

## 3. Non-Negotiable Engineering Invariants
1. **Zero Idle CPU & GPU**:
   - When the radial overlay is hidden, CPU usage MUST stay `< 0.2%` and GPU usage `0%` (strictly event-driven Win32/Dispatcher message loop).
   - Never leave a continuous animation timer, `CompositionTarget.Rendering`, or busy-wait render loop running while hidden.
   - Never hide an active GPU/swapchain window via out-of-band `ShowWindow(SW_HIDE)` if the rendering framework keeps invalidating it (this caused 100% single-core CPU spin in `eframe`/`wgpu` launchers). Use the framework's native visibility/rendering lifecycle cleanly.
2. **Safe `Win`-Key Interception**:
   - A single tap (`LWin` down → `LWin` up with no other key/mouse chord in between) suppresses the Windows Start Menu and toggles Cyber Launch.
   - All `Win+*` system chords (`Win+D`, `Win+E`, `Win+R`, `Win+L`, `Win+I`, `Win+Tab`, `Win+Shift+S`, `Win+Arrows`, etc.) MUST continue to work normally.
   - Low-level keyboard hooks (`WH_KEYBOARD_LL`) must never block inside the hook callback (dispatch work asynchronously via `Dispatcher.BeginInvoke` or a bounded channel) and must always unhook cleanly on exit or unhandled exception.
3. **Per-Monitor DPI v2 & Multi-Monitor Correctness**:
   - Declare `PerMonitorV2` DPI awareness in `app.manifest`.
   - Convert physical screen coordinates (`GetCursorPos`, `MONITORINFO.rcMonitor`/`rcWork`) using each target monitor's actual DPI (`GetDpiForMonitor`) — never assume `96 DPI` or primary monitor scaling.
   - Support all three display modes (`CursorMonitor`, `PinnedMonitor`, `AllMonitors`) and react cleanly to `WM_DISPLAYCHANGE` / `WM_DPICHANGED`.
4. **Modular Boundaries for Parallel Swarm Work**:
   - Keep pure business logic, geometry math, and JSON config serialization in `CyberLaunch.Core` (zero UI or Win32 dependencies) so it is 100% unit-testable.
   - Isolate all P/Invoke, `WH_KEYBOARD_LL`, `AppBar`, monitor/DPI queries, and icon extraction in `CyberLaunch.Platform`.
   - Separate `Overlay`, `Settings`, and `Taskbar` UI cleanly in `CyberLaunch.App` so parallel swarm workers own disjoint directories.
5. **Local-Only Privacy & Resilience**:
   - Store all user configuration and icons locally under `%LOCALAPPDATA%\CyberLaunch\` as human-readable JSON with atomic writes (temp file + replace) and backup fallback. Zero telemetry or network calls.

## 4. Verification Gates (Required Before Marking Any Task Done)
- Every code change MUST pass:
  - `dotnet build` with 0 errors (and fix new warnings).
  - `dotnet test` (all unit tests in `tests/CyberLaunch.Tests` passing).
- Every runtime / UI / hook change MUST additionally be verified on the live desktop or automated smoke test:
  - **Idle CPU Gate**: after opening and closing the overlay, measure process CPU time over 30 seconds — total CPU delta must be `< 0.1s` (`< 0.1%` across 8 cores).
  - Verify `Win+E` / `Win+D` chords still work while the `Win` hook is active, and verify clean shutdown removes the hook.
