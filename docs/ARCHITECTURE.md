# Cyber Launch — Architecture & Technical Design

## 1. Recommended Stack: `.NET 8 + WPF + Win32 P/Invoke`

После анализа альтернатив (см. раздел 7) для **Cyber Launch** выбран стек **`.NET 8` + `WPF` (`net8.0-windows`) + `Win32 P/Invoke`**:
- SDK `.NET 8.0.301` уже установлен в системе.
- `WPF` нативно поддерживает попиксельную прозрачность непрямоугольных окон (`WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`), причём в скрытом состоянии (`Visibility.Hidden` / `Hide()`) окно полностью уходит из цикла композиции и потребляет **0% CPU и 0% GPU**.
- Прямой и тривиальный доступ к Win32 API (`WH_KEYBOARD_LL`, `EnumDisplayMonitors`, `GetDpiForMonitor`, `SHAppBarMessage`, `SHGetFileInfo`) без C++/Rust FFI-обёрток.
- Строгая типизация, быстрая сборка (`dotnet build` за 1–3 сек) и чёткая модульная изоляция под параллельную работу роя агентов.

---

## 2. Solution & Directory Layout

```text
CyberLaunch/
├── AGENTS.md
├── README.md
├── CyberLaunch.sln
├── docs/
│   ├── SPEC.md
│   ├── ARCHITECTURE.md
│   └── SWARM_PLAYBOOK.md
├── src/
│   ├── CyberLaunch.Core/              # Pure .NET 8 classlib (NO WPF, NO Win32)
│   │   ├── Config/                    # AppConfig, SliceItem, ActionSpec, ConfigStore
│   │   ├── Geometry/                  # RadialMath (angle -> slice, deadzone, clamping)
│   │   ├── Navigation/                # MenuSession, SubmenuStack, SelectionResult
│   │   └── Diagnostics/               # Lightweight structured logging contracts
│   ├── CyberLaunch.Platform/          # Win32 P/Invoke & OS integration (.NET 8)
│   │   ├── Input/                     # WinKeyHookService (WH_KEYBOARD_LL tap vs chord)
│   │   ├── Display/                   # MonitorService (EnumDisplayMonitors, GetDpiForMonitor)
│   │   ├── Shell/                     # ShellLauncher, IconExtractor (SHGetFileInfo), AppBarHelper
│   │   └── Startup/                   # AutoStartService (HKCU Run)
│   └── CyberLaunch.App/               # WPF Desktop App (net8.0-windows, UseWPF=true)
│       ├── app.manifest               # PerMonitorV2 DPI awareness
│       ├── App.xaml / App.xaml.cs     # Bootstrap, single-instance mutex, DI, exception cleanup
│       ├── Overlay/                   # RadialWindow, OverlayManager, CyberSliceRenderer
│       ├── Settings/                  # SettingsWindow, SliceEditorViewModel, DragDrop support
│       ├── Tray/                      # TrayIconController (context menu, status, quick reload)
│       └── Taskbar/                   # (Phase 3) CustomTaskbarWindow + AppBar integration
└── tests/
    └── CyberLaunch.Tests/             # xUnit tests (Core math, config, hook state machine)
```

### Phase 1 Scaffold Commands (PowerShell 5.1)
При старте Phase 1 координатор выполняет:
```powershell
dotnet new sln -n CyberLaunch
dotnet new classlib -n CyberLaunch.Core -f net8.0 -o src/CyberLaunch.Core
dotnet new classlib -n CyberLaunch.Platform -f net8.0-windows -o src/CyberLaunch.Platform
dotnet new wpf -n CyberLaunch.App -f net8.0-windows -o src/CyberLaunch.App
dotnet new xunit -n CyberLaunch.Tests -f net8.0 -o tests/CyberLaunch.Tests

dotnet sln add src/CyberLaunch.Core src/CyberLaunch.Platform src/CyberLaunch.App tests/CyberLaunch.Tests
dotnet add src/CyberLaunch.Platform reference src/CyberLaunch.Core
dotnet add src/CyberLaunch.App reference src/CyberLaunch.Core src/CyberLaunch.Platform
dotnet add tests/CyberLaunch.Tests reference src/CyberLaunch.Core src/CyberLaunch.Platform
```

