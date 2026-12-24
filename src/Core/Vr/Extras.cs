using System;
using System.Collections.Generic;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;

namespace FM27VR.Vr;

/// <summary>On-screen keyboard for save names, searches and other text fields.</summary>
public sealed class Keyboard
{
    public const float W = 1.15f, H = W * 420f / 1200f;
    private readonly Picture _pic;
    private readonly List<(Rect r, string label, Action act)> _keys = new();
    private bool _shift;
    public bool Visible;

    public Keyboard(XrSession xr) { _pic = new Picture(xr, "keyboard", 1200, 420); Layout(); }

    private void Layout()
    {
        _keys.Clear();
        string[] rows = { "1234567890-", "qwertyuiop'", "asdfghjkl;&", "zxcvbnm,./" };
        const float k = 88f, gap = 8f, top = 12f;
        for (int r = 0; r < rows.Length; r++)
        {
            float x = 14f + (r == 2 ? 24f : r == 3 ? 48f : 0f);
            foreach (char c in rows[r])
            {
                char ch = _shift ? char.ToUpperInvariant(c) : c;
                _keys.Add((new Rect(x, top + r * 80f, k, 72f), ch.ToString(), () => { Win32.TypeChar(ch); if (_shift) { _shift = false; Layout(); } }));
                x += k + gap;
            }
        }
        float w = 1200f - 14f;
        _keys.Add((new Rect(1080f, top, w - 1080f, 72f), "Del", () => Tap(0x08)));
        _keys.Add((new Rect(1080f, top + 80f, w - 1080f, 72f), "Esc", () => Tap(0x1B)));
        _keys.Add((new Rect(1104f, top + 160f, w - 1104f, 72f), "Tab", () => Tap(0x09)));
        _keys.Add((new Rect(1030f, top + 240f, w - 1030f, 72f), "Enter", () => Tap(0x0D)));
        _keys.Add((new Rect(14f, top + 320f, 180f, 72f), _shift ? "SHIFT" : "Shift", () => { _shift = !_shift; Layout(); }));
        _keys.Add((new Rect(202f, top + 320f, 640f, 72f), "Space", () => Win32.TypeChar(' ')));
        _keys.Add((new Rect(850f, top + 320f, 100f, 72f), "<", () => Tap(0x25)));
        _keys.Add((new Rect(958f, top + 320f, 100f, 72f), ">", () => Tap(0x27)));
        _keys.Add((new Rect(1066f, top + 320f, w - 1066f, 72f), "Close", () => Visible = false));
        _pic.Draw(c =>
        {
            c.Box(0, 0, 1200, 420, 20, 0x10141C, 0.96f);
            foreach (var (r, label, _) in _keys)
            {
                c.Box(r.x, r.y, r.width, r.height, 10, label == "SHIFT" ? 0x7C2BE8u : 0x2A3140u);
                c.Text(label, r.x, r.y, r.width, r.height, label.Length > 1 ? 26 : 34, 0xFFFFFF, 1);
            }
        });
    }

    private static void Tap(ushort vk) { Win32.Key(vk, true); Win32.Key(vk, false); }

    public void Click(Vector2 uv)
    {
        var p = new Vector2(uv.x * 1200f, uv.y * 420f);
        foreach (var (r, _, act) in _keys)
        {
            if (!r.Contains(p)) continue;
            Win32.FocusGame();
            act();
            return;
        }
    }

    public void Submit(ref FrameRecord f, in XrPosef pose) => _pic.Submit(ref f, pose, W, H);
    public void Destroy() => _pic.Destroy();
}

/// <summary>The controls card and short messages.</summary>
public sealed class Cards
{
    public const float HelpW = 0.95f, HelpH = HelpW * 932f / 900f, ToastW = 0.9f, ToastH = ToastW * 100f / 900f;
    private readonly Picture _help, _toast, _beam, _dot, _floor;
    private float _toastUntil;

