using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MiniClawd.Body;

/// <summary>
/// His drawer, at the right edge of the right-most screen, just above the taskbar. Hidden until the mouse touches
/// the edge there; then its front peeks out. Click or pull the handle to slide it open and see his room; click it,
/// push it back or click anywhere else to close it. The brush on the front opens the decorating tray above it.
/// Everything is drawn from 1× pixel art, scaled up crisp. Driven by his window's frame clock (<see cref="Step"/>,
/// <see cref="Render"/>), all on the UI thread.
/// </summary>
public sealed class DrawerWindow : Form
{
    public const int FrontWidth = 8, Board = 3, BackWidth = 3;
    public const int RoomWidth = HomeCatalogue.RoomWidth, RoomHeight = HomeCatalogue.RoomHeight;
    public const int BoxHeight = RoomHeight + 2 * Board, OpenWidth = FrontWidth + RoomWidth + BackWidth, PeekWidth = FrontWidth;

    // The decorating tray: a 3 × 5 grid of furniture, then a row of wallpapers and floors.
    private const int SlotWidth = 35, SlotHeight = 19, SlotColumns = 3, SlotRows = 5, Swatch = 8;
    private const int SwatchTop = 2 + SlotRows * SlotHeight, TrayHeight = SwatchTop + Swatch + 3;

    private readonly HomeArt _art = HomeArt.Load();
    private readonly LayeredSurface _surface = new();
    private readonly ImageAttributes _crisp = new();
    private readonly Dictionary<string, Bitmap> _itemBitmaps = [];
    private readonly ClawdPainter _painter;
    private uint[] _pixels = [];
    private Bitmap? _bitmap;
    private bool _dirty = true, _night;
    private string _lastKey = "";

    private double _open, _lastHover = double.MinValue, _pinnedUntil = double.MinValue, _rattleUntil = double.MinValue;
    private bool _pinnedOpen, _decorating, _openedForDrop;

    // Mouse gestures on the drawer.
    private bool _pullingHandle, _carrying, _mouseWasDown;
    private int _handleDownX;
    private double _handleStartOpen;
    private Point _downAt;
    private (int Index, string Id, int OffsetX, int OffsetY)? _dragging; // index -1: new from the tray
    private Point _dragAt;