---

## 3. Solving Key Windows 11 Pitfalls

### 3.1. Zero Idle CPU & GPU (Avoiding the `eframe`/`wgpu` Trap)
Причина 100% загрузки одного ядра в ряде Rust/wgpu-лаунчеров (включая `Gradial 0.3.0-beta.1`) — постоянные `InvalidateRect` / `request_repaint` на скрытом `winit`-окне.

В **Cyber Launch** соблюдаются жёсткие правила:
1. **Event-driven WPF Dispatcher**: в скрытом состоянии в программе нет ни одного активного `DispatcherTimer` или подписки на `CompositionTarget.Rendering`.
2. **Lifecycle анимации**: анимация открытия (`Storyboard` или таймер 60/120/164 Гц) запускается **только** при `Show()` и **гарантированно останавливается** по завершении (~100 ms) и при `Hide()`.
3. **Скрытие окна**: используем штатный `Window.Hide()` (или `Visibility.Collapsed`), не дёргая параллельно `InvalidateRect` по скрытому окну.
4. **Без фоновых опросов (No Polling)**: никаких `while (true) { Thread.Sleep(10); ... }`. Хук мыши/клавиатуры, события дисплея (`SystemEvents.DisplaySettingsChanged`) и изменение конфига работают через события ОС / `FileSystemWatcher` с debounce.

### 3.2. Safe `Win`-Key (`LWin`) Interception Without Breaking `Win+*` Chords
В Win32 низкоуровневый хук `WH_KEYBOARD_LL` обрабатывает `WM_KEYDOWN` / `WM_KEYUP` для `VK_LWIN` (0x5B):
1. **State machine (изолирована и покрыта unit-тестами в `Core`/`Platform`)**:
   - `LWin Down` → запоминаем `winKeyDown = true`, `chordUsed = false`. Не блокируем `LWin Down`! (Иначе перестанут работать `Win+E`, `Win+D` и т.д.).
   - Пока `winKeyDown == true`, любое нажатие **любой другой клавиши** (кроме повторов самого `VK_LWIN`) или клик мыши ставит `chordUsed = true`.
   - `LWin Up`:
     - Если `chordUsed == true` → пропускаем `LWin Up` штатно в Windows (системный хоткей отработал).
     - Если `chordUsed == false` (чистый одиночный тап `Win`) → чтобы Windows не открыла «Пуск» на `LWin Up`, посылаем `SendInput` с фиктивной неопределённой клавишей (`vk = 0xFF`, `KEYEVENTF_KEYUP` или tap `0xFF`) **перед** или вместо открытия «Пуска» (либо используем проверенный паттерн с `vkFF` + подавлением при необходимости) и асинхронно уведомляем `OverlayManager` через `Dispatcher.BeginInvoke` (никогда не выполняем UI-работу синхронно внутри `LowLevelKeyboardProc`, чтобы не словить таймаут Windows `LowLevelHooksTimeout`).
2. **Аварийное снятие хука**:
   - Хук снимается в `App.OnExit`, `AppDomain.CurrentDomain.UnhandledException` и `DispatcherUnhandledException`.

### 3.3. Per-Monitor DPI v2 & Mixed-DPI Multi-Monitor Placement
- В `app.manifest` обязательно включается `<dpiAwareness>PerMonitorV2</dpiAwareness>`.
- `MonitorService` собирает список мониторов через `EnumDisplayMonitors` + `GetMonitorInfo` + `GetDpiForMonitor` (`MDT_EFFECTIVE_DPI`), возвращая для каждого монитора:
  - `DeviceName`, `IsPrimary`,
  - физические границы `BoundsPx` и `WorkAreaPx`,
  - `DpiX`, `DpiY` и `ScaleFactor = DpiX / 96.0`.
- Позиционирование `RadialWindow` задаётся в Win32 через `SetWindowPos` (в физических пикселях целевого монитора) или через пересчёт `Px / ScaleFactor` в DIP до `Show()`, чтобы избежать прыжков окна при перетаскивании между мониторами с 150% и 125% масштабом.
- Для режима `AllMonitors`: `OverlayManager` держит пул из `N` лёгких `RadialWindow` (по одному на монитор), подключённых к одному `RadialMenuViewModel`. При открытии показываются все окна одновременно; наведение на любом мониторе подсвечивает дольку на этом окне; выбор или `Esc` мгновенно скрывает все окна пула.

