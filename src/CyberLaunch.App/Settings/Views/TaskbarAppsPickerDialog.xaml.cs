using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace CyberLaunch.App.Settings.Views;

/// <summary>
/// Focused modal picker for open + pinned Windows taskbar apps (keeps the Wheel section uncluttered).
/// </summary>
public partial class TaskbarAppsPickerDialog : Window
{
    private readonly SettingsViewModel _viewModel;

    public TaskbarAppsPickerDialog(SettingsViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        StudioResources.MergeInto(this);
        InitializeComponent();
        Loaded += OnLoaded;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _viewModel.ApplyWindowTransitions(new WindowInteropHelper(this).Handle);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        _viewModel.RefreshTaskbarApps(updateStatus: false);
        SearchBox.Focus();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => _viewModel.RefreshTaskbarApps();

    private void OnAssignToSlotClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TaskbarAppCandidateViewModel candidate })
        {
            _viewModel.AssignTaskbarAppToSelectedSlot(candidate);
        }
    }

    private void OnAddToWheelClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TaskbarAppCandidateViewModel candidate })
        {
            _viewModel.AddTaskbarAppToNextSlot(candidate);
        }
    }

    private void OnAppDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: TaskbarAppCandidateViewModel candidate } &&
            e.OriginalSource is DependencyObject source &&
            FindAncestor<Button>(source) is null)
        {
            _viewModel.AddTaskbarAppToNextSlot(candidate);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
            {
                return match;
            }

            node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return null;
    }
}
