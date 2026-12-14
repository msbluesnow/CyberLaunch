# Changelog

All notable changes to **Cyber Launch** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.2.2] - 2026-12-15

### Added
- **Drag-and-Drop Between Wheel Items & Submenus (Wheel Settings Only)**:
  - Drag any non-empty item onto a **Submenu** slice (or row in the **Wheel** slot list) to move it directly inside that folder, filling the first empty slot or appending up to 12 items with an emerald highlight and floating cue (`→ <Submenu>`).
  - Drag any item inside a submenu onto the **Center Hub**, **`← Back`** button, or any clickable **Breadcrumb** level to pull it back out to a parent/ancestor menu (`↑ <Parent>`).
  - Dragging onto regular slices reorders as before; hold `Shift` while dragging onto a submenu to force reordering instead of moving inside.
  - Dragging and dropping hierarchy moves are strictly enabled only in **Studio → Wheel** (`IsWheelSettingsActive == true`), remaining completely locked out on the live desktop wheel and other Studio tabs.
- **Core Hierarchy Operations & Tests**: Added `MenuTreeOperations` (`MoveSliceIntoSubmenu`, `MoveSliceToAncestor`, `MoveSliceToParent`, `ReorderSlice`) and `MenuSession` ancestor/depth helpers with full unit-test coverage.

## [1.2.1] - 2026-12-12

### Fixed
- **Activation & Win-Key Reliability**:
  - Reliable foreground activation when no active window is focused (Desktop, Taskbar, `Win+D`, `GetForegroundWindow() == 0`) and smart `Toggle()` recovery when an unfocused overlay or search palette is still visible.
  - Isolated `WH_KEYBOARD_LL` and `WH_MOUSE_LL` on dedicated zero-idle Win32 message-pump threads, added mechanical switch-bounce debounce (`140 ms`), pre-held modifier/mouse-button chord checks, automatic hook reinstallation on session unlock/resume (`SessionSwitch` / `PowerModeChanged`), and `DisplaySettingsChanged` handling.
- **Window Lifecycle & Stability**:
  - Prevented crashes after `Alt+F4`/window close (`OnClosing` hides pooled windows instead of permanently closing them) and guarded against minimized states and stale `OnDeactivated` races.
  - Fixed `SearchViewModel` `CancellationTokenSource` disposal race, `EverythingIpcProvider` timeout fallback to Windows Search with backoff, `IconExtractor` COM initialization on background threads, `InstalledAppsProvider` STA join timeout, and async `RestartExplorer`.

### Performance
- Eliminated aggressive working-set eviction below `68 MiB` on every overlay close, added startup root-icon prewarming, removed redundant icon-cache clears and duplicate disk writes in Studio (`250 ms` debounced save), cached `CyberOverlayCanvas` geometries and theme palette, cached `WSearch` service status for `10 s`, and switched `FileLogger` to batched async writes with `2 MiB` rotation.

## [1.2.0] - 2026-12-08

### Added
- **Main-Hub Click Opens Quick Search**: Clicking anywhere on the root **Main** center hub (except `⚙`) opens Quick Search with a subtle hover rim glow, hand cursor, and localized `Search` / `Поиск` cue; submenu centers continue navigating Back.
- **Unified Search + Filter Tabs (`All` | `Apps` | `Files`)**: Default `All` scope searches apps, wheel slices, and system commands immediately (`0 ms` Phase-1) and merges Everything IPC / Windows Search Index file results below from 2+ characters (`80 ms` debounced Phase-2). Switch tabs by click, `Tab`, or `/` file prefix.
- **Universal Windows Keyboard-Layout Auto-Correction**: `WindowsKeyboardLayoutConverter` dynamically remaps mistyped queries across **all keyboard layouts installed in Windows** (`GetKeyboardLayoutList`, `VkKeyScanExW`, `MapVirtualKeyExW`, `ToUnicodeEx` with `0x04` non-mutating flag) for both apps and file queries.
- **Local Recent Search History**: Displays up to 5 recently launched items when the search box is empty (`%LOCALAPPDATA%\CyberLaunch\search-history.json`), with a **Clear** button and a toggle in **Studio → Triggers** (`SaveHistory`).
- **2-Step `Esc` in Quick Search**: Clears non-empty queries first while keeping focus in the input box; closes the palette on empty query.

### Changed
- **Centered Hub Chrome**: Removed the redundant tiny magnifying-glass button inside the center hub and centered the Settings (`⚙`) button horizontally on root menus.
- **Live Result Badge Localization**: Switching language in Studio now immediately refreshes result kind badges (`App` / `Wheel` / `File` / `Folder` ↔ `Программа` / `Колесо` / `Файл` / `Папка`).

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

[1.2.2]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.2.2
[1.2.1]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.2.1
[1.2.0]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.2.0
[1.1.0]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.1.0
[1.0.0]: https://github.com/msbluesnow/CyberLaunch/releases/tag/v1.0.0
