using System;
using System.IO;
using System.Linq;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FM27VR.Vr;

/// <summary>Hands the finished eye pictures to OpenXR and shows the headset's view in the game window.</summary>
public sealed class Compositor
{
    private readonly long _format;
    private readonly EyeTarget[] _eyes = new EyeTarget[2];
    private Material _blend;
    private bool _blendTried;

    public Compositor(int w, int h, long format) { _format = format; Resize(w, h); }

    /// <summary>New eye resolution. The caller must have fenced the render thread.</summary>
    public void Resize(int w, int h)
    {
        for (int i = 0; i < 2; i++)
        {
            _eyes[i]?.Destroy();
            _eyes[i] = new EyeTarget(i == 0 ? "SubmitL" : "SubmitR", w, h, 0, _format);
        }
    }

    public void SubmitEyes(ref FrameRecord f, VrRig rig)
    {
        for (int i = 0; i < 2; i++)
        {
            _eyes[i].EnsureValid();
            // Unity's pictures are bottom-up, OpenXR's are top-down.
            Graphics.Blit(rig.Targets[i], _eyes[i].Texture, new Vector2(1f, -1f), new Vector2(0f, 1f));
        }
        f.EyeTex0 = _eyes[0].Native;
        f.EyeTex1 = _eyes[1].Native;
    }

    /// <summary>The left eye, cropped to the window's shape, with the game's interface on top.</summary>
    public void Mirror(RenderTexture eye, RenderTexture ui)
    {
        float windowAspect = Screen.width / (float)Math.Max(1, Screen.height), eyeAspect = eye.width / (float)Math.Max(1, eye.height);
        float sx = 1f, sy = 1f;
        if (windowAspect >= eyeAspect) sy = eyeAspect / windowAspect; else sx = windowAspect / eyeAspect;
        GL.Viewport(new Rect(0, 0, Screen.width, Screen.height));
        Graphics.Blit(eye, (RenderTexture)null, new Vector2(sx, sy), new Vector2((1f - sx) * 0.5f, (1f - sy) * 0.5f));
        if (ui == null) return;
        if (!_blendTried)
        {
            _blendTried = true;
            foreach (string name in new[] { "UI/Default", "Sprites/Default" })
            {
                var sh = Shader.Find(name);
                if (sh == null) continue;
                _blend = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                break;
            }
            Log.Detail(_blend != null ? $"Window interface blended with {_blend.shader.name}" : "No blend shader: the window shows no interface in matches");
        }
        if (_blend == null) return;
        var upright = RenderTexture.GetTemporary(ui.width, ui.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(ui, upright, new Vector2(1f, -1f), new Vector2(0f, 1f));
        Graphics.Blit(upright, (RenderTexture)null, _blend);
        RenderTexture.ReleaseTemporary(upright);
    }

    public RenderTexture SubmitTexture(int eye) => _eyes[eye].Texture;

    public void Destroy()
    {
        foreach (var e in _eyes) e?.Destroy();
        if (_blend != null) Object.Destroy(_blend);
    }
}
