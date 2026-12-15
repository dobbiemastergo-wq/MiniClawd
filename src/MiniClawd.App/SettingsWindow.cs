using System.Reflection;
using MiniClawd.Body;
using MiniClawd.Brain;

namespace MiniClawd.App;

/// <summary>
/// Mini Clawd's settings: him (size, see-through, screen, liveliness, quiet hours), what he notices, Claude Code,
/// his drawer and starting with Windows. Every change applies at once and is saved; there's no OK button.
/// </summary>
internal sealed class SettingsWindow : Form
{
    private static readonly Color Accent = Color.FromArgb(0xB8, 0x5E, 0x40), Muted = Color.FromArgb(0x6A, 0x6A, 0x78);

    private static readonly (Sense Sense, string Name, string Hint)[] Senses =
    [
        (Sense.MouseAndKeyboard, "Mouse and keyboard", "Counts and shortcuts only, never what you type. Always off in full screen."),
        (Sense.WindowsAndApps, "Windows and apps", "Opening, closing, maximizing, snapping; apps by .exe name only, never titles."),
        (Sense.Sound, "Sound and music", "Loudness and the beat of what your PC plays, to dance along. Nothing is recorded."),
        (Sense.MicAndCamera, "Mic and camera in use", "Only whether an app is using them (he hides); never what they hear or see."),
        (Sense.Clipboard, "Clipboard", "Only that you copied, and whether it's text, an image or files; never the content."),
        (Sense.Files, "Downloads and bin", "Finished downloads by kind, and emptying the Recycle Bin."),
        (Sense.LoadAndHeat, "Load and heat", "CPU, memory and graphics card working hard or getting hot."),
        (Sense.Network, "Internet", "Going offline and back, and big downloads."),
        (Sense.Devices, "Devices", "Plugging in controllers, drives, USB things and headphones."),
        (Sense.SystemAndTime, "Your PC's day", "Sleep and lock, screens, battery, updates, mornings, weekends and breaks."),
    ];

    private static readonly string[] Sizes = ["", "", "Small", "Medium", "Large", "Huge"];
    private static readonly string[] Lively = ["Chill", "Calm", "Normal", "Lively", "Chaotic"];

