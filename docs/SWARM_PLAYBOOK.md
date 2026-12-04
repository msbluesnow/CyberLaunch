# Cyber Launch — Swarm Playbook

Этот файл подготовлен для запуска **роя агентов** (через `/swarm` или `/teamwork`) сразу после открытия папки `C:\Users\gaudi\.gemini\antigravity\scratch\CyberLaunch` в Antigravity.

---

## 1. Как запустить работу роя
1. Откройте папку `C:\Users\gaudi\.gemini\antigravity\scratch\CyberLaunch` как активное рабочее пространство (**Active Workspace**) в Antigravity.
2. Введите `/swarm` (или `/teamwork`) и вставьте стартовый промпт из раздела 2 ниже.
3. При желании в первой строке допишите, подтверждаете ли вы стек **`.NET 8 + WPF`** или выбираете другой (например, `Rust + Win32/Direct2D`).

---

## 2. Готовый стартовый промпт для роя (скопируйте в чат)

```text
/swarm Изучи AGENTS.md, docs/SPEC.md и docs/ARCHITECTURE.md.
Наша цель — реализовать Phase 1 (MVP) проекта Cyber Launch на стеке .NET 8 + WPF + Win32 P/Invoke.

Сначала как координатор:
1. Создай решение CyberLaunch.sln и проекты по структуре из docs/ARCHITECTURE.md (CyberLaunch.Core, CyberLaunch.Platform, CyberLaunch.App, CyberLaunch.Tests) и зафиксируй базовые контракты/интерфейсы в Core, чтобы воркеры работали параллельно без конфликтов.
2. Распредели задачи между воркерами согласно матрице владения файлами из docs/SWARM_PLAYBOOK.md (core-dev, platform-dev, overlay-ui, settings-ui, qa-verifier).
3. Обязательные ворота качества перед завершением:
   - dotnet build и dotnet test проходят без ошибок;
   - реализовано перехватывание одиночной клавиши Win без поломки Win+E / Win+D;
   - колесо корректно работает на нескольких мониторах со смешанным DPI (режимы CursorMonitor, PinnedMonitor, AllMonitors);
   - qa-verifier проверяет idle CPU после открытия и закрытия меню (должно быть < 0.2% CPU и 0% GPU).
```

---

## 3. Матрица ролей и владения файлами (чтобы воркеры не конфликтовали)

| Воркер | Зона владения | Задачи в Phase 1–2 |
|---|---|---|
| **coordinator** | `CyberLaunch.sln`, `.csproj`, `App.xaml.cs`, общие контракты | Создаёт каркас решения, связывает DI, мержит этапы и следит за инвариантами из `AGENTS.md` |
| **core-dev** | `src/CyberLaunch.Core/**`, `tests/CyberLaunch.Tests/**` | Модели `AppConfig`, `SliceItem`, `ActionSpec`; `ConfigStore` (атомарное сохранение в `%LOCALAPPDATA%\CyberLaunch\`); `RadialMath` (секторы, мёртвая зона, вложенные меню); `WinKeyTapStateMachine`; unit-тесты |
| **platform-dev** | `src/CyberLaunch.Platform/**` | `WinKeyHookService` (`WH_KEYBOARD_LL` для `LWin` + сохранение хоткеев); `MonitorService` (`EnumDisplayMonitors` + `GetDpiForMonitor`); `ShellLauncher` + `IconExtractor` (`SHGetFileInfo`); `AutoStartService`; `AppBarHelper` (для Phase 3) |
| **overlay-ui** | `src/CyberLaunch.App/Overlay/**`, `app.manifest` | Прозрачное круглое WPF-окно (`AllowsTransparency="True"`, `PerMonitorV2`), отрисовка долек и иконок в cyber/glass стиле, подсветка при наведении, выбор кликом и росчерком, анимация с `ReducedMotion`, `OverlayManager` для `CursorMonitor` / `PinnedMonitor` / `AllMonitors` |
| **settings-ui** | `src/CyberLaunch.App/Settings/**`, `src/CyberLaunch.App/Tray/**` | Иконка в трее с контекстным меню, окно настроек с визуальным редактором долек, Drag & Drop файлов/папок/ярлыков, выбор режима мониторов и темы |
| **taskbar-dev** *(Phase 3)* | `src/CyberLaunch.App/Taskbar/**` | Опциональная кастомная панель задач (`AppBar`), закреплённые приложения, открытые окна, часы и кнопка вызова колеса |
| **qa-verifier** | `scripts/**` + финальная проверка | `dotnet build`, `dotnet test`, проверка работы на реальном десктопе, замер потребления CPU за 30 секунд простоя после закрытия оверлея |

---

## 4. Чеклист приёмки MVP (Phase 1)
- [ ] `dotnet build` и `dotnet test` проходят с кодом `0`.
- [ ] Одиночный тап `LWin` открывает и закрывает круглое меню; стандартный «Пуск» не всплывает.
- [ ] `Win+E`, `Win+D`, `Win+R`, `Win+Shift+S` работают штатно.
- [ ] Проверены все 3 режима мониторов: `CursorMonitor`, `PinnedMonitor`, `AllMonitors`.
- [ ] Через дольку успешно запускается `.exe` приложение и открывается папка в Проводнике.
- [ ] В простое после 2–3 открытий/закрытий процесс ест `< 0.2%` CPU и `0%` GPU.
