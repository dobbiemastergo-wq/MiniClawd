using System.Reflection;
using System.Runtime.InteropServices;
using MiniClawd.Body;

namespace MiniClawd.App;

/// <summary>
/// The app's home while there is no pet window yet: a tray icon with a menu.
/// No timers, no polling, so it costs nothing while idle.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;

    public TrayContext()
    {
        _icon = CrabIcon(SystemInformation.SmallIconSize.Width);

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "dev";
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem($"Mini Clawd {version}") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Debug window (coming soon)") { Enabled = false });
        menu.Items.Add(new ToolStripMenuItem("Settings (coming soon)") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = _icon,
            Text = "Mini Clawd",
            ContextMenuStrip = menu,
            Visible = true,
        };
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>Builds the tray icon from the pixel-grid sprite at the exact size Windows wants.</summary>
    private static Icon CrabIcon(int size)
    {
        using var bmp = Art.ToBitmap(Art.Sprite("icon"), size, size);
        var handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
