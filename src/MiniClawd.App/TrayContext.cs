using System.Reflection;
using System.Runtime.InteropServices;
using MiniClawd.Body;
using MiniClawd.Brain;
using MiniClawd.Claude;
using MiniClawd.Sensors;

namespace MiniClawd.App;

/// <summary>The app's home: the tray icon and its menu, his brain, and Mini Clawd himself.</summary>
internal sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly Icon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly EventBus _bus = new();
    private readonly PetBrain _brain = new(DefaultCatalogue.Create(), DateTimeOffset.Now);
    private readonly PetWindow _pet;
    private readonly ClaudeBridge _claude;
    private readonly SensorHub _sensors;
    private DebugWindow? _debug;
    private readonly ToolStripMenuItem _show;
    private readonly ToolStripMenuItem[] _sizes;

    public TrayContext()
    {
        _icon = CrabIcon(SystemInformation.SmallIconSize.Width);
        _pet = new PetWindow(_brain, _bus);
        _claude = new ClaudeBridge(_bus);
        _claude.Start();
        _pet.Presence = _claude.Presence;
        StartDiaryLog();
        _sensors = new SensorHub(_bus);
        _sensors.Start();

        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "dev";
        _menu.Items.Add(new ToolStripMenuItem($"Mini Clawd {version}") { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());

        _show = new ToolStripMenuItem("Show Mini Clawd", null, (_, _) => SetShown(!_show!.Checked)) { Checked = true };
        _menu.Items.Add(_show);
        _menu.Items.Add("Bring him back", null, (_, _) => { SetShown(true); _pet.Respawn(); });
        var drawer = new ToolStripMenuItem("Put him in his drawer", null, (_, _) =>
        {
            SetShown(true);
            if (_pet.Stored) _pet.TakeOut();
            else _pet.PutAway();
        });
        _pet.StoredChanged += inside => drawer.Text = inside ? "Take him out of his drawer" : "Put him in his drawer";
        _menu.Opening += (_, _) => drawer.Text = _pet.Stored ? "Take him out of his drawer" : "Put him in his drawer";
        _menu.Items.Add(drawer);

        var size = new ToolStripMenuItem("Size");
        _sizes = [.. new[] { ("Small", 2), ("Medium", 3), ("Large", 4) }.Select(s =>
            new ToolStripMenuItem(s.Item1, null, (_, _) => SetSize(s.Item2)) { Tag = s.Item2, Checked = s.Item2 == _pet.SizeLevel })];
        size.DropDownItems.AddRange(_sizes);
        _menu.Items.Add(size);

        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ClaudeMenu(_claude).Item);
        var input = new ToolStripMenuItem("Notice my mouse and keyboard") { Checked = true, CheckOnClick = true };
        input.ToolTipText = "Counts and shortcuts only, never what you type. Always off while something is full screen.";
        input.CheckedChanged += (_, _) => _sensors.InputEnabled = input.Checked;
        _menu.Items.Add(input);
        _menu.Items.Add("Debug window", null, (_, _) => ShowDebug());
        _menu.Items.Add(new ToolStripMenuItem("Settings (coming soon)") { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon { Icon = _icon, Text = "Mini Clawd", ContextMenuStrip = _menu, Visible = true };

        _pet.MenuRequested += (_, at) => _menu.Show(at);
        _pet.Show();
    }

    /// <summary>
    /// Opt-in diagnostics: set MINICLAWD_DIARY_LOG to a file path to log his decisions and every Claude Code hook
    /// (event, tool, session and subagent ids only; never prompts, files or output).
    /// </summary>
    private void StartDiaryLog()
    {
        if (Environment.GetEnvironmentVariable("MINICLAWD_DIARY_LOG") is not { Length: > 0 } path) return;
        var gate = new Lock();
        void Write(string line)
        {
            lock (gate) File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        _brain.Logged += l => Write($"brain  {l.Kind,-6} {l.Text}");
        _claude.Seen = (c, followed) => Write(
            $"hook   {c.Event,-18} {c.ToolName,-14} session {c.SessionId[..Math.Min(8, c.SessionId.Length)]}" +
            $"{(c.AgentId is { } a ? $" agent {a[..Math.Min(8, a.Length)]}" : "")}{(followed ? " (followed)" : "")}");
    }

    private void ShowDebug()
    {
        _debug ??= new DebugWindow(_brain, _bus);
        _debug.Show();
        if (_debug.WindowState == FormWindowState.Minimized) _debug.WindowState = FormWindowState.Normal;
        _debug.Activate();
    }

    private void SetShown(bool shown)
    {
        _show.Checked = shown;
        _pet.Paused = !shown;
    }

    private void SetSize(int level)
    {
        _pet.SizeLevel = level;
        foreach (var item in _sizes) item.Checked = (int)item.Tag! == level;
    }

    protected override void ExitThreadCore()
    {
        _debug?.Dispose();
        _claude.Dispose();
        _sensors.Dispose();
        _pet.Close();
        _pet.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _icon.Dispose();
        _menu.Dispose();
        base.ExitThreadCore();
    }

    /// <summary>Builds the tray icon from the pixel-grid sprite at the exact size Windows wants.</summary>
    private static Icon CrabIcon(int size)
    {
        using var bmp = Art.AppIcon(size);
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