### 3.4. Radial Hit-Testing Math (`CyberLaunch.Core`)
- Начало отсчёта угла: `0°` = верх (12 часов, `North`), далее по часовой стрелке.
- Вход: вектор смещения курсора `(dx, dy)` от центра колеса в DIP.
- Расстояние `r = sqrt(dx² + dy²)`:
  - `r < InnerDeadzoneRadius` → `CenterDeadzone` (подсветки нет, клик = отмена / шаг назад в подменю).
  - `r >= InnerDeadzoneRadius` (и опционально ограничение `OuterCancelRadius`, если включено) → угол `theta = atan2(dx, -dy)` нормализуется в `[0, 360)`.
  - При `N` дольках ширина сектора `step = 360 / N`, со смещением `-step / 2`, чтобы 0-я долька смотрела ровно вверх (`N`).
- Вся геометрия чистая и полностью тестируется в `CyberLaunch.Tests`.

---

## 4. Configuration Schema (`%LOCALAPPDATA%\CyberLaunch\config.json`)

```json
{
  "schemaVersion": 1,
  "activation": {
    "interceptWinKey": true,
    "fallbackHotkey": "Ctrl+Space",
    "mouseSideButton": "None",
    "selectionMode": "HoverClick",
    "hoverDwellMs": 0
  },
  "display": {
    "monitorMode": "CursorMonitor",
    "pinnedMonitorDevice": null,
    "placement": "CenteredOnMonitor",
    "warpCursorToCenter": false,
    "reducedMotion": false
  },
  "theme": {
    "accentColor": "#00E5FF",
    "backgroundColor": "#D910141E",
    "outerRadiusDip": 180,
    "innerRadiusDip": 44,
    "fontFamily": "Segoe UI"
  },
  "taskbar": {
    "enabled": false,
    "edge": "Bottom",
    "heightDip": 42,
    "autoHide": false,
    "hideNativeTaskbar": false
  },
  "rootMenu": {
    "title": "Main",
    "slices": [
      {
        "label": "Browser",
        "actionType": "LaunchApp",
        "target": "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
        "arguments": "",
        "iconPath": null
      },
      {
        "label": "Projects",
        "actionType": "OpenFolder",
        "target": "C:\\Users\\gaudi\\Projects",
        "iconPath": null
      },
      {
        "label": "Tools",
        "actionType": "Submenu",
        "children": []
      }
    ]
  }
}
```

---

## 5. Alternative Stacks (Comparison)

| Стек | Плюсы для Cyber Launch | Минусы | Вердикт |
|---|---|---|---|
| **`.NET 8 + WPF`** | Встроенный `AllowsTransparency`, 0% CPU в скрытом виде, простейший Win32/Shell interop, `dotnet 8.0.301` уже установлен | Для 4K при активной анимации прозрачного окна используется софтверная композиция (но для диаметра ~360–400 DIP на 100 мс нагрузка пренебрежимо мала) | **Лучший выбор по скорости разработки, стабильности и удобству для роя агентов** |
| **`.NET 8 + WinUI 3`** | Нативный GPU-рендер (DirectComposition), современный Fluent UI | Нет встроенной попиксельной прозрачности окна без сложных хаков через `SwapChainPanel`/DWM, крупный рантайм Windows App SDK | Избыточно сложен ради круглого оверлея |
| **`Rust + Win32 + Direct2D`** | Минимальный размер бинарника (~2–4 МБ), нативный GPU-рендер без проблем `winit`/`eframe` | В разы сложнее писать визуальный редактор настроек (Drag & Drop, списки, диалоги) — без готового GUI-фреймворка либо всё равно тянуть WebView/WinUI/egui | Хорош, только если нужен минималистичный C++/Rust-движок без тяжёлого редактора |
| **`Tauri v2` (Rust + WebView2)** | Красивый UI на HTML/CSS/JS | Держит WebView2-процесс (~120–200 МБ ОЗУ) и хуже подходит для мгновенного оверлея и кастомного `AppBar` | Тяжелее WPF по памяти |
