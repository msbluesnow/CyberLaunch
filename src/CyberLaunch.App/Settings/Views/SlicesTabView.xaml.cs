using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CyberLaunch.App.Settings.Views;

public partial class SlicesTabView : UserControl
{
    public SlicesTabView()
    {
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

    private void OnRefreshTaskbarAppsClick(object sender, RoutedEventArgs e) => Vm?.RefreshTaskbarApps();

    private void OnTaskbarFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } &&
            Enum.TryParse<TaskbarAppFilter>(tag, ignoreCase: true, out var filter))
        {
            Vm?.SetTaskbarFilter(filter);
        }
    }

    private void OnAssignTaskbarAppClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TaskbarAppCandidateViewModel candidate })
        {
            Vm?.AssignTaskbarAppToSelectedSlot(candidate);
        }
    }

    private void OnAddTaskbarAppToWheelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TaskbarAppCandidateViewModel candidate })
        {
            Vm?.AddTaskbarAppToNextSlot(candidate);
        }
    }

    private void OnTaskbarAppDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: TaskbarAppCandidateViewModel candidate })
        {
            Vm?.AssignTaskbarAppToSelectedSlot(candidate);
        }
    }
}
