using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class AppearanceSectionView : UserControl
{
    public AppearanceSectionView()
    {
        StudioResources.MergeInto(this);
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnThemeCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ThemeCardViewModel card })
        {
            Vm?.ApplyThemePreset(card.Preset);
        }
    }

    private void OnSaveThemeClick(object sender, RoutedEventArgs e) => Vm?.SaveCustomThemePreset();

    private void OnDeleteThemeClick(object sender, RoutedEventArgs e) => Vm?.DeleteSelectedCustomThemePreset();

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

    private void OnHoverSwatchClick(object sender, RoutedEventArgs e)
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