    private readonly ClaudeMenu _claude;
    private readonly Action<PetSettings> _changed;
    private PetSettings _settings;
    private bool _loading;
    private readonly Label _claudeStatus = new() { AutoSize = true, ForeColor = Muted };
    private readonly Button _claudeButton = new() { Size = new Size(110, 30), Margin = new Padding(0) };
    private readonly CheckBox _autostart = new() { AutoSize = true, Text = "Start Mini Clawd when I sign in to Windows" };
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 2000 };

    public SettingsWindow(PetSettings settings, ClaudeMenu claude, Action<PetSettings> changed, Action showDebug)
    {
        _settings = settings;
        _claude = claude;
        _changed = changed;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f); // laid out in 96-dpi pixels, scaled to the screen
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Mini Clawd settings";
        Font = new Font("Segoe UI", 9.75f);
        BackColor = Color.White;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ClientSize = new Size(560, 720);
        using (var icon = Art.AppIcon(32)) Icon = Icon.FromHandle(icon.GetHicon());

        var page = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            Padding = new Padding(22, 16, 22, 16),
        };
        Controls.Add(page);
        var width = ClientSize.Width - 44 - SystemInformation.VerticalScrollBarWidth;

        // ---- Header
        var header = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 4) };
        header.Controls.Add(new PictureBox
        {
            Image = Art.AppIcon(LogicalToDeviceUnits(48)), SizeMode = PictureBoxSizeMode.CenterImage, Size = new Size(48, 48),
            Margin = new Padding(0, 0, 12, 0),
        });
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "dev";
        header.Controls.Add(new Label
        {
            AutoSize = true, Font = new Font("Segoe UI Semibold", 15f), Text = "Mini Clawd", Margin = new Padding(0, 4, 0, 0),
        });
        header.Controls.Add(new Label { AutoSize = true, ForeColor = Muted, Text = $"v{version}", Margin = new Padding(4, 13, 0, 0) });
        page.Controls.Add(header);
        page.Controls.Add(Note("Changes apply right away and are saved. Everything stays on this PC.", width));

        // ---- Him
        page.Controls.Add(Heading("Him"));
        page.Controls.Add(Slider("Size", PetSettings.MinSize, PetSettings.MaxSize, settings.Size, v => Sizes[v],
            v => Change(s => s with { Size = v }), width));
        page.Controls.Add(Slider("Solid", PetSettings.MinOpacity, 100, settings.Opacity, v => $"{v} %",
            v => Change(s => s with { Opacity = v }), width, step: 10));
        page.Controls.Add(Slider("Liveliness", 0, PetSettings.MaxLiveliness, settings.Liveliness, v => Lively[v],
            v => Change(s => s with { Liveliness = v }), width));
        page.Controls.Add(ScreenPicker(width));

        // ---- Quiet hours
        page.Controls.Add(Heading("Quiet hours"));
        page.Controls.Add(QuietHours());
        page.Controls.Add(Note("He keeps to calm things and lets the PC's goings-on pass. You, Claude Code and anything " +
                               "urgent still get a reaction.", width));

        // ---- Senses
        page.Controls.Add(Heading("What he notices"));
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Width = width, Margin = new Padding(0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var tips = new ToolTip { AutoPopDelay = 15000 };
        foreach (var (sense, name, hint) in Senses)
        {
            var box = new CheckBox { Text = name, AutoSize = true, Checked = settings.On(sense), Margin = new Padding(0, 3, 6, 3) };
            tips.SetToolTip(box, hint);
            box.CheckedChanged += (_, _) => Change(s => s.With(sense, box.Checked));
            grid.Controls.Add(box);
        }
        page.Controls.Add(grid);
        page.Controls.Add(Note("Hover over one to see exactly what it reads. Off means it isn't watched at all.", width));

        // ---- Claude Code
        page.Controls.Add(Heading("Claude Code"));
        var link = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 0, 0, 4) };
        _claudeButton.Click += (_, _) =>
        {
            if (_claude.Connected()) _claude.Disconnect();
            else _claude.Connect();
            RefreshLive();
        };
        _claudeStatus.Margin = new Padding(10, 6, 0, 0);
        link.Controls.AddRange([_claudeButton, _claudeStatus]);
        page.Controls.Add(link);
        page.Controls.Add(Check("Other sessions walk along as little buddies", settings.ShowBuddies, v => Change(s => s with { ShowBuddies = v })));
        page.Controls.Add(Check("Subagents follow him as tiny clones", settings.ShowClones, v => Change(s => s with { ShowClones = v })));
        page.Controls.Add(Check("He wears the hat of the model Claude uses", settings.ShowHats, v => Change(s => s with { ShowHats = v })));

        // ---- More
        page.Controls.Add(Heading("More"));
        page.Controls.Add(Check("His drawer at the right edge of the screen", settings.Drawer, v => Change(s => s with { Drawer = v })));
        _autostart.Margin = new Padding(0, 3, 0, 3);
        _autostart.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            try
            {
                Autostart.Set(_autostart.Checked);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                MessageBox.Show($"Couldn't change it:\n{e.Message}", "Mini Clawd", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        page.Controls.Add(_autostart);
        var debug = new LinkLabel { Text = "Open the debug window (his diary)", AutoSize = true, Margin = new Padding(0, 10, 0, 0), LinkColor = Accent };
        debug.LinkClicked += (_, _) => showDebug();
        page.Controls.Add(debug);

        _refresh.Tick += (_, _) => RefreshLive();
        RefreshLive();
        _refresh.Start();
        ResumeLayout(false);
        PerformLayout();
    }

    /// <summary>Claude's link and autostart can change outside this window: keep them current while it's open.</summary>
    private void RefreshLive()
    {
        _loading = true;
        var connected = _claude.Connected();
        _claudeButton.Text = connected ? "Disconnect…" : "Connect…";
        _claudeStatus.Text = _claude.Status(connected);
        _autostart.Checked = Autostart.Enabled;
        _loading = false;
    }

    private void Change(Func<PetSettings, PetSettings> change)
    {
        if (_loading) return;
        _settings = change(_settings).Clamped();
        _changed(_settings);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _refresh.Dispose();
        base.OnFormClosed(e);
    }

    // ---- Building blocks --------------------------------------------------------------------------

    private static Label Heading(string text) => new()
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Accent,
        Margin = new Padding(0, 16, 0, 6),
    };

    private static Label Note(string text, int width) => new()
    {
        Text = text, ForeColor = Muted, MaximumSize = new Size(width, 0), AutoSize = true, Margin = new Padding(0, 2, 0, 2),
    };

    private static CheckBox Check(string text, bool on, Action<bool> changed)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Checked = on, Margin = new Padding(0, 3, 0, 3) };
        box.CheckedChanged += (_, _) => changed(box.Checked);
        return box;
    }

    private static Control Slider(string name, int min, int max, int value, Func<int, string> show, Action<int> changed, int width, int step = 1)
    {
        var row = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, Width = width, Height = 36, Margin = new Padding(0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var label = new Label { Text = name, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
        var bar = new TrackBar
        {
            Minimum = min, Maximum = max, SmallChange = step, LargeChange = step, TickFrequency = step,
            Value = Math.Clamp(value, min, max), Anchor = AnchorStyles.Left | AnchorStyles.Right, TickStyle = TickStyle.None,
            AutoSize = false, Height = 28, Margin = new Padding(0),
        };
        var shown = new Label { Text = show(bar.Value), AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Muted, Margin = new Padding(8, 0, 0, 0) };
        bar.ValueChanged += (_, _) =>
        {
            shown.Text = show(bar.Value);
            changed(bar.Value);
        };
        row.Controls.Add(label, 0, 0);
        row.Controls.Add(bar, 1, 0);
        row.Controls.Add(shown, 2, 0);
        return row;
    }

    private Control ScreenPicker(int width)
    {
        var row = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Width = width, Height = 36, Margin = new Padding(0, 2, 0, 0) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0) };
        var screens = Screen.AllScreens;
        var names = new List<string?> { null };
        combo.Items.Add(screens.Length > 1 ? "All screens" : "All screens (there's one)");
        for (var i = 0; i < screens.Length; i++)
        {
            var s = screens[i];
            names.Add(s.DeviceName);
            combo.Items.Add($"Screen {i + 1}{(s.Primary ? " (main)" : "")} · {s.Bounds.Width} × {s.Bounds.Height}");
        }
        var at = names.IndexOf(_settings.Screen);
        if (at < 0)
        {
            names.Add(_settings.Screen);
            combo.Items.Add("A screen that isn't connected");
            at = names.Count - 1;
        }
        combo.SelectedIndex = at;
        combo.SelectedIndexChanged += (_, _) => Change(s => s with { Screen = names[combo.SelectedIndex] });
        row.Controls.Add(new Label { Text = "Lives on", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0) }, 0, 0);
        row.Controls.Add(combo, 1, 0);
        return row;
    }

    private Control QuietHours()
    {
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
        var on = new CheckBox { Text = "Quiet from", AutoSize = true, Checked = _settings.QuietHours, Margin = new Padding(0, 5, 6, 0) };
        ComboBox Hours(int value)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
            for (var h = 0; h < 24; h++) c.Items.Add($"{h:00}:00");
            c.SelectedIndex = value;
            return c;
        }
        var from = Hours(_settings.QuietFrom);
        var to = Hours(_settings.QuietTo);
        void Enable() => from.Enabled = to.Enabled = on.Checked;
        Enable();
        on.CheckedChanged += (_, _) =>
        {
            Enable();
            Change(s => s with { QuietHours = on.Checked });
        };
        from.SelectedIndexChanged += (_, _) => Change(s => s with { QuietFrom = from.SelectedIndex });
        to.SelectedIndexChanged += (_, _) => Change(s => s with { QuietTo = to.SelectedIndex });
        row.Controls.AddRange([on, from, new Label { Text = "to", AutoSize = true, Margin = new Padding(6, 6, 6, 0) }, to]);
        return row;
    }
}
