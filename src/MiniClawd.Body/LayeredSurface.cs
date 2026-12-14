using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MiniClawd.Body;

/// <summary>
/// An off-screen premultiplied-ARGB bitmap that a layered window shows with <c>UpdateLayeredWindow</c>
/// (per-pixel alpha: Windows sends clicks only to the visible pixels).
/// </summary>
internal sealed class LayeredSurface : IDisposable
{
    private nint _memDc, _dib, _oldBitmap;
    private Bitmap? _bitmap;
    private Graphics? _g;

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>A pixel-crisp Graphics for a w × h surface (made again only when the size changes).</summary>
    public Graphics Ensure(int w, int h)
    {
        if (_g is not null && w == Width && h == Height) return _g;
        Free();

        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = w, biHeight = -h, // top-down
            biPlanes = 1, biBitCount = 32,
        };
        var screen = Native.GetDC(0);
        _memDc = Native.CreateCompatibleDC(screen);
        Native.ReleaseDC(0, screen);
        _dib = Native.CreateDIBSection(_memDc, ref bmi, 0, out var bits, 0, 0);
        _oldBitmap = Native.SelectObject(_memDc, _dib);

        // Draw straight into the DIB's memory: premultiplied ARGB is exactly what UpdateLayeredWindow wants.
        _bitmap = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, bits);
        _g = Graphics.FromImage(_bitmap);
        _g.InterpolationMode = InterpolationMode.NearestNeighbor;
        _g.PixelOffsetMode = PixelOffsetMode.Half;
        _g.SmoothingMode = SmoothingMode.None;
        _g.CompositingQuality = CompositingQuality.HighSpeed;
        Width = w;
        Height = h;
        return _g;
    }

    /// <summary>Shows the surface in <paramref name="window"/> with its top-left at screen point x, y.</summary>
    public void Present(nint window, int x, int y, byte opacity = 255)
    {
        var dst = new Native.POINT { X = x, Y = y };
        var size = new Native.SIZE { Cx = Width, Cy = Height };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION
        {
            BlendOp = Native.AC_SRC_OVER, SourceConstantAlpha = opacity, AlphaFormat = Native.AC_SRC_ALPHA,
        };
        Native.UpdateLayeredWindow(window, 0, ref dst, ref size, _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
    }

    private void Free()
    {
        _g?.Dispose();
        _bitmap?.Dispose();
        _g = null;
        _bitmap = null;
        if (_memDc != 0)
        {
            Native.SelectObject(_memDc, _oldBitmap);
            Native.DeleteObject(_dib);
            Native.DeleteDC(_memDc);
            _memDc = _dib = 0;
        }
    }

    public void Dispose() => Free();
}
