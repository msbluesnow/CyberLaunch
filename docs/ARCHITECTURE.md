# Cyber Launch — Architecture & Technical Design

## 1. Confirmed Stack: `.NET 8 + WPF + Win32 P/Invoke`

Для **Cyber Launch** утверждён стек **`.NET 8` + `WPF` (`net8.0-windows`) + `Win32 P/Invoke`** (SDK `8.0.301` установлен в системе):
- `WPF` нативно поддерживает попиксельную прозрачность непрямоугольных окон (`WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`), причём в скрытом состоянии (`Visibility.Hidden` / `Hide()`) окно полностью уходит из цикла композиции и потребляет **0% CPU и 0% GPU**.
- Единый WPF-контрол `CyberOverlayCanvas` используется **как в живом `OverlayWindow`, так и в предпросмотре 4-вкладочного `SettingsWindow` (WYSIWYG Studio)** — любые изменения геометрии, формы и темы в настройках выглядят на 100% идентично реальному оверлею.
- Прямой доступ к Win32 API (`WH_KEYBOARD_LL`, `EnumDisplayMonitors`, `GetDpiForMonitor`, `SHGetFileInfo`, `SHAppBarMessage`) без промежуточных нативных мостов.
- Чёткая модульная изоляция под параллельную разработку роем агентов.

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
├── scripts/
│   └── verify-idle-cpu.ps1            # 30s idle CPU/WorkingSet verification script
├── src/
│   ├── CyberLaunch.Core/              # Pure .NET 8 classlib (NO WPF, NO Win32)
│   │   ├── Config/                    # AppConfig, LayoutConfig, ThemeConfig, ActivationConfig, DisplayConfig, SliceItem, ConfigStore
│   │   ├── Geometry/                  # ParametricLayoutEngine (RadialWheel/EdgeArc/EdgeBar, 5 shapes, HitTest, EdgeClamp)
│   │   ├── Input/                     # WinKeyTapStateMachine (pure LWin tap vs Win+* chord state machine)
│   │   ├── Navigation/                # MenuSession, SubmenuBreadcrumb, SelectionResult
│   │   └── Diagnostics/               # Lightweight structured logging contracts
│   ├── CyberLaunch.Platform/          # Win32 P/Invoke & OS integration (.NET 8-windows)
│   │   ├── Input/                     # WinKeyHookService (WH_KEYBOARD_LL), GlobalHotkeyService, MouseButtonHookService
│   │   ├── Display/                   # MonitorService (EnumDisplayMonitors, GetDpiForMonitor, WM_DISPLAYCHANGE)
│   │   ├── Shell/                     # ShellLauncher, IconExtractor (SHGetFileInfo), BrowserDetector, SystemCommandExecutor
│   │   └── Startup/                   # AutoStartService (HKCU\Software\Microsoft\Windows\CurrentVersion\Run)
│   └── CyberLaunch.App/               # WPF Desktop App (net8.0-windows, UseWPF=true)
│       ├── app.manifest               # PerMonitorV2 DPI awareness
│       ├── App.xaml / App.xaml.cs     # Bootstrap, single-instance mutex, wiring, crash/exit hook cleanup
│       ├── Overlay/
│       │   ├── Controls/              # CyberOverlayCanvas (shared WYSIWYG vector renderer & hit-test UI)
│       │   ├── OverlayWindow.xaml(.cs)# Compact transparent window per monitor
│       │   ├── BackdropDimWindow.xaml(.cs) # Optional dim layer (created/shown only when BackdropDimOpacity > 0)
│       │   ├── OverlayManager.cs      # CursorMonitor / PinnedMonitor / AllMonitors orchestration
│       │   └── OverlayViewModel.cs    # Live menu state, in-place submenu transitions, keyboard 1–9 / Backspace
│       ├── Settings/
│       │   ├── SettingsWindow.xaml(.cs)    # 4-tab Studio shell + live CyberOverlayCanvas preview
│       │   ├── SettingsViewModel.cs        # Coordinated state, live config updates, Save/Import/Export
│       │   ├── PresetLibrary.cs            # Built-in layout & theme presets + user presets
│       │   └── Views/                      # SlicesTabView, LayoutTabView, StyleTabView, TriggersTabView
│       ├── Tray/                      # TrayIconController (NotifyIcon context menu, hook toggle, quick reload)
│       └── Taskbar/                   # (Phase 3) CustomTaskbarWindow + AppBar integration
└── tests/
    └── CyberLaunch.Tests/             # xUnit tests (ParametricLayoutEngine, ConfigStore, MenuSession, WinKeyTapStateMachine)