    public DrawerWindow(ClawdArt clawdArt)
    {
        _painter = new ClawdPainter(clawdArt);
        _crisp.SetWrapMode(WrapMode.TileFlipXY);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1, 1);
        Text = "Mini Clawd's drawer";
        Home = HomeLayout.Load(_art.Size);
    }

    /// <summary>What's in his drawer. Saved whenever it changes.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public HomeLayout Home { get; }

    /// <summary>Sprite pixels are drawn this many screen pixels wide (follows his size and the screen's scaling).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Scale
    {
        get => _scale;
        set
        {
            if (_scale == value) return;
            _scale = value;
            _nextAnchor = double.MinValue;
            _lastKey = "";
        }
    }

    private int _scale = 3;

    /// <summary>He's being carried out of the drawer: the cursor moved, or was let go (with the screen point).</summary>
    public event Action<Point>? CarryMoved, CarryReleased;

    /// <summary>Pressed on him in his room: take him out, starting at this screen point.</summary>
    public event Action<Point>? TakeOutRequested;

    /// <summary>Double-click on the handle: let him out.</summary>
    public event Action? ComeOutRequested;

    /// <summary>The furniture changed (he may have new things to stand on).</summary>
    public event Action? Decorated;

    private int TrayRows => _decorating ? TrayHeight : 0;
    private int TotalHeight => TrayRows + BoxHeight;

    /// <summary>The screen it lives on: the right-most one (lowest if two end at the same place).</summary>
    private static Screen HomeScreen() =>
        Screen.AllScreens.OrderByDescending(s => s.Bounds.Right).ThenByDescending(s => s.Bounds.Bottom).First();

    private Point _anchor;
    private double _nextAnchor = double.MinValue;

    /// <summary>Bottom-right corner of the drawer on screen (looked up every couple of seconds).</summary>
    private Point Anchor()
    {
        var now = Environment.TickCount64 / 1000.0;
        if (now < _nextAnchor) return _anchor;
        _nextAnchor = now + 2;
        var s = HomeScreen();
        _anchor = new Point(s.Bounds.Right, s.WorkingArea.Bottom - 2 * Scale);
        return _anchor;
    }

    /// <summary>Where the room's top-left is on screen right now.</summary>
    public Point RoomOrigin
    {
        get
        {
            var a = Anchor();
            var left = a.X - (int)Math.Round(_open) * Scale;
            return new Point(left + FrontWidth * Scale, a.Y - (BoxHeight - Board) * Scale);
        }
    }

    /// <summary>The room for him to live in, in room pixels × scale.</summary>
    public Rectangle RoomBounds => new(0, 0, RoomWidth * Scale, RoomHeight * Scale);

    /// <summary>Things to stand on in the room, in room pixels × scale: the floor, then furniture tops.</summary>
    public IReadOnlyList<Platform> RoomPlatforms()
    {
        var u = Scale;
        var list = new List<Platform> { new(0, RoomWidth * u, HomeCatalogue.FloorLine * u, 0) };
        var id = -1;
        foreach (var (l, r, y) in Home.Surfaces(_art.Size)) list.Add(new Platform(l * u, r * u, y * u, id--));
        return list;
    }

    /// <summary>Where he'd go in the room for a move (room pixels × scale), if some furniture is for it.</summary>
    public (double X, double Y)? SpotFor(string move) =>
        Home.SpotFor(move, _art.Size) is { } spot ? (spot.X * Scale, spot.Y * Scale) : null;

    /// <summary>A screen point in room pixels × scale.</summary>
    public Point ToRoom(Point screen)
    {
        var o = RoomOrigin;
        return new Point(screen.X - o.X, screen.Y - o.Y);
    }

    /// <summary>Open enough to see into.</summary>
    public bool ShowingRoom => _open > PeekWidth + 1;

    /// <summary>Sliding or being dragged: wants smooth frames.</summary>
    public bool Busy => Math.Abs(_open - Target) > 0.05 || _pullingHandle || _dragging is not null || _carrying;

    /// <summary>Whether a screen point is over the drawer (for dropping him in).</summary>
    public bool Accepts(Point screen) => Visible && _open >= PeekWidth - 0.5 && ScreenRect().Contains(screen);

    private Rectangle ScreenRect()
    {
        var a = Anchor();
        var w = (int)Math.Round(_open) * Scale;
        return new Rectangle(a.X - w, a.Y - TotalHeight * Scale, w, TotalHeight * Scale);
    }

    /// <summary>He's just been put in: stay open a moment to see him land, then slide shut.</summary>
    public void ShowLanding(double now) => _pinnedUntil = now + 1.8;

    /// <summary>Something needs you while he's inside: the closed drawer rattles.</summary>
    public void Rattle(double now) => _rattleUntil = now + 2.5;

    private double Target { get; set; }

    /// <summary>Decides how far out it should be, and slides toward it.</summary>
    public void Step(double now, double dt, Point cursor, bool carryingHimNear)
    {
        var a = Anchor();
        var band = new Rectangle(a.X - 4, a.Y - TotalHeight * Scale - 12, 4, TotalHeight * Scale + 24);
        var over = Visible && ScreenRect().Contains(cursor);
        if (over || band.Contains(cursor)) _lastHover = now;

        // Click anywhere else: it closes.
        var down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        if (down && !_mouseWasDown && !over && _pinnedOpen && _dragging is null && !_carrying && !carryingHimNear)
        {
            _pinnedOpen = false;
            SetDecorating(false);
        }
        _mouseWasDown = down;

        if (carryingHimNear) _openedForDrop = true;
        else if (_openedForDrop && !over) _openedForDrop = false;

        if (_pullingHandle) Target = _open;
        else if (_pinnedOpen || _openedForDrop || now < _pinnedUntil || _dragging is not null || _carrying) Target = OpenWidth;
        else if (now < _rattleUntil || now - _lastHover < 1.2) Target = PeekWidth;
        else Target = 0;

        if (!_pullingHandle)
        {
            var gap = Target - _open;
            var step = Math.Sign(gap) * Math.Max(Math.Abs(gap) * Math.Min(1, dt * 14), Math.Min(Math.Abs(gap), 40 * dt));
            _open += step;
        }

        var night = DateTime.Now.Hour is >= 20 or < 7;
        if (night != _night)
        {
            _night = night;
            _dirty = true;
        }
    }

    /// <summary>Within the near-edge zone where carrying him opens the drawer.</summary>
    public bool NearEdge(Point cursor)
    {
        var a = Anchor();
        return cursor.X >= a.X - 70 * Math.Max(1, Scale / 3) && cursor.Y >= a.Y - TotalHeight * Scale - 60 && cursor.Y <= a.Y + 30;
    }

    /// <summary>Draws the drawer (and him, if he's inside) when anything changed.</summary>
    public void Render(Clawd? inside, double now)
    {
        var visible = (int)Math.Round(_open);
        if (visible <= 0)
        {
            if (Visible) Hide();
            _lastKey = "";
            return;
        }
        if (_dirty) Compose();

        var s = Scale;
        var rattle = now < _rattleUntil && !ShowingRoom ? (int)(now * 30) % 3 - 1 : 0;
        var key = $"{visible}|{s}|{rattle}|{_dragging}|{_dragAt}|{_decorating}|{(inside is null ? "" : $"{inside.Look}|{inside.X:F0}|{inside.Y:F0}|{inside.Angle:F1}|{inside.Squash:F2}|{inside.Particles.Count}")}";
        if (key == _lastKey && inside?.Particles.Count is null or 0) return;
        _lastKey = key;

        var h = TotalHeight;
        var g = _surface.Ensure(visible * s, h * s);
        g.ResetTransform();
        g.Clear(Color.Transparent);
        g.TranslateTransform(rattle * s, 0);
        g.DrawImage(_bitmap!, new Rectangle(0, 0, visible * s, h * s), 0, 0, visible, h, GraphicsUnit.Pixel, _crisp);

        if (inside is not null && visible > FrontWidth)
        {
            var room = new Rectangle(FrontWidth * s, (TrayRows + Board) * s, Math.Min(RoomWidth, visible - FrontWidth) * s, RoomHeight * s);
            g.SetClip(room);
            _painter.Paint(g, inside, -room.Left, -room.Top);
            g.ResetClip();
        }

        if (_dragging is { } d && _art.Names.Contains(d.Id))
        {
            var p = PointToClient(_dragAt);
            var flip = d.Index >= 0 && Home.Items[d.Index].Flip;
            DrawItem(g, d.Id, p.X - d.OffsetX * s, p.Y - d.OffsetY * s, s, flip, 200);
        }

        if (!Visible) Show();
        var a = Anchor();
        _surface.Present(Handle, a.X - visible * s, a.Y - h * s);
    }

    private void DrawItem(Graphics g, string id, int x, int y, int s, bool flip, int alpha)
    {
        if (!_itemBitmaps.TryGetValue(id, out var bmp))
        {
            var art = _art[id];
            bmp = Art.ToBitmap(art.Pixels, art.Width, art.Height, 1);
            _itemBitmaps[id] = bmp;
        }
        using var fade = new ImageAttributes();
        fade.SetWrapMode(WrapMode.TileFlipXY);
        fade.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
        var state = g.Save();
        g.TranslateTransform(x + (flip ? bmp.Width * s : 0), y);
        g.ScaleTransform(flip ? -s : s, s);
        g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, fade);
        g.Restore(state);
    }

    // ---- The 1× picture: tray, box, front, room --------------------------------------------------

    private void Compose()
    {
        _dirty = false;
        var w = OpenWidth;
        var h = TotalHeight;
        if (_pixels.Length != w * h)
        {
            _pixels = new uint[w * h];
            _bitmap?.Dispose();
            _bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        }
        Array.Clear(_pixels);
        var pal = Art.Palette;
        uint wood = pal['T'], dark = pal['t'], light = pal['u'];
        void Set(int x, int y, uint c)
        {
            if (x >= 0 && x < w && y >= 0 && y < h) _pixels[y * w + x] = c;
        }

        var top = TrayRows;
        // The box: top and bottom boards, the back.
        for (var x = FrontWidth; x < w; x++)
        {
            Set(x, top, dark);
            Set(x, top + 1, wood);
            Set(x, top + 2, light);
            Set(x, top + BoxHeight - 3, light);
            Set(x, top + BoxHeight - 2, wood);
            Set(x, top + BoxHeight - 1, dark);
        }
        for (var y = top; y < top + BoxHeight; y++)
            for (var x = w - BackWidth; x < w; x++)
                Set(x, y, x == w - 1 ? dark : wood);

        // The room inside, with a soft shadow under the top board.
        var room = new uint[RoomWidth * RoomHeight];
        _art.PaintRoom(Home, room, _night);
        for (var y = 0; y < RoomHeight; y++)
            for (var x = 0; x < RoomWidth; x++)
                Set(FrontWidth + x, top + Board + y, y < 2 ? HomeArt.Darken(room[y * RoomWidth + x], y == 0 ? 0.7 : 0.85) : room[y * RoomWidth + x]);

        // The front, with its handle and the brush for decorating.
        for (var y = top; y < top + BoxHeight; y++)
            for (var x = 0; x < FrontWidth; x++)
                Set(x, y, x == 0 || x == FrontWidth - 1 || y == top || y == top + BoxHeight - 1 ? dark : x == 1 ? light : wood);
        var mid = top + BoxHeight / 2 - 6;
        for (var y = mid - 4; y <= mid + 4; y++)
        {
            Set(3, y, pal['G']);
            Set(4, y, y == mid - 4 || y == mid + 4 ? pal['G'] : pal['K']);
        }
        Set(2, mid - 4, pal['K']);
        Set(2, mid + 4, pal['K']);
        var brush = top + BoxHeight - 14;
        for (var y = brush; y < brush + 10; y++)
            for (var x = 1; x < FrontWidth - 1; x++)
                Set(x, y, _decorating ? pal['i'] : light);
        string[] icon = ["..pp..", ".pppp.", ".pppp.", "..GG..", "..TT..", "..TT..", "..TT..", "..tt.."];
        for (var y = 0; y < icon.Length; y++)
            for (var x = 0; x < icon[y].Length; x++)
                if (icon[y][x] != '.') Set(1 + x, brush + 1 + y, pal[icon[y][x]]);

        if (_decorating) ComposeTray(Set, pal);

        var data = _bitmap!.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (var y = 0; y < h; y++) Marshal.Copy((int[])(object)_pixels, y * w, data.Scan0 + y * data.Stride, w);
        _bitmap.UnlockBits(data);
        _lastKey = "";
    }

    private void ComposeTray(Action<int, int, uint> set, Palette pal)
    {
        for (var y = 0; y < TrayHeight; y++)
            for (var x = 0; x < OpenWidth; x++)
                set(x, y, x == 0 || x == OpenWidth - 1 || y == 0 || y == TrayHeight - 1 ? pal['t'] : pal['R']);

        for (var i = 0; i < HomeCatalogue.Furniture.Count; i++)
        {
            var slot = Slot(i);
            for (var y = slot.Top; y < slot.Bottom; y++)
                for (var x = slot.Left; x < slot.Right; x++)
                    set(x, y, x == slot.Left || x == slot.Right - 1 || y == slot.Top || y == slot.Bottom - 1 ? pal['u'] : 0xFFF8F0E0);
            var id = HomeCatalogue.Furniture[i].Id;
            var art = _art[id];
            var ix = slot.Left + (slot.Width - art.Width) / 2;
            var iy = slot.Bottom - 1 - art.Height;
            for (var y = 0; y < art.Height; y++)
                for (var x = 0; x < art.Width; x++)
                    if (art[x, y] != 0 && slot.Contains(ix + x, iy + y)) set(ix + x, iy + y, art[x, y]);
        }

        for (var i = 0; i < HomeCatalogue.Wallpapers.Count; i++)
            DrawSwatch(set, pal, WallpaperSwatch(i), HomeCatalogue.Wallpapers[i].Id == Home.Wallpaper,
                (x, y) => HomeArt.WallpaperAt(HomeCatalogue.Wallpapers[i], x, y + 3));
        for (var i = 0; i < HomeCatalogue.Floors.Count; i++)
            DrawSwatch(set, pal, FloorSwatch(i), HomeCatalogue.Floors[i].Id == Home.Floor,
                (x, y) => HomeArt.FloorAt(HomeCatalogue.Floors[i], x, y));
    }

    private static void DrawSwatch(Action<int, int, uint> set, Palette pal, Rectangle r, bool chosen, Func<int, int, uint> colour)
    {
        for (var y = 0; y < r.Height; y++)
            for (var x = 0; x < r.Width; x++)
                set(r.Left + x, r.Top + y, colour(x, y));
        if (!chosen) return;
        for (var x = r.Left - 1; x <= r.Right; x++)
        {
            set(x, r.Top - 1, pal['y']);
            set(x, r.Bottom, pal['y']);
        }
        for (var y = r.Top - 1; y <= r.Bottom; y++)
        {
            set(r.Left - 1, y, pal['y']);
            set(r.Right, y, pal['y']);
        }
    }

    private static Rectangle Slot(int i) =>
        new(2 + i % SlotColumns * SlotWidth, 2 + i / SlotColumns * SlotHeight, SlotWidth - 1, SlotHeight - 1);

    private static Rectangle WallpaperSwatch(int i) => new(3 + i * (Swatch + 2), SwatchTop, Swatch, Swatch);

    private static Rectangle FloorSwatch(int i) => new(OpenWidth - 3 - (HomeCatalogue.Floors.Count - i) * (Swatch + 2) + 2, SwatchTop, Swatch, Swatch);

    private void SetDecorating(bool on)
    {
        if (_decorating == on) return;
        _decorating = on;
        _dirty = true;
    }

    // ---- Mouse ----------------------------------------------------------------------------------

    /// <summary>A client point in drawer pixels (the tray, if open, is at the top).</summary>
    private (int X, int Y) Pixel(Point client) => (client.X / Scale, client.Y / Scale);

    /// <summary>The room pixel under a client point, if it's in the room.</summary>
    private (int X, int Y)? RoomPixel(Point client)
    {
        var (x, y) = Pixel(client);
        x -= FrontWidth;
        y -= TrayRows + Board;
        return x is >= 0 and < RoomWidth && y is >= 0 and < RoomHeight ? (x, y) : null;
    }

    /// <summary>The placed item under a room pixel (front-most first), or -1.</summary>
    private int ItemAt(int x, int y)
    {
        foreach (var layer in new[] { ItemLayer.Floor, ItemLayer.Rug, ItemLayer.Wall })
            for (var i = Home.Items.Count - 1; i >= 0; i--)
            {
                var p = Home.Items[i];
                if (HomeCatalogue.Item(p.Id)?.Layer != layer) continue;
                var art = _art[p.Id];
                int ax = x - p.X, ay = y - p.Y;
                if (ax < 0 || ay < 0 || ax >= art.Width || ay >= art.Height) continue;
                if (art[p.Flip ? art.Width - 1 - ax : ax, ay] != 0) return i;
            }
        return -1;
    }

    /// <summary>Set by his window: where he is in the room (room pixels × scale), to grab him there.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<(double X, double Y)?>? Inside { get; set; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        _downAt = e.Location;
        var (px, py) = Pixel(e.Location);
        if (e.Button != MouseButtons.Left) return;

        if (py >= TrayRows && px < FrontWidth)
        {
            _pullingHandle = true;
            _handleDownX = Cursor.Position.X;
            _handleStartOpen = _open;
            return;
        }

        if (RoomPixel(e.Location) is { } r)
        {
            if (Inside?.Invoke() is { } him && Math.Abs(r.X - him.X / Scale) <= 9 && r.Y <= him.Y / Scale + 1 && r.Y >= him.Y / Scale - 16)
            {
                _carrying = true;
                TakeOutRequested?.Invoke(Cursor.Position);
                return;
            }
            if (_decorating && ItemAt(r.X, r.Y) is var i and >= 0)
            {
                var p = Home.Items[i];
                _dragging = (i, p.Id, r.X - p.X, r.Y - p.Y);
                _dragAt = Cursor.Position;
            }
            return;
        }

        if (_decorating && py < TrayHeight)
        {
            for (var i = 0; i < HomeCatalogue.Furniture.Count; i++)
                if (Slot(i).Contains(px, py))
                {
                    var art = _art[HomeCatalogue.Furniture[i].Id];
                    _dragging = (-1, HomeCatalogue.Furniture[i].Id, art.Width / 2, art.Height / 2);
                    _dragAt = Cursor.Position;
                    return;
                }
            for (var i = 0; i < HomeCatalogue.Wallpapers.Count; i++)
                if (WallpaperSwatch(i).Contains(px, py)) Change(() => Home.Wallpaper = HomeCatalogue.Wallpapers[i].Id);
            for (var i = 0; i < HomeCatalogue.Floors.Count; i++)
                if (FloorSwatch(i).Contains(px, py)) Change(() => Home.Floor = HomeCatalogue.Floors[i].Id);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_carrying)
        {
            CarryMoved?.Invoke(Cursor.Position);
            return;
        }
        if (_pullingHandle)
        {
            _open = Math.Clamp(_handleStartOpen + (_handleDownX - Cursor.Position.X) / (double)Scale, PeekWidth, OpenWidth);
            return;
        }
        if (_dragging is not null) _dragAt = Cursor.Position;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        var click = Math.Abs(e.X - _downAt.X) + Math.Abs(e.Y - _downAt.Y) < 4;
        if (_carrying)
        {
            _carrying = false;
            CarryReleased?.Invoke(Cursor.Position);
            return;
        }

        if (_pullingHandle)
        {
            _pullingHandle = false;
            var (px, py) = Pixel(e.Location);
            var onBrush = py >= TrayRows + BoxHeight - 14 && py < TrayRows + BoxHeight - 4;
            if (click && onBrush)
            {
                SetDecorating(!_decorating);
                _pinnedOpen = true;
            }
            else if (click) _pinnedOpen = !ShowingRoom || !_pinnedOpen;
            else _pinnedOpen = _open > (PeekWidth + OpenWidth) / 2.0;
            if (!_pinnedOpen) SetDecorating(false);
            return;
        }

        if (e.Button == MouseButtons.Right && _decorating && RoomPixel(e.Location) is { } rr && ItemAt(rr.X, rr.Y) is var flip and >= 0)
        {
            Change(() => Home.Flip(flip));
            return;
        }

        if (_dragging is { } d)
        {
            _dragging = null;
            var client = PointToClient(Cursor.Position);
            var (px, py) = Pixel(client);
            int x = px - FrontWidth - d.OffsetX, y = py - TrayRows - Board - d.OffsetY;
            var inRoom = RoomPixel(client) is not null;
            if (d.Index >= 0)
            {
                if (inRoom) Change(() => Home.Move(d.Index, x, y, _art.Size));
                else Change(() => Home.Remove(d.Index)); // dragged out of the room: gone
            }
            else if (inRoom)
            {
                Change(() => Home.Place(d.Id, x, y, _art.Size));
            }
            _lastKey = "";
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var (px, py) = Pixel(e.Location);
        if (e.Button == MouseButtons.Left && py >= TrayRows && px < FrontWidth && py < TrayRows + BoxHeight - 14)
            ComeOutRequested?.Invoke();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture) return;
        if (_carrying)
        {
            _carrying = false;
            CarryReleased?.Invoke(Cursor.Position);
        }
        _pullingHandle = false;
    }

    private void Change(Action change)
    {
        change();
        _dirty = true;
        Home.Save();
        Decorated?.Invoke();
    }

    /// <summary>Remembers whether he's inside, for next time.</summary>
    public void SetInside(bool inside)
    {
        if (Home.Inside == inside) return;
        Home.Inside = inside;
        Home.Save();
    }

    // ---- Window plumbing ------------------------------------------------------------------------

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE)
        {
            m.Result = Native.MA_NOACTIVATE;
            return;
        }
        if (m.Msg == Native.WM_DPICHANGED) return;
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _painter.Dispose();
            _crisp.Dispose();
            _bitmap?.Dispose();
            foreach (var b in _itemBitmaps.Values) b.Dispose();
        }
        _surface.Dispose();
        base.Dispose(disposing);
    }
}
