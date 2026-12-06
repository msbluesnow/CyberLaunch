using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Navigation;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Overlay;

public sealed class OpenSettingsRequestedEventArgs : EventArgs
{
    public OpenSettingsRequestedEventArgs(IReadOnlyList<int> menuPath, int slotIndex)
    {
        MenuPath = menuPath;
        SlotIndex = slotIndex;
    }

    public IReadOnlyList<int> MenuPath { get; }
    public int SlotIndex { get; }
}

public sealed class ActionFailedEventArgs : EventArgs
{
    public ActionFailedEventArgs(
        SliceItem item,
        IReadOnlyList<int> menuPath,
        int slotIndex,
        ActionExecutionResult result)
    {
        Item = item;
        MenuPath = menuPath;
        SlotIndex = slotIndex;
        Result = result;
    }

    public SliceItem Item { get; }
    public IReadOnlyList<int> MenuPath { get; }
    public int SlotIndex { get; }
    public ActionExecutionResult Result { get; }
}

public sealed class OverlayViewModel : INotifyPropertyChanged
{
    private readonly MenuSession _session = new();
    private readonly IParametricLayoutEngine _layoutEngine;
    private readonly IShellLauncher _shellLauncher;
    private readonly IconCacheService _iconCache;
    private readonly ILogger? _logger;

    private AppConfig _config;
    private LayoutGeometryResult _geometry;

    public OverlayViewModel(
        AppConfig config,
        IParametricLayoutEngine layoutEngine,
        IShellLauncher shellLauncher,
        IconCacheService iconCache,
        ILogger? logger = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _layoutEngine = layoutEngine ?? throw new ArgumentNullException(nameof(layoutEngine));
        _shellLauncher = shellLauncher ?? throw new ArgumentNullException(nameof(shellLauncher));
        _iconCache = iconCache ?? throw new ArgumentNullException(nameof(iconCache));
        _logger = logger;

        IconResolver = _iconCache.ResolveIcon;
        _session.ResetToRoot(_config.RootMenu);
        _geometry = _layoutEngine.ComputeLayout(_session.CurrentSlices, _config.Layout);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? VisualStateChanged;
    public event EventHandler<bool>? SubmenuTransitionRequested;
    public event EventHandler? DismissRequested;
    public event EventHandler? SearchRequested;
    public event EventHandler<OpenSettingsRequestedEventArgs>? OpenSettingsRequested;
    public event EventHandler<ActionExecutionResult>? ActionInvoked;
    public event EventHandler<ActionFailedEventArgs>? ActionFailed;

    public AppConfig Config => _config;
    public MenuNode CurrentMenuNode => _session.CurrentNode;
    public IReadOnlyList<string> Breadcrumbs => _session.Breadcrumbs;
    public bool CanGoBack => _session.CanGoBack;
    public LayoutConfig LayoutConfig => _config.Layout;
    public ThemeConfig ThemeConfig => _config.Theme;
    public LayoutGeometryResult Geometry => _geometry;
    public Func<SliceItem, ImageSource?> IconResolver { get; }
    public bool DisableAllAnimations => _config.Display.DisableAllAnimations;
    public bool ReducedMotion => _config.Display.ReducedMotion || _config.Display.DisableAllAnimations;

    public void ApplyConfig(AppConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _iconCache.Clear();
        _session.ResetToRoot(_config.RootMenu);
        RecomputeGeometry();
        RaiseAllChanged();
    }

    public void ResetToRoot()
    {
        _session.ResetToRoot(_config.RootMenu);
        RecomputeGeometry();
        RaiseAllChanged();
    }

    public void InvokeSlot(int slotIndex, bool runAsAdmin = false)
    {
        var result = _session.SelectIndex(slotIndex);
        HandleSelectionResult(result, runAsAdmin);
    }

    public void InvokeDigit(int digit)
    {
        var result = _session.SelectDigit(digit);
        HandleSelectionResult(result);
    }

    /// <summary>Opens Studio on the given slot of the current menu (Ctrl+Click / Middle Click quick action).</summary>
    public void RequestEditSlot(int slotIndex)
    {
        var path = _session.GetCurrentMenuPath();
        DismissRequested?.Invoke(this, EventArgs.Empty);
        OpenSettingsRequested?.Invoke(this, new OpenSettingsRequestedEventArgs(path, slotIndex));
    }

    public bool GoBack()
    {
        if (!_session.GoBack())
        {
            return false;
        }

        RecomputeGeometry();
        RaiseAllChanged();
        SubmenuTransitionRequested?.Invoke(this, ReducedMotion);
        return true;
    }

    public void HandleCenterHubClick()
    {
        if (_session.CanGoBack)
        {
            GoBack();
        }
        else if (_config.Search.Enabled)
        {
            SearchRequested?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            DismissRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RequestOpenSettings()
    {
        var path = _session.GetCurrentMenuPath();
        DismissRequested?.Invoke(this, EventArgs.Empty);
        OpenSettingsRequested?.Invoke(this, new OpenSettingsRequestedEventArgs(path, -1));
    }

    public void RequestDismiss() => DismissRequested?.Invoke(this, EventArgs.Empty);

    private void HandleSelectionResult(SelectionResult result, bool runAsAdmin = false)
    {
        switch (result.Outcome)
        {
            case SelectionOutcome.ExecuteAction when result.Item is not null:
                DismissRequested?.Invoke(this, EventArgs.Empty);
                var execResult = ExecuteSafe(result.Item, runAsAdmin);
                ActionInvoked?.Invoke(this, execResult);
                if (!execResult.Success)
                {
                    ActionFailed?.Invoke(this, new ActionFailedEventArgs(
                        result.Item,
                        result.MenuPath,
                        result.SlotIndex,
                        execResult));
                }

                break;

            case SelectionOutcome.NavigatedIntoSubmenu:
                RecomputeGeometry();
                RaiseAllChanged();
                SubmenuTransitionRequested?.Invoke(this, ReducedMotion);
                break;

            case SelectionOutcome.EditEmptySlot:
                DismissRequested?.Invoke(this, EventArgs.Empty);
                OpenSettingsRequested?.Invoke(this, new OpenSettingsRequestedEventArgs(result.MenuPath, result.SlotIndex));
                break;
        }
    }

    private ActionExecutionResult ExecuteSafe(SliceItem item, bool runAsAdmin = false)
    {
        try
        {
            var result = runAsAdmin ? _shellLauncher.Execute(item, true) : _shellLauncher.Execute(item);
            if (!result.Success)
            {
                _logger?.Warn($"Action '{item.Label}' ({item.ActionType}) failed: {result.ErrorMessage}");
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger?.Error($"Unhandled exception executing '{item.Label}'", ex);
            return new ActionExecutionResult(false, ex.Message);
        }
    }

    private void RecomputeGeometry()
    {
        _geometry = _layoutEngine.ComputeLayout(_session.CurrentSlices, _config.Layout);
    }

    private void RaiseAllChanged()
    {
        OnPropertyChanged(nameof(CurrentMenuNode));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(LayoutConfig));
        OnPropertyChanged(nameof(ThemeConfig));
        OnPropertyChanged(nameof(Geometry));
        OnPropertyChanged(nameof(ReducedMotion));
        VisualStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
