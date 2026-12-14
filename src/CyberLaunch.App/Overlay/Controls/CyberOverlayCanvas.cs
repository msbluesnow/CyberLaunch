using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CyberLaunch.App.Localization;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using HitTestResult = CyberLaunch.Core.Geometry.HitTestResult;

namespace CyberLaunch.App.Overlay.Controls;

public sealed class SlotIndexEventArgs : EventArgs
{
    public SlotIndexEventArgs(int slotIndex, bool runAsAdmin = false)
    {
        SlotIndex = slotIndex;
        RunAsAdmin = runAsAdmin;
    }

    public int SlotIndex { get; }
    public bool RunAsAdmin { get; }
}

public sealed class SlotReorderedEventArgs : EventArgs
{
    public SlotReorderedEventArgs(int fromIndex, int toIndex)
    {
        FromIndex = fromIndex;
        ToIndex = toIndex;
    }

    public int FromIndex { get; }
    public int ToIndex { get; }
}

public sealed class SlotMovedToSubmenuEventArgs : EventArgs
{
    public SlotMovedToSubmenuEventArgs(int fromIndex, int targetSubmenuIndex)
    {
        FromIndex = fromIndex;
        TargetSubmenuIndex = targetSubmenuIndex;
    }

    public int FromIndex { get; }
    public int TargetSubmenuIndex { get; }
}

public sealed class SlotDragWindowPositionEventArgs : EventArgs
{
    public SlotDragWindowPositionEventArgs(
        int sourceSlotIndex,
        bool isSourceEmpty,
        Point windowPoint,
        bool isInsideCanvasTarget)
    {
        SourceSlotIndex = sourceSlotIndex;
        IsSourceEmpty = isSourceEmpty;
        WindowPoint = windowPoint;
        IsInsideCanvasTarget = isInsideCanvasTarget;
    }

    public int SourceSlotIndex { get; }
    public bool IsSourceEmpty { get; }
    public Point WindowPoint { get; }
    public bool IsInsideCanvasTarget { get; }
}

public sealed class SlotFilesDroppedEventArgs : EventArgs
{
    public SlotFilesDroppedEventArgs(int slotIndex, string[] filePaths)
    {
        SlotIndex = slotIndex;
        FilePaths = filePaths;
    }

    public int SlotIndex { get; }
    public string[] FilePaths { get; }
}

public class CyberOverlayCanvas : FrameworkElement
{
    private HitRegionKind _hoveredHubRegion = HitRegionKind.None;
    private HitTestResult _pressedHit = HitTestResult.None;
    private ScaleTransform? _transitionScale;

    // Render caches to keep hover redraws allocation-free
    private LayoutGeometryResult? _cachedGeometryRef;
    private Geometry[]? _cachedSliceGeometries;
    private Geometry? _cachedHubGeometry;
    private ThemeCacheKey _cachedThemeKey;
    private ThemePalette _cachedThemePalette;
    private bool _hasCachedThemePalette;

    private enum SliceDragDropKind
    {
        None,
        Reorder,
        MoveIntoSubmenu,
        MoveToParent
    }

    public const string InternalSlotDragFormat = "CyberLaunch.WheelSlotIndex";

    // Studio drag-to-reorder / move-into-submenu state (Wheel Settings only)
    private const double DragStartThresholdDip = 6.0;
    private int _dragCandidateSlotIndex = -1;
    private int _dragSourceSlotIndex = -1;
    private int _dragTargetSlotIndex = -1;
    private SliceDragDropKind _dragDropKind = SliceDragDropKind.None;
    private bool _isSliceDragging;
    private Point _dragStartPoint;
    private Point _dragCurrentPoint;
    private Window? _dragKeyWindow;
    private bool _isExternalSlotDragOver;
    private int _externalDragSourceIndex = -1;

    public CyberOverlayCanvas()
    {
        Focusable = false;
        AllowDrop = false;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        Unloaded += OnUnloaded;
    }

