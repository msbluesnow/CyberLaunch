using CyberLaunch.App.Localization;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CyberLaunch.App.Tray;

public sealed class TrayIconController : IDisposable
{
    private const int MaxNotifyIconTextLength = 63;

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _contextMenu;
    private readonly Forms.ToolStripMenuItem _openMenuItem;
    private readonly Forms.ToolStripMenuItem _openSearchItem;
    private readonly Forms.ToolStripMenuItem _openSettingsItem;
    private readonly Forms.ToolStripMenuItem _reloadConfigItem;
    private readonly Forms.ToolStripMenuItem _winHookItem;
    private readonly Forms.ToolStripMenuItem _exitItem;
    private readonly Drawing.Icon _trayIcon;
    private readonly bool _ownsTrayIcon;
    private Action? _pendingBalloonClick;
    private bool _disposed;

    public TrayIconController(bool initialWinHookEnabled = true)
    {
        (_trayIcon, _ownsTrayIcon) = LoadTrayIcon();

        _contextMenu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            BackColor = Drawing.Color.FromArgb(14, 20, 32),
            ForeColor = Drawing.Color.FromArgb(241, 245, 249),
            Renderer = new CyberMenuRenderer()
        };

        _openMenuItem = new Forms.ToolStripMenuItem();
        _openMenuItem.Click += (_, _) => OpenMenuRequested?.Invoke(this, EventArgs.Empty);

        _openSearchItem = new Forms.ToolStripMenuItem();
        _openSearchItem.Click += (_, _) => OpenSearchRequested?.Invoke(this, EventArgs.Empty);

        _openSettingsItem = new Forms.ToolStripMenuItem();
        _openSettingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        _reloadConfigItem = new Forms.ToolStripMenuItem();
        _reloadConfigItem.Click += (_, _) => ReloadConfigRequested?.Invoke(this, EventArgs.Empty);

        _winHookItem = new Forms.ToolStripMenuItem
        {
            Checked = initialWinHookEnabled,
            CheckOnClick = false
        };
        _winHookItem.Click += (_, _) => ToggleWinHookRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new Forms.ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _contextMenu.Items.Add(_openMenuItem);
        _contextMenu.Items.Add(_openSearchItem);
        _contextMenu.Items.Add(_openSettingsItem);
        _contextMenu.Items.Add(_reloadConfigItem);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(_winHookItem);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(_exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        ApplyLocalizedText();

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenMenuRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
        _notifyIcon.BalloonTipClicked += OnBalloonTipClicked;
        _notifyIcon.BalloonTipClosed += OnBalloonTipClosed;

        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
    }

    public event EventHandler? OpenMenuRequested;
    public event EventHandler? OpenSearchRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ReloadConfigRequested;
    public event EventHandler? ToggleWinHookRequested;
    public event EventHandler? ExitRequested;

    public void SetWinHookChecked(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        _winHookItem.Checked = enabled;
    }

    /// <summary>
    /// Shows a warning balloon. <paramref name="onBalloonClicked"/> runs (once) only if the user clicks this balloon.
    /// </summary>
    public void ShowErrorBalloon(string title, string message, Action? onBalloonClicked = null)
    {
        if (_disposed)
        {
            return;
        }

        _pendingBalloonClick = onBalloonClicked;
        _notifyIcon.ShowBalloonTip(5000, title ?? string.Empty, string.IsNullOrEmpty(message) ? " " : message, Forms.ToolTipIcon.Warning);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;
        _notifyIcon.BalloonTipClicked -= OnBalloonTipClicked;
        _notifyIcon.BalloonTipClosed -= OnBalloonTipClosed;
        _pendingBalloonClick = null;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        if (_ownsTrayIcon)
        {
            _trayIcon.Dispose();
        }
    }

    private void OnBalloonTipClicked(object? sender, EventArgs e)
    {
        var callback = _pendingBalloonClick;
        _pendingBalloonClick = null;
        callback?.Invoke();
    }

    private void OnBalloonTipClosed(object? sender, EventArgs e) => _pendingBalloonClick = null;

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_contextMenu.InvokeRequired)
        {
            try
            {
                _contextMenu.BeginInvoke(new Action(ApplyLocalizedText));
            }
            catch (InvalidOperationException)
            {
                // Handle not created yet / already destroyed.
                ApplyLocalizedText();
            }

            return;
        }

        ApplyLocalizedText();
    }

    private void ApplyLocalizedText()
    {
        if (_disposed)
        {
            return;
        }

        var loc = LocalizationManager.Instance;
        _openMenuItem.Text = loc.Get("tray.openMenu");
        _openSearchItem.Text = loc.Get("tray.search");
        _openSettingsItem.Text = loc.Get("tray.settings");
        _reloadConfigItem.Text = loc.Get("tray.reloadConfig");
        _winHookItem.Text = loc.Get("tray.interceptWinKey");
        _exitItem.Text = loc.Get("tray.exit");

        var tooltip = loc.Get("tray.tooltip");
        if (tooltip.Length > MaxNotifyIconTextLength)
        {
            tooltip = tooltip[..MaxNotifyIconTextLength];
        }

        _notifyIcon.Text = tooltip;
    }

    private static (Drawing.Icon Icon, bool Owned) LoadTrayIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/cyberlaunch.ico"));
            if (info is not null)
            {
                using var stream = info.Stream;
                return (new Drawing.Icon(stream), true);
            }
        }
        catch
        {
            // Running without a WPF application / pack URI: fall back below.
        }

        return (Drawing.SystemIcons.Application, false);
    }

    private sealed class CyberMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public CyberMenuRenderer()
            : base(new CyberColorTable())
        {
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected
                ? Drawing.Color.FromArgb(0, 229, 255)
                : Drawing.Color.FromArgb(241, 245, 249);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var rect = e.ImageRectangle;
            rect.Inflate(-2, -2);
            using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(40, 0, 229, 255));
            using var pen = new Drawing.Pen(Drawing.Color.FromArgb(255, 0, 229, 255), 1.4f);
            e.Graphics.FillRectangle(brush, rect);
            e.Graphics.DrawRectangle(pen, rect);

            using var checkPen = new Drawing.Pen(Drawing.Color.FromArgb(255, 0, 229, 255), 1.8f);
            e.Graphics.DrawLines(checkPen, new[]
            {
                new Drawing.Point(rect.Left + 3, rect.Top + rect.Height / 2),
                new Drawing.Point(rect.Left + rect.Width / 2 - 1, rect.Bottom - 3),
                new Drawing.Point(rect.Right - 3, rect.Top + 3)
            });
        }
    }

    private sealed class CyberColorTable : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Surface = Drawing.Color.FromArgb(14, 20, 32);
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(21, 36, 56);
        private static readonly Drawing.Color Border = Drawing.Color.FromArgb(55, 0, 229, 255);

        public override Drawing.Color ToolStripDropDownBackground => Surface;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemBorder => Border;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color ImageMarginGradientBegin => Surface;
        public override Drawing.Color ImageMarginGradientMiddle => Surface;
        public override Drawing.Color ImageMarginGradientEnd => Surface;
        public override Drawing.Color SeparatorDark => Drawing.Color.FromArgb(40, 255, 255, 255);
        public override Drawing.Color SeparatorLight => Surface;
    }
}
