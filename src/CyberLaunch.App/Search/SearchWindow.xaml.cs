using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;
using CyberLaunch.Core.Search;

namespace CyberLaunch.App.Search;

/// <summary>
/// Cyber Glass quick-search palette. Event-driven only: no timers or animations run while hidden.
/// </summary>
public partial class SearchWindow : Window
{
    private const double PaletteWidthDip = 620.0;
    private const long OpenGraceMs = 180;

    private readonly IWindowPositioner _windowPositioner;
    private readonly SearchViewModel _viewModel;
    private long _lastShowTickMs;
    private bool _suppressDeactivate;
    private bool _isHiding;
    private bool? _appliedDwmTransitionsDisabled;

    public SearchWindow(IWindowPositioner windowPositioner, SearchViewModel viewModel)
    {
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = _viewModel;
        InitializeComponent();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public SearchViewModel ViewModel => _viewModel;
    internal bool AllowClose { get; set; }
    internal bool IsClosed { get; private set; }
    internal nint Handle => new WindowInteropHelper(this).Handle;

    /// <summary>Raised after the palette is hidden so the host can trim the working set.</summary>
    public event EventHandler? Hidden;

    public void ApplyTheme(ThemeConfig theme)
    {
        theme ??= new ThemeConfig();

        var accent = ParseColor(theme.AccentColor, Color.FromRgb(0x00, 0xE5, 0xFF));
        var background = ParseColor(theme.BackgroundColor, Color.FromArgb(0xE0, 0x0E, 0x14, 0x20));
        var text = ParseColor(theme.TextColor, Color.FromRgb(0xF1, 0xF5, 0xF9));
        var opacity = Math.Clamp(theme.BackgroundOpacity, 0.55, 1.0);

        var surfaceTop = Blend(background, Colors.White, 0.07);
        var surfaceBottom = Blend(background, Colors.Black, 0.10);
        var surface = new LinearGradientBrush(
            WithAlpha(surfaceTop, opacity),
            WithAlpha(surfaceBottom, Math.Min(1.0, opacity + 0.03)),
            new Point(0.5, 0.0),
            new Point(0.5, 1.0));
        surface.Freeze();

        Resources["Search.SurfaceBrush"] = surface;
        Resources["Search.BorderBrush"] = Solid(WithAlpha(accent, 0.72));
        Resources["Search.GlowBrush"] = Solid(WithAlpha(accent, 0.10 + (0.20 * Math.Clamp(theme.GlowIntensity, 0.0, 1.0))));
        Resources["Search.AccentBrush"] = Solid(accent);
        Resources["Search.TextBrush"] = Solid(text);
        Resources["Search.DimTextBrush"] = Solid(WithAlpha(text, 0.60));
        Resources["Search.RowSelectedBrush"] = Solid(WithAlpha(accent, 0.17));
        Resources["Search.RowHoverBrush"] = Solid(WithAlpha(accent, 0.08));
        Resources["Search.DividerBrush"] = Solid(WithAlpha(text, 0.09));

        var scale = Math.Clamp(theme.FontSizeDip, 9.0, 22.0) / 12.0;
        Resources["Search.InputFontSize"] = Math.Round(18.0 * scale, 1);
        Resources["Search.TitleFontSize"] = Math.Round(13.5 * scale, 1);
        Resources["Search.SubFontSize"] = Math.Round(11.0 * scale, 1);
        Resources["Search.SmallFontSize"] = Math.Round(10.5 * scale, 1);
        Resources["Search.HintFontSize"] = Math.Round(12.5 * scale, 1);

        try
        {
            FontFamily = new FontFamily(string.IsNullOrWhiteSpace(theme.FontFamily) ? "Segoe UI" : theme.FontFamily);
        }
        catch (Exception)
        {
            FontFamily = new FontFamily("Segoe UI");
        }
    }

    /// <summary>Shows the palette centred horizontally in the upper third of <paramref name="monitor"/>'s work area.</summary>
    public void ShowPalette(MonitorInfo monitor, bool disableAllAnimations, ThemeConfig theme)
    {
        if (IsClosed)
        {
            return;
        }

        _isHiding = false;
        _suppressDeactivate = true;
        try
        {
            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;
            ApplyTheme(theme);
            _viewModel.Reset(loadRecent: true);

            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (_appliedDwmTransitionsDisabled != disableAllAnimations)
            {
                _windowPositioner.SetDwmTransitionsDisabled(hwnd, disableAllAnimations);
                _appliedDwmTransitionsDisabled = disableAllAnimations;
            }

            var scaleX = monitor.ScaleX;
            var scaleY = monitor.ScaleY;
            var work = monitor.WorkAreaPx;
            var workDipH = work.Height / Math.Max(scaleY, 0.5);
            MaxHeight = Math.Clamp(workDipH * 0.72, 240.0, 560.0);

            var widthPx = (int)Math.Round(PaletteWidthDip * scaleX);
            var left = work.Left + ((work.Width - widthPx) / 2);
            var top = work.Top + (int)Math.Round(work.Height * 0.16);
            var provisionalHeightPx = (int)Math.Round(130.0 * scaleY);

            // Pre-show placement so WPF picks up the target monitor's DPI before first layout.
            _windowPositioner.SetPhysicalBounds(hwnd, new RectPx(left, top, widthPx, provisionalHeightPx), topmost: true, activate: false);

            if (!IsVisible)
            {
                Show();
            }

            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(this);
            var heightPx = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
            _windowPositioner.SetPhysicalBounds(hwnd, new RectPx(left, top, widthPx, Math.Max(heightPx, 1)), topmost: true, activate: true);

            _windowPositioner.BringToFront(hwnd);
            Activate();
            QueryBox.Focus();
            Keyboard.Focus(QueryBox);

            _lastShowTickMs = Environment.TickCount64;
        }
        finally
        {
            _suppressDeactivate = false;
        }
    }

    public void HidePalette()
    {
        if (_isHiding)
        {
            return;
        }

        _isHiding = true;
        _suppressDeactivate = true;
        var wasVisible = IsVisible;
        try
        {
            _viewModel.CancelPending();
            _viewModel.Reset(loadRecent: false);
            if (wasVisible)
            {
                Hide();
            }
        }
        finally
        {
            _suppressDeactivate = false;
            _isHiding = false;
        }

        if (wasVisible)
        {
            Hidden?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _windowPositioner.ApplyToolWindowStyle(hwnd);
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_suppressDeactivate || _isHiding || !IsVisible)
        {
            return;
        }

        if ((Environment.TickCount64 - _lastShowTickMs) < OpenGraceMs)
        {
            return;
        }

        HidePalette();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            HidePalette();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.CancelPending();
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        var modifiers = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (!string.IsNullOrEmpty(_viewModel.Query))
                {
                    _viewModel.Query = string.Empty;
                    QueryBox.Focus();
                    Keyboard.Focus(QueryBox);
                }
                else
                {
                    HidePalette();
                }
                break;

            case Key.Tab:
                e.Handled = true;
                _viewModel.CycleScope();
                QueryBox.Focus();
                Keyboard.Focus(QueryBox);
                break;

            case Key.Down:
                e.Handled = true;
                _viewModel.MoveSelection(1);
                break;

            case Key.Up:
                e.Handled = true;
                _viewModel.MoveSelection(-1);
                break;

            case Key.Enter:
                e.Handled = true;
                _viewModel.ActivateSelected(ModeFromModifiers(modifiers));
                break;
        }
    }