    public static readonly DependencyProperty MenuNodeProperty =
        DependencyProperty.Register(
            nameof(MenuNode),
            typeof(MenuNode),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty BreadcrumbsProperty =
        DependencyProperty.Register(
            nameof(Breadcrumbs),
            typeof(IReadOnlyList<string>),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty CanGoBackProperty =
        DependencyProperty.Register(
            nameof(CanGoBack),
            typeof(bool),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty LayoutConfigProperty =
        DependencyProperty.Register(
            nameof(LayoutConfig),
            typeof(LayoutConfig),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty ThemeConfigProperty =
        DependencyProperty.Register(
            nameof(ThemeConfig),
            typeof(ThemeConfig),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty GeometryProperty =
        DependencyProperty.Register(
            nameof(Geometry),
            typeof(LayoutGeometryResult),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty IsDesignModeProperty =
        DependencyProperty.Register(
            nameof(IsDesignMode),
            typeof(bool),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnIsDesignModeChanged));

    public static readonly DependencyProperty AllowSlotDragProperty =
        DependencyProperty.Register(
            nameof(AllowSlotDrag),
            typeof(bool),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnAllowSlotDragChanged));

    public static readonly DependencyProperty SelectedSlotIndexProperty =
        DependencyProperty.Register(
            nameof(SelectedSlotIndex),
            typeof(int),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty HoveredSlotIndexProperty =
        DependencyProperty.Register(
            nameof(HoveredSlotIndex),
            typeof(int),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty IconResolverProperty =
        DependencyProperty.Register(
            nameof(IconResolver),
            typeof(Func<SliceItem, ImageSource?>),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty DisableAllAnimationsProperty =
        DependencyProperty.Register(
            nameof(DisableAllAnimations),
            typeof(bool),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public static readonly DependencyProperty ShowSearchButtonProperty =
        DependencyProperty.Register(
            nameof(ShowSearchButton),
            typeof(bool),
            typeof(CyberOverlayCanvas),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

    public MenuNode? MenuNode
    {
        get => (MenuNode?)GetValue(MenuNodeProperty);
        set => SetValue(MenuNodeProperty, value);
    }

    public IReadOnlyList<string>? Breadcrumbs
    {
        get => (IReadOnlyList<string>?)GetValue(BreadcrumbsProperty);
        set => SetValue(BreadcrumbsProperty, value);
    }

    public bool CanGoBack
    {
        get => (bool)GetValue(CanGoBackProperty);
        set => SetValue(CanGoBackProperty, value);
    }

    public LayoutConfig? LayoutConfig
    {
        get => (LayoutConfig?)GetValue(LayoutConfigProperty);
        set => SetValue(LayoutConfigProperty, value);
    }

    public ThemeConfig? ThemeConfig
    {
        get => (ThemeConfig?)GetValue(ThemeConfigProperty);
        set => SetValue(ThemeConfigProperty, value);
    }

    public LayoutGeometryResult? Geometry
    {
        get => (LayoutGeometryResult?)GetValue(GeometryProperty);
        set => SetValue(GeometryProperty, value);
    }

    public bool IsDesignMode
    {
        get => (bool)GetValue(IsDesignModeProperty);
        set => SetValue(IsDesignModeProperty, value);
    }

    public bool AllowSlotDrag
    {
        get => (bool)GetValue(AllowSlotDragProperty);
        set => SetValue(AllowSlotDragProperty, value);
    }

    public int SelectedSlotIndex
    {
        get => (int)GetValue(SelectedSlotIndexProperty);
        set => SetValue(SelectedSlotIndexProperty, value);
    }

    public int HoveredSlotIndex
    {
        get => (int)GetValue(HoveredSlotIndexProperty);
        set => SetValue(HoveredSlotIndexProperty, value);
    }

    public Func<SliceItem, ImageSource?>? IconResolver
    {
        get => (Func<SliceItem, ImageSource?>?)GetValue(IconResolverProperty);
        set => SetValue(IconResolverProperty, value);
    }

    public bool DisableAllAnimations
    {
        get => (bool)GetValue(DisableAllAnimationsProperty);
        set => SetValue(DisableAllAnimationsProperty, value);
    }

    public bool ShowSearchButton
    {
        get => (bool)GetValue(ShowSearchButtonProperty);
        set => SetValue(ShowSearchButtonProperty, value);
    }

    internal bool AllowFlickRelease { get; set; }

    public event EventHandler<SlotIndexEventArgs>? SlotInvoked;
    public event EventHandler<SlotIndexEventArgs>? SlotSelected;
    public event EventHandler<SlotIndexEventArgs>? EmptySlotInvoked;
    public event EventHandler<SlotIndexEventArgs>? EditSlotRequested;
    public event EventHandler<SlotReorderedEventArgs>? SlotReordered;
    public event EventHandler<SlotMovedToSubmenuEventArgs>? SlotMovedToSubmenu;
    public event EventHandler<SlotIndexEventArgs>? SlotMovedToParent;
    public event EventHandler<SlotDragWindowPositionEventArgs>? SlotDragWindowMoved;
    public event EventHandler<SlotDragWindowPositionEventArgs>? SlotDroppedOutsideCanvas;
    public event EventHandler? SlotDragEnded;
    public event EventHandler? CenterHubClicked;
    public event EventHandler? BackRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? SearchRequested;
    public event EventHandler? DismissRequested;
    public event EventHandler<SlotFilesDroppedEventArgs>? SlotFilesDropped;

    public virtual void RefreshVisuals() => InvalidateVisual();

    public virtual void PlaySubmenuTransition(bool reducedMotion)
    {
        StopAnimations();

        if (reducedMotion || DisableAllAnimations)
        {
            Opacity = 1.0;
            InvalidateVisual();
            return;
        }

        var origin = Geometry?.Origin ?? new PointDip(ActualWidth * 0.5, ActualHeight * 0.5);
        _transitionScale ??= new ScaleTransform(1.0, 1.0, origin.X, origin.Y);
        _transitionScale.CenterX = origin.X;
        _transitionScale.CenterY = origin.Y;
        _transitionScale.ScaleX = 1.0;
        _transitionScale.ScaleY = 1.0;
        RenderTransform = _transitionScale;

        var duration = TimeSpan.FromMilliseconds(90);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        var opacityAnim = new DoubleAnimation(0.45, 1.0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        var scaleAnim = new DoubleAnimation(0.93, 1.0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        Opacity = 1.0;
        BeginAnimation(OpacityProperty, opacityAnim);
        _transitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        _transitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    internal void StopAnimations()
    {
        BeginAnimation(OpacityProperty, null);
        Opacity = 1.0;

        if (_transitionScale is not null)
        {
            _transitionScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _transitionScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _transitionScale.ScaleX = 1.0;
            _transitionScale.ScaleY = 1.0;
        }
    }

    protected void RaiseSlotInvoked(int index, bool runAsAdmin = false) => SlotInvoked?.Invoke(this, new SlotIndexEventArgs(index, runAsAdmin));
    protected void RaiseSlotSelected(int index) => SlotSelected?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseEmptySlotInvoked(int index) => EmptySlotInvoked?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseEditSlotRequested(int index) => EditSlotRequested?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseSlotReordered(int fromIndex, int toIndex) => SlotReordered?.Invoke(this, new SlotReorderedEventArgs(fromIndex, toIndex));
    protected void RaiseSlotMovedToSubmenu(int fromIndex, int targetSubmenuIndex) =>
        SlotMovedToSubmenu?.Invoke(this, new SlotMovedToSubmenuEventArgs(fromIndex, targetSubmenuIndex));
    protected void RaiseSlotMovedToParent(int fromIndex) =>
        SlotMovedToParent?.Invoke(this, new SlotIndexEventArgs(fromIndex));
    protected void RaiseCenterHubClicked() => CenterHubClicked?.Invoke(this, EventArgs.Empty);
    protected void RaiseBackRequested() => BackRequested?.Invoke(this, EventArgs.Empty);
    protected void RaiseSettingsRequested() => SettingsRequested?.Invoke(this, EventArgs.Empty);
    protected void RaiseSearchRequested() => SearchRequested?.Invoke(this, EventArgs.Empty);
    protected void RaiseDismissRequested() => DismissRequested?.Invoke(this, EventArgs.Empty);
    protected void RaiseSlotFilesDropped(int index, string[] paths) =>
        SlotFilesDropped?.Invoke(this, new SlotFilesDroppedEventArgs(index, paths));

    private static void OnVisualInputChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CyberOverlayCanvas canvas)
        {
            canvas.InvalidateVisual();
        }
    }

    private static void OnIsDesignModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CyberOverlayCanvas canvas)
        {
            canvas.AllowDrop = (bool)e.NewValue;
            if (!(bool)e.NewValue)
            {
                canvas.CancelSliceDrag();
                canvas._isExternalSlotDragOver = false;
                canvas._externalDragSourceIndex = -1;
            }
            canvas.InvalidateVisual();
        }
    }

    private static void OnAllowSlotDragChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CyberOverlayCanvas canvas && !(bool)e.NewValue)
        {
            canvas.CancelSliceDrag();
            canvas._isExternalSlotDragOver = false;
            canvas._externalDragSourceIndex = -1;
            canvas.InvalidateVisual();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        CancelSliceDrag();
        StopAnimations();
        HoveredSlotIndex = -1;
        _hoveredHubRegion = HitRegionKind.None;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var g = Geometry;
        return g is not null
            ? new Size(g.CanvasSize.Width, g.CanvasSize.Height)
            : new Size(420, 420);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        UpdateHoverFromPoint(point);
        UpdateSliceDrag(e, point);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsDesignMode && AllowSlotDrag && _isSliceDragging && IsMouseCaptured)
        {
            return;
        }

        CancelSliceDrag();
        ClearHoverState();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);

        if (e.ChangedButton != MouseButton.Middle || IsDesignMode)
        {
            return;
        }

        // Middle click on a live slice opens it in Studio.
        var hit = HitTestAt(e.GetPosition(this));
        if (hit.Region == HitRegionKind.Slice)
        {
            RaiseEditSlotRequested(hit.SlotIndex);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var hit = HitTestAt(e.GetPosition(this));
        _pressedHit = hit;
        UpdateHoverFromHit(hit);

        if (IsDesignMode && hit.Region == HitRegionKind.Slice)
        {
            SelectedSlotIndex = hit.SlotIndex;
            RaiseSlotSelected(hit.SlotIndex);

            var item = GetSliceItem(hit.SlotIndex);
            if (item is null || item.ActionType == ActionType.Empty)
            {
                if (AllowSlotDrag)
                {
                    _dragCandidateSlotIndex = hit.SlotIndex;
                    _dragStartPoint = e.GetPosition(this);
                }
                RaiseEmptySlotInvoked(hit.SlotIndex);
            }
            else if (e.ClickCount >= 2 && item.ActionType == ActionType.Submenu)
            {
                CancelSliceDrag();
                RaiseSlotInvoked(hit.SlotIndex);
            }
            else if (AllowSlotDrag)
            {
                _dragCandidateSlotIndex = hit.SlotIndex;
                _dragStartPoint = e.GetPosition(this);
            }

            e.Handled = true;
            return;
        }

        if (hit.Region != HitRegionKind.None)
        {
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = HitTestAt(e.GetPosition(this));
        var pressed = _pressedHit;
        _pressedHit = HitTestResult.None;

        if (IsDesignMode)
        {
            if (AllowSlotDrag && _isSliceDragging)
            {
                var releasePoint = e.GetPosition(this);
                var source = _dragSourceSlotIndex;
                var sourceIsEmpty = IsSlotEmpty(source);
                var shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                var (dropKind, target) = ResolveDragTarget(source, releasePoint, shiftHeld);
                var windowPoint = _dragKeyWindow is not null ? e.GetPosition(_dragKeyWindow) : default;
                var hasWindow = _dragKeyWindow is not null;

                CancelSliceDrag();

                switch (dropKind)
                {
                    case SliceDragDropKind.MoveIntoSubmenu when source >= 0 && target >= 0:
                        RaiseSlotMovedToSubmenu(source, target);
                        break;

                    case SliceDragDropKind.MoveToParent when source >= 0:
                        RaiseSlotMovedToParent(source);
                        break;

                    case SliceDragDropKind.Reorder when source >= 0 && target >= 0 && target != source:
                        RaiseSlotReordered(source, target);
                        break;

                    case SliceDragDropKind.None when hasWindow && source >= 0:
                        SlotDroppedOutsideCanvas?.Invoke(
                            this,
                            new SlotDragWindowPositionEventArgs(source, sourceIsEmpty, windowPoint, isInsideCanvasTarget: false));
                        break;
                }

                e.Handled = true;
                return;
            }

            CancelSliceDrag();

            if (hit.Region == HitRegionKind.BackButton && pressed.Region == HitRegionKind.BackButton && CanGoBack)
            {
                RaiseBackRequested();
                e.Handled = true;
            }
            else if (hit.Region == HitRegionKind.SettingsButton && pressed.Region == HitRegionKind.SettingsButton)
            {
                RaiseSettingsRequested();
                e.Handled = true;
            }
            else if (hit.Region == HitRegionKind.CenterHub && pressed.Region == HitRegionKind.CenterHub)
            {
                RaiseCenterHubClicked();
                e.Handled = true;
            }

            return;
        }

        if (AllowFlickRelease && hit.Region == HitRegionKind.Slice)
        {
            InvokeLiveSliceWithModifiers(hit.SlotIndex);
            e.Handled = true;
            return;
        }

        if (hit.Region == HitRegionKind.None)
        {
            if (pressed.Region == HitRegionKind.None)
            {
                RaiseDismissRequested();
                e.Handled = true;
            }

            return;
        }

        if (pressed.Region != HitRegionKind.None &&
            (hit.Region != pressed.Region || hit.SlotIndex != pressed.SlotIndex))
        {
            return;
        }

        switch (hit.Region)
        {
            case HitRegionKind.BackButton:
                if (CanGoBack)
                {
                    RaiseBackRequested();
                }
                else
                {
                    RaiseCenterHubClicked();
                }
                e.Handled = true;
                break;

            case HitRegionKind.SettingsButton:
                RaiseSettingsRequested();
                e.Handled = true;
                break;

            case HitRegionKind.CenterHub:
                RaiseCenterHubClicked();
                e.Handled = true;
                break;

            case HitRegionKind.SearchButton:
                RaiseCenterHubClicked();
                e.Handled = true;
                break;

            case HitRegionKind.Slice:
                InvokeLiveSliceWithModifiers(hit.SlotIndex);
                e.Handled = true;
                break;
        }
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (CanGoBack)
        {
            RaiseBackRequested();
        }
        else if (!IsDesignMode)
        {
            RaiseDismissRequested();
        }

        e.Handled = true;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        if (!IsDesignMode)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (AllowSlotDrag &&
            e.Data.GetDataPresent(InternalSlotDragFormat) &&
            e.Data.GetData(InternalSlotDragFormat) is int sourceIndex)
        {
            var point = e.GetPosition(this);
            var shiftHeld = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
            var (dropKind, target) = ResolveDragTarget(sourceIndex, point, shiftHeld);

            _isExternalSlotDragOver = true;
            _externalDragSourceIndex = sourceIndex;
            _dragDropKind = dropKind;
            _dragTargetSlotIndex = target;
            _dragCurrentPoint = point;

            UpdateHoverFromPoint(point);
            InvalidateVisual();

            e.Effects = dropKind != SliceDragDropKind.None ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
            return;
        }

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var hit = HitTestAt(e.GetPosition(this));
        UpdateHoverFromHit(hit);
        e.Effects = hit.Region == HitRegionKind.Slice ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        if (IsDesignMode)
        {
            var wasExternal = _isExternalSlotDragOver;
            _isExternalSlotDragOver = false;
            _externalDragSourceIndex = -1;
            if (!_isSliceDragging)
            {
                _dragDropKind = SliceDragDropKind.None;
                _dragTargetSlotIndex = -1;
            }

            ClearHoverState();
            if (wasExternal)
            {
                InvalidateVisual();
            }
        }
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (!IsDesignMode)
        {
            return;
        }

        if (AllowSlotDrag &&
            e.Data.GetDataPresent(InternalSlotDragFormat) &&
            e.Data.GetData(InternalSlotDragFormat) is int sourceIndex)
        {
            var point = e.GetPosition(this);
            var shiftHeld = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
            var (dropKind, target) = ResolveDragTarget(sourceIndex, point, shiftHeld);

            _isExternalSlotDragOver = false;
            _externalDragSourceIndex = -1;
            _dragDropKind = SliceDragDropKind.None;
            _dragTargetSlotIndex = -1;
            ClearHoverState();
            InvalidateVisual();

            switch (dropKind)
            {
                case SliceDragDropKind.MoveIntoSubmenu when target >= 0:
                    RaiseSlotMovedToSubmenu(sourceIndex, target);
                    break;
                case SliceDragDropKind.MoveToParent:
                    RaiseSlotMovedToParent(sourceIndex);
                    break;
                case SliceDragDropKind.Reorder when target >= 0 && target != sourceIndex:
                    RaiseSlotReordered(sourceIndex, target);
                    break;
            }

            e.Handled = true;
            return;
        }

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        var hit = HitTestAt(e.GetPosition(this));
        if (hit.Region == HitRegionKind.Slice &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            SelectedSlotIndex = hit.SlotIndex;
            RaiseSlotSelected(hit.SlotIndex);
            RaiseSlotFilesDropped(hit.SlotIndex, files);
            e.Handled = true;
        }

        ClearHoverState();
    }

    /// <summary>
    /// Live click on a slice: Shift = run as administrator, Ctrl = edit in Studio, otherwise normal invoke.
    /// </summary>
    private void InvokeLiveSliceWithModifiers(int slotIndex)
    {
        var item = GetSliceItem(slotIndex);
        var isEmpty = item is null || item.ActionType == ActionType.Empty;
        var modifiers = Keyboard.Modifiers;

        if (isEmpty)
        {
            RaiseEmptySlotInvoked(slotIndex);
        }
        else if ((modifiers & ModifierKeys.Control) != 0)
        {
            RaiseEditSlotRequested(slotIndex);
        }
        else if ((modifiers & ModifierKeys.Shift) != 0 && item!.ActionType != ActionType.Submenu)
        {
            RaiseSlotInvoked(slotIndex, runAsAdmin: true);
        }
        else
        {
            RaiseSlotInvoked(slotIndex);
        }
    }

    private bool IsSlotEmpty(int index)
    {
        var item = GetSliceItem(index);
        return item is null || item.ActionType == ActionType.Empty;
    }

    private (SliceDragDropKind Kind, int TargetSlotIndex) ResolveDragTarget(int sourceIndex, Point point, bool shiftHeld)
    {
        if (sourceIndex < 0)
        {
            return (SliceDragDropKind.None, -1);
        }

        var sourceIsEmpty = IsSlotEmpty(sourceIndex);
        var hit = HitTestAt(point);

        if (hit.Region == HitRegionKind.Slice && hit.SlotIndex >= 0 && hit.SlotIndex != sourceIndex)
        {
            var targetItem = GetSliceItem(hit.SlotIndex);
            if (!sourceIsEmpty && !shiftHeld && targetItem?.ActionType == ActionType.Submenu)
            {
                return (SliceDragDropKind.MoveIntoSubmenu, hit.SlotIndex);
            }

            return (SliceDragDropKind.Reorder, hit.SlotIndex);
        }

        if (!sourceIsEmpty && CanGoBack && hit.Region is HitRegionKind.CenterHub or HitRegionKind.BackButton)
        {
            return (SliceDragDropKind.MoveToParent, -1);
        }

        return (SliceDragDropKind.None, -1);
    }

    private void UpdateSliceDrag(MouseEventArgs e, Point point)
    {
        if (!IsDesignMode || !AllowSlotDrag || _dragCandidateSlotIndex < 0)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            CancelSliceDrag();
            return;
        }

        if (!_isSliceDragging)
        {
            var dx = point.X - _dragStartPoint.X;
            var dy = point.Y - _dragStartPoint.Y;
            if (Math.Sqrt((dx * dx) + (dy * dy)) <= DragStartThresholdDip)
            {
                return;
            }

            _isSliceDragging = true;
            _dragSourceSlotIndex = _dragCandidateSlotIndex;
            Cursor = Cursors.SizeAll;
            CaptureMouse();
            AttachDragKeyHandler();
        }

        _dragCurrentPoint = point;
        var shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var (dropKind, target) = ResolveDragTarget(_dragSourceSlotIndex, point, shiftHeld);
        _dragDropKind = dropKind;
        _dragTargetSlotIndex = target;

        if (_dragKeyWindow is not null)
        {
            SlotDragWindowMoved?.Invoke(
                this,
                new SlotDragWindowPositionEventArgs(
                    _dragSourceSlotIndex,
                    IsSlotEmpty(_dragSourceSlotIndex),
                    e.GetPosition(_dragKeyWindow),
                    isInsideCanvasTarget: dropKind != SliceDragDropKind.None));
        }

        InvalidateVisual();
    }

    private void AttachDragKeyHandler()
    {
        DetachDragKeyHandler();
        _dragKeyWindow = Window.GetWindow(this);
        if (_dragKeyWindow is not null)
        {
            _dragKeyWindow.PreviewKeyDown += OnDragWindowPreviewKeyDown;
            _dragKeyWindow.PreviewKeyUp += OnDragWindowPreviewKeyUp;
        }
    }

    private void DetachDragKeyHandler()
    {
        if (_dragKeyWindow is not null)
        {
            _dragKeyWindow.PreviewKeyDown -= OnDragWindowPreviewKeyDown;
            _dragKeyWindow.PreviewKeyUp -= OnDragWindowPreviewKeyUp;
            _dragKeyWindow = null;
        }
    }

    private void OnDragWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isSliceDragging)
        {
            CancelSliceDrag();
            e.Handled = true;
            return;
        }

        if (_isSliceDragging && e.Key is Key.LeftShift or Key.RightShift)
        {
            RefreshDragTargetFromCurrentMouse();
        }
    }

    private void OnDragWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_isSliceDragging && e.Key is Key.LeftShift or Key.RightShift)
        {
            RefreshDragTargetFromCurrentMouse();
        }
    }

    private void RefreshDragTargetFromCurrentMouse()
    {
        if (!_isSliceDragging || _dragSourceSlotIndex < 0)
        {
            return;
        }

        var point = Mouse.GetPosition(this);
        _dragCurrentPoint = point;
        var shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var (dropKind, target) = ResolveDragTarget(_dragSourceSlotIndex, point, shiftHeld);
        _dragDropKind = dropKind;
        _dragTargetSlotIndex = target;
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_isSliceDragging)
        {
            CancelSliceDrag();
        }
    }

    private void CancelSliceDrag()
    {
        var wasDragging = _isSliceDragging;
        var wasActive = _isSliceDragging || _dragTargetSlotIndex >= 0 || _dragDropKind != SliceDragDropKind.None;
        _dragCandidateSlotIndex = -1;
        _dragSourceSlotIndex = -1;
        _dragTargetSlotIndex = -1;
        _dragDropKind = SliceDragDropKind.None;
        _isSliceDragging = false;
        DetachDragKeyHandler();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (wasDragging)
        {
            SlotDragEnded?.Invoke(this, EventArgs.Empty);
        }

        if (wasActive)
        {
            ClearValue(CursorProperty);
            InvalidateVisual();
        }
    }

    private RectDip ResolveEffectiveSettingsBounds(HubGeometry hub)
    {
        if (CanGoBack || hub.SettingsButtonBounds.Width <= 0 || hub.SettingsButtonBounds.Height <= 0)
        {
            return hub.SettingsButtonBounds;
        }

        return new RectDip(
            hub.Center.X - (hub.SettingsButtonBounds.Width * 0.5),
            hub.SettingsButtonBounds.Y,
            hub.SettingsButtonBounds.Width,
            hub.SettingsButtonBounds.Height);
    }

    private HitTestResult HitTestAt(Point point)
    {
        var geom = Geometry;
        if (geom is null)
        {
            return HitTestResult.None;
        }

        var pt = new PointDip(point.X, point.Y);
        var effectiveSettings = ResolveEffectiveSettingsBounds(geom.Hub);
        if (!CanGoBack && effectiveSettings.Width > 0 && effectiveSettings.Height > 0 && effectiveSettings.Contains(pt))
        {
            return new HitTestResult(HitRegionKind.SettingsButton, -1);
        }

        var hit = geom.HitTest(pt);
        if (hit.Region == HitRegionKind.BackButton && !CanGoBack)
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        if (hit.Region == HitRegionKind.SettingsButton && !CanGoBack)
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        if (hit.Region == HitRegionKind.SearchButton)
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        return hit;
    }

    internal void SetHoveredHubRegionForCapture(HitRegionKind region)
    {
        if (_hoveredHubRegion != region)
        {
            _hoveredHubRegion = region;
        }

        RefreshVisuals();
    }

    private void UpdateHoverFromPoint(Point point) => UpdateHoverFromHit(HitTestAt(point));

    private void UpdateHoverFromHit(HitTestResult hit)
    {
        var nextSlot = hit.Region == HitRegionKind.Slice ? hit.SlotIndex : -1;
        var nextHub = hit.Region is HitRegionKind.BackButton or HitRegionKind.SettingsButton or HitRegionKind.SearchButton or HitRegionKind.CenterHub
            ? hit.Region
            : HitRegionKind.None;

        var changed = false;
        if (HoveredSlotIndex != nextSlot)
        {
            HoveredSlotIndex = nextSlot;
            changed = true;
        }

        if (_hoveredHubRegion != nextHub)
        {
            _hoveredHubRegion = nextHub;
            changed = true;
        }

        if (!(IsDesignMode && _isSliceDragging))
        {
            var showHand = hit.Region is HitRegionKind.Slice or HitRegionKind.SettingsButton
                || (hit.Region == HitRegionKind.BackButton && CanGoBack)
                || (hit.Region == HitRegionKind.CenterHub && (CanGoBack || (!IsDesignMode && ShowSearchButton)));
            var desiredCursor = showHand ? Cursors.Hand : null;
            if (Cursor != desiredCursor)
            {
                if (desiredCursor is not null)
                {
                    Cursor = desiredCursor;
                }
                else
                {
                    ClearValue(CursorProperty);
                }
            }
        }

        if (changed)
        {
            InvalidateVisual();
        }
    }

    internal void ClearHoverState()
    {
        var changed = HoveredSlotIndex != -1 || _hoveredHubRegion != HitRegionKind.None;
        if (HoveredSlotIndex != -1)
        {
            HoveredSlotIndex = -1;
        }

        _hoveredHubRegion = HitRegionKind.None;
        _pressedHit = HitTestResult.None;
        if (!(IsDesignMode && AllowSlotDrag && _isSliceDragging))
        {
            ClearValue(CursorProperty);
        }
        if (!(IsDesignMode && AllowSlotDrag && _isSliceDragging && IsMouseCaptured))
        {
            CancelSliceDrag();
        }
        if (changed)
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var geom = Geometry;
        if (geom is null)
        {
            return;
        }

        var theme = ThemeConfig ?? new ThemeConfig();
        var palette = GetOrBuildPalette(theme);
        var (sliceGeometries, hubGeometry) = GetOrBuildGeometries(geom);
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var slices = geom.Slices;

        // Pass 1: non-hovered, non-selected slices
        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var isHovered = slice.Index == HoveredSlotIndex;
            var isSelected = IsDesignMode && slice.Index == SelectedSlotIndex;
            if (!isHovered && !isSelected)
            {
                DrawSlice(dc, slice, sliceGeometries[i], palette, pixelsPerDip, isHovered: false, isSelected: false);
            }
        }

        // Pass 2: selected or hovered slices on top so hover offset & glow overlap cleanly
        for (var i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            var isHovered = slice.Index == HoveredSlotIndex;
            var isSelected = IsDesignMode && slice.Index == SelectedSlotIndex;
            if (isHovered || isSelected)
            {
                DrawSlice(dc, slice, sliceGeometries[i], palette, pixelsPerDip, isHovered, isSelected);
            }
        }

        DrawHub(dc, geom, hubGeometry, palette, pixelsPerDip);

        if (IsDesignMode && AllowSlotDrag && (_isSliceDragging || _isExternalSlotDragOver))
        {
            if (_dragDropKind == SliceDragDropKind.MoveIntoSubmenu && _dragTargetSlotIndex >= 0)
            {
                var targetShape = FindSliceShape(geom, sliceGeometries, _dragTargetSlotIndex);
                if (targetShape is not null)
                {
                    DrawDropTargetHighlight(dc, targetShape, Color.FromRgb(0x34, 0xD3, 0x99));
                }
            }
            else if (_dragDropKind == SliceDragDropKind.MoveToParent && CanGoBack)
            {
                DrawDropTargetHighlight(dc, hubGeometry, Color.FromRgb(0x34, 0xD3, 0x99));
            }
            else if (_dragDropKind == SliceDragDropKind.Reorder && _dragTargetSlotIndex >= 0)
            {
                DrawReorderRing(dc, geom, sliceGeometries, _dragTargetSlotIndex);
            }

            if (_isSliceDragging && _dragSourceSlotIndex >= 0)
            {
                DrawDragGhostPill(dc, geom, palette, pixelsPerDip);
            }
        }
    }

