using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MiniClawd.Body;

/// <summary>
/// Draws him (body, props, tilt, squash) and his particles onto a surface. Used by his own window and by his
/// drawer, which draws him inside his room.
/// </summary>
internal sealed class ClawdPainter(ClawdArt art) : IDisposable
{
    private readonly uint[] _frame = new uint[art.Width * art.Height];
    private readonly Bitmap _sprite = new(art.Width, art.Height, PixelFormat.Format32bppPArgb);
    private readonly ImageAttributes _crisp = Crisp();
    private readonly SolidBrush _brush = new(Color.Transparent);
    private readonly Palette _palette = Art.Palette;

    private static ImageAttributes Crisp()
    {
        var crisp = new ImageAttributes();
        crisp.SetWrapMode(WrapMode.TileFlipXY); // no half-transparent fringe on the sprite's edges
        return crisp;
    }

    /// <summary>
    /// Paints him with his feet at (X − originX, Y − originY) on <paramref name="g"/>: positions are in the same units
    /// as his (screen pixels, or room pixels × scale inside the drawer).
    /// </summary>
    public void Paint(Graphics g, Clawd clawd, double originX, double originY)
    {
        var s = clawd.Scale;
        var look = clawd.Look;
        var (feetX, feetY) = ClawdArt.Feet(look.Legs);

        art.Compose(look, _frame);
        var data = _sprite.LockBits(new Rectangle(0, 0, art.Width, art.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (var y = 0; y < art.Height; y++)
            Marshal.Copy((int[])(object)_frame, y * art.Width, data.Scan0 + y * data.Stride, art.Width);
        _sprite.UnlockBits(data);

        // Feet → squash → tilt around the pivot (the grab point while he's held) → place on the surface.
        var state = g.Save();
        var (px, py) = clawd.Pivot;
        var squash = clawd.Squash;
        g.TranslateTransform((float)(clawd.X - originX + px), (float)(clawd.Y - originY + py));
        if (clawd.Angle != 0) g.RotateTransform((float)clawd.Angle);
        g.TranslateTransform((float)-px, (float)-py);
        g.ScaleTransform((float)(s * (1 - squash * 0.6)), (float)(s * (1 + squash)));
        g.TranslateTransform((float)-feetX, (float)-feetY);
        g.DrawImage(_sprite, new Rectangle(0, 0, art.Width, art.Height), 0, 0, art.Width, art.Height, GraphicsUnit.Pixel, _crisp);
        g.Restore(state);

        var particleState = g.Save();
        foreach (var p in clawd.Particles) DrawParticle(g, p, originX, originY, s);
        g.Restore(particleState);
    }

    private static readonly string[] ZGlyph = ["####", "..#.", ".#..", "####"];
    private static readonly string[] HeartGlyph = [".#.#.", "#####", ".###.", "..#.."];
    private static readonly string[] SweatGlyph = [".#", "##", "##"];
    private static readonly string[] SparkGlyph = ["#", "#", "#", ".", "#"];
    private static readonly string[] StarGlyph = [".#.", "###", ".#."];
    private static readonly string[] NoteGlyph = ["..##", "..#.", ".##.", ".##."];
    private static readonly string[] BubbleGlyph = [".#.", "#.#", ".#."];

    private void DrawParticle(Graphics g, Particle p, double originX, double originY, int s)
    {
        var fade = 1 - p.Age / p.Life;
        var x = (float)Math.Round(p.X - originX);
        var y = (float)Math.Round(p.Y - originY);
        var glyphPixel = Math.Max(1, (s + 1) / 2);
        var late = (int)(255 * Math.Min(1, fade * 3)); // solid, fading out over the last third

        switch (p.Kind)
        {
            case ParticleKind.Dust:
                Fill(g, x, y, s, 200 * fade, _palette['g']);
                break;
            case ParticleKind.Puff:
                Fill(g, x, y, s, 170 * fade, _palette['g']);
                break;
            case ParticleKind.Confetti:
                Fill(g, x, y, s, late, p.Colour);
                break;
            case ParticleKind.Z:
                // The z grows as it floats up.
                Glyph(g, ZGlyph, x, y, Math.Max(1, s / 2) * (p.Age < 0.8 ? 1 : 2), 230 * Math.Min(1, fade * 1.5), _palette['z']);
                break;
            case ParticleKind.Heart:
                Glyph(g, HeartGlyph, x, y, glyphPixel, late, _palette['p']);
                break;
            case ParticleKind.Sweat:
                Glyph(g, SweatGlyph, x, y, glyphPixel, late, _palette['b']);
                break;
            case ParticleKind.Spark:
                Glyph(g, SparkGlyph, x, y, glyphPixel, late, _palette['y']);
                break;
            case ParticleKind.Star:
                Glyph(g, StarGlyph, x, y, glyphPixel, late, _palette['y']);
                break;
            case ParticleKind.Note:
                Glyph(g, NoteGlyph, x, y, glyphPixel, late, _palette['v']);
                break;
            case ParticleKind.Bubble:
                Glyph(g, BubbleGlyph, x, y, glyphPixel, Math.Min(190, late), _palette['b']);
                break;
            case ParticleKind.Thought:
                Fill(g, x, y, s, late, _palette['z']);
                break;
        }
    }

    private void Fill(Graphics g, float x, float y, int size, double alpha, uint argb)
    {
        _brush.Color = Color.FromArgb((int)Math.Clamp(alpha, 0, 255), Color.FromArgb((int)argb));
        g.FillRectangle(_brush, x, y, size, size);
    }

    private void Glyph(Graphics g, string[] glyph, float x, float y, int pixel, double alpha, uint argb)
    {
        _brush.Color = Color.FromArgb((int)Math.Clamp(alpha, 0, 255), Color.FromArgb((int)argb));
        var w = glyph[0].Length * pixel;
        var h = glyph.Length * pixel;
        for (var row = 0; row < glyph.Length; row++)
            for (var col = 0; col < glyph[row].Length; col++)
                if (glyph[row][col] == '#') g.FillRectangle(_brush, x - w / 2f + col * pixel, y - h / 2f + row * pixel, pixel, pixel);
    }

    public void Dispose()
    {
        _sprite.Dispose();
        _crisp.Dispose();
        _brush.Dispose();
    }
}
