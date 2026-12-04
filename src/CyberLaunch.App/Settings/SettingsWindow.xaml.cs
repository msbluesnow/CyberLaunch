using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private nint _hwnd;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;

        StudioResources.MergeInto(this);
        InitializeComponent();

        PreviewCanvas.SlotSelected += OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked += OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked += OnCanvasEmptySlotInvoked;
        PreviewCanvas.SlotReordered += OnCanvasSlotReordered;
        PreviewCanvas.BackRequested += OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped += OnCanvasSlotFilesDropped;

        _viewModel.VisualPreviewChanged += OnVisualPreviewChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public SettingsViewModel ViewModel => _viewModel;

    public void FocusSlot(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        _viewModel.FocusSlot(menuPath, slotIndex);
        PreviewCanvas.RefreshVisuals();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        _viewModel.ApplyWindowTransitions(_hwnd);
    }

    protected override void OnClosed(EventArgs e)
    {
        PreviewCanvas.SlotSelected -= OnCanvasSlotSelected;
        PreviewCanvas.SlotInvoked -= OnCanvasSlotInvoked;
        PreviewCanvas.EmptySlotInvoked -= OnCanvasEmptySlotInvoked;
        PreviewCanvas.SlotReordered -= OnCanvasSlotReordered;
        PreviewCanvas.BackRequested -= OnCanvasBackRequested;
        PreviewCanvas.SlotFilesDropped -= OnCanvasSlotFilesDropped;
        _viewModel.VisualPreviewChanged -= OnVisualPreviewChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.Dispose();

        base.OnClosed(e);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(SettingsViewModel.DisableAllAnimations))
        {
            _viewModel.ApplyWindowTransitions(_hwnd);
        }

        if (e.PropertyName == nameof(SettingsViewModel.ActiveTabIndex))
        {
            InspectorScroll?.ScrollToTop();
        }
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

    private void OnCanvasSlotReordered(object? sender, SlotReorderedEventArgs e)
    {
        _viewModel.ReorderSlot(e.FromIndex, e.ToIndex);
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
}
