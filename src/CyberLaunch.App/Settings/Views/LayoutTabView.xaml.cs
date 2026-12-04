using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class LayoutTabView : UserControl
{
    public LayoutTabView()
    {
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnSavePresetClick(object sender, RoutedEventArgs e) => Vm?.SaveCustomLayoutPreset();

    private void OnDeletePresetClick(object sender, RoutedEventArgs e) => Vm?.DeleteSelectedCustomLayoutPreset();
}