    private (Geometry[] Slices, Geometry Hub) GetOrBuildGeometries(LayoutGeometryResult layout)
    {
        if (ReferenceEquals(_cachedGeometryRef, layout) &&
            _cachedSliceGeometries is not null &&
            _cachedSliceGeometries.Length == layout.Slices.Count &&
            _cachedHubGeometry is not null)
        {
            return (_cachedSliceGeometries, _cachedHubGeometry);
        }

        var slices = layout.Slices;
        var sliceGeometries = new Geometry[slices.Count];
        for (var i = 0; i < slices.Count; i++)
        {
            sliceGeometries[i] = BuildSliceShapeGeometry(slices[i], layout.Origin);
        }

        var hubGeometry = BuildHubShapeGeometry(layout.Hub);

        _cachedGeometryRef = layout;
        _cachedSliceGeometries = sliceGeometries;
        _cachedHubGeometry = hubGeometry;
        return (sliceGeometries, hubGeometry);
    }

    private ThemePalette GetOrBuildPalette(ThemeConfig theme)
    {
        var key = ThemeCacheKey.FromConfig(theme);
        if (_hasCachedThemePalette && key.Equals(_cachedThemeKey))
        {
            return _cachedThemePalette;
        }

        _cachedThemeKey = key;
        _cachedThemePalette = ThemePalette.FromConfig(theme);
        _hasCachedThemePalette = true;
        return _cachedThemePalette;
    }

