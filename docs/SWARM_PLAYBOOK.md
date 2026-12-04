# Cyber Launch — Swarm Playbook

Этот файл подготовлен для запуска **роя агентов** (через `/swarm` или `/teamwork`) в папке `C:\Users\gaudi\Documents\CyberLaunch` на утверждённом стеке **`.NET 8 + WPF + Win32 P/Invoke`**.

---

## 1. Как запустить работу роя
1. Откройте папку `C:\Users\gaudi\Documents\CyberLaunch` как активное рабочее пространство (**Active Workspace**) в Antigravity.
2. Введите `/swarm` и вставьте готовый стартовый промпт из раздела 2 ниже.

---

## 2. Готовый стартовый промпт для роя (скопируйте в чат)

```text
/swarm Изучи AGENTS.md, docs/SPEC.md и docs/ARCHITECTURE.md.
Реализуем Phase 1 + Phase 2 проекта Cyber Launch на утверждённом стеке .NET 8 + WPF (net8.0-windows) + Win32 P/Invoke (без Phase 3 Custom Taskbar).

Ключевые требования к реализации:
1. Единый параметрический движок раскладки (ParametricLayoutEngine в CyberLaunch.Core) с 3 топологиями (RadialWheel, EdgeArc, EdgeBar) и 5 формами элементов (Sector, Circle, RoundedSquare, Hexagon, Pill), настройкой зазоров (ItemGapDip, AngularGapDeg), радиусов, размера узлов, скругления, привязки к краю монитора (EdgeSide, EdgeAlignment включая FollowCursor, EdgeOffsetDip, ArcSweepDeg) и встроенными/пользовательскими пресетами.
2. Активация строго по запросу во всех 3 режимах: одиночный тап LWin (без поломки Win+E/Win+D/Win+Shift+S), резервный хоткей Ctrl+Space, опционально XButton1/XButton2; без Hot-Edge и без постоянного висящего дока.
3. Визуальный стиль Cyber Glass (Dark + Neon) по умолчанию + 5 пресетов тем (Cyber Cyan, Neon Violet, Fluent Dark, Tactical Amber, Ghost Minimal), LabelMode (IconAndLabel / IconOnly / HoverOnly), динамический центр/шапка с хлебными крошками, кнопкой Назад и кнопкой «⚙», вложенные подменю In-Place (~90 мс, возврат по ПКМ / центру / Backspace), выбор цифрами 1–9, BackdropDimOpacity = 0% по умолчанию (компактное окно по границам меню + опциональный слайдер затемнения 0–60%).
4. Гибридный стартовый конфиг (8 слотов): 4 заполненных (автоопределённый браузер, Проводник, Терминал, подменю «Система» с Lock/Sleep/TaskManager/RunDialog/RestartExplorer) + 4 слота Empty («+ Добавить»), клик по которым открывает Studio-редактор на этом слоте.
5. 4-вкладочный WYSIWYG Studio-редактор на базе общего контрола CyberOverlayCanvas: (1) Дольки и подменю (с Drag & Drop файлов/папок/ярлыков прямо на слот, выбором .png/.ico иконок), (2) Форма и раскладка, (3) Стиль и эффекты, (4) Триггеры и система (мониторы, автозапуск, импорт/экспорт JSON) + системный трей.

Сначала как координатор:
1. Создай CyberLaunch.sln и проекты (CyberLaunch.Core, CyberLaunch.Platform, CyberLaunch.App, CyberLaunch.Tests) по docs/ARCHITECTURE.md, зафиксируй общие модели и контракты интерфейсов в Core (и публичный API CyberOverlayCanvas), чтобы воркеры работали параллельно без конфликтов.
2. Распредели работу по матрице владения из docs/SWARM_PLAYBOOK.md (core-dev, platform-dev, overlay-ui, settings-ui, qa-verifier).
3. Обязательные ворота качества перед завершением:
   - dotnet build и dotnet test проходят с 0 ошибок;
   - проверена работа одиночной клавиши Win без поломки Win+E / Win+D и чистое снятие хука;
   - проверена работа на смешанном DPI (CursorMonitor с AtCursor + EdgeClamp, PinnedMonitor, AllMonitors) и переключение RadialWheel / EdgeArc / EdgeBar;
   - qa-verifier замеряет idle CPU за 30 секунд простоя после открытия и закрытия оверлея (< 0.1s CPU delta, < 0.2% CPU, 0% GPU).
```

---

## 3. Матрица ролей и владения файлами (чтобы воркеры не конфликтовали)