    private static SearchActivationMode ModeFromModifiers(ModifierKeys modifiers)
    {
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            return SearchActivationMode.OpenContainingFolder;
        }

        return (modifiers & ModifierKeys.Shift) != 0
            ? SearchActivationMode.RunAsAdmin
            : SearchActivationMode.Launch;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SearchViewModel.SelectedRow) or nameof(SearchViewModel.SelectedIndex))
        {
            var selected = ResultsList.SelectedItem;
            if (selected is not null)
            {
                ResultsList.ScrollIntoView(selected);
            }
        }
    }

    private void OnScopeAllClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SetScope(SearchFilterScope.All);
        e.Handled = true;
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    private void OnScopeAppsClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SetScope(SearchFilterScope.Apps);
        e.Handled = true;
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    private void OnScopeFilesClick(object sender, RoutedEventArgs e)
    {
        _viewModel.SetScope(SearchFilterScope.Files);
        e.Handled = true;
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ClearHistory();
        e.Handled = true;
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SearchResultRow row })
        {
            _viewModel.RequestPin(row);
        }

        e.Handled = true;
        QueryBox.Focus();
    }

    private void OnResultMouseUp(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks that land on the "+" pin button.
        for (var source = e.OriginalSource as DependencyObject; source is not null && !ReferenceEquals(source, sender); source = GetParent(source))
        {
            if (source is ButtonBase)
            {
                return;
            }
        }

        if (sender is ListBoxItem { DataContext: SearchResultRow row })
        {
            e.Handled = true;
            _viewModel.Activate(row, ModeFromModifiers(Keyboard.Modifiers));
        }
    }

    private static DependencyObject? GetParent(DependencyObject child) =>
        child is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(child)
            : LogicalTreeHelper.GetParent(child);

    // ----- color helpers -----

    private static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return fallback;
        }

        try
        {
            if (ColorConverter.ConvertFromString(hex.Trim()) is Color c)
            {
                return c;
            }
        }
        catch (FormatException)
        {
        }

        return fallback;
    }

    private static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(alpha * 255.0, 0, MidpointRounding.AwayFromZero), 0, 255), color.R, color.G, color.B);

    private static Color Blend(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + ((b.R - a.R) * t)),
            (byte)Math.Round(a.G + ((b.G - a.G) * t)),
            (byte)Math.Round(a.B + ((b.B - a.B) * t)));
    }

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
