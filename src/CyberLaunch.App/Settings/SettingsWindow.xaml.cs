using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private nint _hwnd;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        StudioResources.MergeInto(this);
        InitializeComponent();

        PreviewCanvas.SlotSelected += OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked += OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked += OnCanvasEmptySlotInvoked;
        PreviewCanvas.SlotReordered += OnCanvasSlotReordered;
        PreviewCanvas.SlotMovedToSubmenu += OnCanvasSlotMovedToSubmenu;
        PreviewCanvas.SlotMovedToParent += OnCanvasSlotMovedToParent;
        PreviewCanvas.SlotDragWindowMoved += OnCanvasSlotDragWindowMoved;
        PreviewCanvas.SlotDroppedOutsideCanvas += OnCanvasSlotDroppedOutsideCanvas;
        PreviewCanvas.SlotDragEnded += OnCanvasSlotDragEnded;
        PreviewCanvas.BackRequested += OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped += OnCanvasSlotFilesDropped;

        _viewModel.VisualPreviewChanged += OnVisualPreviewChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public SettingsViewModel ViewModel => _viewModel;

    public void FocusSlot(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        _viewModel.FocusSlot(menuPath, slotIndex);
        PreviewCanvas.RefreshVisuals();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        _viewModel.ApplyWindowTransitions(_hwnd);
    }

    protected override void OnClosed(EventArgs e)
    {
        PreviewCanvas.SlotSelected -= OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked -= OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked -= OnCanvasEmptySlotInvoked;
        PreviewCanvas.SlotReordered -= OnCanvasSlotReordered;
        PreviewCanvas.SlotMovedToSubmenu -= OnCanvasSlotMovedToSubmenu;
        PreviewCanvas.SlotMovedToParent -= OnCanvasSlotMovedToParent;
        PreviewCanvas.SlotDragWindowMoved -= OnCanvasSlotDragWindowMoved;
        PreviewCanvas.SlotDroppedOutsideCanvas -= OnCanvasSlotDroppedOutsideCanvas;
        PreviewCanvas.SlotDragEnded -= OnCanvasSlotDragEnded;
        PreviewCanvas.BackRequested -= OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped -= OnCanvasSlotFilesDropped;
        _viewModel.VisualPreviewChanged -= OnVisualPreviewChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.Dispose();

        base.OnClosed(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(SettingsViewModel.DisableAllAnimations))
        {
            _viewModel.ApplyWindowTransitions(_hwnd);
        }

        if (e.PropertyName == nameof(SettingsViewModel.ActiveTabIndex))
        {
            InspectorScroll?.ScrollToTop();
        }
    }

    private void OnVisualPreviewChanged(object? sender, EventArgs e)
    {
        PreviewCanvas.RefreshVisuals();
    }

    private void OnCanvasSlotSelected(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
    }

    private void OnCanvasSlotInvoked(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
        if (_viewModel.SelectedSlot?.ActionType == ActionType.Submenu)
        {
            _viewModel.DrillIntoSlot(e.SlotIndex);
        }
        else
        {
            _viewModel.ActiveTabIndex = 0;
        }
    }

    private void OnCanvasEmptySlotInvoked(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
        _viewModel.ActiveTabIndex = 0;
    }

    private void OnCanvasSlotReordered(object? sender, SlotReorderedEventArgs e)
    {
        _viewModel.ReorderSlot(e.FromIndex, e.ToIndex);
    }

    private void OnCanvasSlotMovedToSubmenu(object? sender, SlotMovedToSubmenuEventArgs e)
    {
        _viewModel.MoveSlotIntoSubmenu(e.FromIndex, e.TargetSubmenuIndex);
    }

    private void OnCanvasSlotMovedToParent(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.MoveSlotToParent(e.SlotIndex);
    }

    private void OnCanvasSlotDragWindowMoved(object? sender, SlotDragWindowPositionEventArgs e)
    {
        if (e.IsSourceEmpty || e.IsInsideCanvasTarget || !_viewModel.IsWheelSettingsActive || !_viewModel.CanGoBack)
        {
            _viewModel.ClearExternalDropHighlights();
            return;
        }

        var (hitBack, depth) = FindExternalDropTarget(e.WindowPoint);
        _viewModel.IsBackDropTargetHighlighted = hitBack;
        foreach (var segment in _viewModel.BreadcrumbSegments)
        {
            segment.IsDropTargetHighlighted = !hitBack && depth.HasValue && segment.Depth == depth.Value;
        }
    }

    private void OnCanvasSlotDroppedOutsideCanvas(object? sender, SlotDragWindowPositionEventArgs e)
    {
        _viewModel.ClearExternalDropHighlights();

        if (e.IsSourceEmpty || !_viewModel.IsWheelSettingsActive || !_viewModel.CanGoBack)
        {
            return;
        }

        var (hitBack, depth) = FindExternalDropTarget(e.WindowPoint);
        if (hitBack)
        {
            _viewModel.MoveSlotToParent(e.SourceSlotIndex);
        }
        else if (depth.HasValue)
        {
            _viewModel.MoveSlotToDepth(e.SourceSlotIndex, depth.Value);
        }
    }

    private void OnCanvasSlotDragEnded(object? sender, EventArgs e)
    {
        _viewModel.ClearExternalDropHighlights();
    }

    private void OnCanvasBackRequested(object? sender, EventArgs e)
    {
        _viewModel.GoBack();
    }

    private void OnCanvasSlotFilesDropped(object? sender, SlotFilesDroppedEventArgs e)
    {
        _viewModel.ApplyDroppedPathsToSlot(e.SlotIndex, e.FilePaths);
    }

    private void OnBackButtonClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GoBack();
    }

    private void OnBackButtonDragOver(object sender, DragEventArgs e)
    {
        if (TryGetValidExternalMoveSource(e, out _))
        {
            _viewModel.IsBackDropTargetHighlighted = true;
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            _viewModel.IsBackDropTargetHighlighted = false;
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnBackButtonDragLeave(object sender, DragEventArgs e)
    {
        _viewModel.IsBackDropTargetHighlighted = false;
    }

    private void OnBackButtonDrop(object sender, DragEventArgs e)
    {
        _viewModel.IsBackDropTargetHighlighted = false;
        if (TryGetValidExternalMoveSource(e, out var sourceIndex))
        {
            _viewModel.MoveSlotToParent(sourceIndex);
            e.Handled = true;
        }
    }

    private void OnBreadcrumbSegmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int depth })
        {
            _viewModel.NavigateToDepth(depth);
        }
    }

    private void OnBreadcrumbSegmentDragOver(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int depth } &&
            TryGetValidExternalMoveSource(e, out _) &&
            depth >= 0 &&
            depth < _viewModel.BreadcrumbSegments.Count - 1)
        {
            foreach (var segment in _viewModel.BreadcrumbSegments)
            {
                segment.IsDropTargetHighlighted = segment.Depth == depth;
            }

            e.Effects = DragDropEffects.Move;
        }
        else
        {
            _viewModel.ClearExternalDropHighlights();
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnBreadcrumbSegmentDragLeave(object sender, DragEventArgs e)
    {
        if (sender is FrameworkElement { Tag: int depth })
        {
            foreach (var segment in _viewModel.BreadcrumbSegments)
            {
                if (segment.Depth == depth)
                {
                    segment.IsDropTargetHighlighted = false;
                }
            }
        }
    }

    private void OnBreadcrumbSegmentDrop(object sender, DragEventArgs e)
    {
        _viewModel.ClearExternalDropHighlights();
        if (sender is FrameworkElement { Tag: int depth } &&
            TryGetValidExternalMoveSource(e, out var sourceIndex) &&
            depth >= 0 &&
            depth < _viewModel.BreadcrumbSegments.Count - 1)
        {
            _viewModel.MoveSlotToDepth(sourceIndex, depth);
            e.Handled = true;
        }
    }

    private bool TryGetValidExternalMoveSource(DragEventArgs e, out int sourceIndex)
    {
        sourceIndex = -1;
        if (!_viewModel.IsWheelSettingsActive ||
            !_viewModel.CanGoBack ||
            !e.Data.GetDataPresent(CyberOverlayCanvas.InternalSlotDragFormat) ||
            e.Data.GetData(CyberOverlayCanvas.InternalSlotDragFormat) is not int index ||
            index < 0 ||
            index >= _viewModel.Slices.Count ||
            _viewModel.Slices[index].IsEmpty)
        {
            return false;
        }

        sourceIndex = index;
        return true;
    }

    private (bool HitBackButton, int? BreadcrumbDepth) FindExternalDropTarget(Point windowPoint)
    {
        if (IsPointOverElement(BackButton, windowPoint))
        {
            return (true, null);
        }

        for (var i = 0; i < BreadcrumbsItemsControl.Items.Count; i++)
        {
            if (BreadcrumbsItemsControl.Items[i] is not BreadcrumbSegmentViewModel { IsCurrent: false } segment)
            {
                continue;
            }

            if (BreadcrumbsItemsControl.ItemContainerGenerator.ContainerFromIndex(i) is not DependencyObject container)
            {
                continue;
            }

            var button = FindVisualChild<Button>(container);
            if (button is not null && IsPointOverElement(button, windowPoint))
            {
                return (false, segment.Depth);
            }
        }

        return (false, null);
    }

    private bool IsPointOverElement(FrameworkElement? element, Point windowPoint)
    {
        if (element is null || !element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
        {
            return false;
        }

        var topLeft = element.TranslatePoint(new Point(0, 0), this);
        var bounds = new Rect(topLeft, new Size(element.ActualWidth, element.ActualHeight));
        return bounds.Contains(windowPoint);
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                return match;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private void OnShowPreviewOnDesktopClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ShowPreviewOnDesktop();
    }
}
