using System;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FM27VR.Vr;

/// <summary>A small picture of the mod's own (laser, cursor, help card, keyboard) shown as a compositor quad.</summary>
public sealed class Picture
{
    public readonly int Width, Height;
    private readonly XrSwapchain _chain;
    private readonly EyeTarget _submit;
    private Texture2D _tex;
    private int _dirty;

    public Picture(XrSession xr, string name, int w, int h)
    {
        Width = w; Height = h;
        _chain = xr.AddQuadChain(name, w, h);
        _submit = new EyeTarget(name, w, h, 0, xr.ColorFormat, rawBytes: true);
        _tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave, name = "FM27VR_" + name };
    }

    /// <summary>New content: premultiplied RGBA, bottom-up.</summary>
    public void Set(byte[] rgba)
    {
        var px = new Color32[Width * Height];
        for (int i = 0; i < px.Length; i++) px[i] = new Color32(rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]);
        _tex.SetPixels32(px);
        _tex.Apply(false);
        _dirty = 2;     // submit twice, in case the first frame is skipped by the compositor
    }

    public void Draw(Action<Canvas2D> paint)
    {
        using var c = new Canvas2D(Width, Height);
        c.Clear();
        paint(c);
        Set(c.ToUnity());
    }

    public void Submit(ref FrameRecord f, in XrPosef pose, float width, float height, bool headLocked = false)
    {
        if (f.QuadCount >= XrSession.MaxQuads || !f.ShouldRender) return;
        IntPtr tex = IntPtr.Zero;
        if (_dirty > 0 || !_chain.HasImage || _submit.EnsureValid())
        {
            Graphics.Blit(_tex, _submit.Texture, new Vector2(1f, -1f), new Vector2(0f, 1f));
            tex = _submit.Native;
            if (_dirty > 0) _dirty--;
        }
        f.Quads[f.QuadCount++] = new QuadLayer { Chain = _chain, Texture = tex, Blend = true, HeadLocked = headLocked, Pose = pose, Size = new XrExtent2Df { Width = width, Height = height } };
    }

    public void Destroy()
    {
        _submit.Destroy();
        if (_tex != null) Object.Destroy(_tex);
        _tex = null;
    }
}
