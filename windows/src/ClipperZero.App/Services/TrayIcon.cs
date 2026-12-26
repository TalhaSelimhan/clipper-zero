using System.Drawing;
using System.Windows.Forms;

namespace ClipperZero.App.Services;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(Action showFlyout, Action openPanel, Action openSettings, Action quit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open panel", null, (_, _) => openPanel());
        menu.Items.Add("Settings", null, (_, _) => openSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => quit());

        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/ClipperZero;component/Assets/app.ico")).Stream;
        _icon = new NotifyIcon
        {
            Icon = new Icon(stream, SystemInformation.SmallIconSize),
            Text = "Clipper Zero",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, click) =>
        {
            if (click.Button == MouseButtons.Left) showFlyout();
        };
    }

    public void Notify(string title, string message) => _icon.ShowBalloonTip(5000, title, message, ToolTipIcon.Info);

    public void Dispose()
    {
        // Without this the icon stays in the tray until the mouse moves over it.
        _icon.Visible = false;
        _icon.Dispose();
    }
}
