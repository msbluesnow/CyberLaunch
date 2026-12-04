using System.Windows;
using System.Windows.Controls;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings.Views;

public partial class StyleTabView : UserControl
{
    public StyleTabView()
    {
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnThemeCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ThemePreset preset })
        {
            Vm?.ApplyThemePreset(preset);
        }
    }

    private void OnSaveThemePresetClick(object sender, RoutedEventArgs e) => Vm?.SaveCustomThemePreset();

    private void OnDeleteThemePresetClick(object sender, RoutedEventArgs e) => Vm?.DeleteSelectedCustomThemePreset();

    private void OnAccentSwatchClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: string hex })
        {
            Vm.AccentColor = hex;
        }
    }

    private void OnBackgroundSwatchClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: string hex })
        {
            Vm.BackgroundColor = hex;
        }
    }

    private void OnHoverBackgroundSwatchClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: string hex })
        {
            Vm.HoverBackgroundColor = hex;
        }
    }

    private void OnTextSwatchClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: string hex })
        {
            Vm.TextColor = hex;
        }
    }
}
