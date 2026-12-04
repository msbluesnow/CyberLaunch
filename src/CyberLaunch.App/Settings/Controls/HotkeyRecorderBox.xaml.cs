using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CyberLaunch.App.Settings.Controls;

/// <summary>
/// Interactive shortcut recorder: click (or Enter/Space when focused) to record, then press a chord.
/// Lone modifiers show a live preview, Esc cancels, Backspace clears, non-F keys require a modifier.
/// </summary>
public partial class HotkeyRecorderBox : UserControl
{
    public static readonly DependencyProperty HotkeyTextProperty =
        DependencyProperty.Register(
            nameof(HotkeyText),
            typeof(string),
            typeof(HotkeyRecorderBox),
            new FrameworkPropertyMetadata(
                string.Empty,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnHotkeyTextChanged));

    private static readonly Brush IdleBorderBrush = CreateFrozenBrush("#223047");
    private static readonly Brush HoverBorderBrush = CreateFrozenBrush("#6600E5FF");
    private static readonly Brush RecordingBorderBrush = CreateFrozenBrush("#00E5FF");
    private static readonly Brush InvalidBorderBrush = CreateFrozenBrush("#FBBF24");
    private static readonly Brush IdleBackgroundBrush = CreateFrozenBrush("#0B111C");
    private static readonly Brush RecordingBackgroundBrush = CreateFrozenBrush("#0F1C2A");
    private static readonly Brush IdleIconBrush = CreateFrozenBrush("#64748B");
    private static readonly Brush RecordingIconBrush = CreateFrozenBrush("#00E5FF");

    private readonly DropShadowEffect _glowEffect;
    private bool _isRecording;
    private string? _livePreview;
    private bool _showInvalid;

    public HotkeyRecorderBox()
    {
        InitializeComponent();
        _glowEffect = new DropShadowEffect
        {
            Color = Color.FromRgb(0x00, 0xE5, 0xFF),
            BlurRadius = 14,
            ShadowDepth = 0,
            Opacity = 0.65
        };
        _glowEffect.Freeze();
        UpdateVisuals();
    }

    public event EventHandler<string>? HotkeyRecorded;
    public event EventHandler<bool>? RecordingChanged;

    public string HotkeyText
    {
        get => (string)GetValue(HotkeyTextProperty);
        set => SetValue(HotkeyTextProperty, value);
    }

    public bool IsRecording => _isRecording;

    public void StartRecording()
    {
        if (_isRecording)
        {
            return;
        }

        if (!IsKeyboardFocusWithin)
        {
            Focus();
            Keyboard.Focus(this);
        }

        _isRecording = true;
        _livePreview = null;
        _showInvalid = false;
        UpdateVisuals();
        RecordingChanged?.Invoke(this, true);
    }

    public void CancelRecording() => StopRecording();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        Keyboard.Focus(this);
        StartRecording();
        e.Handled = true;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateVisuals();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        UpdateVisuals();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (_isRecording && !IsKeyboardFocusWithin)
        {
            StopRecording();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        var key = ResolveKey(e);
        if (!_isRecording)
        {
            if (key is Key.Enter or Key.Space)
            {
                StartRecording();
                e.Handled = true;
            }

            return;
        }

        e.Handled = true;

        var modifiers = Keyboard.Modifiers;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;
        var alt = (modifiers & ModifierKeys.Alt) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        var win = (modifiers & ModifierKeys.Windows) != 0 || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
        var anyModifier = ctrl || alt || shift || win;

        if (IsModifier(key))
        {
            ctrl |= key is Key.LeftCtrl or Key.RightCtrl;
            alt |= key is Key.LeftAlt or Key.RightAlt;
            shift |= key is Key.LeftShift or Key.RightShift;
            win |= key is Key.LWin or Key.RWin;
            UpdateLivePreview(ctrl, alt, shift, win);
            return;
        }

        if (!anyModifier && key == Key.Escape)
        {
            StopRecording();
            return;
        }

        if (!anyModifier && key == Key.Back)
        {
            HotkeyText = string.Empty;
            StopRecording();
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (HotkeyTextFormatter.TryFormat(ctrl, alt, shift, win, virtualKey, out var canonical, out _))
        {
            HotkeyText = canonical;
            StopRecording();
            HotkeyRecorded?.Invoke(this, canonical);
            return;
        }

        _showInvalid = true;
        _livePreview = null;
        UpdateVisuals();
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (!_isRecording)
        {
            return;
        }

        e.Handled = true;
        var key = ResolveKey(e);
        if (!IsModifier(key))
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var ctrl = (modifiers & ModifierKeys.Control) != 0 && key is not (Key.LeftCtrl or Key.RightCtrl);
        var alt = (modifiers & ModifierKeys.Alt) != 0 && key is not (Key.LeftAlt or Key.RightAlt);
        var shift = (modifiers & ModifierKeys.Shift) != 0 && key is not (Key.LeftShift or Key.RightShift);
        var win = ((modifiers & ModifierKeys.Windows) != 0 || Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin)) &&
                  key is not (Key.LWin or Key.RWin);
        UpdateLivePreview(ctrl, alt, shift, win);
    }

    private void UpdateLivePreview(bool ctrl, bool alt, bool shift, bool win)
    {
        var text = HotkeyTextFormatter.FormatModifiers(ctrl, alt, shift, win);
        _livePreview = string.IsNullOrEmpty(text) ? null : $"{text} + …";
        _showInvalid = false;
        UpdateVisuals();
    }

    private void StopRecording()
    {
        if (!_isRecording)
        {
            return;
        }

        _isRecording = false;
        _livePreview = null;
        _showInvalid = false;
        UpdateVisuals();
        RecordingChanged?.Invoke(this, false);
    }

    private static Key ResolveKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        Key.DeadCharProcessed => e.DeadCharProcessedKey,
        _ => e.Key
    };

    private static bool IsModifier(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
            Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static void OnHotkeyTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HotkeyRecorderBox box)
        {
            box.UpdateVisuals();
        }
    }

    private void UpdateVisuals()
    {
        if (RootBorder is null)
        {
            return;
        }

        var committed = HotkeyText ?? string.Empty;
        var value = _isRecording ? _livePreview ?? string.Empty : committed;

        ValueText.Text = value;
        ValueText.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        PlaceholderText.Visibility = !_isRecording && string.IsNullOrEmpty(committed) ? Visibility.Visible : Visibility.Collapsed;
        PromptText.Visibility = _isRecording && string.IsNullOrEmpty(_livePreview) ? Visibility.Visible : Visibility.Collapsed;
        FeedbackText.Visibility = _isRecording && _showInvalid ? Visibility.Visible : Visibility.Collapsed;

        if (_isRecording)
        {
            RootBorder.BorderBrush = _showInvalid ? InvalidBorderBrush : RecordingBorderBrush;
            RootBorder.Background = RecordingBackgroundBrush;
            RootBorder.Effect = _glowEffect;
            KeyboardIcon.Stroke = RecordingIconBrush;
        }
        else
        {
            RootBorder.BorderBrush = IsMouseOver ? HoverBorderBrush : IdleBorderBrush;
            RootBorder.Background = IdleBackgroundBrush;
            RootBorder.Effect = null;
            KeyboardIcon.Stroke = IdleIconBrush;
        }
    }

    private static Brush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
