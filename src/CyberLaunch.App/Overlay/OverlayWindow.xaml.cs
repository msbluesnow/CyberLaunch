using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Overlay;

public partial class OverlayWindow : Window
{
    private readonly IWindowPositioner _windowPositioner;
    private DispatcherTimer? _dwellTimer;
    private int _dwellSlotIndex = -1;
    private ScaleTransform? _openScale;
    private long _lastShowTickMs;
    private bool _suppressDeactivate;
    private bool _isHiding;
    private bool _reducedMotion;
    private bool? _appliedDwmTransitionsDisabled;
    private DependencyPropertyDescriptor? _hoveredDescriptor;

    public OverlayWindow(IWindowPositioner windowPositioner)
    {
        _windowPositioner = windowPositioner ?? throw new ArgumentNullException(nameof(windowPositioner));
        InitializeComponent();

        _hoveredDescriptor = DependencyPropertyDescriptor.FromProperty(
            CyberOverlayCanvas.HoveredSlotIndexProperty,
            typeof(CyberOverlayCanvas));
        _hoveredDescriptor?.AddValueChanged(OverlayCanvas, OnHoveredSlotChanged);

        OverlayCanvas.MouseLeave += OnCanvasMouseLeave;
    }

    public CyberOverlayCanvas Canvas => OverlayCanvas;

    internal bool AllowClose { get; set; }
    internal bool IsClosed { get; private set; }
    internal nint Handle => new WindowInteropHelper(this).Handle;

    public SelectionMode SelectionMode { get; set; } = SelectionMode.HoverClick;
    public int HoverDwellMs { get; set; }
    public bool DismissOnDeactivate { get; set; } = true;
    public bool DisableAllAnimations { get; set; }

    /// <summary>Alias of <see cref="DisableAllAnimations"/>; kept so existing callers do not break.</summary>
    public bool ReducedMotion
    {
        get => DisableAllAnimations || _reducedMotion;
        set => _reducedMotion = value;
    }

    public event EventHandler<int>? DigitInvoked;
    public event EventHandler? EscapePressed;
    public event EventHandler? BackspacePressed;
    public event EventHandler<int>? DwellInvoked;
    public event EventHandler? DeactivatedOutside;

    public void ShowAtPlacement(
        WindowPlacementResult placement,
        LayoutGeometryResult geometry,
        bool activate,
        bool playOpenAnimation)
    {
        if (IsClosed)
        {
            return;
        }

        _isHiding = false;
        _suppressDeactivate = true;
        try
        {
            StopDwellTimer();
            OverlayCanvas.ClearHoverState();
            OverlayCanvas.AllowFlickRelease = SelectionMode == SelectionMode.FlickRelease;

            if (WindowState != WindowState.Normal)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;
            Opacity = 1.0;
            RootGrid.Opacity = 1.0;

            Width = Math.Max(1.0, geometry.CanvasSize.Width);
            Height = Math.Max(1.0, geometry.CanvasSize.Height);
            ShowActivated = activate;

            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            ApplyDwmTransitions(hwnd);

            // Pre-show placement switches PerMonitorV2 DPI before first layout/render.
            _windowPositioner.SetPhysicalBounds(hwnd, placement.PhysicalWindowRectPx, topmost: true, activate: false);

            if (!IsVisible)
            {
                base.Show();
            }

            // Post-show placement guarantees exact physical bounds on mixed-DPI / negative-X monitors.
            _windowPositioner.SetPhysicalBounds(hwnd, placement.PhysicalWindowRectPx, topmost: true, activate: activate);

            if (activate)
            {
                _windowPositioner.BringToFront(hwnd);
                Activate();
                Focus();
                Keyboard.Focus(this);
            }

            if (playOpenAnimation && !DisableAllAnimations && !_reducedMotion)
            {
                PlayOpenAnimation(geometry.Origin);
            }
            else
            {
                StopOpenAnimation();
            }

            _lastShowTickMs = Environment.TickCount64;
        }
        finally
        {
            _suppressDeactivate = false;
        }
    }

    public void HideOverlay()
    {
        if (_isHiding && !IsVisible)
        {
            return;
        }

        _isHiding = true;
        _suppressDeactivate = true;
        try
        {
            StopDwellTimer();
            StopOpenAnimation();
            OverlayCanvas.StopAnimations();
            OverlayCanvas.ClearHoverState();

            if (IsVisible)
            {
                base.Hide();
            }
        }
        finally
        {
            _suppressDeactivate = false;
            _isHiding = false;
        }
    }

