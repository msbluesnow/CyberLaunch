using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class LayoutSectionView : UserControl
{
    public LayoutSectionView()
    {
        StudioResources.MergeInto(this);
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnSavePresetClick(object sender, RoutedEventArgs e) => Vm?.SaveCustomLayoutPreset();

    private void OnDeletePresetClick(object sender, RoutedEventArgs e) => Vm?.DeleteSelectedCustomLayoutPreset();
}
