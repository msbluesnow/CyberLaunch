using System.Windows.Media;
using System.Windows.Threading;
using CyberLaunch.App.Localization;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Overlay;

public sealed class OverlayManager : IDisposable
{
    private readonly IParametricLayoutEngine _layoutEngine;
    private readonly IMonitorService _monitorService;
    private readonly IWindowPositioner _windowPositioner;
    private readonly IconCacheService _iconCache;
    private readonly ILogger? _logger;
    private readonly Dispatcher _dispatcher;

    private readonly List<OverlayWindow> _overlayPool = [];
    private readonly List<BackdropDimWindow> _dimPool = [];
    private readonly List<MonitorInfo> _activeMonitors = [];

    private PointPx? _sessionCursorPx;
    private int _primaryActiveIndex;
    private long _showGeneration;
    private bool _isChangingLayout;
    private bool _disposed;

    public OverlayManager(
        AppConfig config,
        IParametricLayoutEngine layoutEngine,
        IMonitorService monitorService,
        IWindowPositioner windowPositioner,
        IShellLauncher shellLauncher,
        IIconExtractor? iconExtractor,
        ILogger? logger = null,
        Dispatcher? dispatcher = null)
    {
        _layoutEngine = layoutEngine ?? throw new ArgumentNullException(nameof(layoutEngine));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        _logger = logger;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;

        _iconCache = new IconCacheService(iconExtractor, _logger);
        ViewModel = new OverlayViewModel(config, _layoutEngine, shellLauncher, _iconCache, _logger);
        ViewModel.VisualStateChanged += OnViewModelVisualStateChanged;
        ViewModel.SubmenuTransitionRequested += OnSubmenuTransitionRequested;
        ViewModel.DismissRequested += OnViewModelDismissRequested;
        ViewModel.SearchRequested += OnCanvasSearchRequested;
        ViewModel.OpenSettingsRequested += OnViewModelOpenSettingsRequested;
        ViewModel.ActionInvoked += OnViewModelActionInvoked;
        ViewModel.ActionFailed += OnViewModelActionFailed;

        _monitorService.DisplaysChanged += OnDisplaysChanged;
        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
    }

    public event EventHandler<OpenSettingsRequestedEventArgs>? OpenSettingsRequested;
    public event EventHandler? SearchRequested;
    public event EventHandler? Hidden;
    public event EventHandler<ActionExecutionResult>? ActionInvoked;
    public event EventHandler<ActionFailedEventArgs>? ActionFailed;

    public OverlayViewModel ViewModel { get; }
    public AppConfig Config => ViewModel.Config;
    public Func<SliceItem, ImageSource?> IconResolver => _iconCache.ResolveIcon;

    public void ClearIconCache() => _iconCache.Clear();

    public void PrewarmIconsAsync()
    {
        if (_disposed)
        {
            return;
        }

        var slices = Config.RootMenu.Slices.Select(s => s.Clone()).ToArray();
        _ = Task.Run(() =>
        {
            for (var i = 0; i < slices.Length; i++)
            {
                if (_disposed)
                {
                    return;
                }

                try
                {
                    _ = _iconCache.ResolveIcon(slices[i]);
                }
                catch
                {
                    // Best-effort startup prewarm.
                }
            }
        });
    }

    public bool IsVisible
    {
        get
        {
            for (var i = 0; i < _overlayPool.Count; i++)
            {
                if (!_overlayPool[i].IsClosed && _overlayPool[i].IsVisible)
                {
                    return true;
                }
            }

            return false;
        }
    }

    private bool IsAnyWindowActive()
    {
        for (var i = 0; i < _overlayPool.Count; i++)
        {
            var win = _overlayPool[i];
            if (!win.IsClosed && win.IsVisible && (win.IsActive || _windowPositioner.IsForegroundWindow(win.Handle)))
            {
                return true;
            }
        }

        return false;
    }

