using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Overlay;

public partial class BackdropDimWindow : Window
{
    private readonly IWindowPositioner _windowPositioner;

    public BackdropDimWindow(IWindowPositioner windowPositioner)
    {
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        InitializeComponent();
    }

    public bool DisableAllAnimations { get; set; }
    internal bool AllowClose { get; set; }
    internal bool IsClosed { get; private set; }

    public event EventHandler? BackdropClicked;

    public void ShowDim(MonitorInfo monitor, double backdropDimOpacity)
    {
        if (IsClosed)
        {
            return;
        }

        if (backdropDimOpacity <= 0.001)
        {
            HideDim();
            return;
        }

        if (WindowState != WindowState.Normal)
        {
            WindowState = WindowState.Normal;
        }

        DimSurface.Opacity = Math.Clamp(backdropDimOpacity, 0.0, 0.60);
        Width = Math.Max(1.0, monitor.BoundsDip.Width);
        Height = Math.Max(1.0, monitor.BoundsDip.Height);

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        _windowPositioner.SetDwmTransitionsDisabled(hwnd, DisableAllAnimations);
        _windowPositioner.SetPhysicalBounds(hwnd, monitor.BoundsPx, topmost: true, activate: false);

        if (!IsVisible)
        {
            base.Show();
        }

        _windowPositioner.SetPhysicalBounds(hwnd, monitor.BoundsPx, topmost: true, activate: false);
    }

    public void HideDim()
    {
        DimSurface.Opacity = 0;
        if (IsVisible)
        {
            base.Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _windowPositioner.ApplyToolWindowStyle(hwnd);
            _windowPositioner.SetDwmTransitionsDisabled(hwnd, DisableAllAnimations);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            HideDim();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        BackdropClicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        e.Handled = true;
        BackdropClicked?.Invoke(this, EventArgs.Empty);
    }
}
