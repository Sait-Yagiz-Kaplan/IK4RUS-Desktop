using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using IK4RUS.Desktop.Core;
using IK4RUS.Desktop.Localization;

namespace IK4RUS.Desktop.Shell.Tray;

/// <summary>
/// System tray icon and localized dark context menu using a crisp vector-rendered geometric Icarus mark.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _toggleCmdItem;
    private readonly ToolStripMenuItem _toggleCcItem;
    private readonly ToolStripMenuItem _toggleCoreItem;
    private readonly ToolStripMenuItem _moveMonitorItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _reindexItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly Icon _trayIcon;
    private string _lastHotkeyLabel = "Alt+Space";
    private string _lastCcHotkeyLabel = "Ctrl+Alt+Space";
    private bool _lastCoreVisible = true;
    private bool _lastConflict;
    private bool _disposed;

    public event Action? ToggleCommandSpaceRequested;
    public event Action? ToggleControlCenterRequested;
    public event Action? ToggleDynamicCoreRequested;
    public event Action? CycleMonitorRequested;
    public event Action? OpenSettingsRequested;
    public event Action? ReindexAppsRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _trayIcon = CreateIcarusTrayIcon();

        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = Color.FromArgb(18, 21, 19),
            ForeColor = Color.FromArgb(241, 243, 239),
            Renderer = new DarkIndustrialToolStripRenderer()
        };

        _toggleCmdItem = new ToolStripMenuItem();
        _toggleCmdItem.Click += (_, _) => ToggleCommandSpaceRequested?.Invoke();

        _toggleCcItem = new ToolStripMenuItem();
        _toggleCcItem.Click += (_, _) => ToggleControlCenterRequested?.Invoke();

        _toggleCoreItem = new ToolStripMenuItem { Checked = true };
        _toggleCoreItem.Click += (_, _) => ToggleDynamicCoreRequested?.Invoke();

        _moveMonitorItem = new ToolStripMenuItem();
        _moveMonitorItem.Click += (_, _) => CycleMonitorRequested?.Invoke();

        _settingsItem = new ToolStripMenuItem();
        _settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _reindexItem = new ToolStripMenuItem();
        _reindexItem.Click += (_, _) => ReindexAppsRequested?.Invoke();

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_toggleCmdItem);
        menu.Items.Add(_toggleCcItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleCoreItem);
        menu.Items.Add(_moveMonitorItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_settingsItem);
        menu.Items.Add(_reindexItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = $"IK4RUS Desktop {AppVersionInfo.DisplayVersion}",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleCommandSpaceRequested?.Invoke();
            }
        };

        LocalizationService.Instance.LanguageChanged += RefreshLabels;
        RefreshLabels();
    }

    public void UpdateState(string hotkeyLabel, bool isDynamicCoreVisible, bool hotkeyConflict, string? controlCenterHotkeyLabel = null)
    {
        if (_disposed) return;
        _lastHotkeyLabel = hotkeyLabel;
        if (!string.IsNullOrWhiteSpace(controlCenterHotkeyLabel))
            _lastCcHotkeyLabel = controlCenterHotkeyLabel;
        _lastCoreVisible = isDynamicCoreVisible;
        _lastConflict = hotkeyConflict;
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        if (_disposed) return;
        var loc = LocalizationService.Instance;
        _toggleCmdItem.Text = loc.Format("tray.cmd", _lastHotkeyLabel);
        _toggleCcItem.Text = loc.Format("tray.cc", _lastCcHotkeyLabel);
        _toggleCoreItem.Text = loc.Get("tray.show_core");
        _toggleCoreItem.Checked = _lastCoreVisible;
        _moveMonitorItem.Text = loc.Get("tray.next_monitor");
        _settingsItem.Text = loc.Get("tray.settings");
        _reindexItem.Text = loc.Get("tray.reindex");
        _exitItem.Text = loc.Get("tray.exit");

        string tip = _lastConflict
            ? $"IK4RUS {AppVersionInfo.DisplayVersion} · {_lastHotkeyLabel} (Yedek)"
            : $"IK4RUS Desktop {AppVersionInfo.DisplayVersion} · {_lastHotkeyLabel}";
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    private static Icon CreateIcarusTrayIcon()
    {
        const int size = 32;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(Color.FromArgb(12, 15, 13));
            using var borderPen = new Pen(Color.FromArgb(46, 56, 49), 1.5f);
            g.FillRectangle(bgBrush, 1, 1, size - 2, size - 2);
            g.DrawRectangle(borderPen, 1.5f, 1.5f, size - 3, size - 3);

            float s = size / 24.0f;
            using var markBrush = new SolidBrush(Color.FromArgb(181, 245, 162)); // #B5F5A2

            g.FillRectangle(markBrush, 3.5f * s, 3.5f * s, 2.7f * s, 2.7f * s);
            g.FillRectangle(markBrush, 3.5f * s, 8.5f * s, 2.7f * s, 12.0f * s);
            g.FillPolygon(markBrush, [
                new PointF(8.6f * s, 20.5f * s),
                new PointF(17.4f * s, 3.5f * s),
                new PointF(20.4f * s, 3.5f * s),
                new PointF(11.6f * s, 20.5f * s)
            ]);
            g.FillPolygon(markBrush, [
                new PointF(14.4f * s, 20.5f * s),
                new PointF(18.2f * s, 13.0f * s),
                new PointF(21.0f * s, 13.0f * s),
                new PointF(17.2f * s, 20.5f * s)
            ]);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Core.Win32.NativeMethods.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationService.Instance.LanguageChanged -= RefreshLabels;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }

    private sealed class DarkIndustrialToolStripRenderer : ToolStripProfessionalRenderer
    {
        public DarkIndustrialToolStripRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected
                ? Color.FromArgb(181, 245, 162)
                : Color.FromArgb(241, 243, 239);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using var brush = new SolidBrush(e.Item.Selected
                ? Color.FromArgb(30, 38, 32)
                : Color.FromArgb(18, 21, 19));
            e.Graphics.FillRectangle(brush, rect);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(34, 40, 36));
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(18, 21, 19);
        public override Color MenuBorder => Color.FromArgb(42, 48, 44);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color ImageMarginGradientBegin => Color.FromArgb(18, 21, 19);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(18, 21, 19);
        public override Color ImageMarginGradientEnd => Color.FromArgb(18, 21, 19);
    }
}
