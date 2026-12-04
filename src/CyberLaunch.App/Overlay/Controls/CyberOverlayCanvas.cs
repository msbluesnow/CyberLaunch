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
            canvas.InvalidateVisual();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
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
        UpdateHoverFromPoint(e.GetPosition(this));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHoverState();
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
                RaiseEmptySlotInvoked(hit.SlotIndex);
            }
            else if (e.ClickCount >= 2 && item.ActionType == ActionType.Submenu)
            {
                RaiseSlotInvoked(hit.SlotIndex);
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
            InvokeLiveSlice(hit.SlotIndex);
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

            case HitRegionKind.Slice:
                InvokeLiveSlice(hit.SlotIndex);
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
        if (!IsDesignMode || !e.Data.GetDataPresent(DataFormats.FileDrop))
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
            ClearHoverState();
        }
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (!IsDesignMode || !e.Data.GetDataPresent(DataFormats.FileDrop))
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

    private void InvokeLiveSlice(int slotIndex)
    {
        var item = GetSliceItem(slotIndex);
        if (item is null || item.ActionType == ActionType.Empty)
        {
            RaiseEmptySlotInvoked(slotIndex);
        }
        else
        {
            RaiseSlotInvoked(slotIndex);
        }
    }

    private HitTestResult HitTestAt(Point point)
    {
        var geom = Geometry;
        if (geom is null)
        {
            return HitTestResult.None;
        }

        var hit = geom.HitTest(new PointDip(point.X, point.Y));
        if (hit.Region == HitRegionKind.BackButton && !CanGoBack)
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        return hit;
    }

    private void UpdateHoverFromPoint(Point point) => UpdateHoverFromHit(HitTestAt(point));

    private void UpdateHoverFromHit(HitTestResult hit)
    {
        var nextSlot = hit.Region == HitRegionKind.Slice ? hit.SlotIndex : -1;
        var nextHub = hit.Region is HitRegionKind.BackButton or HitRegionKind.SettingsButton or HitRegionKind.CenterHub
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
        var palette = ThemePalette.FromConfig(theme);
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
                DrawSlice(dc, geom, slice, palette, pixelsPerDip, isHovered: false, isSelected: false);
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
                DrawSlice(dc, geom, slice, palette, pixelsPerDip, isHovered, isSelected);
            }
        }

        DrawHub(dc, geom, palette, pixelsPerDip);
    }

    private void DrawSlice(
        DrawingContext dc,
        LayoutGeometryResult layout,
        SliceGeometry slice,
        ThemePalette palette,
        double pixelsPerDip,
        bool isHovered,
        bool isSelected)
    {
        var item = GetSliceItem(slice.Index);
        var isEmpty = item is null || item.ActionType == ActionType.Empty;
        var accent = ParseColor(item?.AccentOverride, palette.Accent);

        var hasHoverOffset = isHovered && !DisableAllAnimations &&
                             (Math.Abs(slice.HoverOffsetVector.X) > 0.01 || Math.Abs(slice.HoverOffsetVector.Y) > 0.01);
        if (hasHoverOffset)
        {
            dc.PushTransform(new TranslateTransform(slice.HoverOffsetVector.X, slice.HoverOffsetVector.Y));
        }

        try
        {
            var shapeGeometry = BuildSliceShapeGeometry(slice, layout.Origin);

            // Simulated multi-pass neon glow (zero DropShadowEffect/BlurEffect)
            if (palette.GlowIntensity > 0.01 && (!isEmpty || isHovered || isSelected))
            {
                DrawSimulatedGlow(dc, shapeGeometry, accent, palette.BorderThickness, palette.GlowIntensity, isHovered || isSelected);
            }

            // Glass fill
            Brush fillBrush;
            if (isEmpty)
            {
                var emptyAlpha = Math.Clamp(palette.BackgroundOpacity * (isHovered || isSelected ? 0.65 : 0.36), 0.08, 0.85);
                fillBrush = CreateBrush(ApplyOpacity(palette.Background, emptyAlpha));
            }
            else if (isHovered || isSelected)
            {
                var hoverColor = BlendColor(palette.HoverBackground, accent, 0.14);
                fillBrush = CreateBrush(ApplyOpacity(hoverColor, Math.Clamp(palette.BackgroundOpacity + 0.08, 0.18, 0.98)));
            }
            else
            {
                fillBrush = CreateBrush(ApplyOpacity(palette.Background, palette.BackgroundOpacity));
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

            // Subtle inner top sheen on filled slices
            if (!isEmpty && isHovered)
            {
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

        // Draw Bitmap icon or built-in crisp vector fallback
        var bitmap = !isEmpty && item is not null ? IconResolver?.Invoke(item) : null;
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
                : item?.ActionType == ActionType.Submenu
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
        if (slice.Index is >= 0 and < 9)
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
        if (slice.EffectiveShape == ItemShape.Sector)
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
        }

        DrawVectorIcon24(dc, BuiltInVectorIcons.ChevronRight, chevronCenter, 11.0, ApplyOpacity(accent, 0.90), strokeWidthIn24: 2.3);
    }

    private void DrawHub(
        DrawingContext dc,
        LayoutGeometryResult layout,
        ThemePalette palette,
        double pixelsPerDip)
    {
        var hub = layout.Hub;
        var hubHovered = _hoveredHubRegion == HitRegionKind.CenterHub;
        var hubFillColor = hubHovered
            ? BlendColor(palette.HoverBackground, palette.Accent, 0.10)
            : BlendColor(palette.Background, Colors.Black, 0.16);
        var hubFill = CreateBrush(ApplyOpacity(hubFillColor, Math.Clamp(palette.BackgroundOpacity + 0.06, 0.25, 0.98)));
        var hubPen = CreatePen(ApplyOpacity(palette.Accent, hubHovered ? 0.95 : 0.65), Math.Max(1.2, palette.BorderThickness));

        Geometry hubShape;
        if (hub.IsCircular)
        {
            var center = new Point(hub.Center.X, hub.Center.Y);
            hubShape = new EllipseGeometry(center, hub.RadiusDip, hub.RadiusDip);
            hubShape.Freeze();

            if (palette.GlowIntensity > 0.01)
            {
                DrawSimulatedGlow(dc, hubShape, palette.Accent, palette.BorderThickness, palette.GlowIntensity, hubHovered);
            }

            dc.DrawGeometry(hubFill, hubPen, hubShape);

            if (hub.RadiusDip > 12)
            {
                var innerRingPen = CreatePen(ApplyOpacity(palette.Accent, 0.22), 1.0);
                dc.DrawEllipse(null, innerRingPen, center, hub.RadiusDip - 4.0, hub.RadiusDip - 4.0);
            }

            DrawCircularHubText(dc, hub, palette, pixelsPerDip);
        }
        else
        {
            var bounds = new Rect(hub.Bounds.X, hub.Bounds.Y, hub.Bounds.Width, hub.Bounds.Height);
            var corner = Math.Min(12.0, Math.Min(bounds.Width, bounds.Height) * 0.32);
            hubShape = new RectangleGeometry(bounds, corner, corner);
            hubShape.Freeze();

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

        // Interactive Settings ⚙ button
        if (hub.SettingsButtonBounds.Width > 4 && hub.SettingsButtonBounds.Height > 4)
        {
            DrawChromeButton(
                dc,
                hub.SettingsButtonBounds,
                BuiltInVectorIcons.SettingsGear,
                _hoveredHubRegion == HitRegionKind.SettingsButton,
                palette);
        }
    }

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
        var buttonsCenterY = (hub.BackButtonBounds.CenterY + hub.SettingsButtonBounds.CenterY) * 0.5;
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
        Typeface Typeface)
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
                Typeface: typeface);
        }
    }
}