    private static Geometry? FindSliceShape(
        LayoutGeometryResult layout,
        Geometry[] sliceGeometries,
        int targetIndex)
    {
        for (var i = 0; i < layout.Slices.Count; i++)
        {
            if (layout.Slices[i].Index == targetIndex)
            {
                return sliceGeometries[i];
            }
        }

        return null;
    }

    private void DrawReorderRing(
        DrawingContext dc,
        LayoutGeometryResult layout,
        Geometry[] sliceGeometries,
        int targetIndex)
    {
        var shape = FindSliceShape(layout, sliceGeometries, targetIndex);
        if (shape is null)
        {
            return;
        }

        var ringColor = Color.FromRgb(0x2A, 0xF0, 0xFF);

        var haloPen = CreatePen(ApplyOpacity(ringColor, 0.26), 7.0);
        dc.DrawGeometry(null, haloPen, shape);

        var ringPen = new Pen(CreateBrush(ringColor), 2.4)
        {
            DashStyle = new DashStyle(new double[] { 3.0, 2.0 }, 0),
            LineJoin = PenLineJoin.Round
        };
        ringPen.Freeze();
        dc.DrawGeometry(null, ringPen, shape);
    }

    private static void DrawDropTargetHighlight(DrawingContext dc, Geometry shape, Color highlightColor)
    {
        var washBrush = CreateBrush(ApplyOpacity(highlightColor, 0.20));
        var haloPen = CreatePen(ApplyOpacity(highlightColor, 0.34), 8.0);
        var borderPen = CreatePen(highlightColor, 2.6);

        dc.DrawGeometry(washBrush, haloPen, shape);
        dc.DrawGeometry(null, borderPen, shape);
    }

    private void DrawDragGhostPill(
        DrawingContext dc,
        LayoutGeometryResult layout,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var sourceItem = GetSliceItem(_dragSourceSlotIndex);
        if (sourceItem is null)
        {
            return;
        }

        var isEmpty = sourceItem.ActionType == ActionType.Empty;
        var label = ResolveSliceLabel(sourceItem, isEmpty);

        string? cueText = null;
        var cueColor = Color.FromRgb(0x34, 0xD3, 0x99);
        if (_dragDropKind == SliceDragDropKind.MoveIntoSubmenu && _dragTargetSlotIndex >= 0)
        {
            var targetLabel = ResolveSliceLabel(GetSliceItem(_dragTargetSlotIndex), isEmpty: false);
            cueText = LocalizationManager.Instance.Format("studio.wheel.dropIntoSubmenuCue", targetLabel);
        }
        else if (_dragDropKind == SliceDragDropKind.MoveToParent && CanGoBack)
        {
            var parentLabel = Breadcrumbs is { Count: > 1 }
                ? Breadcrumbs[Breadcrumbs.Count - 2]
                : LocalizationManager.Instance.Get("overlay.rootTitleFallback");
            cueText = LocalizationManager.Instance.Format("studio.wheel.dropToParentCue", parentLabel);
        }
        else if (_dragDropKind == SliceDragDropKind.Reorder && _dragTargetSlotIndex >= 0)
        {
            cueColor = Color.FromRgb(0x2A, 0xF0, 0xFF);
            cueText = $"⇄ #{_dragTargetSlotIndex + 1}";
        }

        var accent = _dragDropKind != SliceDragDropKind.None
            ? cueColor
            : ParseColor(sourceItem.AccentOverride, palette.Accent);

        var titleFt = CreateFormattedText(
            label,
            palette.Typeface,
            11.5,
            CreateBrush(Colors.White),
            pixelsPerDip,
            150);

        FormattedText? cueFt = null;
        if (!string.IsNullOrEmpty(cueText))
        {
            cueFt = CreateFormattedText(
                cueText,
                palette.Typeface,
                10.0,
                CreateBrush(cueColor),
                pixelsPerDip,
                160);
        }

        var iconSize = 18.0;
        var padX = 10.0;
        var padY = 7.0;
        var gap = 7.0;
        var textWidth = Math.Max(titleFt.Width, cueFt?.Width ?? 0.0);
        var pillW = padX + iconSize + gap + textWidth + padX;
        var textHeight = titleFt.Height + (cueFt is not null ? cueFt.Height + 1.0 : 0.0);
        var pillH = Math.Max(iconSize, textHeight) + (padY * 2.0);

        var maxX = Math.Max(4.0, layout.CanvasSize.Width - pillW - 4.0);
        var maxY = Math.Max(4.0, layout.CanvasSize.Height - pillH - 4.0);
        var pillX = Math.Clamp(_dragCurrentPoint.X + 14.0, 4.0, maxX);
        var pillY = Math.Clamp(_dragCurrentPoint.Y + 14.0, 4.0, maxY);
        var pillRect = new Rect(pillX, pillY, pillW, pillH);

        var pillFill = CreateBrush(Color.FromArgb(0xE8, 0x0B, 0x12, 0x20));
        var pillHalo = CreatePen(ApplyOpacity(accent, 0.30), 4.5);
        var pillBorder = CreatePen(ApplyOpacity(accent, 0.92), 1.4);

        dc.DrawRoundedRectangle(pillFill, pillHalo, pillRect, 9, 9);
        dc.DrawRoundedRectangle(null, pillBorder, pillRect, 9, 9);

        var iconCenter = new Point(pillX + padX + (iconSize * 0.5), pillY + (pillH * 0.5));
        var preferVector = !isEmpty &&
                           !string.IsNullOrWhiteSpace(sourceItem.VectorIconKey) &&
                           string.IsNullOrWhiteSpace(sourceItem.IconPath) &&
                           BuiltInVectorIcons.TryGetByKey(sourceItem.VectorIconKey, out _);
        var bitmap = !isEmpty && !preferVector ? IconResolver?.Invoke(sourceItem) : null;
        if (bitmap is not null)
        {
            dc.DrawImage(bitmap, new Rect(iconCenter.X - (iconSize * 0.5), iconCenter.Y - (iconSize * 0.5), iconSize, iconSize));
        }
        else
        {
            var glyph = BuiltInVectorIcons.GetIconForSlice(sourceItem);
            DrawVectorIcon24(dc, glyph, iconCenter, iconSize, accent, strokeWidthIn24: 1.9);
        }

        var textX = pillX + padX + iconSize + gap;
        var textY = pillY + ((pillH - textHeight) * 0.5);
        dc.DrawText(titleFt, new Point(textX, textY));
        if (cueFt is not null)
        {
            dc.DrawText(cueFt, new Point(textX, textY + titleFt.Height + 1.0));
        }
    }

