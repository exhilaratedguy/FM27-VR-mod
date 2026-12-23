using System;
using System.Runtime.InteropServices;

namespace FM27VR.Gfx;

/// <summary>
/// A tiny drawing surface using Windows GDI, for the mod's own panels (help card, keyboard, messages). It keeps the mod
/// independent of the game's fonts and UI system. Pixels are premultiplied RGBA, top-down.
/// </summary>
public sealed unsafe class Canvas2D : IDisposable
{
    public readonly int Width, Height;
    private IntPtr _dc, _bmp, _old;
    private byte* _bits;             // GDI's BGRX surface
    private readonly byte[] _alpha;

    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFO { public int Size, W, H; public short Planes, Bits; public int Compression, SizeImage, X, Y, Used, Important, C0; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, BITMAPINFO* bi, uint usage, byte** bits, IntPtr sec, uint off);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFontW(int h, int w, int esc, int ori, int weight, uint it, uint ul, uint so, uint cs, uint op, uint cp, uint q, uint pf, string face);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr dc, uint c);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr dc, int m);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawTextW(IntPtr dc, string s, int n, ref RECT r, uint f);

    public Canvas2D(int w, int h)
    {
        Width = w; Height = h;
        _dc = CreateCompatibleDC(IntPtr.Zero);
        var bi = new BITMAPINFO { Size = 40, W = w, H = -h, Planes = 1, Bits = 32 };
        byte* bits;
        _bmp = CreateDIBSection(_dc, &bi, 0, &bits, IntPtr.Zero, 0);
        if (_bmp == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");
        _bits = bits;
        _old = SelectObject(_dc, _bmp);
        SetBkMode(_dc, 1);
        _alpha = new byte[w * h];
    }

    public void Clear() { GdiFlush(); new Span<byte>(_bits, Width * Height * 4).Clear(); Array.Clear(_alpha, 0, _alpha.Length); }

    /// <summary>Anti-aliased rounded rectangle. Colours are 0xRRGGBB.</summary>
    public void Box(float x, float y, float w, float h, float radius, uint rgb, float opacity = 1f)
    {
        GdiFlush();
        float r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255;
        int x0 = Math.Max(0, (int)x), y0 = Math.Max(0, (int)y), x1 = Math.Min(Width, (int)(x + w) + 1), y1 = Math.Min(Height, (int)(y + h) + 1);
        float cx = x + w / 2, cy = y + h / 2, hx = w / 2 - radius, hy = h / 2 - radius;
        for (int j = y0; j < y1; j++)
        for (int i = x0; i < x1; i++)
        {
            float dx = Math.Max(Math.Abs(i + .5f - cx) - hx, 0), dy = Math.Max(Math.Abs(j + .5f - cy) - hy, 0);
            float cover = Math.Clamp(radius - MathF.Sqrt(dx * dx + dy * dy) + .5f, 0f, 1f) * opacity;
            if (cover <= 0f) continue;
            byte* p = _bits + (j * Width + i) * 4;
            p[0] = (byte)(p[0] * (1 - cover) + b * cover);
            p[1] = (byte)(p[1] * (1 - cover) + g * cover);
            p[2] = (byte)(p[2] * (1 - cover) + r * cover);
            ref byte a = ref _alpha[j * Width + i];
            a = (byte)Math.Min(255f, a * (1 - cover) + 255f * cover + .5f);
        }
    }

    /// <summary>Text inside a rectangle. align: 0 left, 1 centre, 2 right. Text needs an opaque box below it.</summary>
    public void Text(string s, float x, float y, float w, float h, int size, uint rgb, int align = 0, bool bold = false, bool wrap = false)
    {
        IntPtr font = CreateFontW(-size, 0, 0, 0, bold ? 700 : 400, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
        IntPtr prev = SelectObject(_dc, font);
        SetTextColor(_dc, ((rgb & 255) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 255));
        var r = new RECT { L = (int)x, T = (int)y, R = (int)(x + w), B = (int)(y + h) };
        DrawTextW(_dc, s, s.Length, ref r, (uint)align | (wrap ? 0x10u : 0x24u) | 0x800u);
        SelectObject(_dc, prev);
        DeleteObject(font);
        GdiFlush();
    }

    /// <summary>Bottom-up RGBA bytes, the layout Unity textures use.</summary>
    public byte[] ToUnity()
    {
        GdiFlush();
        var o = new byte[Width * Height * 4];
        for (int j = 0; j < Height; j++)
        for (int i = 0; i < Width; i++)
        {
            byte* p = _bits + (j * Width + i) * 4;
            int k = ((Height - 1 - j) * Width + i) * 4;
            o[k] = p[2]; o[k + 1] = p[1]; o[k + 2] = p[0]; o[k + 3] = _alpha[j * Width + i];
        }
        return o;
    }

    public void Dispose()
    {
        if (_dc == IntPtr.Zero) return;
        SelectObject(_dc, _old);
        DeleteObject(_bmp);
        DeleteDC(_dc);
        _dc = IntPtr.Zero;
    }
}
