using MiniClawd.Brain;

namespace MiniClawd.App;

/// <summary>
/// A look inside his head: what he's doing and why, his mood, a live diary of events and decisions,
/// and a poke menu that fires any event on demand. Opened from the tray; closing it only hides it.
/// </summary>
internal sealed class DebugWindow : Form
{
    private readonly PetBrain _brain;
    private readonly EventBus _bus;
    private readonly Label _now = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ListView _diary = new()
    {
        View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable,
    };
    private readonly ComboBox _eventType = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly ComboBox _reaction = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _follow = new() { Text = "Follow", Checked = true, AutoSize = true };
    private readonly (TrackBar Bar, Label Value, Action<double> Set, Func<double> Get)[] _mood;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 250 };

    public DebugWindow(PetBrain brain, EventBus bus)
    {
        _brain = brain;
        _bus = bus;
        Text = "Mini Clawd · Debug";
        Icon = null;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 640);
        MinimumSize = new Size(420, 420);
        Font = new Font("Segoe UI", 9f);

        var mood = brain.Mood;
        _mood =
        [
            Slider("Energy", v => mood.Set(energy: v), () => mood.Energy),
            Slider("Happiness", v => mood.Set(happiness: v), () => mood.Happiness),
            Slider("Nervousness", v => mood.Set(nervousness: v), () => mood.Nervousness),
            Slider("Grumpiness", v => mood.Set(grumpiness: v), () => mood.Grumpiness),
        ];

        // ---- Now ----
        var stop = new Button { Text = "Stop", AutoSize = true, Anchor = AnchorStyles.Right };
        stop.Click += (_, _) => _brain.Stop(DateTimeOffset.Now);
        var nowRow = Row(2);
        nowRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nowRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        nowRow.Controls.Add(_now, 0, 0);
        nowRow.Controls.Add(stop, 1, 0);
        var nowBox = Group("Doing", nowRow);

        // ---- Mood ----
        var moodGrid = Row(3);
        moodGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        moodGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        moodGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var names = new[] { "Energy", "Happiness", "Nervousness", "Grumpiness" };
        for (var i = 0; i < _mood.Length; i++)
        {
            moodGrid.Controls.Add(new Label { Text = names[i], AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
            moodGrid.Controls.Add(_mood[i].Bar, 1, i);
            moodGrid.Controls.Add(_mood[i].Value, 2, i);
        }
        var moodBox = Group("Mood (drag to change)", moodGrid);

        // ---- Poke ----
        _eventType.Items.AddRange([.. brain.Catalogue.EventTypes]);
        _eventType.Text = "claude.done";
        _eventType.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Fire();
        };
        var fire = new Button { Text = "Fire", AutoSize = true };
        fire.Click += (_, _) => Fire();
        var pokeRow = Row(2);
        pokeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pokeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pokeRow.Controls.Add(_eventType, 0, 0);
        pokeRow.Controls.Add(fire, 1, 0);
        var pokeBox = Group("Poke: fire a fake event", pokeRow);

        // ---- Do ----
        _reaction.Items.AddRange([.. brain.Catalogue.Reactions.Select(r => r.Name)]);
        _reaction.SelectedItem = "on his laptop";
        var doIt = new Button { Text = "Do it", AutoSize = true };
        doIt.Click += (_, _) =>
        {
            if (_reaction.SelectedItem is string name) _brain.Force(name, DateTimeOffset.Now);
        };
        var doRow = Row(2);
        doRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        doRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        doRow.Controls.Add(_reaction, 0, 0);
        doRow.Controls.Add(doIt, 1, 0);
        var doBox = Group("Do: start any reaction now", doRow);

        // ---- Diary ----
        _diary.Columns.Add("Time", 80);
        _diary.Columns.Add("", 70);
        _diary.Columns.Add("What", 420);
        var clear = new Button { Text = "Clear", AutoSize = true };
        clear.Click += (_, _) => _diary.Items.Clear();
        var diaryButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        diaryButtons.Controls.Add(clear);
        diaryButtons.Controls.Add(_follow);
        var diaryPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
        diaryPanel.Controls.Add(_diary);
        diaryPanel.Controls.Add(diaryButtons);

        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(8, 8, 8, 0) };
        top.Controls.Add(nowBox);
        top.Controls.Add(moodBox);
        top.Controls.Add(pokeBox);
        top.Controls.Add(doBox);

        Controls.Add(diaryPanel);
        Controls.Add(top);

        foreach (var line in brain.Log) Add(line);
        brain.Logged += OnLogged;
        _refresh.Tick += (_, _) => RefreshNow();
        VisibleChanged += (_, _) =>
        {
            _refresh.Enabled = Visible;
            if (Visible) RefreshNow();
        };
        Resize += (_, _) => _diary.Columns[2].Width = Math.Max(120, _diary.ClientSize.Width - 160);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _brain.Logged -= OnLogged;
            _refresh.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Fire()
    {
        var type = _eventType.Text.Trim();
        if (type.Length == 0) return;
        _bus.Publish(PetEvent.Now(type));
        if (!_eventType.Items.Contains(type)) _eventType.Items.Add(type);
    }

    private void OnLogged(BrainLog line)
    {
        if (IsDisposed) return;
        Add(line);
    }

    private void Add(BrainLog line)
    {
        var item = new ListViewItem([line.Time.LocalDateTime.ToString("HH:mm:ss.f"), Label(line.Kind), line.Text])
        {
            ForeColor = line.Kind switch
            {
                LogKind.Event => SystemColors.GrayText,
                LogKind.Start => Color.FromArgb(0xB0, 0x4A, 0x2A),
                LogKind.Bored => Color.FromArgb(0x3A, 0x6E, 0x9E),
                LogKind.Skip => Color.FromArgb(0x99, 0x77, 0x22),
                _ => SystemColors.WindowText,
            },
        };
        _diary.BeginUpdate();
        _diary.Items.Add(item);
        while (_diary.Items.Count > PetBrain.LogSize) _diary.Items.RemoveAt(0);
        _diary.EndUpdate();
        if (_follow.Checked && Visible) item.EnsureVisible();
    }

    private static string Label(LogKind kind) => kind switch
    {
        LogKind.Event => "event",
        LogKind.Start => "▶ react",
        LogKind.Bored => "▶ bored",
        LogKind.Extend => "+ more",
        LogKind.Skip => "✗ skip",
        LogKind.End => "■ end",
        _ => "",
    };

    private void RefreshNow()
    {
        var c = _brain.Current;
        _now.Text = c is null
            ? $"Nothing (taking a breather) · mood says {_brain.Mood.Variant}"
            : $"{c.Reaction.Name}  ·  move {c.Move}{(c.Variant == Variants.Normal ? "" : $" ({c.Variant})")}  ·  " +
              $"{Math.Max(0, (c.Until - DateTimeOffset.Now).TotalSeconds):F1} s left  ·  because {c.Cause}";

        foreach (var (bar, value, _, get) in _mood)
        {
            var v = (int)Math.Round(get() * 100);
            if (!bar.Capture) bar.Value = Math.Clamp(v, 0, 100);
            value.Text = $"{get():F2}";
        }
    }

    private (TrackBar, Label, Action<double>, Func<double>) Slider(string name, Action<double> set, Func<double> get)
    {
        var bar = new TrackBar
        {
            Minimum = 0, Maximum = 100, TickFrequency = 10, Dock = DockStyle.Fill, AutoSize = false, Height = 28,
            AccessibleName = name,
        };
        bar.Scroll += (_, _) => set(bar.Value / 100.0);
        var value = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Width = 40 };
        return (bar, value, set, get);
    }

    private static TableLayoutPanel Row(int columns) => new()
    {
        Dock = DockStyle.Fill, AutoSize = true, ColumnCount = columns,
    };

    private static GroupBox Group(string title, Control content)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 4, 8, 6) };
        box.Controls.Add(content);
        return box;
    }
}
