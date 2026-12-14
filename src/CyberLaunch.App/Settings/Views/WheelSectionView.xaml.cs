using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CyberLaunch.App.Overlay.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class WheelSectionView : UserControl
{
    private const double ListDragThresholdDip = 6.0;
    private Point? _slotDragStartPoint;
    private int _slotDragSourceIndex = -1;
    private bool _isInternalListDragging;

    public WheelSectionView()
    {
        StudioResources.MergeInto(this);
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnAddSlotClick(object sender, RoutedEventArgs e) => Vm?.AddSlot();
    private void OnRemoveSlotClick(object sender, RoutedEventArgs e) => Vm?.RemoveSelectedSlot();
    private void OnMoveUpClick(object sender, RoutedEventArgs e) => Vm?.MoveSelectedSlotUp();
    private void OnMoveDownClick(object sender, RoutedEventArgs e) => Vm?.MoveSelectedSlotDown();
    private void OnDrillIntoSubmenuClick(object sender, RoutedEventArgs e) => Vm?.DrillIntoSelectedSlot();
    private void OnConvertToSubmenuClick(object sender, RoutedEventArgs e) => Vm?.ConvertSelectedToSubmenu();
    private void OnClearSlotClick(object sender, RoutedEventArgs e) => Vm?.ClearSelectedToEmpty();
    private void OnBrowseFileClick(object sender, RoutedEventArgs e) => Vm?.BrowseTargetFile();
    private void OnBrowseFolderClick(object sender, RoutedEventArgs e) => Vm?.BrowseTargetFolder();
    private void OnBrowseIconClick(object sender, RoutedEventArgs e) => Vm?.BrowseIconFile();
    private void OnClearIconClick(object sender, RoutedEventArgs e) => Vm?.ClearCustomIcon();

    private void OnSliceAccentSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string color })
        {
            Vm?.ApplySelectedSlotAccent(color);
        }
    }

    private void OnSliceAccentThemeDefaultClick(object sender, RoutedEventArgs e) => Vm?.ClearSelectedSlotAccent();

    private void OnVectorIconAutoClick(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
        {
            vm.SelectedSlotVectorIconKey = null;
        }
    }

    private void OnVectorIconClick(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && sender is Button { CommandParameter: string key })
        {
            vm.SelectedSlotVectorIconKey = key;
        }
    }

    private void OnOpenTaskbarPickerClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var dialog = new TaskbarAppsPickerDialog(vm)
        {
            Owner = Window.GetWindow(this)
        };
        dialog.ShowDialog();
    }

    private void OnSlotsListPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _slotDragStartPoint = null;
        _slotDragSourceIndex = -1;

        if (e.ClickCount > 1 || Vm is not { IsWheelSettingsActive: true })
        {
            return;
        }

        var item = FindVisualAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is SliceSlotItemViewModel slotVm)
        {
            _slotDragStartPoint = e.GetPosition(SlotsListBox);
            _slotDragSourceIndex = slotVm.Index;
        }
    }

    private void OnSlotsListPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_slotDragStartPoint is not { } start ||
            _slotDragSourceIndex < 0 ||
            e.LeftButton != MouseButtonState.Pressed ||
            _isInternalListDragging ||
            Vm is not { IsWheelSettingsActive: true } vm)
        {
            return;
        }

        var current = e.GetPosition(SlotsListBox);
        var dx = current.X - start.X;
        var dy = current.Y - start.Y;
        if (Math.Sqrt((dx * dx) + (dy * dy)) <= ListDragThresholdDip)
        {
            return;
        }

        var sourceIndex = _slotDragSourceIndex;
        _slotDragStartPoint = null;
        _slotDragSourceIndex = -1;

        if (sourceIndex < 0 || sourceIndex >= vm.Slices.Count)
        {
            return;
        }

        _isInternalListDragging = true;
        try
        {
            var data = new DataObject(CyberOverlayCanvas.InternalSlotDragFormat, sourceIndex);
            DragDrop.DoDragDrop(SlotsListBox, data, DragDropEffects.Move);
        }
        finally
        {
            _isInternalListDragging = false;
            ClearSlotDropHighlights();
            vm.ClearExternalDropHighlights();
        }
    }

    private void OnSlotsListPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _slotDragStartPoint = null;
        _slotDragSourceIndex = -1;
    }

    private void OnSlotsListDragOver(object sender, DragEventArgs e)
    {
        if (Vm is not { IsWheelSettingsActive: true } vm ||
            !e.Data.GetDataPresent(CyberOverlayCanvas.InternalSlotDragFormat) ||
            e.Data.GetData(CyberOverlayCanvas.InternalSlotDragFormat) is not int sourceIndex ||
            sourceIndex < 0 ||
            sourceIndex >= vm.Slices.Count)
        {
            ClearSlotDropHighlights();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var targetVm = GetSlotAtPoint(e.GetPosition(SlotsListBox));
        if (targetVm is null || targetVm.Index == sourceIndex)
        {
            ClearSlotDropHighlights();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var sourceVm = vm.Slices[sourceIndex];
        var shiftHeld = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
        var highlight = !sourceVm.IsEmpty && targetVm.IsSubmenu && !shiftHeld
            ? SlotDropHighlight.MoveIntoSubmenu
            : SlotDropHighlight.Reorder;

        foreach (var slice in vm.Slices)
        {
            slice.DropHighlight = ReferenceEquals(slice, targetVm) ? highlight : SlotDropHighlight.None;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnSlotsListDragLeave(object sender, DragEventArgs e)
    {
        ClearSlotDropHighlights();
    }

    private void OnSlotsListDrop(object sender, DragEventArgs e)
    {
        ClearSlotDropHighlights();

        if (Vm is not { IsWheelSettingsActive: true } vm ||
            !e.Data.GetDataPresent(CyberOverlayCanvas.InternalSlotDragFormat) ||
            e.Data.GetData(CyberOverlayCanvas.InternalSlotDragFormat) is not int sourceIndex ||
            sourceIndex < 0 ||
            sourceIndex >= vm.Slices.Count)
        {
            return;
        }

        var targetVm = GetSlotAtPoint(e.GetPosition(SlotsListBox));
        if (targetVm is null || targetVm.Index == sourceIndex)
        {
            return;
        }

        var sourceVm = vm.Slices[sourceIndex];
        var shiftHeld = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
        if (!sourceVm.IsEmpty && targetVm.IsSubmenu && !shiftHeld)
        {
            vm.MoveSlotIntoSubmenu(sourceIndex, targetVm.Index);
        }
        else
        {
            vm.ReorderSlot(sourceIndex, targetVm.Index);
        }

        e.Handled = true;
    }

    private void OnSlotsListMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var item = FindVisualAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (item?.DataContext is SliceSlotItemViewModel { IsSubmenu: true } slotVm)
        {
            vm.DrillIntoSlot(slotVm.Index);
            e.Handled = true;
        }
    }

    private SliceSlotItemViewModel? GetSlotAtPoint(Point point)
    {
        if (SlotsListBox.InputHitTest(point) is not DependencyObject hit)
        {
            return null;
        }

        var item = FindVisualAncestor<ListBoxItem>(hit);
        return item?.DataContext as SliceSlotItemViewModel;
    }

    private void ClearSlotDropHighlights()
    {
        if (Vm is not { } vm)
        {
            return;
        }

        foreach (var slice in vm.Slices)
        {
            slice.DropHighlight = SlotDropHighlight.None;
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }
}
