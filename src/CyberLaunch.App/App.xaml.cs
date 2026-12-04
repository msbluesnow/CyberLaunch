using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CyberLaunch.App.Localization;
using CyberLaunch.App.Overlay;
using CyberLaunch.App.Settings;
using CyberLaunch.App.Tray;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Localization;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Display;
using CyberLaunch.Platform.Input;
using CyberLaunch.Platform.Shell;
using CyberLaunch.Platform.Startup;
using Microsoft.Win32;

namespace CyberLaunch.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\CyberLaunch_SingleInstance_Mutex";
    private const string WakeEventName = @"Local\CyberLaunch_Wake_Event";
    private const int WmHotkey = 0x0312;
    private const int WmDisplayChange = 0x007E;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(nint hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize);

    private readonly HashSet<OverlayWindow> _observedOverlayWindows = [];
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _wakeEvent;
    private RegisteredWaitHandle? _wakeWaitHandle;
    private FileLogger? _logger;
    private LocalizationService? _localizationService;
    private ConfigStore? _configStore;
    private AppConfig? _config;
    private IBrowserDetector? _browserDetector;
    private IMonitorService? _monitorService;
    private IWindowPositioner? _windowPositioner;
    private ISystemCommandExecutor? _systemCommandExecutor;
    private IShellLauncher? _shellLauncher;
    private ISliceTargetValidator? _sliceTargetValidator;
    private IConfigPortabilityService? _portabilityService;
    private IIconExtractor? _iconExtractor;
    private ITaskbarAppsDiscoveryService? _taskbarAppsDiscovery;
    private IAutoStartService? _autoStartService;
    private IParametricLayoutEngine? _layoutEngine;
    private IWinKeyHookService? _winKeyHookService;
    private IGlobalHotkeyService? _globalHotkeyService;
    private IMouseButtonHookService? _mouseButtonHookService;
    private OverlayManager? _overlayManager;
    private TrayIconController? _trayIconController;
    private HwndSource? _messageWindow;
    private SettingsWindow? _settingsWindow;

    private string _registeredHotkeysSignature = string.Empty;
    private IReadOnlyList<HotkeyRegistrationResult> _lastHotkeyResults = [];
    private bool _hotkeysPausedForRecording;
    private bool? _lastAutoStartEnabled;
    private bool _isAutomationMode;
    private bool _cleanedUp;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startupTimer = Stopwatch.StartNew();
        var args = e.Args ?? [];
        var isBackground = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var isSmokeCycle = args.Any(a => string.Equals(a, "--smoke-cycle", StringComparison.OrdinalIgnoreCase));
        var captureDir = ParseArgValue(args, "--capture-screenshots");
        _isAutomationMode = isSmokeCycle || !string.IsNullOrEmpty(captureDir);

        _logger = new FileLogger();

        if (!_isAutomationMode)
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
            if (!createdNew)
            {
                if (!isBackground && EventWaitHandle.TryOpenExisting(WakeEventName, out var existingWake))
                {
                    using (existingWake)
                    {
                        existingWake.Set();
                    }

                    _logger.Info("Another CyberLaunch instance is already running; signaled it to open overlay.");
                }
                else
                {
                    _logger.Info("Another CyberLaunch instance is already running. Exiting.");
                }

                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Shutdown(0);
                return;
            }

            _wakeEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, WakeEventName);
            _wakeWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                _wakeEvent,
                OnWakeEventSignaled,
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: false);
        }

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledDomainException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        try
        {
            _configStore = new ConfigStore();
            _localizationService = new LocalizationService(
                builtInLocalesDirectory: Path.Combine(AppContext.BaseDirectory, "locales"),
                userLocalesDirectory: Path.Combine(_configStore.ConfigDirectory, "locales"));
            LocalizationManager.Instance.Initialize(_localizationService);

            var isFirstRun = !File.Exists(_configStore.ConfigPath) && !File.Exists(_configStore.BackupPath);
            _browserDetector = new BrowserDetector(_logger);

            if (isFirstRun)
            {
                var detected = _browserDetector.DetectDefaultBrowser();
                var created = DefaultConfigFactory.CreateDefault(
                    detected.ExecutablePath,
                    detected.Name,
                    _localizationService);
                if (!string.IsNullOrWhiteSpace(detected.Arguments) && created.RootMenu.Slices.Count > 0)
                {
                    created.RootMenu.Slices[0].Arguments = detected.Arguments;
                }

                _config = ConfigValidator.Normalize(created, _localizationService);
                _configStore.Save(_config);
            }
            else
            {
                _config = _configStore.Load();
            }

            _localizationService.SetLanguage(_config.UiLanguage);

            _monitorService = new MonitorService(_logger);
            _windowPositioner = new Win32WindowPositioner(_logger);
            _systemCommandExecutor = new SystemCommandExecutor(_logger);
            _shellLauncher = new ShellLauncher(_browserDetector, _systemCommandExecutor, _logger);
            _sliceTargetValidator = new SliceTargetValidator(_browserDetector, _logger);
            _portabilityService = new ConfigPortabilityService(_sliceTargetValidator);
            _iconExtractor = new IconExtractor(_browserDetector, _logger);
            _taskbarAppsDiscovery = new TaskbarAppsDiscoveryService(_logger);
            _autoStartService = new AutoStartService(_logger);
            _layoutEngine = new ParametricLayoutEngine();

            _overlayManager = new OverlayManager(
                _config,
                _layoutEngine,
                _monitorService,
                _windowPositioner,
                _shellLauncher,
                _iconExtractor,
                _logger,
                Dispatcher);
            _overlayManager.OpenSettingsRequested += OnOverlayOpenSettingsRequested;
            _overlayManager.ActionInvoked += (_, _) => ScheduleIdleMemoryTrim();
            _overlayManager.ActionFailed += OnOverlayActionFailed;

            _messageWindow = CreateMessageWindow();

            _winKeyHookService = new WinKeyHookService(_logger);
            _winKeyHookService.IsEnabled = _config.Activation.InterceptWinKey;
            _winKeyHookService.WinKeyTapped += OnTriggerToggleRequested;
            _winKeyHookService.Install();

            _globalHotkeyService = new GlobalHotkeyService(_logger);
            _globalHotkeyService.HotkeyPressed += OnTriggerToggleRequested;
            ApplyCustomHotkeys(_config.Activation.CustomHotkeys, force: true);

            _mouseButtonHookService = new MouseButtonHookService(_logger);
            _mouseButtonHookService.ActiveButton = _config.Activation.MouseSideButton;
            _mouseButtonHookService.SideButtonPressed += OnTriggerToggleRequested;
            _mouseButtonHookService.Install();

            _trayIconController = new TrayIconController(_config.Activation.InterceptWinKey);
            _trayIconController.OpenMenuRequested += (_, _) => ShowOverlayAndObserve();
            _trayIconController.OpenSettingsRequested += (_, _) => OpenSettingsWindow(null, -1);
            _trayIconController.ReloadConfigRequested += (_, _) => ReloadConfigFromDisk();
            _trayIconController.ToggleWinHookRequested += (_, _) => ToggleWinKeyHook();
            _trayIconController.ExitRequested += (_, _) => Shutdown(0);

            SyncAutoStartIfChanged(_config.Activation.AutoStartWithWindows);

            startupTimer.Stop();
            _logger.Info(FormattableString.Invariant($"COLD_START_MS={startupTimer.Elapsed.TotalMilliseconds:F2}"));

            if (isSmokeCycle)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, RunSmokeCycleAsync);
            }
            else if (!string.IsNullOrEmpty(captureDir))
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => RunScreenshotCaptureAsync(captureDir));
            }
            else if (!isBackground)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    ShowOverlayAndObserve();
                    _logger?.Info("Overlay shown on interactive launch.");
                });
            }
        }
        catch (Exception ex)
        {
            HandleFatalCrash("Fatal error during CyberLaunch startup.", ex);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanupAll();
        base.OnExit(e);
    }

    private static string? ParseArgValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                return args[i + 1];
            }

            if (args[i].StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
            {
                return args[i][(flag.Length + 1)..];
            }
        }

        return null;
    }

    private HwndSource CreateMessageWindow()
    {
        var parameters = new HwndSourceParameters("CyberLaunchMessageWindow")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        var source = new HwndSource(parameters);
        source.AddHook(WndProc);
        return source;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmHotkey && _globalHotkeyService is not null)
        {
            if (_globalHotkeyService.ProcessMessage(msg, wParam))
            {
                handled = true;
            }
        }
        else if (msg == WmDisplayChange)
        {
            _monitorService?.NotifyDisplayChanged();
        }

        return nint.Zero;
    }

    private void OnWakeEventSignaled(object? state, bool timedOut)
    {
        if (timedOut || _cleanedUp)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_cleanedUp)
            {
                return;
            }

            ShowOverlayAndObserve();
            _logger?.Info("Overlay opened via second-instance wakeup.");
        });
    }

    private void ShowOverlayAndObserve()
    {
        if (_cleanedUp || _overlayManager is null)
        {
            return;
        }

        _overlayManager.Show();
        ObserveOverlayWindows();
    }

    private void OnTriggerToggleRequested(object? sender, EventArgs e)
    {
        if (_cleanedUp || _overlayManager is null || _hotkeysPausedForRecording)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            ToggleOverlayWithLogging();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, ToggleOverlayWithLogging);
        }
    }

    private void ToggleOverlayWithLogging()
    {
        if (_cleanedUp || _overlayManager is null || _hotkeysPausedForRecording)
        {
            return;
        }

        var wasVisible = _overlayManager.IsVisible;
        _overlayManager.Toggle();
        ObserveOverlayWindows();
        _logger?.Info(wasVisible ? "Overlay hidden by trigger." : "Overlay opened by trigger.");
        if (!_overlayManager.IsVisible)
        {
            ScheduleIdleMemoryTrim();
        }
    }

    private void OnOverlayOpenSettingsRequested(object? sender, OpenSettingsRequestedEventArgs e)
    {
        OpenSettingsWindow(e.MenuPath, e.SlotIndex);
    }

    private void OnOverlayActionFailed(object? sender, ActionFailedEventArgs e)
    {
        if (_cleanedUp)
        {
            return;
        }

        var loc = LocalizationManager.Instance;
        var label = string.IsNullOrWhiteSpace(e.Item.Label) ? loc.Get("defaults.untitled") : e.Item.Label;
        var target = string.IsNullOrWhiteSpace(e.Result.Target) ? e.Item.Target : e.Result.Target;

        var title = loc.Format("tray.launchErrorTitle", label);
        var body = e.Result.FailureKind switch
        {
            ActionFailureKind.TargetNotFound => loc.Format("tray.launchErrorNotFound", target),
            ActionFailureKind.AccessDenied => loc.Format("tray.launchErrorAccessDenied", target),
            _ => loc.Format("tray.launchErrorGeneric", e.Result.ErrorMessage ?? target)
        };

        _logger?.Warn($"Surfacing launch error for '{label}': {e.Result.FailureKind} ({e.Result.ErrorMessage})");

        if (!_isAutomationMode)
        {
            _trayIconController?.ShowErrorBalloon(
                title,
                body,
                () => Dispatcher.BeginInvoke(() => OpenSettingsWindow(e.MenuPath, e.SlotIndex)));
        }
    }

    private void OpenSettingsWindow(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        if (_cleanedUp || _config is null || _layoutEngine is null || _monitorService is null || _configStore is null || _overlayManager is null)
        {
            return;
        }

        if (_settingsWindow is not null)
        {
            if (slotIndex >= 0 || (menuPath is not null && menuPath.Count > 0))
            {
                _settingsWindow.FocusSlot(menuPath, slotIndex);
            }

            if (_settingsWindow.WindowState == WindowState.Minimized)
            {
                _settingsWindow.WindowState = WindowState.Normal;
            }

            _settingsWindow.Activate();
            return;
        }

        var vm = new SettingsViewModel(
            _config,
            _layoutEngine,
            _monitorService,
            _configStore,
            _overlayManager.IconResolver,
            onConfigChanged: ApplyAndSaveConfig,
            onShowPreviewOnDesktop: () => Dispatcher.BeginInvoke(ShowOverlayAndObserve),
            onConfigReloaded: null,
            taskbarAppsDiscovery: _taskbarAppsDiscovery,
            localization: _localizationService,
            sliceValidator: _sliceTargetValidator,
            portabilityService: _portabilityService,
            getHotkeyStatuses: () => _lastHotkeyResults,
            setHotkeyRecordingPaused: SetHotkeyRecordingPaused,
            windowPositioner: _windowPositioner,
            logFilePath: _logger?.LogFilePath);

        if (slotIndex >= 0 || (menuPath is not null && menuPath.Count > 0))
        {
            vm.FocusSlot(menuPath, slotIndex);
        }

        _settingsWindow = new SettingsWindow(vm);
        _settingsWindow.Closed += OnSettingsWindowClosed;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void OnSettingsWindowClosed(object? sender, EventArgs e)
    {
        if (_hotkeysPausedForRecording)
        {
            SetHotkeyRecordingPaused(false);
        }

        if (_settingsWindow is not null)
        {
            _settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
        }

        ScheduleIdleMemoryTrim();
    }

    private void ApplyAndSaveConfig(AppConfig updatedConfig)
    {
        if (_cleanedUp || _configStore is null || _overlayManager is null)
        {
            return;
        }

        _config = ConfigValidator.Normalize(updatedConfig, _localizationService);
        _configStore.Save(_config);

        if (_localizationService is not null &&
            !string.Equals(_localizationService.ConfiguredLanguage, _config.UiLanguage, StringComparison.OrdinalIgnoreCase))
        {
            _localizationService.SetLanguage(_config.UiLanguage);
        }

        _overlayManager.ApplyConfig(_config);

        if (_winKeyHookService is not null && !_hotkeysPausedForRecording)
        {
            _winKeyHookService.IsEnabled = _config.Activation.InterceptWinKey;
        }

        _trayIconController?.SetWinHookChecked(_config.Activation.InterceptWinKey);

        if (_mouseButtonHookService is not null)
        {
            _mouseButtonHookService.ActiveButton = _config.Activation.MouseSideButton;
        }

        ApplyCustomHotkeys(_config.Activation.CustomHotkeys, force: false);
        SyncAutoStartIfChanged(_config.Activation.AutoStartWithWindows);
    }

    private void ReloadConfigFromDisk()
    {
        if (_cleanedUp || _configStore is null)
        {
            return;
        }

        try
        {
            var reloaded = _configStore.Load();
            ApplyAndSaveConfig(reloaded);
            _logger?.Info("Configuration reloaded from disk.");
        }
        catch (Exception ex)
        {
            _logger?.Error("Failed to reload configuration from disk.", ex);
        }
    }

    private void ToggleWinKeyHook()
    {
        if (_cleanedUp || _config is null)
        {
            return;
        }

        _config.Activation.InterceptWinKey = !_config.Activation.InterceptWinKey;
        ApplyAndSaveConfig(_config);
    }

    private void SetHotkeyRecordingPaused(bool paused)
    {
        if (_cleanedUp || _hotkeysPausedForRecording == paused)
        {
            return;
        }

        _hotkeysPausedForRecording = paused;

        if (paused)
        {
            _globalHotkeyService?.Unregister();
            if (_winKeyHookService is not null)
            {
                _winKeyHookService.IsEnabled = false;
            }
        }
        else if (_config is not null)
        {
            if (_winKeyHookService is not null)
            {
                _winKeyHookService.IsEnabled = _config.Activation.InterceptWinKey;
            }

            ApplyCustomHotkeys(_config.Activation.CustomHotkeys, force: true);
            _settingsWindow?.ViewModel.RefreshHotkeyStatuses();
        }
    }

    private void ApplyCustomHotkeys(IReadOnlyList<string>? hotkeys, bool force)
    {
        if (_globalHotkeyService is null || _messageWindow is null || _messageWindow.Handle == nint.Zero)
        {
            return;
        }

        var items = hotkeys ?? [];
        var signature = string.Join("|", items);
        if (!force && !_hotkeysPausedForRecording &&
            string.Equals(_registeredHotkeysSignature, signature, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_hotkeysPausedForRecording)
        {
            _registeredHotkeysSignature = string.Empty;
            _globalHotkeyService.Unregister();
            return;
        }

        _registeredHotkeysSignature = signature;

        var descriptors = new List<HotkeyDescriptor>(items.Count);
        var invalidResults = new List<HotkeyRegistrationResult>();

        foreach (var raw in items)
        {
            if (HotkeyParser.TryParse(raw, out var descriptor))
            {
                descriptors.Add(descriptor);
            }
            else if (!string.IsNullOrWhiteSpace(raw))
            {
                invalidResults.Add(new HotkeyRegistrationResult(
                    raw.Trim(),
                    IsRegistered: false,
                    Win32ErrorCode: 0,
                    ErrorReasonKey: "studio.triggers.hotkeyInvalid"));
            }
        }

        var synced = _globalHotkeyService.SyncHotkeys(_messageWindow.Handle, descriptors);
        if (invalidResults.Count == 0)
        {
            _lastHotkeyResults = synced;
        }
        else
        {
            var combined = new List<HotkeyRegistrationResult>(synced.Count + invalidResults.Count);
            combined.AddRange(synced);
            combined.AddRange(invalidResults);
            _lastHotkeyResults = combined;
        }
    }

    private void SyncAutoStartIfChanged(bool enabled)
    {
        if (_autoStartService is null || _lastAutoStartEnabled == enabled)
        {
            return;
        }

        _lastAutoStartEnabled = enabled;
        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            _autoStartService.SetEnabled(enabled, exePath);
        }
    }

    private async Task RunSmokeCycleAsync()
    {
        if (_overlayManager is null)
        {
            return;
        }

        try
        {
            for (var cycle = 0; cycle < 3; cycle++)
            {
                _overlayManager.Show();
                await Task.Delay(140);

                if (cycle == 0 && _overlayManager.Config.RootMenu.Slices.Count > 3 &&
                    _overlayManager.Config.RootMenu.Slices[3].ActionType == ActionType.Submenu)
                {
                    _overlayManager.ViewModel.InvokeSlot(3);
                    await Task.Delay(140);
                    _overlayManager.ViewModel.GoBack();
                    await Task.Delay(120);
                }

                _overlayManager.Hide();
                await Task.Delay(120);
            }

            TrimIdleWorkingSet();
            _logger?.Info("SMOKE_CYCLES_DONE");
        }
        catch (Exception ex)
        {
            _logger?.Error("Smoke cycle failed.", ex);
        }
    }

    private async Task RunScreenshotCaptureAsync(string outputDir)
    {
        if (_overlayManager is null || _config is null || _layoutEngine is null || _monitorService is null || _configStore is null)
        {
            Shutdown(1);
            return;
        }

        try
        {
            Directory.CreateDirectory(outputDir);
            var originalConfig = _config.DeepClone();
            var originalLang = _localizationService?.ConfiguredLanguage ?? "auto";

            // 1. RadialWheel (Cyber Cyan, 0ms instant mode)
            var wheelCfg = originalConfig.DeepClone();
            wheelCfg.Display.MonitorMode = MonitorMode.CursorMonitor;
            wheelCfg.Display.Placement = OverlayPlacement.CenteredOnMonitor;
            wheelCfg.Display.DisableAllAnimations = true;
            wheelCfg.Layout = BuiltInPresets.LayoutPresets[0].Layout.Clone();
            wheelCfg.Theme = BuiltInPresets.ThemePresets[0].Theme.Clone();
            _overlayManager.ApplyConfig(wheelCfg);
            _overlayManager.Show();
            await Task.Delay(220);
            var wheelWin = Windows.OfType<OverlayWindow>().FirstOrDefault(w => w.IsVisible);
            if (wheelWin is not null)
            {
                wheelWin.Canvas.HoveredSlotIndex = 0;
                wheelWin.Canvas.RefreshVisuals();
                await Task.Delay(60);
                CaptureOverlayWindow(wheelWin, Path.Combine(outputDir, "overlay-radial-wheel.png"));
            }
            _overlayManager.Hide();
            await Task.Delay(100);

            // 2. EdgeArc (Left Edge Fan)
            var arcCfg = originalConfig.DeepClone();
            arcCfg.Display.MonitorMode = MonitorMode.CursorMonitor;
            arcCfg.Display.DisableAllAnimations = true;
            arcCfg.Layout = BuiltInPresets.LayoutPresets[2].Layout.Clone();
            arcCfg.Theme = BuiltInPresets.ThemePresets[1].Theme.Clone();
            _overlayManager.ApplyConfig(arcCfg);
            _overlayManager.Show();
            await Task.Delay(220);
            var arcWin = Windows.OfType<OverlayWindow>().FirstOrDefault(w => w.IsVisible);
            if (arcWin is not null)
            {
                arcWin.Canvas.HoveredSlotIndex = 2;
                arcWin.Canvas.RefreshVisuals();
                await Task.Delay(60);
                CaptureOverlayWindow(arcWin, Path.Combine(outputDir, "overlay-edge-arc.png"));
            }
            _overlayManager.Hide();
            await Task.Delay(100);

            // 3. EdgeBar (Bottom Circle Bar)
            var barCfg = originalConfig.DeepClone();
            barCfg.Display.MonitorMode = MonitorMode.CursorMonitor;
            barCfg.Display.DisableAllAnimations = true;
            barCfg.Layout = BuiltInPresets.LayoutPresets[3].Layout.Clone();
            barCfg.Theme = BuiltInPresets.ThemePresets[0].Theme.Clone();
            _overlayManager.ApplyConfig(barCfg);
            _overlayManager.Show();
            await Task.Delay(220);
            var barWin = Windows.OfType<OverlayWindow>().FirstOrDefault(w => w.IsVisible);
            if (barWin is not null)
            {
                barWin.Canvas.HoveredSlotIndex = 1;
                barWin.Canvas.RefreshVisuals();
                await Task.Delay(60);
                CaptureOverlayWindow(barWin, Path.Combine(outputDir, "overlay-edge-bar.png"));
            }
            _overlayManager.Hide();
            await Task.Delay(100);

            // 4. Redesigned 3-Column Studio — all 5 sections in EN and live-switched RU
            var previewConfig = originalConfig.DeepClone();
            previewConfig.Display.DisableAllAnimations = true;
            if (previewConfig.Activation.CustomHotkeys.Count == 0)
            {
                previewConfig.Activation.CustomHotkeys.Add("Alt+Q");
            }

            var vm = new SettingsViewModel(
                previewConfig,
                _layoutEngine,
                _monitorService,
                _configStore,
                _overlayManager.IconResolver,
                taskbarAppsDiscovery: _taskbarAppsDiscovery,
                localization: _localizationService,
                sliceValidator: _sliceTargetValidator,
                portabilityService: _portabilityService,
                getHotkeyStatuses: () => [new HotkeyRegistrationResult("Alt+Q", true)],
                windowPositioner: _windowPositioner,
                logFilePath: _logger?.LogFilePath);

            var settingsWin = new SettingsWindow(vm);
            settingsWin.Show();

            _localizationService?.SetLanguage("en");
            for (var section = 0; section < 5; section++)
            {
                vm.ActiveTabIndex = section;
                await Task.Delay(200);
                CaptureWpfWindow(settingsWin, Path.Combine(outputDir, $"studio-en-{section + 1}.png"));
            }

            _localizationService?.SetLanguage("ru");
            for (var section = 0; section < 5; section++)
            {
                vm.ActiveTabIndex = section;
                await Task.Delay(200);
                CaptureWpfWindow(settingsWin, Path.Combine(outputDir, $"studio-ru-{section + 1}.png"));
            }

            settingsWin.Close();
            _localizationService?.SetLanguage(originalLang);
            _logger?.Info($"SCREENSHOTS_CAPTURED dir={outputDir}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            _logger?.Error("Screenshot capture failed.", ex);
            Shutdown(1);
        }
    }

    private void ObserveOverlayWindows()
    {
        foreach (var win in Windows.OfType<OverlayWindow>())
        {
            if (_observedOverlayWindows.Add(win))
            {
                win.IsVisibleChanged += OnOverlayWindowIsVisibleChanged;
            }
        }
    }

    private void OnOverlayWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && _overlayManager is not null && !_overlayManager.IsVisible)
        {
            ScheduleIdleMemoryTrim();
        }
    }

    private void ScheduleIdleMemoryTrim()
    {
        if (_cleanedUp)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (!_cleanedUp && (_overlayManager is null || !_overlayManager.IsVisible) && _settingsWindow is null)
            {
                TrimIdleWorkingSet();
            }
        });
    }

    private static void TrimIdleWorkingSet()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            using var current = Process.GetCurrentProcess();
            _ = SetProcessWorkingSetSize(current.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Best-effort idle working set trim.
        }
    }

    private static void CaptureOverlayWindow(OverlayWindow window, string filePath)
    {
        window.UpdateLayout();
        var canvas = window.Canvas;
        canvas.UpdateLayout();

        var dpi = VisualTreeHelper.GetDpi(window);
        var widthDip = Math.Max(1.0, canvas.ActualWidth > 0 ? canvas.ActualWidth : window.Width);
        var heightDip = Math.Max(1.0, canvas.ActualHeight > 0 ? canvas.ActualHeight : window.Height);
        var widthPx = Math.Max(1, (int)Math.Ceiling(widthDip * dpi.DpiScaleX));
        var heightPx = Math.Max(1, (int)Math.Ceiling(heightDip * dpi.DpiScaleY));

        var canvasRtb = new RenderTargetBitmap(widthPx, heightPx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        canvasRtb.Render(canvas);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(8, 13, 24)),
                null,
                new Rect(0, 0, widthDip, heightDip));
            dc.DrawImage(canvasRtb, new Rect(0, 0, widthDip, heightDip));
        }

        var finalRtb = new RenderTargetBitmap(widthPx, heightPx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        finalRtb.Render(dv);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(finalRtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    private static void CaptureWpfWindow(Window window, string filePath)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var rtb = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        _winKeyHookService?.ResetState();
    }

    private void OnUnhandledDomainException(object sender, UnhandledExceptionEventArgs e)
    {
        HandleFatalCrash("Unhandled domain exception.", e.ExceptionObject as Exception);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        HandleFatalCrash("Unhandled dispatcher exception.", e.Exception);
        e.Handled = true;
        Shutdown(1);
    }

    private void HandleFatalCrash(string context, Exception? ex)
    {
        _logger?.Error(context, ex);
        CleanupAll();

        var crashPath = WriteCrashReport(context, ex);
        if (!_isAutomationMode)
        {
            try
            {
                var loc = LocalizationManager.Instance;
                var title = loc.Get("errors.crashTitle");
                var body = loc.Format("errors.crashBody", crashPath);
                MessageBox.Show(body, title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // Ignore UI dialog failures during crash handling.
            }
        }
    }

    private string WriteCrashReport(string context, Exception? ex)
    {
        var dir = _configStore?.ConfigDirectory
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CyberLaunch");
        var fileName = $"crash-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log";
        var path = Path.Combine(dir, fileName);

        try
        {
            Directory.CreateDirectory(dir);
            var sb = new StringBuilder();
            sb.AppendLine($"Timestamp: {DateTimeOffset.Now:O}");
            sb.AppendLine($"AppVersion: {typeof(App).Assembly.GetName().Version}");
            sb.AppendLine($"OS: {Environment.OSVersion}");
            sb.AppendLine($"Context: {context}");
            sb.AppendLine();
            sb.AppendLine(ex?.ToString() ?? "(no exception details)");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch
        {
            return _logger?.LogFilePath ?? path;
        }

        return path;
    }

    private void CleanupAll()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;

        try
        {
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledDomainException;
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
        }
        catch
        {
            // Ignore event unsubscription failures during shutdown.
        }

        try { _winKeyHookService?.Dispose(); } catch { }
        try { _globalHotkeyService?.Dispose(); } catch { }
        try { _mouseButtonHookService?.Dispose(); } catch { }

        if (_settingsWindow is not null)
        {
            try
            {
                _settingsWindow.Closed -= OnSettingsWindowClosed;
                _settingsWindow.Close();
            }
            catch { }
            _settingsWindow = null;
        }

        foreach (var win in _observedOverlayWindows)
        {
            try { win.IsVisibleChanged -= OnOverlayWindowIsVisibleChanged; } catch { }
        }
        _observedOverlayWindows.Clear();

        if (_overlayManager is not null)
        {
            try
            {
                _overlayManager.ActionFailed -= OnOverlayActionFailed;
                _overlayManager.OpenSettingsRequested -= OnOverlayOpenSettingsRequested;
                _overlayManager.Dispose();
            }
            catch { }
        }

        try { _trayIconController?.Dispose(); } catch { }

        if (_messageWindow is not null)
        {
            try
            {
                _messageWindow.RemoveHook(WndProc);
                _messageWindow.Dispose();
            }
            catch { }
            _messageWindow = null;
        }

        try { _monitorService?.Dispose(); } catch { }

        if (_wakeWaitHandle is not null)
        {
            try { _wakeWaitHandle.Unregister(_wakeEvent); } catch { }
            _wakeWaitHandle = null;
        }

        if (_wakeEvent is not null)
        {
            try { _wakeEvent.Dispose(); } catch { }
            _wakeEvent = null;
        }

        if (_singleInstanceMutex is not null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            try { _singleInstanceMutex.Dispose(); } catch { }
            _singleInstanceMutex = null;
        }
    }
}
