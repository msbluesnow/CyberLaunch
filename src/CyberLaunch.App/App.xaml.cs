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
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.App.Search;
using CyberLaunch.App.Settings;
using CyberLaunch.App.Tray;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Localization;
using CyberLaunch.Core.Platform;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Display;
using CyberLaunch.Platform.Input;
using CyberLaunch.Platform.Search;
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
    private const long IdleMemoryTrimThresholdBytes = 68L * 1024L * 1024L;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(nint hProcess, nint dwMinimumWorkingSetSize, nint dwMaximumWorkingSetSize);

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
    private IInstalledAppsProvider? _installedAppsProvider;
    private IFileSearchProvider? _everythingProvider;
    private IFileSearchProvider? _windowsSearchProvider;
    private IKeyboardLayoutConverter? _keyboardLayoutConverter;
    private ISearchHistoryStore? _searchHistoryStore;
    private IHybridSearchEngine? _searchEngine;
    private IconCacheService? _searchIconCache;
    private SearchManager? _searchManager;
    private IAutoStartService? _autoStartService;
    private IParametricLayoutEngine? _layoutEngine;
    private IWinKeyHookService? _winKeyHookService;
    private IGlobalHotkeyService? _globalHotkeyService;
    private IMouseButtonHookService? _mouseButtonHookService;
    private OverlayManager? _overlayManager;
    private TrayIconController? _trayIconController;
    private HwndSource? _messageWindow;
    private SettingsWindow? _settingsWindow;
    private DispatcherTimer? _configSaveTimer;
    private AppConfig? _pendingConfigSave;

    private string _registeredHotkeysSignature = string.Empty;
    private IReadOnlyList<HotkeyRegistrationResult> _lastHotkeyResults = [];
    private IReadOnlyList<HotkeyRegistrationResult> _lastSearchHotkeyResults = [];
    private bool _hotkeysPausedForRecording;
    private bool? _lastAutoStartEnabled;
    private bool _isAutomationMode;
    private bool _idleTrimScheduled;
    private bool _idleTrimForcePending;
    private bool _cleanedUp;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startupTimer = Stopwatch.StartNew();
        var args = e.Args ?? [];
        var isBackground = args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase));
        var isSmokeCycle = args.Any(a => string.Equals(a, "--smoke-cycle", StringComparison.OrdinalIgnoreCase));
        var captureDir = ParseArgValue(args, "--capture-screenshots");
        var demoCaptureDir = ParseArgValue(args, "--demo-screenshots");
        _isAutomationMode = isSmokeCycle || !string.IsNullOrEmpty(captureDir) || !string.IsNullOrEmpty(demoCaptureDir);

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
        SessionEnding += OnSessionEnding;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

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
            _installedAppsProvider = new InstalledAppsProvider(_logger);
            _everythingProvider = new EverythingIpcProvider(_logger);
            _windowsSearchProvider = new WindowsSearchProvider(_logger);
            _keyboardLayoutConverter = new WindowsKeyboardLayoutConverter(_logger);
            _searchHistoryStore = new SearchHistoryStore(Path.Combine(_configStore.ConfigDirectory, "search-history.json"));
            _searchEngine = new HybridSearchEngine(
                _installedAppsProvider,
                [_everythingProvider, _windowsSearchProvider],
                _localizationService,
                _keyboardLayoutConverter);
            _searchIconCache = new IconCacheService(_iconExtractor, _logger);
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
            _overlayManager.SearchRequested += OnOverlaySearchRequested;
            _overlayManager.Hidden += OnOverlayHidden;
            _overlayManager.ActionInvoked += OnOverlayActionInvoked;
            _overlayManager.ActionFailed += OnOverlayActionFailed;

            _searchManager = new SearchManager(
                _config,
                _searchEngine,
                _shellLauncher,
                _monitorService,
                _windowPositioner,
                _searchIconCache,
                _searchHistoryStore,
                _logger,
                Dispatcher);
            _searchManager.PinToWheelRequested += OnSearchPinToWheelRequested;
            _searchManager.ActionFailed += OnSearchActionFailed;
            _searchManager.Hidden += OnSearchHidden;

            _messageWindow = CreateMessageWindow();

            _winKeyHookService = new WinKeyHookService(_logger);
            _winKeyHookService.IsEnabled = _config.Activation.InterceptWinKey;
            _winKeyHookService.WinKeyTapped += OnTriggerToggleRequested;
            _winKeyHookService.Install();

            _globalHotkeyService = new GlobalHotkeyService(_logger);
            _globalHotkeyService.HotkeyPressed += OnTriggerToggleRequested;
            _globalHotkeyService.SearchHotkeyPressed += OnSearchHotkeyToggleRequested;
            ApplyCustomHotkeys(_config.Activation.CustomHotkeys, _config.Search.Enabled ? _config.Search.Hotkeys : [], force: true);

            _mouseButtonHookService = new MouseButtonHookService(_logger);
            _mouseButtonHookService.ActiveButton = _config.Activation.MouseSideButton;
            _mouseButtonHookService.SideButtonPressed += OnTriggerToggleRequested;
            _mouseButtonHookService.Install();

            _trayIconController = new TrayIconController(_config.Activation.InterceptWinKey);
            _trayIconController.OpenMenuRequested += (_, _) => ShowOverlayAndObserve();
            _trayIconController.OpenSearchRequested += (_, _) => ShowSearchPalette();
            _trayIconController.OpenSettingsRequested += (_, _) => OpenSettingsWindow(null, -1);
            _trayIconController.ReloadConfigRequested += (_, _) => ReloadConfigFromDisk();
            _trayIconController.ToggleWinHookRequested += (_, _) => ToggleWinKeyHook();
            _trayIconController.ExitRequested += (_, _) => Shutdown(0);

            if (!_isAutomationMode)
            {
                SyncAutoStartIfChanged(_config.Activation.AutoStartWithWindows);
            }

            startupTimer.Stop();
            _logger.Info(FormattableString.Invariant($"COLD_START_MS={startupTimer.Elapsed.TotalMilliseconds:F2}"));
            _logger.Flush();

            if (isSmokeCycle)
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, RunSmokeCycleAsync);
            }
            else if (!string.IsNullOrEmpty(captureDir))
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => RunScreenshotCaptureAsync(captureDir));
            }
            else if (!string.IsNullOrEmpty(demoCaptureDir))
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => RunDemoScreenshotCaptureAsync(demoCaptureDir));
            }
            else
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    if (!_cleanedUp)
                    {
                        _overlayManager?.PrewarmIconsAsync();
                    }
                });

                if (!isBackground)
                {
                    _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                    {
                        ShowOverlayAndObserve();
                        _logger?.Info("Overlay shown on interactive launch.");
                    });
                }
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

        _searchManager?.Hide();
        _overlayManager.Show();
    }

    private void ShowSearchPalette()
    {
        if (_cleanedUp || _searchManager is null || _config is null || !_config.Search.Enabled)
        {
            return;
        }

        _overlayManager?.Hide();
        _searchManager.Show();
        _logger?.Info("Quick Search palette opened.");
    }

    private void OnOverlaySearchRequested(object? sender, EventArgs e)
    {
        if (_cleanedUp)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, ShowSearchPalette);
    }

    private void OnSearchHotkeyToggleRequested(object? sender, EventArgs e)
    {
        if (_cleanedUp || _searchManager is null || _hotkeysPausedForRecording || _config is null || !_config.Search.Enabled)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            ToggleSearchWithLogging();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, ToggleSearchWithLogging);
        }
    }

    private void ToggleSearchWithLogging()
    {
        if (_cleanedUp || _searchManager is null || _hotkeysPausedForRecording || _config is null || !_config.Search.Enabled)
        {
            return;
        }

        var wasVisible = _searchManager.IsVisible;
        if (!wasVisible)
        {
            _overlayManager?.Hide();
        }

        _searchManager.Toggle();
        _logger?.Info(wasVisible ? "Quick Search hidden by hotkey." : "Quick Search opened by hotkey.");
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
        if (!wasVisible)
        {
            _searchManager?.Hide();
        }

        _overlayManager.Toggle();
        _logger?.Info(wasVisible ? "Overlay hidden by trigger." : "Overlay opened by trigger.");
    }

    private void OnOverlayHidden(object? sender, EventArgs e) => ScheduleIdleMemoryTrim();

    private void OnOverlayActionInvoked(object? sender, ActionExecutionResult e) => ScheduleIdleMemoryTrim();

    private void OnSearchHidden(object? sender, EventArgs e) => ScheduleIdleMemoryTrim();

    private void OnSearchPinToWheelRequested(object? sender, SearchPinRequestedEventArgs e)
    {
        if (_cleanedUp || _config is null)
        {
            e.Outcome = SearchPinOutcome.Failed;
            return;
        }

        var slices = _config.RootMenu.Slices;
        var emptyIndex = -1;
        for (var i = 0; i < slices.Count; i++)
        {
            if (slices[i].ActionType == ActionType.Empty)
            {
                emptyIndex = i;
                break;
            }
        }

        var pinnedSlice = e.Slice.Clone();
        if (emptyIndex >= 0)
        {
            slices[emptyIndex] = pinnedSlice;
        }
        else if (slices.Count < ConfigValidator.MaxSlices)
        {
            slices.Add(pinnedSlice);
        }
        else
        {
            e.Outcome = SearchPinOutcome.WheelFull;
            return;
        }

        ApplyAndSaveConfig(_config);
        e.Outcome = SearchPinOutcome.Pinned;
        _logger?.Info($"Pinned '{pinnedSlice.Label}' from Quick Search to wheel.");
    }

    private void OnSearchActionFailed(object? sender, SearchActionFailedEventArgs e)
    {
        if (_cleanedUp)
        {
            return;
        }

        SurfaceLaunchError(e.Item.Title, e.Item.Target, e.Result, onBalloonClick: null);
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

        SurfaceLaunchError(
            e.Item.Label,
            e.Item.Target,
            e.Result,
            () => Dispatcher.BeginInvoke(() => OpenSettingsWindow(e.MenuPath, e.SlotIndex)));
    }

    private void SurfaceLaunchError(string rawLabel, string rawTarget, ActionExecutionResult result, Action? onBalloonClick)
    {
        var loc = LocalizationManager.Instance;
        var label = string.IsNullOrWhiteSpace(rawLabel) ? loc.Get("defaults.untitled") : rawLabel;
        var target = string.IsNullOrWhiteSpace(result.Target) ? rawTarget : result.Target;

        var title = loc.Format("tray.launchErrorTitle", label);
        var body = result.FailureKind switch
        {
            ActionFailureKind.TargetNotFound => loc.Format("tray.launchErrorNotFound", target),
            ActionFailureKind.AccessDenied => loc.Format("tray.launchErrorAccessDenied", target),
            _ => loc.Format("tray.launchErrorGeneric", result.ErrorMessage ?? target)
        };

        _logger?.Warn($"Surfacing launch error for '{label}': {result.FailureKind} ({result.ErrorMessage})");

        if (!_isAutomationMode)
        {
            _trayIconController?.ShowErrorBalloon(title, body, onBalloonClick);
        }
    }

    private void OpenSettingsWindow(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        if (_cleanedUp || _config is null || _layoutEngine is null || _monitorService is null || _configStore is null || _overlayManager is null)
        {
            return;
        }

        _overlayManager.Hide();
        _searchManager?.Hide();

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
            onConfigChanged: cfg => ApplyAndSaveConfig(cfg, debounceDiskWrite: true),
            onShowPreviewOnDesktop: () => Dispatcher.BeginInvoke(ShowOverlayAndObserve),
            onConfigReloaded: null,
            taskbarAppsDiscovery: _taskbarAppsDiscovery,
            localization: _localizationService,
            sliceValidator: _sliceTargetValidator,
            portabilityService: _portabilityService,
            getHotkeyStatuses: () => _lastHotkeyResults,
            setHotkeyRecordingPaused: SetHotkeyRecordingPaused,
            windowPositioner: _windowPositioner,
            logFilePath: _logger?.LogFilePath,
            getSearchHotkeyStatuses: () => _lastSearchHotkeyResults,
            isEverythingAvailable: () => _searchEngine?.IsEverythingAvailable ?? false);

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

        FlushPendingConfigSave();
        ScheduleIdleMemoryTrim(force: true);
    }

    private void ApplyAndSaveConfig(AppConfig updatedConfig) =>
        ApplyAndSaveConfig(updatedConfig, debounceDiskWrite: false);

    private void ApplyAndSaveConfig(AppConfig updatedConfig, bool debounceDiskWrite)
    {
        if (_cleanedUp || _configStore is null || _overlayManager is null)
        {
            return;
        }

        _config = ConfigValidator.Normalize(updatedConfig, _localizationService);
        if (debounceDiskWrite)
        {
            ScheduleDebouncedConfigSave(_config);
        }
        else
        {
            CancelPendingConfigSave();
            _configStore.Save(_config);
        }

        if (_localizationService is not null &&
            !string.Equals(_localizationService.ConfiguredLanguage, _config.UiLanguage, StringComparison.OrdinalIgnoreCase))
        {
            _localizationService.SetLanguage(_config.UiLanguage);
        }

        _overlayManager.ApplyConfig(_config);
        _searchManager?.ApplyConfig(_config);

        if (!_config.Search.Enabled)
        {
            _searchManager?.Hide();
        }

        if (_winKeyHookService is not null && !_hotkeysPausedForRecording)
        {
            _winKeyHookService.IsEnabled = _config.Activation.InterceptWinKey;
        }

        _trayIconController?.SetWinHookChecked(_config.Activation.InterceptWinKey);

        if (_mouseButtonHookService is not null)
        {
            _mouseButtonHookService.ActiveButton = _config.Activation.MouseSideButton;
        }

        ApplyCustomHotkeys(
            _config.Activation.CustomHotkeys,
            _config.Search.Enabled ? _config.Search.Hotkeys : [],
            force: false);
        SyncAutoStartIfChanged(_config.Activation.AutoStartWithWindows);
    }

    private void ScheduleDebouncedConfigSave(AppConfig config)
    {
        _pendingConfigSave = config;
        if (_configSaveTimer is null)
        {
            _configSaveTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _configSaveTimer.Tick += OnConfigSaveTimerTick;
        }

        _configSaveTimer.Stop();
        _configSaveTimer.Start();
    }

    private void OnConfigSaveTimerTick(object? sender, EventArgs e)
    {
        _configSaveTimer?.Stop();
        var pending = _pendingConfigSave;
        _pendingConfigSave = null;
        if (pending is not null && _configStore is not null)
        {
            try
            {
                _configStore.Save(pending);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Debounced config save failed: {ex.Message}");
            }
        }
    }

    private void FlushPendingConfigSave()
    {
        _configSaveTimer?.Stop();
        var pending = _pendingConfigSave;
        _pendingConfigSave = null;
        if (pending is not null && _configStore is not null)
        {
            try
            {
                _configStore.Save(pending);
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Failed flushing pending config save: {ex.Message}");
            }
        }
    }

    private void CancelPendingConfigSave()
    {
        _configSaveTimer?.Stop();
        _pendingConfigSave = null;
    }

    private void ReloadConfigFromDisk()
    {
        if (_cleanedUp || _configStore is null)
        {
            return;
        }

        try
        {
            CancelPendingConfigSave();
            var reloaded = _configStore.Load();
            _overlayManager?.ClearIconCache();
            ApplyAndSaveConfig(reloaded, debounceDiskWrite: false);
            _searchEngine?.InvalidateAppCache();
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

            ApplyCustomHotkeys(
                _config.Activation.CustomHotkeys,
                _config.Search.Enabled ? _config.Search.Hotkeys : [],
                force: true);
            _settingsWindow?.ViewModel.RefreshHotkeyStatuses();
        }
    }

    private void ApplyCustomHotkeys(
        IReadOnlyList<string>? wheelHotkeys,
        IReadOnlyList<string>? searchHotkeys,
        bool force)
    {
        if (_globalHotkeyService is null || _messageWindow is null || _messageWindow.Handle == nint.Zero)
        {
            return;
        }

        var wheelItems = wheelHotkeys ?? [];
        var searchItems = searchHotkeys ?? [];
        var signature = $"{string.Join("|", wheelItems)}##{string.Join("|", searchItems)}";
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

        var (wheelDescriptors, wheelInvalid) = ParseHotkeyList(wheelItems);
        var (searchDescriptors, searchInvalid) = ParseHotkeyList(searchItems);

        var synced = _globalHotkeyService.SyncHotkeyGroups(_messageWindow.Handle, wheelDescriptors, searchDescriptors);
        _lastHotkeyResults = CombineResults(synced.WheelResults, wheelInvalid);
        _lastSearchHotkeyResults = CombineResults(synced.SearchResults, searchInvalid);
    }

    private static (List<HotkeyDescriptor> Valid, List<HotkeyRegistrationResult> Invalid) ParseHotkeyList(IReadOnlyList<string> rawList)
    {
        var valid = new List<HotkeyDescriptor>(rawList.Count);
        var invalid = new List<HotkeyRegistrationResult>();

        foreach (var raw in rawList)
        {
            if (HotkeyParser.TryParse(raw, out var descriptor))
            {
                valid.Add(descriptor);
            }
            else if (!string.IsNullOrWhiteSpace(raw))
            {
                invalid.Add(new HotkeyRegistrationResult(
                    raw.Trim(),
                    IsRegistered: false,
                    Win32ErrorCode: 0,
                    ErrorReasonKey: "studio.triggers.hotkeyInvalid"));
            }
        }

        return (valid, invalid);
    }

    private static IReadOnlyList<HotkeyRegistrationResult> CombineResults(
        IReadOnlyList<HotkeyRegistrationResult> synced,
        List<HotkeyRegistrationResult> invalid)
    {
        if (invalid.Count == 0)
        {
            return synced;
        }

        var combined = new List<HotkeyRegistrationResult>(synced.Count + invalid.Count);
        combined.AddRange(synced);
        combined.AddRange(invalid);
        return combined;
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

                if (cycle == 0)
                {
                    var subIdx = _overlayManager.Config.RootMenu.Slices.FindIndex(s => s.ActionType == ActionType.Submenu);
                    if (subIdx >= 0)
                    {
                        _overlayManager.ViewModel.InvokeSlot(subIdx);
                        await Task.Delay(140);
                        _overlayManager.ViewModel.GoBack();
                        await Task.Delay(120);
                    }
                }

                _overlayManager.Hide();
                await Task.Delay(120);
            }

            if (_searchManager is not null && _config?.Search.Enabled == true)
            {
                _searchManager.Show();
                await Task.Delay(140);
                _searchManager.Hide();
                await Task.Delay(120);
            }

            TrimIdleWorkingSet(force: true);
            _logger?.Info("SMOKE_CYCLES_DONE");
            _logger?.Flush();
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

            // 1. CircularWheel (6 slices)
            await CaptureWheelSampleAsync(
                originalConfig,
                LayoutMode.CircularWheel,
                sliceCount: 6,
                cornerRadius: 10,
                themePresetIndex: 0,
                Path.Combine(outputDir, "overlay-circular-6.png"));

            // 1b. Main hub hover cue (center hover displays "Search" / "Поиск" without tiny magnifying-glass button)
            var hubCueCfg = originalConfig.DeepClone();
            hubCueCfg.Display.MonitorMode = MonitorMode.CursorMonitor;
            hubCueCfg.Display.Placement = OverlayPlacement.CenteredOnMonitor;
            hubCueCfg.Display.DisableAllAnimations = true;
            hubCueCfg.Search.Enabled = true;
            hubCueCfg.Layout.Mode = LayoutMode.CircularWheel;
            hubCueCfg.Theme = BuiltInPresets.ThemePresets[0].Theme.Clone();
            hubCueCfg.RootMenu = BuildSampleMenuForCount(originalConfig.RootMenu, 6);
            _localizationService?.SetLanguage("en");
            _overlayManager.ApplyConfig(hubCueCfg);
            _overlayManager.Show();
            await Task.Delay(180);
            var hubCueWin = Windows.OfType<OverlayWindow>().FirstOrDefault(w => w.IsVisible);
            if (hubCueWin is not null)
            {
                hubCueWin.Canvas.HoveredSlotIndex = -1;
                hubCueWin.Canvas.SetHoveredHubRegionForCapture(HitRegionKind.CenterHub);
                await Task.Delay(60);
                CaptureOverlayWindow(hubCueWin, Path.Combine(outputDir, "overlay-hub-search-hover.png"));
            }
            _overlayManager.Hide();
            await Task.Delay(80);

            // 2. AdaptivePolygon showcase across key N = 3, 4, 5, 6, 8, 10, 12
            int[] polyCounts = [3, 4, 5, 6, 8, 10, 12];
            for (var idx = 0; idx < polyCounts.Length; idx++)
            {
                var n = polyCounts[idx];
                await CaptureWheelSampleAsync(
                    originalConfig,
                    LayoutMode.AdaptivePolygon,
                    sliceCount: n,
                    cornerRadius: n == 6 ? 4 : 8,
                    themePresetIndex: n is 6 or 12 ? 0 : (n == 8 ? 1 : 0),
                    Path.Combine(outputDir, $"overlay-poly-{n}.png"));
            }

            // 3. SearchWindow (Recent History, Unified All EN & RU, File prefix mode — never mutating user's live history)
            if (_shellLauncher is not null && _searchIconCache is not null && _windowPositioner is not null)
            {
                var tempHistoryPath = Path.Combine(Path.GetTempPath(), $"cyberlaunch-shot-history-{Guid.NewGuid():N}.json");
                try
                {
                    var shotHistory = new SearchHistoryStore(tempHistoryPath);
                    shotHistory.Record(new SearchResultItem("hist-1", "Windows Terminal", "Wheel", SearchResultKind.WheelSlice, ActionType.LaunchApp, "wt.exe", VectorIconKey: "terminal", CanPinToWheel: false, CanRunAsAdmin: true));
                    shotHistory.Record(new SearchResultItem("hist-2", "PowerShell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", SearchResultKind.InstalledApp, ActionType.LaunchApp, "powershell.exe", VectorIconKey: "terminal", CanPinToWheel: true, CanRunAsAdmin: true));
                    shotHistory.Record(new SearchResultItem("hist-3", "README.md", @"C:\Users\Developer\CyberLaunch", SearchResultKind.File, ActionType.LaunchApp, @"C:\Users\Developer\CyberLaunch\README.md", CanPinToWheel: true, CanOpenLocation: true));

                    var shotFileProvider = new CaptureSampleFileProvider();
                    var shotEngine = new HybridSearchEngine(
                        new DemoInstalledAppsProvider(),
                        [shotFileProvider],
                        _localizationService,
                        _keyboardLayoutConverter);

                    var searchCfg = originalConfig.DeepClone();
                    searchCfg.Display.DisableAllAnimations = true;
                    searchCfg.Search.SaveHistory = true;
                    searchCfg.Search.MaxResults = 6;
                    searchCfg.Theme = BuiltInPresets.ThemePresets[0].Theme.Clone();

                    using var shotSearchManager = new SearchManager(
                        searchCfg,
                        shotEngine,
                        _shellLauncher,
                        _monitorService,
                        _windowPositioner,
                        _searchIconCache,
                        shotHistory,
                        _logger,
                        Dispatcher);

                    _localizationService?.SetLanguage("en");
                    shotSearchManager.Show();
                    await Task.Delay(260);

                    var searchWin = Windows.OfType<SearchWindow>().FirstOrDefault(w => w.IsVisible);
                    if (searchWin is not null && searchWin.DataContext is SearchViewModel svm)
                    {
                        CaptureWpfWindowWithBackdrop(searchWin, Path.Combine(outputDir, "search-recent.png"));

                        svm.Query = "ter";
                        await Task.Delay(340);
                        CaptureWpfWindowWithBackdrop(searchWin, Path.Combine(outputDir, "search-unified-en.png"));

                        _localizationService?.SetLanguage("ru");
                        await Task.Delay(160);
                        CaptureWpfWindowWithBackdrop(searchWin, Path.Combine(outputDir, "search-unified-ru.png"));

                        _localizationService?.SetLanguage("en");
                        svm.Query = "/cyber";
                        await Task.Delay(340);
                        CaptureWpfWindowWithBackdrop(searchWin, Path.Combine(outputDir, "search-files.png"));
                    }

                    shotSearchManager.Hide();
                    await Task.Delay(80);
                }
                finally
                {
                    try { if (File.Exists(tempHistoryPath)) File.Delete(tempHistoryPath); } catch { }
                }
            }

            // 4. Redesigned v1.1 Studio — all 5 sections in EN and live-switched RU
            var previewConfig = originalConfig.DeepClone();
            previewConfig.Display.DisableAllAnimations = true;
            previewConfig.Layout.Mode = LayoutMode.AdaptivePolygon;
            previewConfig.Layout.CornerRadiusDip = 8;
            previewConfig.Layout.ItemGapDip = 8;
            if (previewConfig.Activation.CustomHotkeys.Count == 0)
            {
                previewConfig.Activation.CustomHotkeys.Add("Alt+Q");
            }

            if (previewConfig.Search.Hotkeys.Count == 0)
            {
                previewConfig.Search.Hotkeys.Add("Alt+S");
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
                logFilePath: _logger?.LogFilePath,
                getSearchHotkeyStatuses: () => [new HotkeyRegistrationResult("Alt+S", true)],
                isEverythingAvailable: () => _searchEngine?.IsEverythingAvailable ?? false);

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

    private async Task RunDemoScreenshotCaptureAsync(string outputDir)
    {
        if (_overlayManager is null || _layoutEngine is null || _monitorService is null || _configStore is null)
        {
            Shutdown(1);
            return;
        }

        try
        {
            Directory.CreateDirectory(outputDir);
            var originalLang = _localizationService?.ConfiguredLanguage ?? "auto";
            _localizationService?.SetLanguage("en");

            var demoConfig = BuildCleanDemoConfig();

            // 1. CircularWheel (6 slices)
            await CaptureWheelSampleAsync(
                demoConfig,
                LayoutMode.CircularWheel,
                sliceCount: 6,
                cornerRadius: 10,
                themePresetIndex: 0,
                Path.Combine(outputDir, "overlay-circular-6.png"));

            // 2. AdaptivePolygon showcases (6 = Hexagonal Honeycomb, 8 = 3x3 Square Grid)
            await CaptureWheelSampleAsync(
                demoConfig,
                LayoutMode.AdaptivePolygon,
                sliceCount: 6,
                cornerRadius: 4,
                themePresetIndex: 0,
                Path.Combine(outputDir, "overlay-poly-6.png"));

            await CaptureWheelSampleAsync(
                demoConfig,
                LayoutMode.AdaptivePolygon,
                sliceCount: 8,
                cornerRadius: 8,
                themePresetIndex: 1,
                Path.Combine(outputDir, "overlay-poly-8.png"));

            // 3. SearchWindow (unified All | Apps | Files showcase with synthetic items)
            if (_shellLauncher is not null && _searchIconCache is not null && _windowPositioner is not null)
            {
                var searchCfg = demoConfig.DeepClone();
                searchCfg.Display.DisableAllAnimations = true;
                searchCfg.Theme = BuiltInPresets.ThemePresets[0].Theme.Clone();
                var demoEngine = new HybridSearchEngine(
                    new DemoInstalledAppsProvider(),
                    [new CaptureSampleFileProvider()],
                    _localizationService,
                    _keyboardLayoutConverter);
                using var demoSearchManager = new SearchManager(
                    searchCfg,
                    demoEngine,
                    _shellLauncher,
                    _monitorService,
                    _windowPositioner,
                    _searchIconCache,
                    historyStore: null,
                    _logger,
                    Dispatcher);

                demoSearchManager.Show();
                await Task.Delay(180);

                var searchWin = Windows.OfType<SearchWindow>().FirstOrDefault(w => w.IsVisible);
                if (searchWin is not null && searchWin.DataContext is SearchViewModel svm)
                {
                    svm.Query = "ter";
                    for (var wait = 0; wait < 20 && svm.Results.Count == 0; wait++)
                    {
                        await Task.Delay(50);
                    }

                    // Allow Phase-2 file results to finish merging into the unified list.
                    await Task.Delay(320);
                    CaptureWpfWindowWithBackdrop(searchWin, Path.Combine(outputDir, "search-apps.png"));
                }

                demoSearchManager.Hide();
                await Task.Delay(80);
            }

            // 4. Cyber Launch Studio (Wheel & Layout tabs in English)
            var studioConfig = demoConfig.DeepClone();
            studioConfig.Display.DisableAllAnimations = true;
            studioConfig.Layout.Mode = LayoutMode.AdaptivePolygon;
            studioConfig.Layout.CornerRadiusDip = 8;
            studioConfig.Layout.ItemGapDip = 8;
            studioConfig.RootMenu = new MenuNode
            {
                Title = "Main",
                Slices = demoConfig.RootMenu.Slices.Take(6).Select(s => s.Clone()).ToList()
            };

            var vm = new SettingsViewModel(
                studioConfig,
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
                logFilePath: null,
                getSearchHotkeyStatuses: () => [new HotkeyRegistrationResult("Alt+Space", true)],
                isEverythingAvailable: () => true);

            var settingsWin = new SettingsWindow(vm);
            settingsWin.Show();

            vm.ActiveTabIndex = 0;
            await Task.Delay(240);
            CaptureWindowContent(settingsWin, Path.Combine(outputDir, "studio-wheel.png"));

            vm.ActiveTabIndex = 1;
            await Task.Delay(240);
            CaptureWindowContent(settingsWin, Path.Combine(outputDir, "studio-layout.png"));

            settingsWin.Close();
            _localizationService?.SetLanguage(originalLang);
            _logger?.Info($"DEMO_SCREENSHOTS_CAPTURED dir={outputDir}");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            _logger?.Error("Demo screenshot capture failed.", ex);
            Shutdown(1);
        }
    }

    private static AppConfig BuildCleanDemoConfig()
    {
        var systemChildren = new List<SliceItem>
        {
            new() { Id = "demo-sys-lock", Label = "Lock", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.Lock), VectorIconKey = "shield" },
            new() { Id = "demo-sys-sleep", Label = "Sleep", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.Sleep), VectorIconKey = "system" },
            new() { Id = "demo-sys-task", Label = "Task Manager", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.TaskManager), VectorIconKey = "tools" },
            new() { Id = "demo-sys-settings", Label = "Windows Settings", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.OpenWindowsSettings), VectorIconKey = "system" },
            new() { Id = "demo-sys-run", Label = "Run Dialog", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.RunDialog), VectorIconKey = "terminal" },
            new() { Id = "demo-sys-explorer", Label = "Restart Explorer", ActionType = ActionType.SystemCommand, Target = nameof(SystemCommandKind.RestartExplorer), VectorIconKey = "folder" }
        };

        var rootSlices = new List<SliceItem>
        {
            new() { Id = "demo-1", Label = "Browser", ActionType = ActionType.OpenUrl, Target = "https://github.com/msbluesnow/CyberLaunch", VectorIconKey = "browsers", AccentOverride = "#00E5FF" },
            new() { Id = "demo-2", Label = "Files", ActionType = ActionType.OpenFolder, Target = @"C:\Windows", VectorIconKey = "folder", AccentOverride = "#38BDF8" },
            new() { Id = "demo-3", Label = "Terminal", ActionType = ActionType.LaunchApp, Target = "cmd.exe", VectorIconKey = "terminal", AccentOverride = "#34D399" },
            new() { Id = "demo-4", Label = "Code", ActionType = ActionType.LaunchApp, Target = "notepad.exe", VectorIconKey = "code", AccentOverride = "#C084FC" },
            new() { Id = "demo-5", Label = "System", ActionType = ActionType.Submenu, VectorIconKey = "system", AccentOverride = "#F59E0B", Children = systemChildren },
            new() { Id = "demo-6", Label = "Tools", ActionType = ActionType.Submenu, VectorIconKey = "tools", AccentOverride = "#FB7185", Children = [] },
            new() { Id = "demo-7", Label = "Work", ActionType = ActionType.Submenu, VectorIconKey = "work", Children = [] },
            new() { Id = "demo-8", Label = "Media", ActionType = ActionType.Submenu, VectorIconKey = "media", Children = [] },
            new() { Id = "demo-9", Label = "Games", ActionType = ActionType.Submenu, VectorIconKey = "games", Children = [] },
            new() { Id = "demo-10", Label = "Chat", ActionType = ActionType.Submenu, VectorIconKey = "chat", Children = [] },
            new() { Id = "demo-11", Label = "Security", ActionType = ActionType.Submenu, VectorIconKey = "shield", Children = [] },
            new() { Id = "demo-12", Label = "Favorites", ActionType = ActionType.Submenu, VectorIconKey = "star", Children = [] }
        };

        return new AppConfig
        {
            SchemaVersion = ConfigValidator.CurrentSchemaVersion,
            UiLanguage = "en",
            Activation = new ActivationConfig
            {
                InterceptWinKey = true,
                CustomHotkeys = ["Alt+Q"],
                MouseSideButton = MouseSideButton.None,
                SelectionMode = SelectionMode.HoverClick,
                DismissOnDeactivate = true
            },
            Search = new SearchConfig
            {
                Enabled = true,
                Hotkeys = ["Alt+Space"],
                FileSearchPrefix = "/",
                UseEverythingIpc = true,
                UseWindowsSearchFallback = true,
                MaxResults = 6
            },
            Display = new DisplayConfig
            {
                MonitorMode = MonitorMode.CursorMonitor,
                Placement = OverlayPlacement.CenteredOnMonitor,
                DisableAllAnimations = true
            },
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.AdaptivePolygon,
                OuterRadiusDip = 204,
                InnerRadiusDip = 54,
                ItemGapDip = 8,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 8,
                ActivePresetName = "Adaptive Cyber Poly"
            },
            Theme = BuiltInPresets.ThemePresets[0].Theme.Clone(),
            RootMenu = new MenuNode
            {
                Title = "Main",
                Slices = rootSlices
            }
        };
    }

    private async Task CaptureWheelSampleAsync(
        AppConfig baseConfig,
        LayoutMode mode,
        int sliceCount,
        double cornerRadius,
        int themePresetIndex,
        string filePath)
    {
        if (_overlayManager is null)
        {
            return;
        }

        var cfg = baseConfig.DeepClone();
        cfg.Display.MonitorMode = MonitorMode.CursorMonitor;
        cfg.Display.Placement = OverlayPlacement.CenteredOnMonitor;
        cfg.Display.DisableAllAnimations = true;
        cfg.Layout.Mode = mode;
        cfg.Layout.OuterRadiusDip = 204;
        cfg.Layout.InnerRadiusDip = 54;
        cfg.Layout.ItemGapDip = 8;
        cfg.Layout.AngularGapDeg = 4.0;
        cfg.Layout.CornerRadiusDip = cornerRadius;
        cfg.Layout.StartAngleOffsetDeg = 0;
        cfg.Theme = BuiltInPresets.ThemePresets[Math.Clamp(themePresetIndex, 0, BuiltInPresets.ThemePresets.Count - 1)].Theme.Clone();
        cfg.RootMenu = BuildSampleMenuForCount(baseConfig.RootMenu, sliceCount);

        _overlayManager.ApplyConfig(cfg);
        _overlayManager.Show();
        await Task.Delay(180);

        var win = Windows.OfType<OverlayWindow>().FirstOrDefault(w => w.IsVisible);
        if (win is not null)
        {
            win.Canvas.HoveredSlotIndex = 0;
            win.Canvas.RefreshVisuals();
            await Task.Delay(60);
            CaptureOverlayWindow(win, filePath);
        }

        _overlayManager.Hide();
        await Task.Delay(80);
    }

    private static MenuNode BuildSampleMenuForCount(MenuNode source, int count)
    {
        var icons = BuiltInVectorIcons.SlotIcons;
        string[] sampleAccents = ["#00E5FF", "#C084FC", "#34D399", "#F59E0B", "#38BDF8", "#FB7185"];
        var slices = new List<SliceItem>(count);

        for (var i = 0; i < count; i++)
        {
            if (i < source.Slices.Count && source.Slices[i].ActionType != ActionType.Empty)
            {
                slices.Add(source.Slices[i].Clone());
            }
            else
            {
                var iconEntry = icons[i % icons.Count];
                slices.Add(new SliceItem
                {
                    Id = $"sample-{i + 1}",
                    Label = char.ToUpperInvariant(iconEntry.Key[0]) + iconEntry.Key[1..],
                    ActionType = ActionType.Submenu,
                    VectorIconKey = iconEntry.Key,
                    AccentOverride = i % 3 == 0 ? sampleAccents[(i / 3) % sampleAccents.Length] : null,
                    Children = []
                });
            }
        }

        return new MenuNode
        {
            Title = $"N={count}",
            Slices = slices
        };
    }

    private void ScheduleIdleMemoryTrim(bool force = false)
    {
        if (_cleanedUp)
        {
            return;
        }

        if (force)
        {
            _idleTrimForcePending = true;
        }

        if (_idleTrimScheduled)
        {
            return;
        }

        _idleTrimScheduled = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var forceNow = _idleTrimForcePending;
            _idleTrimScheduled = false;
            _idleTrimForcePending = false;

            if (!_cleanedUp &&
                (_overlayManager is null || !_overlayManager.IsVisible) &&
                (_searchManager is null || !_searchManager.IsVisible) &&
                _settingsWindow is null)
            {
                TrimIdleWorkingSet(forceNow);
            }
        });
    }

    private static void TrimIdleWorkingSet(bool force = false)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            if (!force && current.WorkingSet64 <= IdleMemoryTrimThresholdBytes)
            {
                return;
            }

            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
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

    private static void CaptureWpfWindowWithBackdrop(Window window, string filePath)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var widthDip = Math.Max(1.0, window.ActualWidth);
        var heightDip = Math.Max(1.0, window.ActualHeight);
        var widthPx = Math.Max(1, (int)Math.Ceiling(widthDip * dpi.DpiScaleX));
        var heightPx = Math.Max(1, (int)Math.Ceiling(heightDip * dpi.DpiScaleY));

        var winRtb = new RenderTargetBitmap(widthPx, heightPx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        winRtb.Render(window);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(8, 13, 24)),
                null,
                new Rect(0, 0, widthDip, heightDip));
            dc.DrawImage(winRtb, new Rect(0, 0, widthDip, heightDip));
        }

        var finalRtb = new RenderTargetBitmap(widthPx, heightPx, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        finalRtb.Render(dv);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(finalRtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    private sealed class DemoInstalledAppsProvider : IInstalledAppsProvider
    {
        public IReadOnlyList<SearchResultItem> GetInstalledApps(bool forceRefresh = false) =>
        [
            new("demo-app-wt", "Windows Terminal", @"C:\Windows\System32\cmd.exe", SearchResultKind.InstalledApp, ActionType.LaunchApp, "wt.exe", VectorIconKey: "terminal", CanPinToWheel: true, CanRunAsAdmin: true),
            new("demo-app-ps", "PowerShell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", SearchResultKind.InstalledApp, ActionType.LaunchApp, "powershell.exe", VectorIconKey: "terminal", CanPinToWheel: true, CanRunAsAdmin: true),
            new("demo-app-termpad", "Text Editor", @"C:\Windows\System32\notepad.exe", SearchResultKind.InstalledApp, ActionType.LaunchApp, "notepad.exe", VectorIconKey: "code", CanPinToWheel: true, CanRunAsAdmin: true),
            new("demo-app-calc", "Calculator", @"C:\Windows\System32\calc.exe", SearchResultKind.InstalledApp, ActionType.LaunchApp, "calc.exe", VectorIconKey: "tools", CanPinToWheel: true)
        ];
    }

    private sealed class CaptureSampleFileProvider : IFileSearchProvider
    {
        public SearchBackendKind Backend => SearchBackendKind.EverythingIpc;
        public bool IsAvailable() => true;

        public Task<IReadOnlyList<SearchResultItem>> SearchAsync(string query, int maxResults, CancellationToken cancellationToken)
        {
            IReadOnlyList<SearchResultItem> items =
            [
                new("file-1", "terminal-notes.md", @"C:\Users\Developer\Documents", SearchResultKind.File, ActionType.LaunchApp, @"C:\Users\Developer\Documents\terminal-notes.md", CanPinToWheel: true, CanOpenLocation: true),
                new("file-2", "CyberLaunch.sln", @"C:\Users\Developer\CyberLaunch", SearchResultKind.File, ActionType.LaunchApp, @"C:\Users\Developer\CyberLaunch\CyberLaunch.sln", CanPinToWheel: true, CanOpenLocation: true),
                new("folder-1", "Terminals", @"C:\Users\Developer\Tools", SearchResultKind.Folder, ActionType.OpenFolder, @"C:\Users\Developer\Tools\Terminals", CanPinToWheel: true, CanOpenLocation: true)
            ];
            return Task.FromResult<IReadOnlyList<SearchResultItem>>(items.Take(maxResults).ToArray());
        }
    }

    private static void CaptureWindowContent(Window window, string filePath)
    {
        if (window.Content is FrameworkElement content)
        {
            window.UpdateLayout();
            content.UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(window);
            var widthDip = Math.Max(1.0, content.ActualWidth);
            var heightDip = Math.Max(1.0, content.ActualHeight);
            var width = Math.Max(1, (int)Math.Ceiling(widthDip * dpi.DpiScaleX));
            var height = Math.Max(1, (int)Math.Ceiling(heightDip * dpi.DpiScaleY));

            var contentRtb = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            contentRtb.Render(content);

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(
                    window.Background ?? new SolidColorBrush(Color.FromRgb(11, 16, 27)),
                    null,
                    new Rect(0, 0, widthDip, heightDip));
                dc.DrawImage(contentRtb, new Rect(0, 0, widthDip, heightDip));
            }

            var finalRtb = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            finalRtb.Render(dv);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(finalRtb));
            using var fs = File.Create(filePath);
            encoder.Save(fs);
            return;
        }

        CaptureWpfWindow(window, filePath);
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
        if (_cleanedUp)
        {
            return;
        }

        _winKeyHookService?.ResetState();

        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (!_cleanedUp)
                {
                    _overlayManager?.Hide();
                    _searchManager?.Hide();
                }
            });
            return;
        }

        if (e.Reason is SessionSwitchReason.SessionUnlock or
            SessionSwitchReason.SessionLogon or
            SessionSwitchReason.ConsoleConnect or
            SessionSwitchReason.RemoteConnect)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (_cleanedUp)
                {
                    return;
                }

                _winKeyHookService?.Reinstall();
                _mouseButtonHookService?.Reinstall();
            });
        }
    }

    private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_cleanedUp)
        {
            return;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (!_cleanedUp)
            {
                _monitorService?.NotifyDisplayChanged();
            }
        });
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (_cleanedUp)
        {
            return;
        }

        if (e.Mode == PowerModes.Suspend)
        {
            _winKeyHookService?.ResetState();
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (!_cleanedUp)
                {
                    _overlayManager?.Hide();
                    _searchManager?.Hide();
                }
            });
        }
        else if (e.Mode == PowerModes.Resume)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
            {
                if (_cleanedUp)
                {
                    return;
                }

                _winKeyHookService?.Reinstall();
                _mouseButtonHookService?.Reinstall();
            });
        }
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        CleanupAll();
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

        if (_configSaveTimer is not null)
        {
            try
            {
                _configSaveTimer.Stop();
                _configSaveTimer.Tick -= OnConfigSaveTimerTick;
            }
            catch { }
            _configSaveTimer = null;
        }

        FlushPendingConfigSave();

        try
        {
            AppDomain.CurrentDomain.UnhandledException -= OnUnhandledDomainException;
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            SessionEnding -= OnSessionEnding;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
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

        if (_overlayManager is not null)
        {
            try
            {
                _overlayManager.ActionFailed -= OnOverlayActionFailed;
                _overlayManager.ActionInvoked -= OnOverlayActionInvoked;
                _overlayManager.Hidden -= OnOverlayHidden;
                _overlayManager.SearchRequested -= OnOverlaySearchRequested;
                _overlayManager.OpenSettingsRequested -= OnOverlayOpenSettingsRequested;
                _overlayManager.Dispose();
            }
            catch { }
        }

        if (_searchManager is not null)
        {
            try
            {
                _searchManager.PinToWheelRequested -= OnSearchPinToWheelRequested;
                _searchManager.ActionFailed -= OnSearchActionFailed;
                _searchManager.Hidden -= OnSearchHidden;
                _searchManager.Dispose();
            }
            catch { }
        }

        try { _searchIconCache?.Clear(); } catch { }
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

        try { _logger?.Flush(); } catch { }
    }
}
