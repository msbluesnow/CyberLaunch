using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace CyberLaunch.App.Tray;

public sealed class TrayIconController : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _contextMenu;
    private readonly Forms.ToolStripMenuItem _winHookItem;
    private readonly Drawing.Icon _trayIcon;
    private bool _disposed;

    public TrayIconController(bool initialWinHookEnabled = true)
    {
        _trayIcon = CreateCyberRingIcon();

        _contextMenu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            BackColor = Drawing.Color.FromArgb(14, 20, 32),
            ForeColor = Drawing.Color.FromArgb(241, 245, 249),
            Renderer = new CyberMenuRenderer()
        };

        var openMenuItem = new Forms.ToolStripMenuItem("Открыть меню");
        openMenuItem.Click += (_, _) => OpenMenuRequested?.Invoke(this, EventArgs.Empty);

        var openSettingsItem = new Forms.ToolStripMenuItem("Настройки");
        openSettingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        var reloadConfigItem = new Forms.ToolStripMenuItem("Перезагрузить конфиг");
        reloadConfigItem.Click += (_, _) => ReloadConfigRequested?.Invoke(this, EventArgs.Empty);

        _winHookItem = new Forms.ToolStripMenuItem("Перехват клавиши Win")
        {
            Checked = initialWinHookEnabled,
            CheckOnClick = false
        };
        _winHookItem.Click += (_, _) => ToggleWinHookRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new Forms.ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        _contextMenu.Items.Add(openMenuItem);
        _contextMenu.Items.Add(openSettingsItem);
        _contextMenu.Items.Add(reloadConfigItem);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(_winHookItem);
        _contextMenu.Items.Add(new Forms.ToolStripSeparator());
        _contextMenu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Cyber Launch",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                OpenMenuRequested?.Invoke(this, EventArgs.Empty);
            }
        };
        _notifyIcon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? OpenMenuRequested;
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _contextMenu.Dispose();
        _trayIcon.Dispose();
    }

    private static Drawing.Icon CreateCyberRingIcon()
    {
        using var bitmap = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var graphics = Drawing.Graphics.FromImage(bitmap);
        graphics.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Drawing.Color.Transparent);

        // Dark circular backdrop
        using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(245, 11, 16, 27));
        graphics.FillEllipse(bgBrush, 1.5f, 1.5f, 29f, 29f);

        // Subtle outer glow halo
        using var glowPen = new Drawing.Pen(Drawing.Color.FromArgb(80, 0, 229, 255), 3.6f);
        graphics.DrawEllipse(glowPen, 3.5f, 3.5f, 25f, 25f);

        // Segmented cyan cyber ring arcs
        using var ringPen = new Drawing.Pen(Drawing.Color.FromArgb(255, 0, 229, 255), 2.4f)
        {
            StartCap = Drawing2D.LineCap.Round,
            EndCap = Drawing2D.LineCap.Round
        };
        graphics.DrawArc(ringPen, 3.5f, 3.5f, 25f, 25f, -72f, 140f);
        graphics.DrawArc(ringPen, 3.5f, 3.5f, 25f, 25f, 108f, 140f);

        // Inner reticle ring + core dot
        using var innerRingPen = new Drawing.Pen(Drawing.Color.FromArgb(170, 0, 229, 255), 1.4f);
        graphics.DrawEllipse(innerRingPen, 9.5f, 9.5f, 13f, 13f);

        using var coreBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 0, 229, 255));
        graphics.FillEllipse(coreBrush, 13f, 13f, 6f, 6f);

        nint hIcon = bitmap.GetHicon();
        try
        {
            using var tempIcon = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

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