    public void Toggle()
    {
        if (_disposed)
        {
            return;
        }

        if (IsVisible)
        {
            if (Config.Activation.DismissOnDeactivate && !IsAnyWindowActive())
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

    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        _showGeneration++;
        _isChangingLayout = true;
        try
        {
            ViewModel.ResetToRoot();

            var cursorPx = _monitorService.GetCursorPositionPx();
            _sessionCursorPx = cursorPx;

            var (monitors, primaryIndex) = ResolveTargetMonitors(cursorPx);
            _activeMonitors.Clear();
            _activeMonitors.AddRange(monitors);
            _primaryActiveIndex = primaryIndex;

            if (_activeMonitors.Count == 0)
            {
                return;
            }

            RenderActiveMonitors(playOpenAnimation: true, allowWarpCursor: true);
        }
        finally
        {
            _isChangingLayout = false;
        }
    }

    public void Hide()
    {
        if (_disposed)
        {
            return;
        }

        var wasVisible = IsVisible;
        _showGeneration++;
        _isChangingLayout = true;
        try
        {
            for (var i = 0; i < _overlayPool.Count; i++)
            {
                _overlayPool[i].HideOverlay();
            }

            for (var i = 0; i < _dimPool.Count; i++)
            {
                _dimPool[i].HideDim();
            }

            _activeMonitors.Clear();
            _sessionCursorPx = null;
        }
        finally
        {
            _isChangingLayout = false;
        }

        if (wasVisible)
        {
            Hidden?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ApplyConfig(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        var wasVisible = IsVisible;
        ViewModel.ApplyConfig(config);

        if (wasVisible)
        {
            _isChangingLayout = true;
            try
            {
                var cursorPx = _sessionCursorPx ?? _monitorService.GetCursorPositionPx();
                var (monitors, primaryIndex) = ResolveTargetMonitors(cursorPx);
                _activeMonitors.Clear();
                _activeMonitors.AddRange(monitors);
                _primaryActiveIndex = primaryIndex;
                RenderActiveMonitors(playOpenAnimation: false, allowWarpCursor: false);
            }
            finally
            {
                _isChangingLayout = false;
            }
        }
        else if (config.Theme.BackdropDimOpacity <= 0.001)
        {
            for (var i = 0; i < _dimPool.Count; i++)
            {
                _dimPool[i].HideDim();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _monitorService.DisplaysChanged -= OnDisplaysChanged;
        LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;

        ViewModel.VisualStateChanged -= OnViewModelVisualStateChanged;
        ViewModel.SubmenuTransitionRequested -= OnSubmenuTransitionRequested;
        ViewModel.DismissRequested -= OnViewModelDismissRequested;
        ViewModel.SearchRequested -= OnCanvasSearchRequested;
        ViewModel.OpenSettingsRequested -= OnViewModelOpenSettingsRequested;
        ViewModel.ActionInvoked -= OnViewModelActionInvoked;
        ViewModel.ActionFailed -= OnViewModelActionFailed;

        for (var i = 0; i < _overlayPool.Count; i++)
        {
            var win = _overlayPool[i];
            DetachWindowEvents(win);
            win.HideOverlay();
            win.AllowClose = true;
            win.Close();
        }
        _overlayPool.Clear();

        for (var i = 0; i < _dimPool.Count; i++)
        {
            var dim = _dimPool[i];
            dim.BackdropClicked -= OnBackdropClicked;
            dim.HideDim();
            dim.AllowClose = true;
            dim.Close();
        }
        _dimPool.Clear();

        _activeMonitors.Clear();
        _iconCache.Clear();
    }

    private (List<MonitorInfo> Monitors, int PrimaryIndex) ResolveTargetMonitors(PointPx cursorPx)
    {
        var list = new List<MonitorInfo>();
        var display = Config.Display;

        switch (display.MonitorMode)
        {
            case MonitorMode.PinnedMonitor:
            {
                var target = _monitorService.FindMonitorByDevice(display.PinnedMonitorDevice)
                             ?? _monitorService.GetMonitorAtCursor();
                list.Add(target);
                return (list, 0);
            }

            case MonitorMode.AllMonitors:
            {
                var all = _monitorService.GetMonitors();
                if (all.Count == 0)
                {
                    list.Add(_monitorService.GetMonitorAtCursor());
                    return (list, 0);
                }

                list.AddRange(all);
                var cursorMonitor = _monitorService.GetMonitorAtCursor();
                var primaryIdx = 0;
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].DeviceName, cursorMonitor.DeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        primaryIdx = i;
                        break;
                    }
                }

                return (list, primaryIdx);
            }

            case MonitorMode.CursorMonitor:
            default:
            {
                list.Add(_monitorService.GetMonitorAtCursor());
                return (list, 0);
            }
        }
    }

    private void RenderActiveMonitors(bool playOpenAnimation, bool allowWarpCursor)
    {
        var geometry = ViewModel.Geometry;
        var config = ViewModel.Config;
        var dimOpacity = config.Theme.BackdropDimOpacity;
        var useDim = dimOpacity > 0.001;

        // 1. Optional backdrop dim windows ONLY when BackdropDimOpacity > 0.001
        if (useDim)
        {
            EnsureDimPoolSize(_activeMonitors.Count);
            for (var i = 0; i < _dimPool.Count; i++)
            {
                if (i < _activeMonitors.Count)
                {
                    _dimPool[i].DisableAllAnimations = config.Display.DisableAllAnimations;
                    _dimPool[i].ShowDim(_activeMonitors[i], dimOpacity);
                }
                else
                {
                    _dimPool[i].HideDim();
                }
            }
        }
        else
        {
            for (var i = 0; i < _dimPool.Count; i++)
            {
                _dimPool[i].HideDim();
            }
        }

        // 2. Synchronized OverlayWindow pool on target monitors
        EnsureOverlayPoolSize(_activeMonitors.Count);
        PointPx? warpTarget = null;

        for (var i = 0; i < _overlayPool.Count; i++)
        {
            var win = _overlayPool[i];
            if (i >= _activeMonitors.Count)
            {
                win.HideOverlay();
                continue;
            }

            var monitor = _activeMonitors[i];
            var isPrimaryWindow = i == _primaryActiveIndex;
            var cursorForMonitor = GetCursorForMonitor(monitor, config.Display.MonitorMode, isPrimaryWindow);
            var placement = _layoutEngine.ComputeWindowPlacement(
                geometry,
                config.Layout,
                config.Display,
                monitor,
                cursorForMonitor);

            ApplyViewModelToWindow(win);
            win.ShowAtPlacement(
                placement,
                geometry,
                activate: isPrimaryWindow,
                playOpenAnimation: playOpenAnimation);

            if (isPrimaryWindow && allowWarpCursor && config.Display.WarpCursorToCenter)
            {
                warpTarget = placement.WarpCursorTargetPx;
            }
        }

        if (warpTarget.HasValue)
        {
            _monitorService.SetCursorPositionPx(warpTarget.Value);
        }
    }

    private PointPx? GetCursorForMonitor(MonitorInfo monitor, MonitorMode mode, bool isPrimaryWindow)
    {
        if (_sessionCursorPx is not { } cursor)
        {
            return null;
        }

        if (mode == MonitorMode.CursorMonitor)
        {
            return cursor;
        }

        if (mode == MonitorMode.PinnedMonitor && ContainsPx(monitor.BoundsPx, cursor))
        {
            return cursor;
        }

        if (mode == MonitorMode.AllMonitors && isPrimaryWindow && ContainsPx(monitor.BoundsPx, cursor))
        {
            return cursor;
        }

        return null;
    }

    private static bool ContainsPx(RectPx rect, PointPx pt) =>
        pt.X >= rect.Left && pt.X < rect.Right && pt.Y >= rect.Top && pt.Y < rect.Bottom;

    private void ApplyViewModelToWindow(OverlayWindow window)
    {
        var config = ViewModel.Config;
        window.SelectionMode = config.Activation.SelectionMode;
        window.HoverDwellMs = config.Activation.HoverDwellMs;
        window.DismissOnDeactivate = config.Activation.DismissOnDeactivate;
        window.DisableAllAnimations = config.Display.DisableAllAnimations;
        window.ReducedMotion = config.Display.ReducedMotion || config.Display.DisableAllAnimations;

        var canvas = window.Canvas;
        canvas.IsDesignMode = false;
        canvas.ShowSearchButton = config.Search.Enabled;
        canvas.DisableAllAnimations = config.Display.DisableAllAnimations;
        canvas.MenuNode = ViewModel.CurrentMenuNode;
        canvas.Breadcrumbs = ViewModel.Breadcrumbs;
        canvas.CanGoBack = ViewModel.CanGoBack;
        canvas.LayoutConfig = ViewModel.LayoutConfig;
        canvas.ThemeConfig = ViewModel.ThemeConfig;
        canvas.Geometry = ViewModel.Geometry;
        canvas.IconResolver = ViewModel.IconResolver;
        canvas.AllowFlickRelease = config.Activation.SelectionMode == SelectionMode.FlickRelease;
        canvas.RefreshVisuals();
    }

    private void EnsureOverlayPoolSize(int required)
    {
        for (var i = _overlayPool.Count - 1; i >= 0; i--)
        {
            if (_overlayPool[i].IsClosed)
            {
                DetachWindowEvents(_overlayPool[i]);
                _overlayPool.RemoveAt(i);
            }
        }

        while (_overlayPool.Count < required)
        {
            var win = new OverlayWindow(_windowPositioner);
            AttachWindowEvents(win);
            _overlayPool.Add(win);
        }
    }

    private void EnsureDimPoolSize(int required)
    {
        for (var i = _dimPool.Count - 1; i >= 0; i--)
        {
            if (_dimPool[i].IsClosed)
            {
                _dimPool[i].BackdropClicked -= OnBackdropClicked;
                _dimPool.RemoveAt(i);
            }
        }

        while (_dimPool.Count < required)
        {
            var dim = new BackdropDimWindow(_windowPositioner);
            dim.BackdropClicked += OnBackdropClicked;
            _dimPool.Add(dim);
        }
    }

    private void AttachWindowEvents(OverlayWindow win)
    {
        win.Canvas.SlotInvoked += OnCanvasSlotInvoked;
        win.Canvas.EmptySlotInvoked += OnCanvasEmptySlotInvoked;
        win.Canvas.CenterHubClicked += OnCanvasCenterHubClicked;
        win.Canvas.BackRequested += OnCanvasBackRequested;
        win.Canvas.SettingsRequested += OnCanvasSettingsRequested;
        win.Canvas.SearchRequested += OnCanvasSearchRequested;
        win.Canvas.EditSlotRequested += OnCanvasEditSlotRequested;
        win.Canvas.DismissRequested += OnCanvasDismissRequested;

        win.DigitInvoked += OnWindowDigitInvoked;
        win.EscapePressed += OnWindowEscapePressed;
        win.BackspacePressed += OnWindowBackspacePressed;
        win.DwellInvoked += OnWindowDwellInvoked;
        win.DeactivatedOutside += OnWindowDeactivatedOutside;
    }

    private void DetachWindowEvents(OverlayWindow win)
    {
        win.Canvas.SlotInvoked -= OnCanvasSlotInvoked;
        win.Canvas.EmptySlotInvoked -= OnCanvasEmptySlotInvoked;
        win.Canvas.CenterHubClicked -= OnCanvasCenterHubClicked;
        win.Canvas.BackRequested -= OnCanvasBackRequested;
        win.Canvas.SettingsRequested -= OnCanvasSettingsRequested;
        win.Canvas.SearchRequested -= OnCanvasSearchRequested;
        win.Canvas.EditSlotRequested -= OnCanvasEditSlotRequested;
        win.Canvas.DismissRequested -= OnCanvasDismissRequested;

        win.DigitInvoked -= OnWindowDigitInvoked;
        win.EscapePressed -= OnWindowEscapePressed;
        win.BackspacePressed -= OnWindowBackspacePressed;
        win.DwellInvoked -= OnWindowDwellInvoked;
        win.DeactivatedOutside -= OnWindowDeactivatedOutside;
    }

    private void OnViewModelVisualStateChanged(object? sender, EventArgs e)
    {
        if (!IsVisible || _activeMonitors.Count == 0)
        {
            return;
        }

        _isChangingLayout = true;
        try
        {
            RenderActiveMonitors(playOpenAnimation: false, allowWarpCursor: false);
        }
        finally
        {
            _isChangingLayout = false;
        }
    }

    private void OnSubmenuTransitionRequested(object? sender, bool reducedMotion)
    {
        for (var i = 0; i < _overlayPool.Count; i++)
        {
            if (_overlayPool[i].IsVisible)
            {
                _overlayPool[i].Canvas.PlaySubmenuTransition(reducedMotion);
            }
        }
    }

    private void OnViewModelDismissRequested(object? sender, EventArgs e) => Hide();

    private void OnViewModelOpenSettingsRequested(object? sender, OpenSettingsRequestedEventArgs e) =>
        OpenSettingsRequested?.Invoke(this, e);

    private void OnViewModelActionInvoked(object? sender, ActionExecutionResult e) =>
        ActionInvoked?.Invoke(this, e);

    private void OnViewModelActionFailed(object? sender, ActionFailedEventArgs e) =>
        ActionFailed?.Invoke(this, e);

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(RefreshVisibleVisuals));
            return;
        }

