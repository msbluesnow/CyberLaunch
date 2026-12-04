using System.Windows;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        InitializeComponent();

        PreviewCanvas.SlotSelected += OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked += OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked += OnCanvasEmptySlotInvoked;
        PreviewCanvas.BackRequested += OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped += OnCanvasSlotFilesDropped;

        _viewModel.VisualPreviewChanged += OnVisualPreviewChanged;
        Closed += OnWindowClosed;
    }

    public SettingsViewModel ViewModel => _viewModel;

    public void FocusSlot(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        _viewModel.FocusSlot(menuPath, slotIndex);
        PreviewCanvas.RefreshVisuals();
    }

    private void OnVisualPreviewChanged(object? sender, EventArgs e)
    {
        PreviewCanvas.RefreshVisuals();
    }

    private void OnCanvasSlotSelected(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
    }

    private void OnCanvasSlotInvoked(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
        if (_viewModel.SelectedSlot?.ActionType == ActionType.Submenu)
        {
            _viewModel.DrillIntoSlot(e.SlotIndex);
        }
        else
        {
            _viewModel.ActiveTabIndex = 0;
        }
    }

    private void OnCanvasEmptySlotInvoked(object? sender, SlotIndexEventArgs e)
    {
        _viewModel.SelectedSlotIndex = e.SlotIndex;
        _viewModel.ActiveTabIndex = 0;
    }

    private void OnCanvasBackRequested(object? sender, EventArgs e)
    {
        _viewModel.GoBack();
    }

    private void OnCanvasSlotFilesDropped(object? sender, SlotFilesDroppedEventArgs e)
    {
        _viewModel.ApplyDroppedPathsToSlot(e.SlotIndex, e.FilePaths);
    }

    private void OnBackButtonClick(object sender, RoutedEventArgs e)
    {
        _viewModel.GoBack();
    }

    private void OnShowPreviewOnDesktopClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ShowPreviewOnDesktop();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        PreviewCanvas.SlotSelected -= OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked -= OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked -= OnCanvasEmptySlotInvoked;
        PreviewCanvas.BackRequested -= OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped -= OnCanvasSlotFilesDropped;
        _viewModel.VisualPreviewChanged -= OnVisualPreviewChanged;
        Closed -= OnWindowClosed;
    }
}
