# Contributing to Cyber Launch

Thank you for considering contributing to **Cyber Launch**!

## Prerequisites
- **Windows 11 x64**
- **.NET 8 SDK** (`8.0.301` or newer)
- Internet access on first build to restore NuGet packages (`xunit`, `WixToolset.Sdk`, etc.)

## Repository Structure
- `src/CyberLaunch.Core` — Pure `.NET 8` domain models, 2-mode adaptive geometry engine (`CircularWheel` & `AdaptivePolygon`), hybrid search ranking & contracts, hotkey parsing, localization service, and portable profile serialization (zero WPF or Win32 dependencies).
- `src/CyberLaunch.Platform` — Win32 P/Invoke (`WH_KEYBOARD_LL`, global hotkeys, mouse hook, `PerMonitorV2` monitor/DPI queries, icon extraction, taskbar discovery, installed app discovery, Everything IPC & Windows Search providers, auto-start).
- `src/CyberLaunch.App` — WPF radial overlay, Quick Search palette, optional backdrop dimmer, Cyber Launch Studio, system tray controller, and JSON localization files (`locales/`).
- `installer/CyberLaunch.Installer` — WiX Toolset v5 SDK-style per-user `.msi` installer.
- `tests/CyberLaunch.Tests` — xUnit unit tests.

## Building & Testing (Windows PowerShell)

```powershell
# Build entire solution in Release mode
dotnet build CyberLaunch.sln -c Release

# Run all unit tests
dotnet test CyberLaunch.sln -c Release --no-build
```

### Idle CPU & Memory Verification Gate
Any change touching application startup, window lifecycle, rendering, or input hooks must pass the 30-second idle CPU gate:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/verify-idle-cpu.ps1
```

Expected thresholds:
- `CpuDeltaSeconds < 0.1 s` (`< 0.2%` across all logical cores)
- `WorkingSetMiB < 90 MiB`
- `COLD_START_MS < 500 ms`

### Building Release Packages
```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1 -Version 1.1.0
```

## Non-Negotiable Engineering Invariants
1. **Zero Idle CPU & GPU**: Never leave active timers, `CompositionTarget.Rendering`, or background polling running while the overlay or search palette is hidden.
2. **Safe `Win`-Key Interception**: Never block inside `WH_KEYBOARD_LL` callbacks, preserve all `Win+*` system chords, and always unhook cleanly on exit or unhandled exceptions.
3. **PerMonitorV2 & Mixed DPI**: Convert physical pixel coordinates using each target monitor's actual DPI rather than assuming `96 DPI` or primary monitor scaling.
4. **Local-Only Privacy**: Zero telemetry, zero cloud services, and atomic local JSON writes under `%LOCALAPPDATA%\CyberLaunch\`.
5. **Modular Boundaries**: Keep `CyberLaunch.Core` free of WPF/Win32 references so geometry, config, and search logic stay 100% unit-testable.

## Adding or Updating Localizations
- Bundled locales live in `src/CyberLaunch.App/locales/` (`en.json`, `ru.json`).
- If you add or rename UI localization keys, update both `en.json` and `ru.json` and verify `LocalizationServiceTests` passes.
- Community translations can be added as `<language-code>.json` modeled on `en.json`.

## Pull Request Process
1. Fork the repository and create a topic branch from `main`.
2. Keep changes focused and well-tested.
3. Ensure `dotnet build CyberLaunch.sln -c Release` and `dotnet test CyberLaunch.sln -c Release --no-build` pass without warnings or errors.
4. Open a pull request against `main` using the PR template.