    private void DrawSlice(
        DrawingContext dc,
        SliceGeometry slice,
        Geometry shapeGeometry,
        ThemePalette palette,
        double pixelsPerDip,
        bool isHovered,
        bool isSelected)
    {
        var item = GetSliceItem(slice.Index);
        var isEmpty = item is null || item.ActionType == ActionType.Empty;
        var accent = ParseColor(item?.AccentOverride, palette.Accent);

        var activeDragSource = -1;
        if (IsDesignMode && AllowSlotDrag)
        {
            if (_isSliceDragging)
            {
                activeDragSource = _dragSourceSlotIndex;
            }
            else if (_isExternalSlotDragOver)
            {
                activeDragSource = _externalDragSourceIndex;
            }
        }

        var isDraggedSource = slice.Index == activeDragSource;
        if (isDraggedSource)
        {
            dc.PushOpacity(0.42);
        }

        var hasHoverOffset = isHovered && !DisableAllAnimations &&
                             (Math.Abs(slice.HoverOffsetVector.X) > 0.01 || Math.Abs(slice.HoverOffsetVector.Y) > 0.01);
        if (hasHoverOffset)
        {
            var offsetTransform = new TranslateTransform(slice.HoverOffsetVector.X, slice.HoverOffsetVector.Y);
            offsetTransform.Freeze();
            dc.PushTransform(offsetTransform);
        }

        try
        {

            // Simulated multi-pass neon glow (zero DropShadowEffect/BlurEffect)
            if (palette.GlowIntensity > 0.01 && (!isEmpty || isHovered || isSelected))
            {
                DrawSimulatedGlow(dc, shapeGeometry, accent, palette.BorderThickness, palette.GlowIntensity, isHovered || isSelected);
            }

            // Glass fill (vertical sheen gradient: lighter translucent top blending into base surface)
            Brush fillBrush;
            if (isEmpty)
            {
                var emptyAlpha = Math.Clamp(palette.BackgroundOpacity * (isHovered || isSelected ? 0.65 : 0.36), 0.08, 0.85);
                fillBrush = CreateGlassBrush(palette.Background, emptyAlpha, isHovered || isSelected ? 0.10 : 0.05);
            }
            else if (isHovered || isSelected)
            {
                var hoverColor = BlendColor(palette.HoverBackground, accent, 0.14);
                fillBrush = CreateGlassBrush(hoverColor, Math.Clamp(palette.BackgroundOpacity + 0.08, 0.18, 0.98), 0.16);
            }
            else
            {
                fillBrush = CreateGlassBrush(palette.Background, palette.BackgroundOpacity, 0.08);
            }

            // Crisp border pen
            Pen borderPen;
            if (isEmpty)
            {
                var dashColor = ApplyOpacity(accent, isHovered || isSelected ? 0.85 : 0.35);
                borderPen = new Pen(CreateBrush(dashColor), Math.Max(1.0, palette.BorderThickness))
                {
                    DashStyle = DashStyles.Dash
                };
                borderPen.Freeze();
            }
            else
            {
                var borderAlpha = isSelected ? 1.0 : (isHovered ? 0.96 : 0.45);
                var borderWidth = isHovered || isSelected
                    ? Math.Max(1.2, palette.BorderThickness + 0.65)
                    : palette.BorderThickness;
                borderPen = CreatePen(ApplyOpacity(accent, borderAlpha), borderWidth);
            }

            dc.DrawGeometry(fillBrush, borderPen, shapeGeometry);

            // Inner neon rim (clipped stroke so only the inside half shows) on hover / selection
            if (!isEmpty && (isHovered || isSelected))
            {
                dc.PushClip(shapeGeometry);
                var rimPen = CreatePen(ApplyOpacity(accent, isSelected ? 0.55 : 0.42), 5.0);
                dc.DrawGeometry(null, rimPen, shapeGeometry);
                dc.Pop();

                var innerSheenPen = CreatePen(ApplyOpacity(Colors.White, 0.14), 1.0);
                dc.DrawGeometry(null, innerSheenPen, shapeGeometry);
            }

            // Distinct design-mode selection frame
            if (isSelected)
            {
                var selectOuterPen = CreatePen(ApplyOpacity(Colors.White, 0.92), 1.5);
                dc.DrawGeometry(null, selectOuterPen, shapeGeometry);
            }

            DrawSliceContents(dc, slice, item, isEmpty, isHovered, isSelected, accent, palette, pixelsPerDip);
        }
        finally
        {
            if (hasHoverOffset)
            {
                dc.Pop();
            }

            if (isDraggedSource)
            {
                dc.Pop();
            }
        }
    }

    private void DrawSliceContents(
        DrawingContext dc,
        SliceGeometry slice,
        SliceItem? item,
        bool isEmpty,
        bool isHovered,
        bool isSelected,
        Color accent,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var (nodeW, nodeH, avail) = GetSliceDimensions(slice);
        var showLabel = palette.LabelMode switch
        {
            LabelMode.IconAndLabel => avail >= 36,
            LabelMode.HoverOnly => (isHovered || isSelected) && avail >= 36,
            _ => false
        };

        var iconSize = showLabel
            ? Math.Clamp(avail * 0.42, 16, 30)
            : Math.Clamp(avail * 0.52, 18, 36);

        var center = new Point(slice.Center.X, slice.Center.Y);
        var iconCenterY = showLabel ? center.Y - (iconSize * 0.25) : center.Y;

        // Draw Bitmap icon or built-in crisp vector fallback.
        // An explicitly chosen VectorIconKey (with no custom raster IconPath) wins over the Shell icon.
        var preferVector = !isEmpty && item is not null &&
                           !string.IsNullOrWhiteSpace(item.VectorIconKey) &&
                           string.IsNullOrWhiteSpace(item.IconPath) &&
                           BuiltInVectorIcons.TryGetByKey(item.VectorIconKey, out _);
        var bitmap = !isEmpty && !preferVector && item is not null ? IconResolver?.Invoke(item) : null;
        if (bitmap is not null)
        {
            var iconRect = new Rect(
                center.X - (iconSize * 0.5),
                iconCenterY - (iconSize * 0.5),
                iconSize,
                iconSize);
            dc.DrawImage(bitmap, iconRect);
        }
        else
        {
            var glyph = BuiltInVectorIcons.GetIconForSlice(item);
            var glyphColor = isEmpty
                ? ApplyOpacity(palette.Text, isHovered || isSelected ? 0.78 : 0.42)
                : (item?.ActionType == ActionType.Submenu || preferVector)
                    ? accent
                    : (isHovered ? Colors.White : palette.Text);
            DrawVectorIcon24(dc, glyph, new Point(center.X, iconCenterY), iconSize, glyphColor, strokeWidthIn24: isEmpty ? 2.0 : 1.85);
        }

        // Draw Label
        if (showLabel)
        {
            var labelText = ResolveSliceLabel(item, isEmpty);
            var fontSize = Math.Clamp(palette.FontSize * (avail < 56 ? 0.84 : 0.94), 9.0, 15.0);
            var maxWidth = slice.EffectiveShape == ItemShape.Sector
                ? Math.Max(42, avail * 1.08)
                : Math.Max(42, nodeW * 0.90);

            var textColor = isEmpty
                ? ApplyOpacity(palette.Text, isHovered || isSelected ? 0.82 : 0.48)
                : (isHovered ? Colors.White : ApplyOpacity(palette.Text, 0.94));

            var formatted = CreateFormattedText(
                labelText,
                palette.Typeface,
                fontSize,
                CreateBrush(textColor),
                pixelsPerDip,
                maxWidth);

            var labelY = center.Y + (iconSize * 0.28);
            var labelX = center.X - (formatted.Width * 0.5);
            dc.DrawText(formatted, new Point(labelX, labelY));
        }

        // Subtle digit badge 1-9
        if (palette.ShowDigitBadges && slice.Index is >= 0 and < 9)
        {
            DrawDigitBadge(dc, slice, nodeW, nodeH, isHovered || isSelected, palette, pixelsPerDip);
        }

        // Submenu chevron ›
        if (item?.ActionType == ActionType.Submenu)
        {
            DrawSubmenuChevron(dc, slice, nodeW, accent);
        }
    }

    private static void DrawDigitBadge(
        DrawingContext dc,
        SliceGeometry slice,
        double nodeW,
        double nodeH,
        bool emphasized,
        ThemePalette palette,
        double pixelsPerDip)
    {
        Point badgeCenter;
        if (slice.PolygonVertices.Count >= 3)
        {
            if (!TryGetPolygonBadgeCenter(slice, out badgeCenter))
            {
                return;
            }
        }
        else if (slice.EffectiveShape == ItemShape.Sector)
        {
            var band = slice.OuterRadiusDip - slice.InnerRadiusDip;
            if (band < 48)
            {
                return;
            }

            var rad = slice.MidAngleDeg * Math.PI / 180.0;
            var r = slice.InnerRadiusDip + 11.0;
            // Offset slightly from origin using slice.Center relative math
            var midR = (slice.InnerRadiusDip + slice.OuterRadiusDip) * 0.5;
            var deltaR = r - midR;
            badgeCenter = new Point(
                slice.Center.X + (deltaR * Math.Sin(rad)),
                slice.Center.Y - (deltaR * Math.Cos(rad)));
        }
        else
        {
            var (offsetX, offsetY) = slice.EffectiveShape switch
            {
                ItemShape.Circle => (nodeW * 0.22, nodeH * 0.19),
                ItemShape.Hexagon => (nodeW * 0.21, nodeH * 0.18),
                ItemShape.Pill => (nodeW * 0.30, nodeH * 0.18),
                _ => (nodeW * 0.27, nodeH * 0.26)
            };
            badgeCenter = new Point(
                slice.Center.X - offsetX,
                slice.Center.Y - offsetY);
        }

        var digitBrush = CreateBrush(ApplyOpacity(palette.Text, emphasized ? 0.85 : 0.42));
        var ft = CreateFormattedText(
            (slice.Index + 1).ToString(CultureInfo.InvariantCulture),
            palette.Typeface,
            9.5,
            digitBrush,
            pixelsPerDip,
            16);
        dc.DrawText(ft, new Point(badgeCenter.X - (ft.Width * 0.5), badgeCenter.Y - (ft.Height * 0.5)));
    }