        RefreshVisibleVisuals();
    }

    private void RefreshVisibleVisuals()
    {
        if (_disposed || !IsVisible)
        {
            return;
        }

        for (var i = 0; i < _overlayPool.Count; i++)
        {
            if (_overlayPool[i].IsVisible)
            {
                _overlayPool[i].Canvas.RefreshVisuals();
            }
        }
    }

    private void OnCanvasSlotInvoked(object? sender, SlotIndexEventArgs e) => ViewModel.InvokeSlot(e.SlotIndex, e.RunAsAdmin);
    private void OnCanvasEmptySlotInvoked(object? sender, SlotIndexEventArgs e) => ViewModel.InvokeSlot(e.SlotIndex);
    private void OnCanvasCenterHubClicked(object? sender, EventArgs e) => ViewModel.HandleCenterHubClick();
    private void OnCanvasBackRequested(object? sender, EventArgs e) => ViewModel.GoBack();
    private void OnCanvasSettingsRequested(object? sender, EventArgs e) => ViewModel.RequestOpenSettings();
    private void OnCanvasDismissRequested(object? sender, EventArgs e) => Hide();

    private void OnCanvasEditSlotRequested(object? sender, SlotIndexEventArgs e) => ViewModel.RequestEditSlot(e.SlotIndex);

    private void OnCanvasSearchRequested(object? sender, EventArgs e)
    {
        Hide();

        // Defer so the overlay's mouse-up fully unwinds before the search palette takes focus.
        _dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!_disposed)
            {
                SearchRequested?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    private void OnWindowDigitInvoked(object? sender, int digit) => ViewModel.InvokeDigit(digit);
    private void OnWindowEscapePressed(object? sender, EventArgs e) => Hide();
    private void OnWindowBackspacePressed(object? sender, EventArgs e) => ViewModel.GoBack();
    private void OnWindowDwellInvoked(object? sender, int slotIndex) => ViewModel.InvokeSlot(slotIndex);
    private void OnBackdropClicked(object? sender, EventArgs e) => Hide();

    private void OnWindowDeactivatedOutside(object? sender, EventArgs e)
    {
        if (_isChangingLayout || _disposed || !IsVisible || !Config.Activation.DismissOnDeactivate)
        {
            return;
        }

        var generation = _showGeneration;
        _dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (generation != _showGeneration || _isChangingLayout || _disposed || !IsVisible || !Config.Activation.DismissOnDeactivate)
            {
                return;
            }

            // In AllMonitors mode, focus may move between windows of the same overlay pool.
            if (IsAnyWindowActive())
            {
                return;
            }

            Hide();
        });
    }

    private void OnDisplaysChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (_disposed || !IsVisible)
            {
                return;
            }

            Hide();
        });
    }
}
