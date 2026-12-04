using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class WheelSectionView : UserControl
{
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
}