| Воркер | Зона владения | Задачи в Phase 1 + Phase 2 |
|---|---|---|
| **coordinator** | `CyberLaunch.sln`, `.csproj`, `App.xaml.cs`, общие контракты | Создаёт каркас решения, фиксирует интерфейсы `Core` / `Platform` и контракт `CyberOverlayCanvas`, связывает DI, мержит этапы и следит за инвариантами `AGENTS.md` |
| **core-dev** | `src/CyberLaunch.Core/**`, `tests/CyberLaunch.Tests/**` | Модели `AppConfig` (`schemaVersion: 2`), `LayoutConfig`, `ThemeConfig`, `SliceItem` (включая `Empty`); `ParametricLayoutEngine` (`RadialWheel`/`EdgeArc`/`EdgeBar`, 5 форм, hit-test, `EdgeClamp`); `MenuSession`; `WinKeyTapStateMachine`; атомарный `ConfigStore` и стартовый гибридный конфиг; xUnit-тесты |
| **platform-dev** | `src/CyberLaunch.Platform/**` | `WinKeyHookService` (`WH_KEYBOARD_LL` + `SendInput` `vk=0xFF` + async dispatch), `GlobalHotkeyService`, `MouseButtonHookService`, `MonitorService` (`EnumDisplayMonitors` + `GetDpiForMonitor` + `WM_DISPLAYCHANGE`), `ShellLauncher`, `BrowserDetector`, `SystemCommandExecutor`, `IconExtractor` (`SHGetFileInfo`), `AutoStartService` |
| **overlay-ui** | `src/CyberLaunch.App/Overlay/**`, `app.manifest` | `CyberOverlayCanvas` (единый векторный WYSIWYG-рендерер для 3 раскладок, 5 форм, Cyber Glass тем, ин-плейс подменю, центрального хаба/шапки, слотов `+ Добавить`, режима `IsDesignMode` + Drag & Drop), `OverlayWindow`, `BackdropDimWindow`, `OverlayManager` (`CursorMonitor`/`PinnedMonitor`/`AllMonitors`), `OverlayViewModel` |
| **settings-ui** | `src/CyberLaunch.App/Settings/**`, `src/CyberLaunch.App/Tray/**` | `TrayIconController`, 4-вкладочный `SettingsWindow` (`Дольки и подменю`, `Форма и раскладка`, `Стиль и эффекты`, `Триггеры и система`), встроенные/пользовательские пресеты `PresetLibrary`, Drag & Drop на встроенный `CyberOverlayCanvas`, выбор `.png`/`.ico` иконок, экспорт/импорт `config.json` |
| **qa-verifier** | `scripts/**` + финальная проверка | `dotnet build`, `dotnet test`, smoke-проверка на живом десктопе, проверка `Win` / `Win+E` / `Win+D`, 30-секундный замер idle CPU (`scripts/verify-idle-cpu.ps1`) и памяти (`< 90 MiB`) |

> Внимание: `settings-ui` использует `CyberOverlayCanvas` только через его публичный контракт (свойства и события), не модифицируя файлы внутри `src/CyberLaunch.App/Overlay/**`.

---

## 4. Чеклист приёмки (Phase 1 + Phase 2 Combined)
- [ ] `dotnet build` и `dotnet test` проходят с кодом `0` (все тесты `ParametricLayoutEngine`, `WinKeyTapStateMachine`, `MenuSession`, `ConfigStore` зелёные).
- [ ] Одиночный тап `LWin` открывает и закрывает оверлей; стандартный «Пуск» не всплывает; `Win+E`, `Win+D`, `Win+R`, `Win+Shift+S` работают штатно.
- [ ] Работают все 3 раскладки (`RadialWheel`, `EdgeArc`, `EdgeBar`) и все 5 форм (`Sector`, `Circle`, `RoundedSquare`, `Hexagon`, `Pill`) с настройкой зазоров, радиусов, скруглений и края монитора.
- [ ] Проверены все 3 режима мониторов (`CursorMonitor` с `AtCursor`+`EdgeClamp`, `PinnedMonitor`, `AllMonitors`) на смешанном DPI.
- [ ] Первый запуск формирует гибридный набор (`4` действия + `4` слота `+ Добавить`); клик по `Empty`-слоту открывает Studio-редактор на нужном слоте; вложенное подменю «Система» переключается на месте и возвращается по ПКМ/центру/`Backspace`.
- [ ] Работают все 4 вкладки Studio-редактора с живым WYSIWYG-превью, Drag & Drop файлов/папок/ярлыков, темами и треем.
- [ ] По умолчанию `BackdropDimOpacity = 0%`, а в простое после 2–3 открытий/закрытий за 30 секунд процесс потребляет `< 0.1s` CPU (`< 0.2%`), `0%` GPU и `< 90 MiB` RAM.
