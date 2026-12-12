using System.Windows.Threading;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Core.Search;

namespace CyberLaunch.App.Search;

public sealed class SearchActionFailedEventArgs : EventArgs
{
    public SearchActionFailedEventArgs(SearchResultItem item, ActionExecutionResult result)
    {
        Item = item;
        Result = result;
    }

    public SearchResultItem Item { get; }
    public ActionExecutionResult Result { get; }
}

/// <summary>
/// Owns the quick-search palette. The window is created lazily on first <see cref="Show"/> and only hidden
/// afterwards, so an idle palette costs no CPU/GPU.
/// </summary>
public sealed class SearchManager : IDisposable
{
    private readonly IHybridSearchEngine _engine;
    private readonly IShellLauncher _shellLauncher;
    private readonly IMonitorService _monitorService;
    private readonly IWindowPositioner _windowPositioner;
    private readonly IconCacheService _iconCache;
    private readonly ISearchHistoryStore? _historyStore;
    private readonly ILogger? _logger;
    private readonly Dispatcher _dispatcher;

    private AppConfig _config;
    private SearchViewModel? _viewModel;
    private SearchWindow? _window;
    private bool _disposed;

    public SearchManager(
        AppConfig config,
        IHybridSearchEngine engine,
        IShellLauncher shellLauncher,
        IMonitorService monitorService,
        IWindowPositioner windowPositioner,
        IconCacheService iconCache,
        ISearchHistoryStore? historyStore = null,
        ILogger? logger = null,
        Dispatcher? dispatcher = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _shellLauncher = shellLauncher ?? throw new ArgumentNullException(nameof(shellLauncher));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        _iconCache = iconCache ?? throw new ArgumentNullException(nameof(iconCache));
        _historyStore = historyStore;
        _logger = logger;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    /// <summary>
    /// Raised when the user presses "+" on a result. Handlers append <see cref="SearchPinRequestedEventArgs.Slice"/>
    /// to the wheel and set <see cref="SearchPinRequestedEventArgs.Outcome"/> (Pinned / WheelFull).
    /// </summary>
    public event EventHandler<SearchPinRequestedEventArgs>? PinToWheelRequested;

    /// <summary>Raised when launching / opening a result failed.</summary>
    public event EventHandler<SearchActionFailedEventArgs>? ActionFailed;

    /// <summary>Raised after the palette hides (host can trim the working set).</summary>
    public event EventHandler? Hidden;

    public bool IsVisible => _window is { IsClosed: false, IsVisible: true };

    private bool IsWindowActive() =>
        _window is { IsClosed: false, IsVisible: true } window &&
        (window.IsActive || _windowPositioner.IsForegroundWindow(window.Handle));

    public void ApplyConfig(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        _config = config ?? throw new ArgumentNullException(nameof(config));
        _viewModel?.ApplyConfig(_config);

        if (_window is { IsVisible: true } window)
        {
            window.ApplyTheme(_config.Theme);
        }
    }

    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        var window = EnsureWindow();
        var monitor = ResolveMonitor();
        window.ShowPalette(monitor, _config.Display.DisableAllAnimations, _config.Theme);
    }

    public void Hide()
    {
        if (_disposed)
        {
            return;
        }

        _window?.HidePalette();
    }

    public void Toggle()
    {
        if (_disposed)
        {
            return;
        }

        if (IsVisible)
        {
            if (!IsWindowActive())
            {
                Show();
            }
            else
            {
                Hide();
            }
        }
        else
        {
            Show();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_window is not null)
        {
            _window.Hidden -= OnWindowHidden;
            _window.HidePalette();
            _window.AllowClose = true;
            _window.Close();
            _window = null;
        }

        if (_viewModel is not null)
        {
            _viewModel.ActivationRequested -= OnActivationRequested;
            _viewModel.PinRequested -= OnPinRequested;
            _viewModel.Dispose();
            _viewModel = null;
        }
    }

    private SearchWindow EnsureWindow()
    {
        if (_window is not null && !_window.IsClosed)
        {
            return _window;
        }

        if (_window is not null)
        {
            _window.Hidden -= OnWindowHidden;
            _window = null;
        }

        _viewModel ??= CreateViewModel();
        _window = new SearchWindow(_windowPositioner, _viewModel);
        _window.Hidden += OnWindowHidden;
        return _window;
    }

    private SearchViewModel CreateViewModel()
    {
        var vm = new SearchViewModel(_engine, _iconCache, _historyStore, _logger, _dispatcher);
        vm.ApplyConfig(_config);
        vm.ActivationRequested += OnActivationRequested;
        vm.PinRequested += OnPinRequested;
        return vm;
    }

    private MonitorInfo ResolveMonitor()
    {
        var display = _config.Display;
        if (display.MonitorMode == MonitorMode.PinnedMonitor)
        {
            var pinned = _monitorService.FindMonitorByDevice(display.PinnedMonitorDevice);
            if (pinned is not null)
            {
                return pinned;
            }
        }

        return _monitorService.GetMonitorAtCursor();
    }

    private void OnWindowHidden(object? sender, EventArgs e) => Hidden?.Invoke(this, EventArgs.Empty);

    private void OnPinRequested(object? sender, SearchPinRequestedEventArgs e)
    {
        try
        {
            PinToWheelRequested?.Invoke(this, e);
        }
        catch (Exception ex)
        {
            _logger?.Error($"Pin to wheel failed for '{e.Result.Title}'", ex);
            e.Outcome = SearchPinOutcome.Failed;
        }
    }

    private void OnActivationRequested(object? sender, SearchActivationEventArgs e)
    {
        // Hide first so focus returns to the previous window before the target launches.
        Hide();

        var item = e.Result;
        ActionExecutionResult result;
        try
        {
            result = e.Mode switch
            {
                SearchActivationMode.OpenContainingFolder => _shellLauncher.OpenContainingFolder(item.Target),
                SearchActivationMode.RunAsAdmin => _shellLauncher.Execute(item.ToSliceItem(), true),
                _ => _shellLauncher.Execute(item.ToSliceItem())
            };
        }
        catch (Exception ex)
        {
            _logger?.Error($"Search action failed for '{item.Title}'", ex);
            result = new ActionExecutionResult(false, ex.Message, ActionFailureKind.ExecutionError, item.Target);
        }

        if (result.Success)
        {
            _viewModel?.RecordHistoryLaunch(item);
        }
        else
        {
            _logger?.Warn($"Search result '{item.Title}' ({e.Mode}) failed: {result.ErrorMessage}");
            ActionFailed?.Invoke(this, new SearchActionFailedEventArgs(item, result));
        }
    }
}