    private static bool TryGetPolygonBadgeCenter(SliceGeometry slice, out Point badgeCenter)
    {
        badgeCenter = default;
        var verts = slice.PolygonVertices;
        var minX = double.MaxValue;
        var maxX = double.MinValue;
        var minY = double.MaxValue;
        var maxY = double.MinValue;
        for (var i = 0; i < verts.Count; i++)
        {
            minX = Math.Min(minX, verts[i].X);
            maxX = Math.Max(maxX, verts[i].X);
            minY = Math.Min(minY, verts[i].Y);
            maxY = Math.Max(maxY, verts[i].Y);
        }

        if (Math.Min(maxX - minX, maxY - minY) < 40.0)
        {
            return false;
        }

        // Pick the top-left-most vertex (prefer top, then left) and pull the badge inward from it.
        var best = 0;
        var bestScore = double.MaxValue;
        for (var i = 0; i < verts.Count; i++)
        {
            var score = verts[i].Y + (verts[i].X * 0.35);
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        var sumX = 0.0;
        var sumY = 0.0;
        for (var i = 0; i < verts.Count; i++)
        {
            sumX += verts[i].X;
            sumY += verts[i].Y;
        }

        var cx = sumX / verts.Count;
        var cy = sumY / verts.Count;
        foreach (var factor in new[] { 0.34, 0.42, 0.52 })
        {
            var candidate = new Point(
                verts[best].X + ((cx - verts[best].X) * factor),
                verts[best].Y + ((cy - verts[best].Y) * factor));
            if (IsInsidePolygon(verts, candidate))
            {
                badgeCenter = candidate;
                return true;
            }
        }

        return false;
    }

    private static bool IsInsidePolygon(IReadOnlyList<PointDip> verts, Point p)
    {
        var inside = false;
        for (int i = 0, j = verts.Count - 1; i < verts.Count; j = i++)
        {
            var a = verts[i];
            var b = verts[j];
            if (((a.Y > p.Y) != (b.Y > p.Y)) &&
                (p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X))
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static void DrawSubmenuChevron(
        DrawingContext dc,
        SliceGeometry slice,
        double nodeW,
        Color accent)
    {
        Point chevronCenter;
        if (slice.EffectiveShape == ItemShape.Sector)
        {
            var band = slice.OuterRadiusDip - slice.InnerRadiusDip;
            if (band < 48)
            {
                return;
            }

            var rad = slice.MidAngleDeg * Math.PI / 180.0;
            var r = slice.OuterRadiusDip - 11.0;
            var midR = (slice.InnerRadiusDip + slice.OuterRadiusDip) * 0.5;
            var deltaR = r - midR;
            chevronCenter = new Point(
                slice.Center.X + (deltaR * Math.Sin(rad)),
                slice.Center.Y - (deltaR * Math.Cos(rad)));
        }
        else
        {
            chevronCenter = new Point(
                slice.Center.X + (nodeW * 0.35),
                slice.Center.Y);
            if (slice.PolygonVertices.Count >= 3 && !IsInsidePolygon(slice.PolygonVertices, new Point(chevronCenter.X + 7.0, chevronCenter.Y)))
            {
                return;
            }
        }

        DrawVectorIcon24(dc, BuiltInVectorIcons.ChevronRight, chevronCenter, 11.0, ApplyOpacity(accent, 0.90), strokeWidthIn24: 2.3);
    }

    private static Geometry BuildHubShapeGeometry(HubGeometry hub)
    {
        if (hub.IsCircular)
        {
            var g = new EllipseGeometry(new Point(hub.Center.X, hub.Center.Y), hub.RadiusDip, hub.RadiusDip);
            g.Freeze();
            return g;
        }

        if (hub.PolygonVertices.Count >= 3)
        {
            return BuildRoundedPolygonGeometry(hub.PolygonVertices, hub.CornerRadiusDip);
        }

        var bounds = new Rect(hub.Bounds.X, hub.Bounds.Y, hub.Bounds.Width, hub.Bounds.Height);
        var corner = Math.Min(12.0, Math.Min(bounds.Width, bounds.Height) * 0.32);
        var rectGeom = new RectangleGeometry(bounds, corner, corner);
        rectGeom.Freeze();
        return rectGeom;
    }

    private void DrawHub(
        DrawingContext dc,
        LayoutGeometryResult layout,
        Geometry hubShape,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var hub = layout.Hub;
        var hubHovered = _hoveredHubRegion == HitRegionKind.CenterHub;
        var hubFillColor = hubHovered
            ? BlendColor(palette.HoverBackground, palette.Accent, 0.10)
            : BlendColor(palette.Background, Colors.Black, 0.16);
        var hubFill = CreateGlassBrush(
            hubFillColor,
            Math.Clamp(palette.BackgroundOpacity + 0.06, 0.25, 0.98),
            hubHovered ? 0.16 : 0.09);
        var hubPen = CreatePen(ApplyOpacity(palette.Accent, hubHovered ? 0.95 : 0.65), Math.Max(1.2, palette.BorderThickness));

        if (hub.IsCircular)
        {
            var center = new Point(hub.Center.X, hub.Center.Y);
            if (palette.GlowIntensity > 0.01)
            {
                DrawSimulatedGlow(dc, hubShape, palette.Accent, palette.BorderThickness, palette.GlowIntensity, hubHovered);
            }

            dc.DrawGeometry(hubFill, hubPen, hubShape);

            if (hub.RadiusDip > 12)
            {
                var ringAlpha = IsShowingHubSearchCue ? 0.44 : 0.22;
                var ringWidth = IsShowingHubSearchCue ? 1.4 : 1.0;
                var innerRingPen = CreatePen(ApplyOpacity(palette.Accent, ringAlpha), ringWidth);
                dc.DrawEllipse(null, innerRingPen, center, hub.RadiusDip - 4.0, hub.RadiusDip - 4.0);
            }

            DrawCircularHubText(dc, hub, palette, pixelsPerDip);
        }
        else if (hub.PolygonVertices.Count >= 3)
        {
            if (palette.GlowIntensity > 0.01)
            {
                DrawSimulatedGlow(dc, hubShape, palette.Accent, palette.BorderThickness, palette.GlowIntensity, hubHovered);
            }

            dc.DrawGeometry(hubFill, hubPen, hubShape);

            if (hubHovered)
            {
                dc.PushClip(hubShape);
                dc.DrawGeometry(null, CreatePen(ApplyOpacity(palette.Accent, 0.30), 5.0), hubShape);
                dc.Pop();
            }

            DrawCircularHubText(dc, hub, palette, pixelsPerDip);
        }
        else
        {
            if (palette.GlowIntensity > 0.01)
            {
                DrawSimulatedGlow(dc, hubShape, palette.Accent, palette.BorderThickness, palette.GlowIntensity, hubHovered);
            }

            dc.DrawGeometry(hubFill, hubPen, hubShape);
            DrawBarHubText(dc, hub, palette, pixelsPerDip);
        }

        // Interactive Back ← button (shown only when CanGoBack)
        if (CanGoBack && hub.BackButtonBounds.Width > 4 && hub.BackButtonBounds.Height > 4)
        {
            DrawChromeButton(
                dc,
                hub.BackButtonBounds,
                BuiltInVectorIcons.BackArrow,
                _hoveredHubRegion == HitRegionKind.BackButton,
                palette);
        }

        // Interactive Settings ⚙ button (centered horizontally on root hub when Back is hidden)
        var settingsBounds = ResolveEffectiveSettingsBounds(hub);
        if (settingsBounds.Width > 4 && settingsBounds.Height > 4)
        {
            DrawChromeButton(
                dc,
                settingsBounds,
                BuiltInVectorIcons.SettingsGear,
                _hoveredHubRegion == HitRegionKind.SettingsButton,
                palette);
        }
    }

    private bool IsShowingHubSearchCue =>
        !IsDesignMode && !CanGoBack && ShowSearchButton && _hoveredHubRegion == HitRegionKind.CenterHub && HoveredSlotIndex < 0;

    private void DrawCircularHubText(
        DrawingContext dc,
        HubGeometry hub,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var (title, crumbText) = ResolveHubTexts();
        var maxWidth = Math.Max(32, (hub.RadiusDip * 2.0) - 18.0);
        var titleFontSize = Math.Clamp(palette.FontSize * 0.92, 9.5, 14.0);

        // Position text to avoid overlapping BackButtonBounds / SettingsButtonBounds
        var buttonsCenterY = CanGoBack
            ? (hub.BackButtonBounds.CenterY + hub.SettingsButtonBounds.CenterY) * 0.5
            : hub.SettingsButtonBounds.CenterY;
        var buttonsInLowerHalf = buttonsCenterY > hub.Center.Y + 4.0;
        var buttonsInUpperHalf = buttonsCenterY < hub.Center.Y - 4.0;

        double titleCenterY;
        double? crumbCenterY = null;

        if (buttonsInLowerHalf)
        {
            titleCenterY = hub.Center.Y - (hub.RadiusDip * 0.22);
            if (!string.IsNullOrEmpty(crumbText))
            {
                crumbCenterY = hub.Center.Y - (hub.RadiusDip * 0.50);
            }
        }
        else if (buttonsInUpperHalf)
        {
            titleCenterY = hub.Center.Y + (hub.RadiusDip * 0.24);
            if (!string.IsNullOrEmpty(crumbText))
            {
                crumbCenterY = hub.Center.Y + (hub.RadiusDip * 0.54);
            }
        }
        else
        {
            // Buttons straddle center Y: put title above buttons and breadcrumbs below buttons
            titleCenterY = hub.Center.Y - (hub.RadiusDip * 0.48);
            if (!string.IsNullOrEmpty(crumbText))
            {
                crumbCenterY = hub.Center.Y + (hub.RadiusDip * 0.44);
            }
        }

        if (IsShowingHubSearchCue)
        {
            var cueLabel = LocalizationManager.Instance.Get("overlay.hubSearchCue");
            var cueIconSize = Math.Clamp(titleFontSize + 1.5, 10.5, 14.0);
            var cueGap = 4.0;
            var cueMaxTextWidth = Math.Max(20, maxWidth - cueIconSize - cueGap - 4.0);
            var cueText = CreateFormattedText(
                cueLabel,
                palette.Typeface,
                titleFontSize,
                CreateBrush(palette.Text),
                pixelsPerDip,
                cueMaxTextWidth);

            var totalW = cueIconSize + cueGap + cueText.Width;
            var startX = hub.Center.X - (totalW * 0.5);
            DrawVectorIcon24(
                dc,
                BuiltInVectorIcons.SearchGlass,
                new Point(startX + (cueIconSize * 0.5), titleCenterY),
                cueIconSize,
                palette.Accent,
                strokeWidthIn24: 2.2);
            dc.DrawText(cueText, new Point(startX + cueIconSize + cueGap, titleCenterY - (cueText.Height * 0.5)));
            return;
        }

        var titleText = CreateFormattedText(
            title,
            palette.Typeface,
            titleFontSize,
            CreateBrush(palette.Text),
            pixelsPerDip,
            maxWidth);
        dc.DrawText(titleText, new Point(hub.Center.X - (titleText.Width * 0.5), titleCenterY - (titleText.Height * 0.5)));

        if (crumbCenterY.HasValue && !string.IsNullOrEmpty(crumbText))
        {
            var crumbFt = CreateFormattedText(
                crumbText,
                palette.Typeface,
                Math.Max(8.5, titleFontSize - 2.2),
                CreateBrush(ApplyOpacity(palette.Accent, 0.88)),
                pixelsPerDip,
                maxWidth);
            dc.DrawText(crumbFt, new Point(hub.Center.X - (crumbFt.Width * 0.5), crumbCenterY.Value - (crumbFt.Height * 0.5)));
        }
    }

    private void DrawBarHubText(
        DrawingContext dc,
        HubGeometry hub,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var (title, crumbText) = ResolveHubTexts();
        var bounds = hub.Bounds;

        // Compute horizontal span excluding Back/Settings buttons on left/right edges
        var textLeft = bounds.X + 10.0;
        var textRight = bounds.Right - 10.0;

        if (CanGoBack && hub.BackButtonBounds.Width > 0)
        {
            if (hub.BackButtonBounds.CenterX < bounds.CenterX)
            {
                textLeft = Math.Max(textLeft, hub.BackButtonBounds.Right + 6.0);
            }
            else
            {
                textRight = Math.Min(textRight, hub.BackButtonBounds.X - 6.0);
            }
        }

        if (hub.SettingsButtonBounds.Width > 0)
        {
            if (hub.SettingsButtonBounds.CenterX < bounds.CenterX)
            {
                textLeft = Math.Max(textLeft, hub.SettingsButtonBounds.Right + 6.0);
            }
            else
            {
                textRight = Math.Min(textRight, hub.SettingsButtonBounds.X - 6.0);
            }
        }

        var availableWidth = Math.Max(36.0, textRight - textLeft);
        var centerX = (textLeft + textRight) * 0.5;
        var titleFontSize = Math.Clamp(palette.FontSize * 0.94, 9.5, 14.0);

        if (!string.IsNullOrEmpty(crumbText) && bounds.Height >= 32)
        {
            var combined = $"{crumbText}  ·  {title}";
            var ft = CreateFormattedText(combined, palette.Typeface, titleFontSize, CreateBrush(palette.Text), pixelsPerDip, availableWidth);
            dc.DrawText(ft, new Point(centerX - (ft.Width * 0.5), bounds.CenterY - (ft.Height * 0.5)));
        }
        else
        {
            var ft = CreateFormattedText(title, palette.Typeface, titleFontSize, CreateBrush(palette.Text), pixelsPerDip, availableWidth);
            dc.DrawText(ft, new Point(centerX - (ft.Width * 0.5), bounds.CenterY - (ft.Height * 0.5)));
        }
    }

    private static string ResolveSliceLabel(SliceItem? item, bool isEmpty)
    {
        var label = item?.Label;
        if (string.IsNullOrWhiteSpace(label))
        {
            return LocalizationManager.Instance.Get("overlay.emptySlotHint");
        }

        if (isEmpty)
        {
            var trimmed = label.Trim();
            if (trimmed == "+ Добавить" || trimmed == "+ Add")
            {
                return LocalizationManager.Instance.Get("overlay.emptySlotHint");
            }
        }

        return label;
    }

    private (string Title, string? BreadcrumbText) ResolveHubTexts()
    {
        var hoveredItem = HoveredSlotIndex >= 0 ? GetSliceItem(HoveredSlotIndex) : null;
        var hoveredEmpty = hoveredItem is not null && hoveredItem.ActionType == ActionType.Empty;
        var title = hoveredItem is not null && !string.IsNullOrWhiteSpace(hoveredItem.Label)
            ? ResolveSliceLabel(hoveredItem, hoveredEmpty)
            : (string.IsNullOrWhiteSpace(MenuNode?.Title)
                ? LocalizationManager.Instance.Get("overlay.rootTitleFallback")
                : MenuNode!.Title);

        var crumbText = Breadcrumbs is { Count: > 1 }
            ? string.Join(" › ", Breadcrumbs)
            : null;

        return (title, crumbText);
    }

    private static void DrawChromeButton(
        DrawingContext dc,
        RectDip boundsDip,
        StreamGeometry icon,
        bool isHovered,
        ThemePalette palette)
    {
        var rect = new Rect(boundsDip.X, boundsDip.Y, boundsDip.Width, boundsDip.Height);
        var center = new Point(rect.X + (rect.Width * 0.5), rect.Y + (rect.Height * 0.5));
        var radius = Math.Min(rect.Width, rect.Height) * 0.5;

        var fill = CreateBrush(ApplyOpacity(palette.Accent, isHovered ? 0.30 : 0.10));
        var pen = CreatePen(ApplyOpacity(palette.Accent, isHovered ? 0.95 : 0.38), isHovered ? 1.2 : 0.9);
        dc.DrawEllipse(fill, pen, center, radius, radius);

        var iconSize = Math.Clamp(Math.Min(rect.Width, rect.Height) * 0.62, 10, 18);
        var iconColor = isHovered ? Colors.White : ApplyOpacity(palette.Text, 0.90);
        DrawVectorIcon24(dc, icon, center, iconSize, iconColor, strokeWidthIn24: 2.0);
    }

    private static void DrawSimulatedGlow(
        DrawingContext dc,
        Geometry geometry,
        Color accent,
        double baseThickness,
        double glowIntensity,
        bool emphasized)
    {
        var boost = emphasized ? 1.35 : 0.65;
        var outerAlpha = Math.Clamp(0.11 * glowIntensity * boost, 0.01, 0.32);
        var midAlpha = Math.Clamp(0.24 * glowIntensity * boost, 0.02, 0.52);

        var outerPen = CreatePen(ApplyOpacity(accent, outerAlpha), baseThickness + (7.5 * glowIntensity));
        var midPen = CreatePen(ApplyOpacity(accent, midAlpha), baseThickness + (3.2 * glowIntensity));

        dc.DrawGeometry(null, outerPen, geometry);
        dc.DrawGeometry(null, midPen, geometry);
    }

    private static Geometry BuildSliceShapeGeometry(SliceGeometry slice, PointDip origin)
    {
        // Adaptive polygon tiles (triangles, squares, pentagons, hexagons, trapezoids ...)
        if (slice.PolygonVertices.Count >= 3)
        {
            return BuildRoundedPolygonGeometry(slice.PolygonVertices, slice.CornerRadiusDip);
        }

        switch (slice.EffectiveShape)
        {
            case ItemShape.Sector:
                return BuildAnnularSectorGeometry(
                    origin,
                    slice.InnerRadiusDip,
                    slice.OuterRadiusDip,
                    slice.StartAngleDeg,
                    slice.EndAngleDeg);

            case ItemShape.Circle:
            {
                var (w, h, _) = GetSliceDimensions(slice);
                var g = new EllipseGeometry(new Point(slice.Center.X, slice.Center.Y), w * 0.5, h * 0.5);
                g.Freeze();
                return g;
            }

            case ItemShape.RoundedSquare:
            {
                var (w, h, _) = GetSliceDimensions(slice);
                var r = Math.Clamp(slice.CornerRadiusDip, 0, Math.Min(w, h) * 0.5);
                var g = new RectangleGeometry(
                    new Rect(slice.Center.X - (w * 0.5), slice.Center.Y - (h * 0.5), w, h),
                    r,
                    r);
                g.Freeze();
                return g;
            }

            case ItemShape.Pill:
            {
                var (w, h, _) = GetSliceDimensions(slice);
                var r = Math.Min(w, h) * 0.5;
                var g = new RectangleGeometry(
                    new Rect(slice.Center.X - (w * 0.5), slice.Center.Y - (h * 0.5), w, h),
                    r,
                    r);
                g.Freeze();
                return g;
            }

            case ItemShape.Hexagon:
                return BuildHexagonGeometry(slice);

            default:
            {
                var (w, h, _) = GetSliceDimensions(slice);
                var g = new RectangleGeometry(
                    new Rect(slice.Center.X - (w * 0.5), slice.Center.Y - (h * 0.5), w, h),
                    8,
                    8);
                g.Freeze();
                return g;
            }
        }
    }

    /// <summary>
    /// Builds a closed polygon whose corners are softened with quadratic-Bezier fillets.
    /// Fillet radius is capped at 42% of the shorter adjacent edge so neighbouring fillets never overlap;
    /// radii &lt;= 0.25 DIP produce razor-sharp corners.
    /// </summary>
    public static Geometry BuildRoundedPolygonGeometry(IReadOnlyList<PointDip> vertices, double cornerRadiusDip)
    {
        var n = vertices?.Count ?? 0;
        if (vertices is null || n < 3)
        {
            return System.Windows.Media.Geometry.Empty;
        }

        var starts = new Point[n];
        var ends = new Point[n];
        var corners = new Point[n];
        var rounded = new bool[n];
        var radius = double.IsFinite(cornerRadiusDip) ? Math.Max(0.0, cornerRadiusDip) : 0.0;

        for (var i = 0; i < n; i++)
        {
            var prev = vertices[(i + n - 1) % n];
            var cur = vertices[i];
            var next = vertices[(i + 1) % n];
            corners[i] = new Point(cur.X, cur.Y);

            var vpx = prev.X - cur.X;
            var vpy = prev.Y - cur.Y;
            var vnx = next.X - cur.X;
            var vny = next.Y - cur.Y;
            var lenPrev = Math.Sqrt((vpx * vpx) + (vpy * vpy));
            var lenNext = Math.Sqrt((vnx * vnx) + (vny * vny));

            var r = Math.Min(radius, Math.Min(lenPrev, lenNext) * 0.42);
            if (r <= 0.25 || lenPrev < 1e-6 || lenNext < 1e-6)
            {
                starts[i] = corners[i];
                ends[i] = corners[i];
                continue;
            }

            rounded[i] = true;
            starts[i] = new Point(cur.X + (vpx / lenPrev * r), cur.Y + (vpy / lenPrev * r));
            ends[i] = new Point(cur.X + (vnx / lenNext * r), cur.Y + (vny / lenNext * r));
        }

        var stream = new StreamGeometry();
        using (var ctx = stream.Open())
        {
            // Begin where corner 0 ends so the closing segment finishes with corner 0's fillet.
            ctx.BeginFigure(rounded[0] ? ends[0] : corners[0], isFilled: true, isClosed: true);
            for (var i = 1; i < n; i++)
            {
                if (rounded[i])
                {
                    ctx.LineTo(starts[i], true, false);
                    ctx.QuadraticBezierTo(corners[i], ends[i], true, false);
                }
                else
                {
                    ctx.LineTo(corners[i], true, false);
                }
            }

            if (rounded[0])
            {
                ctx.LineTo(starts[0], true, false);
                ctx.QuadraticBezierTo(corners[0], ends[0], true, false);
            }
        }

        stream.Freeze();
        return stream;
    }

    private static Brush CreateGlassBrush(Color baseColor, double alpha, double sheen)
    {
        var top = ApplyOpacity(BlendColor(baseColor, Colors.White, sheen), Math.Min(1.0, alpha + 0.07));
        var mid = ApplyOpacity(baseColor, alpha);
        var bottom = ApplyOpacity(BlendColor(baseColor, Colors.Black, 0.06), alpha);
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(top, 0.0),
            new GradientStop(mid, 0.55),
            new GradientStop(bottom, 1.0)
        }, new Point(0.5, 0.0), new Point(0.5, 1.0));
        brush.Freeze();
        return brush;
    }

    private static Geometry BuildAnnularSectorGeometry(
        PointDip origin,
        double innerRadius,
        double outerRadius,
        double startAngleDeg,
        double endAngleDeg)
    {
        var sweep = endAngleDeg - startAngleDeg;
        if (sweep <= 0.01)
        {
            return System.Windows.Media.Geometry.Empty;
        }

        if (sweep >= 359.9)
        {
            var outerCircle = new EllipseGeometry(new Point(origin.X, origin.Y), outerRadius, outerRadius);
            var innerCircle = new EllipseGeometry(new Point(origin.X, origin.Y), innerRadius, innerRadius);
            var ring = new CombinedGeometry(GeometryCombineMode.Exclude, outerCircle, innerCircle);
            ring.Freeze();
            return ring;
        }

        var isLargeArc = sweep > 180.0;
        var pOuterStart = PolarNorthCw(origin, outerRadius, startAngleDeg);
        var pOuterEnd = PolarNorthCw(origin, outerRadius, endAngleDeg);
        var pInnerEnd = PolarNorthCw(origin, innerRadius, endAngleDeg);
        var pInnerStart = PolarNorthCw(origin, innerRadius, startAngleDeg);

        var stream = new StreamGeometry();
        using (var ctx = stream.Open())
        {
            ctx.BeginFigure(pOuterStart, isFilled: true, isClosed: true);
            ctx.ArcTo(pOuterEnd, new Size(outerRadius, outerRadius), 0, isLargeArc, SweepDirection.Clockwise, true, false);
            ctx.LineTo(pInnerEnd, true, false);
            ctx.ArcTo(pInnerStart, new Size(innerRadius, innerRadius), 0, isLargeArc, SweepDirection.Counterclockwise, true, false);
        }

        stream.Freeze();
        return stream;
    }

    private static Geometry BuildHexagonGeometry(SliceGeometry slice)
    {
        var stream = new StreamGeometry();
        using (var ctx = stream.Open())
        {
            if (slice.PolygonVertices.Count >= 3)
            {
                ctx.BeginFigure(new Point(slice.PolygonVertices[0].X, slice.PolygonVertices[0].Y), isFilled: true, isClosed: true);
                for (var i = 1; i < slice.PolygonVertices.Count; i++)
                {
                    ctx.LineTo(new Point(slice.PolygonVertices[i].X, slice.PolygonVertices[i].Y), true, false);
                }
            }
            else
            {
                var (w, h, _) = GetSliceDimensions(slice);
                var r = Math.Min(w, h) * 0.5;
                for (var i = 0; i < 6; i++)
                {
                    var pt = PolarNorthCw(slice.Center, r, i * 60.0);
                    if (i == 0)
                    {
                        ctx.BeginFigure(pt, isFilled: true, isClosed: true);
                    }
                    else
                    {
                        ctx.LineTo(pt, true, false);
                    }
                }
            }
        }

        stream.Freeze();
        return stream;
    }

    private static (double Width, double Height, double Available) GetSliceDimensions(SliceGeometry slice)
    {
        if (slice.EffectiveShape == ItemShape.Sector)
        {
            var band = Math.Max(20.0, slice.OuterRadiusDip - slice.InnerRadiusDip);
            var midR = (slice.InnerRadiusDip + slice.OuterRadiusDip) * 0.5;
            var sweepRad = Math.Abs(slice.EndAngleDeg - slice.StartAngleDeg) * Math.PI / 180.0;
            var chord = 2.0 * midR * Math.Sin(Math.Min(Math.PI, sweepRad) * 0.5);
            var avail = Math.Max(20.0, Math.Min(band * 0.84, chord * 0.84));
            return (avail, avail, avail);
        }

        var w = slice.WidthDip > 0 ? slice.WidthDip : slice.Bounds.Width;
        var h = slice.HeightDip > 0 ? slice.HeightDip : slice.Bounds.Height;
        if (w <= 0) w = 48;
        if (h <= 0) h = 48;
        return (w, h, Math.Min(w, h) * 0.88);
    }

    private static Point PolarNorthCw(PointDip origin, double radius, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return new Point(origin.X + (radius * Math.Sin(rad)), origin.Y - (radius * Math.Cos(rad)));
    }

    private static void DrawVectorIcon24(
        DrawingContext dc,
        StreamGeometry geometry,
        Point center,
        double targetSize,
        Color color,
        double strokeWidthIn24)
    {
        var scale = targetSize / 24.0;
        if (scale <= 0.01)
        {
            return;
        }

        var transform = new Matrix();
        transform.Scale(scale, scale);
        transform.Translate(center.X - (targetSize * 0.5), center.Y - (targetSize * 0.5));
        var matrixTransform = new MatrixTransform(transform);
        matrixTransform.Freeze();

        var pen = new Pen(CreateBrush(color), strokeWidthIn24)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        dc.PushTransform(matrixTransform);
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
    }

    private static FormattedText CreateFormattedText(
        string text,
        Typeface typeface,
        double fontSize,
        Brush brush,
        double pixelsPerDip,
        double maxTextWidth)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            brush,
            pixelsPerDip)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxTextWidth = Math.Max(12.0, maxTextWidth)
        };
        return ft;
    }

    private SliceItem? GetSliceItem(int index)
    {
        var slices = MenuNode?.Slices;
        return slices is not null && index >= 0 && index < slices.Count
            ? slices[index]
            : null;
    }

    private static SolidColorBrush CreateBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static Pen CreatePen(Color color, double thickness)
    {
        var p = new Pen(CreateBrush(color), Math.Max(0.1, thickness))
        {
            LineJoin = PenLineJoin.Round
        };
        p.Freeze();
        return p;
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        try
        {
            var converted = ColorConverter.ConvertFromString(hex.Trim());
            if (converted is Color c)
            {
                return c;
            }
        }
        catch
        {
            // Ignore malformed color strings in live editing.
        }

        return fallback;
    }

    private static Color ApplyOpacity(Color color, double opacity)
    {
        var a = (byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255);
        return Color.FromArgb(a, color.R, color.G, color.B);
    }

    private static Color BlendColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromArgb(
            (byte)Math.Round(a.A + ((b.A - a.A) * t)),
            (byte)Math.Round(a.R + ((b.R - a.R) * t)),
            (byte)Math.Round(a.G + ((b.G - a.G) * t)),
            (byte)Math.Round(a.B + ((b.B - a.B) * t)));
    }

    private readonly record struct ThemeCacheKey(
        string? AccentColor,
        string? BackgroundColor,
        string? HoverBackgroundColor,
        string? TextColor,
        double BackgroundOpacity,
        double GlowIntensity,
        double BorderThicknessDip,
        string? FontFamily,
        double FontSizeDip,
        LabelMode LabelMode,
        bool ShowDigitBadges)
    {
        public static ThemeCacheKey FromConfig(ThemeConfig theme) => new(
            theme.AccentColor,
            theme.BackgroundColor,
            theme.HoverBackgroundColor,
            theme.TextColor,
            theme.BackgroundOpacity,
            theme.GlowIntensity,
            theme.BorderThicknessDip,
            theme.FontFamily,
            theme.FontSizeDip,
            theme.LabelMode,
            theme.ShowDigitBadges);
    }

    private readonly record struct ThemePalette(
        Color Accent,
        Color Background,
        Color HoverBackground,
        Color Text,
        double BackgroundOpacity,
        double GlowIntensity,
        double BorderThickness,
        double FontSize,
        LabelMode LabelMode,
        Typeface Typeface,
        bool ShowDigitBadges)
    {
        public static ThemePalette FromConfig(ThemeConfig theme)
        {
            var fontName = string.IsNullOrWhiteSpace(theme.FontFamily) ? "Segoe UI" : theme.FontFamily;
            var typeface = new Typeface(
                new FontFamily(fontName),
                FontStyles.Normal,
                FontWeights.SemiBold,
                FontStretches.Normal);

            return new ThemePalette(
                Accent: ParseColor(theme.AccentColor, Color.FromRgb(0x00, 0xE5, 0xFF)),
                Background: ParseColor(theme.BackgroundColor, Color.FromArgb(0xE0, 0x0E, 0x14, 0x20)),
                HoverBackground: ParseColor(theme.HoverBackgroundColor, Color.FromArgb(0xF2, 0x15, 0x24, 0x38)),
                Text: ParseColor(theme.TextColor, Color.FromRgb(0xF1, 0xF5, 0xF9)),
                BackgroundOpacity: Math.Clamp(theme.BackgroundOpacity, 0.10, 1.0),
                GlowIntensity: Math.Clamp(theme.GlowIntensity, 0.0, 1.0),
                BorderThickness: Math.Clamp(theme.BorderThicknessDip, 0.0, 6.0),
                FontSize: Math.Clamp(theme.FontSizeDip, 9.0, 22.0),
                LabelMode: theme.LabelMode,
                Typeface: typeface,
                ShowDigitBadges: theme.ShowDigitBadges);
        }
    }
}
