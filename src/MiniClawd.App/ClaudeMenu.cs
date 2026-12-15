using MiniClawd.Claude;

namespace MiniClawd.App;

/// <summary>
/// The tray's "Claude Code" menu: connect and disconnect (each shows the exact change to Claude Code's settings
/// and asks first), and what he's following.
/// </summary>
internal sealed class ClaudeMenu
{
    private readonly ClaudeBridge _bridge;
    private readonly string _settings = ClaudeHooks.DefaultSettingsPath;
    private readonly ToolStripMenuItem _status = new() { Enabled = false };
    private readonly ToolStripMenuItem _connect, _disconnect;

    public ToolStripMenuItem Item { get; } = new("Claude Code");

    public ClaudeMenu(ClaudeBridge bridge)
    {
        _bridge = bridge;
        _connect = new ToolStripMenuItem("Connect to Claude Code…", null, (_, _) => Connect());
        _disconnect = new ToolStripMenuItem("Disconnect from Claude Code…", null, (_, _) => Disconnect());
        Item.DropDownItems.AddRange([_status, new ToolStripSeparator(), _connect, _disconnect]);
        Item.DropDownOpening += (_, _) => Refresh();
        Refresh();
    }

    public bool Connected()
    {
        try
        {
            return ClaudeHooks.HasHooks(ClaudeHooks.Read(_settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or
                                       System.Text.Json.JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    private void Refresh()
    {
        var connected = Connected();
        _status.Text = Status(connected);
        _connect.Enabled = !connected;
        _disconnect.Enabled = connected;
    }

    /// <summary>One line on the link: not connected, waiting, or who he's following.</summary>
    public string Status(bool connected)
    {
        var presence = _bridge.Presence();
        return _bridge.Problem is { } problem ? problem
            : !connected ? "Not connected"
            : presence.Model is null && presence.Buddies.Count == 0 ? "Connected · waiting for a session"
            : $"Connected · following {Name(presence.Model)}" +
              (presence.Buddies.Count > 0 ? $" · {presence.Buddies.Count} more session(s)" : "") +
              (presence.Clones.Count > 0 ? $" · {presence.Clones.Count} subagent(s)" : "");
    }

    private static string Name(string? model) => model ?? "a session";

    public void Connect() => Change(
        "Connect Mini Clawd to Claude Code", "Add the hooks", s => ClaudeHooks.WithHooks(s),
        $"This adds hooks to {_settings} so Claude Code tells Mini Clawd what it's doing. Each hook runs " +
        "Windows' curl in the background and sends the step to Mini Clawd on 127.0.0.1 only; Claude never " +
        "waits for it. Mini Clawd reads only the step's kind, tool name and model.",
        "Connected. Claude Code sessions started from now on will show up; restart running ones.");

    public void Disconnect() => Change(
        "Disconnect Mini Clawd from Claude Code", "Remove the hooks", s => ClaudeHooks.WithoutHooks(s),
        $"This takes every Mini Clawd hook out of {_settings} again; your own hooks and settings stay.",
        "Disconnected: Mini Clawd's hooks are gone from Claude Code's settings.");

    /// <summary>Shows the whole file after the change, asks first, and writes only if nothing else changed it meanwhile.</summary>
    private void Change(string title, string okText, Func<string?, string> edit, string explanation, string done)
    {
        string? before;
        string after;
        bool reformats;
        try
        {
            before = ClaudeHooks.Read(_settings);
            after = edit(before);
            reformats = ClaudeHooks.Reformats(before);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException)
        {
            MessageBox.Show($"Couldn't read {_settings}:\n{e.Message}", "Mini Clawd", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dialog = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(720, 560),
            Font = new Font("Segoe UI", 9f),
            ShowIcon = false,
            MinimizeBox = false,
        };
        var intro = new Label
        {
            Dock = DockStyle.Top, Height = reformats ? 112 : 74, Padding = new Padding(8),
            Text = explanation + " A backup of the file as it is now is kept as settings.json.before-miniclawd." +
                   (reformats ? " Note: the file is written back as standard JSON, so its comments and custom " +
                                "spacing aren't kept (no setting changes)." : "") +
                   " Here is the whole file after the change:",
        };
        var text = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9f), Text = after.ReplaceLineEndings(Environment.NewLine),
        };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var ok = new Button { Text = okText, DialogResult = DialogResult.OK, AutoSize = true };
        buttons.Controls.AddRange([cancel, ok]);
        dialog.Controls.AddRange([text, buttons, intro]);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog() != DialogResult.OK) return;

        try
        {
            if (ClaudeHooks.Read(_settings) != before)
            {
                MessageBox.Show("Claude Code's settings changed in the meantime; nothing was written. Try again.", "Mini Clawd");
                return;
            }
            ClaudeHooks.Write(_settings, after);
            MessageBox.Show(done, "Mini Clawd");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Couldn't write {_settings}:\n{e.Message}", "Mini Clawd", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