```

### Initial Scaffold Commands (PowerShell 5.1)
При старте координатор выполняет:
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
Причина 100% загрузки одного ядра в ряде Rust/wgpu-лаунчеров — постоянные `InvalidateRect` / `request_repaint` на скрытом окне.

В **Cyber Launch** соблюдаются жёсткие правила:
1. **Event-driven WPF Dispatcher**: в скрытом состоянии в приложении нет ни одного работающего `DispatcherTimer` или подписки на `CompositionTarget.Rendering`.
2. **Lifecycle анимации**: анимация появления/исчезновения и перехода подменю (~`90 ms`, отключаемая при `ReducedMotion`) запускается **только** на момент `Show()` / переключения подменю / `Hide()` и гарантированно останавливается по завершении.
3. **Компактное окно при `BackdropDimOpacity == 0`**: по умолчанию `OverlayWindow` имеет размер строго по ограничивающему прямоугольнику раскладки (+ запас на glow), а `BackdropDimWindow` вообще не показывается (и не держится в композиции), пока пользователь не сдвинет ползунок затемнения выше `0%`.
4. **Ленивый Studio-редактор**: `SettingsWindow` создаётся только по явному запросу (из трея, кнопки `⚙` или клика по слоту `+ Добавить`) и полностью закрывается (`Close()`) после завершения настройки, освобождая UI-дерево.
5. **Никаких фоновых опросов (No Polling)**: никаких `while (true) { Thread.Sleep(...); }` и никаких Hot-Edge поллингов координат курсора.

### 3.2. Safe `LWin` Hook Without Breaking `Win+*` Chords
В Win32 низкоуровневый хук `WH_KEYBOARD_LL` обрабатывает `WM_KEYDOWN` / `WM_KEYUP` для `VK_LWIN` (`0x5B`):
1. **Pure State Machine (`WinKeyTapStateMachine` в `CyberLaunch.Core`)**:
   - `LWin Down` → фиксирует `winKeyDown = true`, `chordUsed = false`. **Не блокирует** `LWin Down`, чтобы система видела модификатор для `Win+E`, `Win+D`, `Win+Shift+S` и т.д.
   - Пока `winKeyDown == true`, любое событие нажатия другой клавиши (кроме автоповтора самого `VK_LWIN`) или клика мыши переводит `chordUsed = true`.
   - `LWin Up`:
     - Если `chordUsed == true` → пропускаем `LWin Up` штатно в Windows.
     - Если `chordUsed == false` (чистый одиночный тап `Win`) → отправляем фиктивный input (`SendInput` с `vk = 0xFF` / `KEYEVENTF_KEYUP`), чтобы подавить всплытие меню «Пуск», и асинхронно уведомляем `OverlayManager` через `Dispatcher.BeginInvoke` (внутри `LowLevelKeyboardProc` запрещены любые блокирующие или UI-операции, чтобы не превысить `LowLevelHooksTimeout`).
2. **Аварийное снятие хука**:
   - Хук снимается в `App.OnExit`, `AppDomain.CurrentDomain.UnhandledException` и `DispatcherUnhandledException`.

### 3.3. Per-Monitor DPI v2 & Mixed-DPI Multi-Monitor Placement
- В `app.manifest` обязательно задано `<dpiAwareness>PerMonitorV2</dpiAwareness>`.
- `MonitorService` собирает активные дисплеи через `EnumDisplayMonitors` + `GetMonitorInfo` + `GetDpiForMonitor` (`MDT_EFFECTIVE_DPI`) и хранит `DeviceName`, `IsPrimary`, `BoundsPx`, `WorkAreaPx`, `DpiX`, `DpiY`, `ScaleFactor = DpiX / 96.0`.
- `OverlayManager`:
  - Вычисляет компактный логический размер окна `BoundsDip` из `ParametricLayoutEngine` (+ `GlowMarginDip`).
  - В `RadialWheel` с `AtCursor` переводит координаты курсора в DIP целевого монитора и применяет `EdgeClamp` в границах `WorkArea` (чтобы ни один край колеса не ушёл за экран).
  - В `EdgeArc` / `EdgeBar` привязывает окно к выбранному краю `WorkArea` с учётом `EdgeSide`, `EdgeAlignment` (`Center` / `Start` / `End` / `FollowCursor`) и `EdgeOffsetDip`.
  - В `AllMonitors` управляет пулом лёгких `OverlayWindow` (по одному на монитор) поверх общей сессии `OverlayViewModel`.

### 3.4. Unified Parametric Layout & Hit-Test Math (`CyberLaunch.Core`)
`ParametricLayoutEngine` принимает `(IReadOnlyList<SliceItem> items, LayoutConfig layout, PointDip? originHint)` и возвращает неизменяемый `LayoutGeometryResult`:
- Общие входные данные: `LayoutMode` (`RadialWheel`, `EdgeArc`, `EdgeBar`), `ItemShape` (`Sector`, `Circle`, `RoundedSquare`, `Hexagon`, `Pill`), `OuterRadiusDip`, `InnerRadiusDip`, `NodeSizeDip`, `ItemGapDip`, `AngularGapDeg`, `CornerRadiusDip`, `StartAngleOffsetDeg`, `EdgeSide`, `EdgeAlignment`, `EdgeOffsetDip`, `ArcSweepDeg`.
- **Система углов**: `0°` = верх (`12 часов`, North), далее по часовой стрелке (`x = r * sin(theta)`, `y = -r * cos(theta)`).
- **`RadialWheel`**:
  - Для `Sector`: угловой шаг `360° / N`, угловой зазор `AngularGapDeg` ограничивается сверху, чтобы сектор не вырождался при `N = 12`.
  - Для отдельных фигур (`Circle`, `RoundedSquare`, `Hexagon`, `Pill`): центры узлов размещаются по среднему радиусу с гарантированным расстоянием не меньше `NodeSizeDip + ItemGapDip` (если `N * (NodeSizeDip + ItemGapDip)` превышает длину окружности, радиус кольца автоматически адаптируется, чтобы кнопки никогда не наезжали друг на друга).
- **`EdgeArc`**:
  - Центр дуги крепится к выбранной стороне монитора (`Left` → веер вправо от `-90°..+90°` относительно нормали, `Right` → влево, `Bottom` → вверх, `Top` → вниз) с настраиваемым `ArcSweepDeg`. Поддерживает как `Sector`, так и отдельные фигуры.
- **`EdgeBar`**:
  - Элементы выстраиваются в одну линию вдоль выбранного края монитора с шагом `NodePitch = NodeWidth + ItemGapDip`; форма `Sector` в линейном режиме автоматически деградирует в аккуратный `RoundedSquare` (с выбранным `CornerRadiusDip`), а рядом с полосой формируется компактный `HubAnchor` (заголовок, хлебные крошки, кнопки `←` и `⚙`).
- **Hit-testing (`HitTest(dx, dy)`)**:
  - Для `Sector`: проверка `r >= InnerRadiusDip && r <= OuterRadiusDip` и попадания угла в сектор с учётом `AngularGapDeg`.
  - Для отдельных узлов (`Circle`, `RoundedSquare`, `Hexagon`, `Pill` и всех элементов `EdgeBar`): точная проверка попадания в геометрию узла (круг / AABB со скруглением / правильный шестиугольник) и центральный хаб/шапку.

### 3.5. Shared WYSIWYG Control Contract (`CyberOverlayCanvas`)
Чтобы `overlay-ui` и `settings-ui` работали полностью независимо и не дублировали рендер, `CyberOverlayCanvas` (живёт в `src/CyberLaunch.App/Overlay/Controls/`) предоставляет чёткий публичный контракт:
- **Свойства входа**: `MenuNode` (текущий узел меню + глубина стека), `LayoutConfig`, `ThemeConfig`, `LayoutGeometryResult`, `IsDesignMode` (отключает автозакрытие и включает рамку выделения слота и Drag & Drop подсветку), `SelectedSlotIndex`, `HoveredSlotIndex`.
- **События**: `SlotInvoked(int index)`, `EmptySlotInvoked(int index)`, `BackRequested`, `SettingsRequested`, `SlotFilesDropped(int index, string[] paths)`.
- `OverlayWindow` подключает `CyberOverlayCanvas` в режиме `IsDesignMode = false`; `SettingsWindow` встраивает тот же `CyberOverlayCanvas` в левую панель превью с `IsDesignMode = true` и `AllowDrop = true`.

---

## 4. Configuration Schema (`%LOCALAPPDATA%\CyberLaunch\config.json`)

```json
{
  "schemaVersion": 2,
  "activation": {
    "interceptWinKey": true,
    "fallbackHotkey": "Ctrl+Space",
    "mouseSideButton": "None",
    "selectionMode": "HoverClick",
    "hoverDwellMs": 0,
    "autoStartWithWindows": false
  },
  "display": {
    "monitorMode": "CursorMonitor",
    "pinnedMonitorDevice": null,
    "placement": "AtCursor",
    "warpCursorToCenter": false,
    "reducedMotion": false
  },
  "layout": {
    "mode": "RadialWheel",
    "itemShape": "Sector",
    "outerRadiusDip": 188,
    "innerRadiusDip": 50,
    "nodeSizeDip": 64,
    "itemGapDip": 10,
    "angularGapDeg": 4.0,
    "cornerRadiusDip": 14,
    "startAngleOffsetDeg": 0,
    "edgeSide": "Bottom",
    "edgeAlignment": "Center",
    "edgeOffsetDip": 16,
    "arcSweepDeg": 160,
    "activePresetName": "Cyber Wheel"
  },
  "theme": {
    "presetName": "Cyber Cyan",
    "accentColor": "#00E5FF",
    "backgroundColor": "#E00E1420",
    "hoverBackgroundColor": "#F2152438",
    "textColor": "#F1F5F9",
    "backgroundOpacity": 0.88,
    "glowIntensity": 0.65,
    "borderThicknessDip": 1.25,
    "fontFamily": "Segoe UI",
    "fontSizeDip": 12,
    "labelMode": "IconAndLabel",
    "backdropDimOpacity": 0.0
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
      { "label": "Браузер", "actionType": "LaunchApp", "target": "AUTO_DEFAULT_BROWSER", "arguments": "", "iconPath": null },
      { "label": "Проводник", "actionType": "OpenFolder", "target": "shell:MyComputerFolder", "arguments": "", "iconPath": null },
      { "label": "Терминал", "actionType": "LaunchApp", "target": "wt.exe", "arguments": "", "iconPath": null },
      {
        "label": "Система",
        "actionType": "Submenu",
        "children": [
          { "label": "Блокировка", "actionType": "SystemCommand", "target": "Lock" },
          { "label": "Сон", "actionType": "SystemCommand", "target": "Sleep" },
          { "label": "Диспетчер", "actionType": "SystemCommand", "target": "TaskManager" },
          { "label": "Выполнить", "actionType": "SystemCommand", "target": "RunDialog" },
          { "label": "Explorer ↻", "actionType": "SystemCommand", "target": "RestartExplorer" }
        ]
      },
      { "label": "+ Добавить", "actionType": "Empty" },
      { "label": "+ Добавить", "actionType": "Empty" },
      { "label": "+ Добавить", "actionType": "Empty" },
      { "label": "+ Добавить", "actionType": "Empty" }
    ]
  }
}
```

---

## 5. Alternative Stacks (Comparison)

| Стек | Плюсы для Cyber Launch | Минусы | Вердикт |
|---|---|---|---|
| **`.NET 8 + WPF`** | Встроенный `AllowsTransparency`, 0% CPU в скрытом виде, общая векторная геометрия для живого оверлея и WYSIWYG-превью, простой Win32/Drag&Drop interop, SDK `8.0.301` установлен | Для 4K при активной анимации прозрачного окна используется софтверная композиция (на компактном оверлее за ~90 мс нагрузка минимальна) | **Утверждённый стек проекта** |
| **`.NET 8 + WinUI 3`** | Нативный GPU-рендер (DirectComposition), современный Fluent UI | Нет встроенной попиксельной прозрачности окна без сложных хаков через `SwapChainPanel`/DWM, крупный рантайм Windows App SDK | Избыточно сложен ради круглого оверлея |
| **`Rust + Win32 + Direct2D`** | Минимальный размер бинарника (~2–4 МБ), нативный GPU-рендер | В разы сложнее реализовывать 4-вкладочный WYSIWYG Studio-редактор с Drag & Drop и темами | Оправдан только без визуального Studio-редактора |
| **`Tauri v2` (Rust + WebView2)** | Красивый UI на HTML/CSS/JS | Держит WebView2-процесс (~120–200 МБ ОЗУ), хуже подходит для мгновенного оверлея и `AppBar` | Тяжелее WPF по памяти |
