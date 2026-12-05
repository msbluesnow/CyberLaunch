# Changelog

All notable changes to **Cyber Launch** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.1.0] - 2026-12-04

### Added
- **2-Mode Adaptive Geometry Engine**: Added `AdaptivePolygon` mode alongside `CircularWheel`, automatically tessellating 3–12 slices into equilateral triangles (`3`), `2×2` squares (`4`), regular pentagons (`5`), hexagonal honeycombs (`6`), `3×3` square grids (`8`), `4×3` cyber rectangles (`10`), `4×4` square frames (`12`), and regular N-gons (`7, 9, 11`), with matching polygonal center hubs and per-submenu dynamic morphing.
- **Zero-Idle Hybrid Quick Search**: Added a command and file search palette activated via dedicated search global hotkeys or the center hub magnifying glass:
  - Lazy on-demand index (`< 1 ms`) across installed apps (Start Menu `.lnk`, Store/MSIX, Registry App Paths), wheel slices/submenus, and built-in system commands.
  - Full-disk file search (`/` or leading space prefix) powered by local **Everything IPC (`WM_COPYDATA`)** with optional **Windows Search `SystemIndex`** fallback.
  - Keyboard actions (`Enter` Open, `Shift+Enter` Run as Administrator, `Ctrl+Enter` Open Containing Folder, `+` Pin directly to wheel).
- **Per-Slice Customization & Direct Power Actions**: Added per-slice accent overrides (`AccentOverride`), 12 built-in crisp vector icons (`BuiltInVectorIcons`), live drag-and-drop slice reordering in Studio, `Shift+Click` to run elevated, `Ctrl+Click` to jump directly to slice editing in Studio, and toggleable `1–9` shortcut badges.
- **Schema v4 Configuration & Migration**: Automatic migration from v1–v3 configurations while preserving existing user slices, themes, and hotkeys.
- **Redesigned Cyber Launch Studio**: Updated 5-section navigation (`Wheel`, `Layout`, `Appearance`, `Triggers`, `System`) with live active-pattern feedback and search trigger settings.

### Changed
- **Seamless `.msi` Upgrades**: WiX v5 per-user installer upgrades smoothly over `v1.0.0` while closing running instances and preserving `%LOCALAPPDATA%\CyberLaunch\` settings.
- **UI & Localization Polish**: Updated English and Russian (`en.json` / `ru.json`) localizations and refined layout pill wrapping and search scrollbar theming.

## [1.0.0] - 2026-12-04

### Added
- **Initial Public Release**: Event-driven WPF/Win32 radial launcher for Windows 11 x64 with `< 0.2%` idle CPU and `0%` idle GPU.
- **Safe `Win`-Key Interception & Multi-Hotkeys**: Single-tap `LWin` toggle suppressing the Windows Start Menu while preserving `Win+*` chords, plus multiple simultaneous custom global hotkeys with conflict detection and mouse side-button (`XButton1`/`XButton2`) triggers.
- **PerMonitorV2 Mixed-DPI Multi-Monitor Support**: `CursorMonitor`, `PinnedMonitor`, and `AllMonitors` modes with `AtCursor` edge clamping, `CenteredOnMonitor`, and optional cursor warping.
- **Zero-Animation Mode (`0 ms`)**: Global toggle disabling overlay, DWM, submenu, hover, and Studio animations.
- **Cross-PC Portable Profile Transfer**: Export/import bundles with `%USERPROFILE%`/`%LOCALAPPDATA%` path remapping, embedded custom icons, and an automatic post-import validation report.
- **Dynamic JSON Localization**: Bundled `en` and `ru` locales with runtime hot-reload and custom JSON locale discovery.
- **Per-User WiX v5 `.msi` Installer & Portable `.zip`**: Self-contained `.NET 8` Windows x64 distribution with `SHA256SUMS.txt`.

[1.1.0]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.1.0
[1.0.0]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.0.0
