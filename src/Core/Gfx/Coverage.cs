using System;
using FM27VR.Vr;
using UnityEngine;

namespace FM27VR.Gfx;

/// <summary>
/// Measures how much of the game window is covered by interface: a tiny copy of the picture is read back from the
/// graphics card without waiting for it. Used to tell "match with a few buttons" from "full-screen menu".
/// </summary>
public sealed unsafe class Coverage
{
    private const int W = 48, H = 27;
    private readonly EyeTarget _small = new("Coverage", W, H, 0, DxgiFormat.R8G8B8A8_UNORM, rawBytes: true);
    private IntPtr _staging;
    private volatile int _covered = -1;   // cells with interface, 0..W*H
    private volatile bool _pending;
    private float _next;
    public volatile bool Armed;           // a copy was requested this frame (read by the render thread)

    /// <summary>0..1, or -1 while unknown.</summary>
    public float Fraction => _covered < 0 ? -1f : _covered / (float)(W * H);

    public void Forget() => _covered = -1;

    /// <summary>Main thread, right after the window picture was captured.</summary>
    public void Sample(RenderTexture picture)
    {
        if (_pending || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.1f;
        Graphics.Blit(picture, _small.Texture);
        Armed = true;
    }

    /// <summary>Render thread.</summary>
    public void RT_Tick(IntPtr device, IntPtr context)
    {
        if (_staging == IntPtr.Zero)
        {
            var d = new D3D11Texture2DDesc { Width = W, Height = H, MipLevels = 1, ArraySize = 1, Format = DxgiFormat.R8G8B8A8_UNORM, SampleCount = 1, Usage = 3, CpuAccessFlags = 0x20000 };
            IntPtr t;
            if (((delegate* unmanaged[Stdcall]<IntPtr, D3D11Texture2DDesc*, void*, IntPtr*, int>)Fn(device, 5))(device, &d, null, &t) < 0) return;
            _staging = t;
        }
        if (_pending)
        {
            Mapped m = default;
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, Mapped*, int>)Fn(context, 14))(context, _staging, 0, 1, 0x100000, &m);
            if (hr < 0) return;          // still being drawn
            int n = 0;
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (((byte*)m.Data)[y * m.RowPitch + x * 4 + 3] > 100) n++;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)Fn(context, 15))(context, _staging, 0);
            _covered = n;
            _pending = false;
        }
        else if (Armed)
        {
            Armed = false;
            D3D11.CopyResource(context, _staging, _small.Native);
            _pending = true;
        }
    }

    private struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }
    private static void* Fn(IntPtr obj, int slot) => (*(void***)obj)[slot];

    public void Destroy()
    {
        _small.Destroy();
        if (_staging != IntPtr.Zero) { D3D11.Release(_staging); _staging = IntPtr.Zero; }
    }
}
