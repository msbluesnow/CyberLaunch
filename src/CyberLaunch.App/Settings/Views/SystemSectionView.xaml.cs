using System.Windows;
using System.Windows.Controls;
using CyberLaunch.App.Localization;

namespace CyberLaunch.App.Settings.Views;

public partial class SystemSectionView : UserControl
{
    public SystemSectionView()
    {
        StudioResources.MergeInto(this);
        InitializeComponent();
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private static string Tr(string key) => LocalizationManager.Instance.Get(key);

    private void OnOpenLocalesFolderClick(object sender, RoutedEventArgs e) =>
        RunSafely(() => Vm?.OpenLocalesFolder());

    private void OnReloadLocalesClick(object sender, RoutedEventArgs e) =>
        RunSafely(() => Vm?.ReloadLocales());

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e) =>
        RunSafely(() => Vm?.OpenConfigFolder());

    private void OnOpenLogFileClick(object sender, RoutedEventArgs e) =>
        RunSafely(() => Vm?.OpenLogFile());

    private void OnExportProfileClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Vm?.ExportProfile();
        }
        catch (Exception ex)
        {
            ShowError(LocalizationManager.Instance.Format("errors.exportFailed", ex.Message));
        }
    }

    private void OnImportProfileClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        try
        {
            var report = vm.ImportProfile();
            if (report is null)
            {
                return;
            }

            var dialog = new ImportReportDialog(report, vm)
            {
                Owner = Window.GetWindow(this)
            };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            ShowError(LocalizationManager.Instance.Format("errors.importFailed", ex.Message));
        }
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        if (Vm is null)
        {
            return;
        }

        var owner = Window.GetWindow(this);
        var result = owner is null
            ? MessageBox.Show(Tr("studio.system.resetConfirmBody"), Tr("studio.system.resetConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, Tr("studio.system.resetConfirmBody"), Tr("studio.system.resetConfirmTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (result == MessageBoxResult.Yes)
        {
            Vm.ResetToDefaults();
        }
    }

    private void RunSafely(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message)
    {
        var owner = Window.GetWindow(this);
        if (owner is null)
        {
            MessageBox.Show(message, Tr("common.error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        else
        {
            MessageBox.Show(owner, message, Tr("common.error"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
