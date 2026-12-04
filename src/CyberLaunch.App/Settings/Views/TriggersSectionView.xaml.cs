using System.Windows;
using System.Windows.Controls;

namespace CyberLaunch.App.Settings.Views;

public partial class TriggersSectionView : UserControl
{
    public TriggersSectionView()
    {
        StudioResources.MergeInto(this);
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnRecorderRecordingChanged(object? sender, bool isRecording) =>
        Vm?.SetHotkeyRecording(Recorder.IsRecording || SearchRecorder.IsRecording);

    private void OnRecorderHotkeyRecorded(object? sender, string hotkeyText)
    {
        if (Vm is not null)
        {
            Vm.PendingHotkeyText = hotkeyText;
        }
    }

    private void OnSearchRecorderHotkeyRecorded(object? sender, string hotkeyText)
    {
        if (Vm is not null)
        {
            Vm.PendingSearchHotkeyText = hotkeyText;
        }
    }

    private void OnAddHotkeyClick(object sender, RoutedEventArgs e) => Vm?.AddPendingHotkey();

    private void OnRemoveHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hotkey })
        {
            Vm?.RemoveCustomHotkey(hotkey);
        }
    }

    private void OnAddSearchHotkeyClick(object sender, RoutedEventArgs e) => Vm?.AddPendingSearchHotkey();

    private void OnRemoveSearchHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hotkey })
        {
            Vm?.RemoveSearchHotkey(hotkey);
        }
    }

    private void OnRefreshMonitorsClick(object sender, RoutedEventArgs e) => Vm?.RefreshMonitors();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Never leave global hotkeys paused if the view goes away mid-recording.
        if (Recorder.IsRecording)
        {
            Recorder.CancelRecording();
        }

        if (SearchRecorder.IsRecording)
        {
            SearchRecorder.CancelRecording();
        }
    }
}
