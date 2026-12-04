using System.Globalization;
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

    private void OnRotationSnapClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var degrees))
        {
            Vm?.SnapRotation(degrees);
        }
    }
}