    public void SetSuppressDeactivate(bool suppress) => _suppressDeactivate = suppress;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            _windowPositioner.ApplyToolWindowStyle(hwnd);
            ApplyDwmTransitions(hwnd);
        }
    }

    private void ApplyDwmTransitions(nint hwnd)
    {
        if (_appliedDwmTransitionsDisabled == DisableAllAnimations)
        {
            return;
        }

        _windowPositioner.SetDwmTransitionsDisabled(hwnd, DisableAllAnimations);
        _appliedDwmTransitionsDisabled = DisableAllAnimations;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_suppressDeactivate || _isHiding || !IsVisible || !DismissOnDeactivate)
        {
            return;
        }

        if ((Environment.TickCount64 - _lastShowTickMs) < 200)
        {
            return;
        }

        DeactivatedOutside?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            EscapePressed?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (e.Key == Key.Back)
        {
            e.Handled = true;
            BackspacePressed?.Invoke(this, EventArgs.Empty);
            return;
        }

        var digit = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => (e.Key - Key.D1) + 1,
            >= Key.NumPad1 and <= Key.NumPad9 => (e.Key - Key.NumPad1) + 1,
            _ => 0
        };

        if (digit >= 1)
        {
            e.Handled = true;
            DigitInvoked?.Invoke(this, digit);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            HideOverlay();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        StopDwellTimer();
        StopOpenAnimation();
        OverlayCanvas.StopAnimations();
        OverlayCanvas.MouseLeave -= OnCanvasMouseLeave;
        _hoveredDescriptor?.RemoveValueChanged(OverlayCanvas, OnHoveredSlotChanged);
        _hoveredDescriptor = null;
        base.OnClosed(e);
    }

    private void OnCanvasMouseLeave(object sender, MouseEventArgs e) => StopDwellTimer();

    private void OnHoveredSlotChanged(object? sender, EventArgs e)
    {
        if (!IsVisible || _isHiding || SelectionMode != SelectionMode.HoverDwell)
        {
            StopDwellTimer();
            return;
        }

        var slotIndex = OverlayCanvas.HoveredSlotIndex;
        var slices = OverlayCanvas.MenuNode?.Slices;
        if (slotIndex < 0 || slices is null || slotIndex >= slices.Count)
        {
            StopDwellTimer();
            return;
        }

        if (slices[slotIndex].ActionType == ActionType.Empty)
        {
            StopDwellTimer();
            return;
        }

        if (_dwellSlotIndex == slotIndex && _dwellTimer is { IsEnabled: true })
        {
            return;
        }

        StartDwellTimer(slotIndex);
    }

    private void StartDwellTimer(int slotIndex)
    {
        StopDwellTimer();

        _dwellSlotIndex = slotIndex;
        var dwellMs = HoverDwellMs > 0 ? Math.Clamp(HoverDwellMs, 80, 2000) : 350;

        _dwellTimer ??= CreateDwellTimer();
        _dwellTimer.Interval = TimeSpan.FromMilliseconds(dwellMs);
        _dwellTimer.Start();
    }

    private DispatcherTimer CreateDwellTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher);
        timer.Tick += OnDwellTimerTick;
        return timer;
    }

    private void OnDwellTimerTick(object? sender, EventArgs e)
    {
        var slot = _dwellSlotIndex;
        StopDwellTimer();

        if (!IsVisible || _isHiding || SelectionMode != SelectionMode.HoverDwell)
        {
            return;
        }

        if (slot >= 0 && OverlayCanvas.HoveredSlotIndex == slot)
        {
            DwellInvoked?.Invoke(this, slot);
        }
    }

    private void StopDwellTimer()
    {
        _dwellSlotIndex = -1;
        if (_dwellTimer is not null)
        {
            _dwellTimer.Stop();
        }
    }

    private void PlayOpenAnimation(PointDip origin)
    {
        StopOpenAnimation();

        if (DisableAllAnimations)
        {
            RootGrid.Opacity = 1.0;
            return;
        }

        _openScale ??= new ScaleTransform(1.0, 1.0, origin.X, origin.Y);
        _openScale.CenterX = origin.X;
        _openScale.CenterY = origin.Y;
        _openScale.ScaleX = 1.0;
        _openScale.ScaleY = 1.0;
        RootGrid.RenderTransform = _openScale;

        var duration = TimeSpan.FromMilliseconds(90);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        var opacityAnim = new DoubleAnimation(0.0, 1.0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        var scaleAnim = new DoubleAnimation(0.92, 1.0, duration)
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };

        RootGrid.Opacity = 1.0;
        RootGrid.BeginAnimation(OpacityProperty, opacityAnim);
        _openScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        _openScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    private void StopOpenAnimation()
    {
        RootGrid.BeginAnimation(OpacityProperty, null);
        RootGrid.Opacity = 1.0;

        if (_openScale is not null)
        {
            _openScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _openScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _openScale.ScaleX = 1.0;
            _openScale.ScaleY = 1.0;
        }
    }
}
