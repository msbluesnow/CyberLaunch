using System.Windows;
using System.Windows.Media;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;

namespace CyberLaunch.App.Overlay.Controls;

public sealed class SlotIndexEventArgs : EventArgs
{
    public SlotIndexEventArgs(int slotIndex) => SlotIndex = slotIndex;
    public int SlotIndex { get; }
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
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnVisualInputChanged));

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

    public event EventHandler<SlotIndexEventArgs>? SlotInvoked;
    public event EventHandler<SlotIndexEventArgs>? SlotSelected;
    public event EventHandler<SlotIndexEventArgs>? EmptySlotInvoked;
    public event EventHandler? CenterHubClicked;
    public event EventHandler? BackRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? DismissRequested;
    public event EventHandler<SlotFilesDroppedEventArgs>? SlotFilesDropped;

    public virtual void RefreshVisuals() => InvalidateVisual();

    public virtual void PlaySubmenuTransition(bool reducedMotion)
    {
        // Implemented by overlay-ui.
    }

    protected void RaiseSlotInvoked(int index) => SlotInvoked?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseSlotSelected(int index) => SlotSelected?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseEmptySlotInvoked(int index) => EmptySlotInvoked?.Invoke(this, new SlotIndexEventArgs(index));
    protected void RaiseCenterHubClicked() => CenterHubClicked?.Invoke(this, EventArgs.Empty);
    protected void RaiseBackRequested() => BackRequested?.Invoke(this, EventArgs.Empty);
    protected void RaiseSettingsRequested() => SettingsRequested?.Invoke(this, EventArgs.Empty);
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

    protected override Size MeasureOverride(Size availableSize)
    {
        var g = Geometry;
        return g is not null
            ? new Size(g.CanvasSize.Width, g.CanvasSize.Height)
            : new Size(420, 420);
    }
}
