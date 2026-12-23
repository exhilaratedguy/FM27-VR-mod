using System;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FM27VR.Vr;

/// <summary>
/// The game's own 2D interface as one floating screen. In menus it is a large solid screen in front of the player. In a
/// match it is a smaller see-through panel, lower down, that can be hidden. The picture is the finished game window, so
/// every menu, pop-up and tooltip of the game is there without special cases.
/// </summary>
public sealed class GameScreen
{
    private readonly XrSession _xr;
    private XrSwapchain _chain;
    private EyeTarget _submit;
    private int _w, _h;

    // Shared with the render thread
    private IntPtr _dest;
    private volatile int _captures, _wrong;

    public GameScreen(XrSession xr) { _xr = xr; }

    public float Aspect => _w > 0 ? _h / (float)_w : 9f / 16f;
    /// <summary>The window picture, top-down.</summary>
    public RenderTexture Picture => _submit?.Texture;
    /// <summary>The window is copied directly; the mirror may then be drawn into the window afterwards.</summary>
    public bool Direct => _wrong == 0;

    /// <summary>(Re)creates textures for the current window size. Main thread, no frame open.</summary>
    public void EnsureSize()
    {
        int w = Mathf.Clamp(Screen.width, 320, 7680), h = Mathf.Clamp(Screen.height, 200, 4320);
        if (w == _w && h == _h && _chain != null) return;
        if (_chain != null)
        {
            if (!RenderThread.WaitForFence()) return;
            _xr.RemoveQuadChain(_chain);
            _submit.Destroy();
        }
        _w = w; _h = h;
        _chain = _xr.AddQuadChain("screen", w, h);
        _submit = new EyeTarget("SubmitScreen", w, h, 0, _xr.ColorFormat);
        _dest = _submit.Native;
        _wrong = 0;
    }

    /// <summary>End of frame: copies the finished game window, byte for byte.</summary>
    public bool Capture()
    {
        if (_submit == null || Screen.width != _w || Screen.height != _h) return false;
        if (_submit.EnsureValid()) _dest = _submit.Native;
        if (Direct)
        {
            Graphics.SetRenderTarget((RenderTexture)null);
            RenderThread.Issue(RenderThread.Op.CaptureWindow);
        }
        else ScreenCapture.CaptureScreenshotIntoRenderTexture(_submit.Texture);
        return true;
    }

    /// <summary>Render thread: the window's back buffer is bound for drawing right now.</summary>
    public void RT_Capture(IntPtr context)
    {
        IntPtr tex = D3D11.CurrentTarget(context), dest = _dest;
        if (tex == IntPtr.Zero || dest == IntPtr.Zero) { _wrong = 1; return; }
        try
        {
            var a = D3D11.GetDesc(tex);
            var b = D3D11.GetDesc(dest);
            if (_captures++ == 0) Log.Info($"Game window picture: {a}");
            if (a.Width != b.Width || a.Height != b.Height || a.SampleCount != 1 || !DxgiFormat.CopyCompatible(a.Format, b.Format))
            {
                if (_captures > 30) { _wrong = 1; Log.Limited("window", 3, $"The window picture ({a}) cannot be copied directly to {b}; using Unity's capture, without the headset view in the window"); }
                return;
            }
            D3D11.CopyResource(context, dest, tex);
        }
        finally { D3D11.Release(tex); }
    }

    public void Submit(ref FrameRecord f, in XrPosef pose, float width, bool blend)
    {
        if (_chain == null || f.QuadCount >= XrSession.MaxQuads) return;
        f.Quads[f.QuadCount++] = new QuadLayer
        {
            Chain = _chain, Texture = _submit.Native, Blend = blend, Pose = pose,
            Size = new XrExtent2Df { Width = width, Height = width * Aspect },
        };
    }

    public void Destroy()
    {
        _dest = IntPtr.Zero;
        _submit?.Destroy();
        _submit = null; _chain = null;
    }
}