    public Cards(XrSession xr)
    {
        _help = new Picture(xr, "help", 900, 932);
        _toast = new Picture(xr, "toast", 900, 100);
        _beam = new Picture(xr, "beam", 256, 8);
        _dot = new Picture(xr, "dot", 64, 64);
        _floor = new Picture(xr, "floor", 1024, 1024);
        _help.Draw(PaintHelp);
        _beam.Set(Pixels(256, 8, (x, y) =>
        {
            float a = Mathf.Lerp(0.75f, 0.15f, x) * Mathf.Clamp01(1.6f - Mathf.Abs(y * 2f - 1f) * 1.6f);
            return new Color(0.75f, 0.55f, 1f, a);
        }));
        _dot.Set(Pixels(64, 64, (x, y) =>
        {
            float r = new Vector2(x - 0.5f, y - 0.5f).magnitude * 2f;
            float edge = Mathf.Clamp01((0.97f - r) * 12f), ring = Mathf.Clamp01((0.84f - r) * 12f), core = Mathf.Clamp01((0.52f - r) * 12f);
            var c = Color.Lerp(new Color(0.05f, 0.02f, 0.1f, edge * 0.8f), Color.white, ring);
            return Color.Lerp(c, new Color(0.78f, 0.12f, 0.95f, 1f), core);
        }));
        // A dim mown pitch under the player's feet, so menus do not float in a void.
        _floor.Set(Pixels(1024, 1024, (x, y) =>
        {
            float dx = x - 0.5f, dy = y - 0.5f, r = Mathf.Sqrt(dx * dx + dy * dy) * 2f;
            float fade = Mathf.SmoothStep(1f, 0f, Mathf.Clamp01((r - 0.25f) / 0.75f));
            bool stripe = Mathf.FloorToInt((y + 0.0625f) * 8f) % 2 == 0;
            Color g = stripe ? new Color(0.05f, 0.20f, 0.08f) : new Color(0.04f, 0.155f, 0.065f);
            float line = Mathf.Min(Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - 0.30f), Mathf.Abs(dy));
            g = Color.Lerp(g, new Color(0.55f, 0.6f, 0.56f), Mathf.Clamp01(1.6f - line * 620f) * 0.8f);
            g.a = fade;
            return g;
        }));
    }

    private static byte[] Pixels(int w, int h, Func<float, float, Color> f)
    {
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            Color c = f((x + 0.5f) / w, (y + 0.5f) / h);
            int i = (y * w + x) * 4;
            o[i] = (byte)(Mathf.Clamp01(c.r * c.a) * 255f); o[i + 1] = (byte)(Mathf.Clamp01(c.g * c.a) * 255f); o[i + 2] = (byte)(Mathf.Clamp01(c.b * c.a) * 255f); o[i + 3] = (byte)(Mathf.Clamp01(c.a) * 255f);
        }
        return o;
    }

    private static void PaintHelp(Canvas2D c)
    {
        c.Box(0, 0, 900, 932, 28, 0x10141C, 0.95f);
        c.Box(0, 0, 900, 92, 28, 0x7C2BE8);
        c.Text("FM27 VR controls", 36, 0, 700, 92, 42, 0xFFFFFF, 0, true);
        c.Text("click to close", 600, 0, 264, 92, 24, 0xE8DAFF, 2);
        (string, string)[] rows =
        {
            ("Trigger", "click what the pointer touches"),
            ("A / X", "right click"),
            ("Stick up / down", "scroll the list you point at"),
            ("Hold grip", "move the screen; stick resizes it"),
            ("B / Y", "in a match: show or hide the panel"),
            ("Hold B / Y", "recentre: face forward first"),
            ("A / X elsewhere", "in a match: show or hide the monitor"),
            ("Right stick", "in a match: turn"),
            ("Left stick", "in a match: walk in your area"),
            ("Click right stick", "keyboard for names and searches"),
            ("Click left stick", "this card"),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 112 + i * 72;
            if (i % 2 == 0) c.Box(20, y, 860, 68, 10, 0x1B2130);
            c.Text(rows[i].Item1, 40, y, 290, 68, 28, 0xD9B8FF, 0, true);
            c.Text(rows[i].Item2, 330, y, 550, 68, 28, 0xFFFFFF);
        }
    }

    public void Say(string text, float seconds = 3f)
    {
        _toast.Draw(c => { c.Box(0, 0, 900, 100, 30, 0x10141C, 0.93f); c.Text(text, 20, 0, 860, 100, 36, 0xFFFFFF, 1, true); });
        _toastUntil = Time.unscaledTime + seconds;
    }

    public bool ToastVisible => Time.unscaledTime < _toastUntil;
    public void SubmitHelp(ref FrameRecord f, in XrPosef p) => _help.Submit(ref f, p, HelpW, HelpH);
    public void SubmitToast(ref FrameRecord f, in XrPosef p) => _toast.Submit(ref f, p, ToastW, ToastH);
    public void SubmitBeam(ref FrameRecord f, in XrPosef p, float length) => _beam.Submit(ref f, p, length, 0.007f);
    public void SubmitDot(ref FrameRecord f, in XrPosef p, float size) => _dot.Submit(ref f, p, size, size);
    public void SubmitFloor(ref FrameRecord f, in XrPosef p) => _floor.Submit(ref f, p, 7f, 7f);

    public void Destroy() { _help.Destroy(); _toast.Destroy(); _beam.Destroy(); _dot.Destroy(); _floor.Destroy(); }
}
