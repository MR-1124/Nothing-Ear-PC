using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace EarPC.App.Services;

internal sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusItem;

    public event Action? ShowRequested;
    public event Action? BluetoothSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _statusItem = new ToolStripMenuItem("Disconnected")
        {
            Enabled = false
        };

        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            BackColor = Color.FromArgb(24, 24, 27),
            ForeColor = Color.FromArgb(244, 244, 245)
        };

        var showItem = new ToolStripMenuItem("Show Nothing Ear (PC)");
        showItem.Click += (_, _) => ShowRequested?.Invoke();

        var btItem = new ToolStripMenuItem("Windows Bluetooth Settings");
        btItem.Click += (_, _) => BluetoothSettingsRequested?.Invoke();

        var exitItem = new ToolStripMenuItem("Quit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(showItem);
        menu.Items.Add(btItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadEmbeddedIcon(),
            Text = "Nothing Ear (PC)",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void UpdateStatus(string statusText)
    {
        string clean = string.IsNullOrWhiteSpace(statusText) ? "Disconnected" : statusText.Trim();
        _statusItem.Text = clean;

        string tooltip = $"Nothing Ear (PC) · {clean}";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    private static Icon LoadEmbeddedIcon()
    {
        try
        {
            Assembly asm = typeof(TrayIconService).Assembly;
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.Replace('\\', '/').Equals("ear-web/favicon.ico", StringComparison.OrdinalIgnoreCase));

            if (resName is not null)
            {
                using Stream? stream = asm.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    return new Icon(stream);
                }
            }
        }
        catch
        {
            // Fallback below
        }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled
                ? Color.FromArgb(244, 244, 245)
                : Color.FromArgb(161, 161, 170);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Color.FromArgb(46, 46, 52);
        public override Color ToolStripDropDownBackground => Color.FromArgb(24, 24, 27);
        public override Color MenuItemSelected => Color.FromArgb(42, 42, 48);
        public override Color MenuItemBorder => Color.FromArgb(63, 63, 70);
        public override Color SeparatorDark => Color.FromArgb(42, 42, 48);
        public override Color SeparatorLight => Color.FromArgb(42, 42, 48);
    }
}
