using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class TriggersTabView : UserControl
{
    public TriggersTabView()
    {
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnQuickHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: string hotkey })
        {
            Vm.FallbackHotkey = hotkey;
        }
    }

    private void OnRefreshMonitorsClick(object sender, RoutedEventArgs e) => Vm?.RefreshMonitors();

    private void OnExportConfigClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Vm?.ExportConfig();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось экспортировать конфиг:\n{ex.Message}", "Cyber Launch", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnImportConfigClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Vm?.ImportConfig();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось импортировать конфиг:\n{ex.Message}", "Cyber Launch", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnOpenConfigFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Vm?.OpenConfigFolder();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось открыть папку конфигурации:\n{ex.Message}", "Cyber Launch", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (Vm is null)
        {
            return;
        }

        var result = MessageBox.Show(
            "Сбросить все настройки, раскладку, тему и слоты меню к значениям по умолчанию?",
            "Сброс настроек Cyber Launch",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            Vm.ResetToDefaults();
        }
    }
}
