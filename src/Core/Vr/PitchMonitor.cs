using System;
using System.Collections.Generic;
using FM27VR.Game;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace FM27VR.Vr;

/// <summary>
/// The monitor in the technical area: a real object in the stadium that shows what the game's match camera films,
/// replays included. A small camera follows the match camera and draws up to 45 pictures a second, and only while the
/// player can see the monitor. Its picture is left ungraded: the eyes grade everything they see, this monitor too.
/// </summary>
public sealed class PitchMonitor
{
    /// <summary>
    /// The game's "Environment" layer. Its match camera leaves that layer out and the eyes draw it, so the monitor never
    /// films itself. A layer without a name does not work: the game's renderer skips solid objects on those.
    /// </summary>
    public const int Layer = 27;
    /// <summary>Render effects that would not show in a picture of this size, or that the eyes add to it anyway.</summary>
    public static string[] NotNeeded = { "UmbraRenderFeature", "Beautify", "ShinySSRR", "RadiantRenderFeature", "RadiantShadowMapRenderFeature", "ColorblindRendererFeature", "RoughnessDebugRenderFeature" };
    private const float Aspect = 9f / 16f, Thick = 0.036f, Bezel = 0.02f;      // relative to the picture's width

    private readonly MatchWatch _match;
    private readonly GameObject _all;
    private readonly Transform _slab, _pole, _foot;
    private readonly Camera _cam;
    private readonly UniversalAdditionalCameraData _data;
    private readonly int _id;
    private readonly MeshRenderer[] _bodyParts;
    private readonly MeshRenderer _glass;
    private Material _screen, _body;
    private readonly List<Mesh> _meshes = new();
    private RenderTexture _picture;
    private float _last = -1f;
    private bool _synced;

    // Place in the stadium
    private Vector3 _pos;
    private Quaternion _rot = Quaternion.identity;      // +Z points away from the player, as for all panels
    private bool _placed;

    /// <summary>The monitor's camera draws in this frame.</summary>
    public bool Due { get; private set; }
    /// <summary>The monitor is standing in the stadium right now.</summary>
    public bool Shown { get; private set; }
    public long Pictures { get; private set; }

    public PitchMonitor(Transform parent, MatchWatch match)
    {
        _match = match;
        _all = new GameObject("FM27VR_Monitor");
        _all.transform.SetParent(parent, false);
        MeshRenderer slab = Part("Slab", Slab()), pole = Part("Pole", Cylinder(0.011f, 14)), foot = Part("Foot", Cylinder(0.17f, 40));
        _glass = Part("Picture", PictureMesh());
        _glass.shadowCastingMode = ShadowCastingMode.Off;
        _bodyParts = new[] { slab, pole, foot };
        _slab = slab.transform; _pole = pole.transform; _foot = foot.transform;
        _glass.transform.SetParent(_slab, false);
        _foot.localScale = new Vector3(1f, 0.022f, 1f);
        _all.SetActive(false);

        var go = new GameObject("FM27VR_MonitorCamera");
        go.transform.SetParent(parent, false);
        _cam = go.AddComponent<Camera>();
        _data = go.AddComponent<UniversalAdditionalCameraData>();
        _cam.enabled = false;
        _id = _cam.GetInstanceID();
    }

    private const string LitShader = "FM/Environment/FMUber", ScreenShader = "FM/Unlit/FMUnlit", PlainShader = "Sprites/Default";

    /// <summary>
    /// The materials use the stadium's own shaders: the game was built without the parts of Unity's standard ones that are
    /// needed here (they draw nothing or pink). The stadium's shaders are only there once a stadium is loaded.
    /// </summary>
    private void Dress()
    {
        if (Fits(_body, LitShader) && Fits(_screen, ScreenShader)) return;
        Shader lit = Shader.Find(LitShader), flat = Shader.Find(ScreenShader);
        if (lit == null || flat == null)
            foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Shader>()))
            {
                var s = o.Cast<Shader>();
                if (lit == null && s.name == LitShader) lit = s;
                if (flat == null && s.name == ScreenShader) flat = s;
            }
        var plain = lit == null || flat == null ? Shader.Find(PlainShader) : null;
        if (_body != null) Object.Destroy(_body);
        if (_screen != null) Object.Destroy(_screen);

        _body = new Material(lit != null ? lit : plain) { hideFlags = HideFlags.HideAndDontSave };
        var dark = new Color(0.15f, 0.155f, 0.17f);
        if (lit != null)
        {
            _body.SetColor("_BaseColor", dark);
            Float("_ENABLE_MOS", 0f); Float("_SmoothnessNonPOMS", 0.45f); Float("_SmoothnessMultiplier", 0.45f);
            Float("_RainIntensity", 0f); Float("_SnowIntensity", 0f);
        }
        else _body.color = new Color(0.03f, 0.031f, 0.034f);

        _screen = new Material(flat != null ? flat : plain) { hideFlags = HideFlags.HideAndDontSave };
        Light();
        if (flat == null) _screen.renderQueue = 3010;       // see-through materials: the picture goes on top of the body
        foreach (var r in _bodyParts) r.sharedMaterial = _body;
        _glass.sharedMaterial = _screen;
        ShowPicture();
        Log.Detail($"Monitor drawn with {_body.shader.name} and {_screen.shader.name}");

        void Float(string name, float v) { if (_body.HasProperty(name)) _body.SetFloat(name, v); }
    }

    /// <summary>The headset's picture is darker than the game's; the monitor shines by itself and is not.</summary>
    private void Light()
    {
        if (_screen == null || !_screen.HasProperty("_BaseColor")) return;
        float k = Mathf.LinearToGammaSpace(1f / Settings.Exposure.Value);
        _screen.SetColor("_BaseColor", new Color(k, k, k, 1f));
    }

    private static bool Fits(Material m, string shader) => m != null && m.shader != null && m.shader.name == shader && m.shader.isSupported;

    private void ShowPicture()
    {
        if (_screen != null && _picture != null) _screen.SetTexture(_screen.HasProperty("_BaseMap") ? "_BaseMap" : "_MainTex", _picture);
    }

    public bool Is(Camera c) => c.GetInstanceID() == _id;

    // ------------------------------------------------------------------ picture

    /// <summary>Copies the match camera's look now and then; its movement is copied for every picture.</summary>
    public void SyncFrom(Camera main, UniversalAdditionalCameraData src)
    {
        EnsurePicture();
        Light();
        _cam.CopyFrom(main);
        _cam.enabled = Due;
        _cam.ResetCullingMatrix();
        _cam.ResetWorldToCameraMatrix();
        _cam.ResetProjectionMatrix();
        _cam.tag = "Untagged";
        _cam.targetTexture = _picture;
        _cam.depth = main.depth - 3f;               // before the eyes
        _cam.rect = new Rect(0, 0, 1, 1);
        _cam.clearFlags = CameraClearFlags.Skybox;
        _cam.cullingMask &= ~(1 << 5 | 1 << Layer);
        _cam.allowDynamicResolution = false;
        _cam.allowMSAA = false;
        _cam.allowHDR = true;
        _cam.useOcclusionCulling = false;
        _data.renderType = CameraRenderType.Base;
        _data.renderPostProcessing = false;
        _data.antialiasing = AntialiasingMode.None;
        _data.renderShadows = Settings.MonitorShadows.Value;
        if (src != null)
        {
            _data.requiresDepthTexture = src.requiresDepthTexture;
            _data.requiresColorTexture = src.requiresColorTexture;
            _data.volumeLayerMask = src.volumeLayerMask;
            _data.volumeTrigger = src.volumeTrigger != null ? src.volumeTrigger : null;
        }
        _synced = true;
    }

    private void EnsurePicture()
    {
        int h = Mathf.Clamp(Settings.MonitorPictureHeight.Value, 180, 1440) & ~7, w = h * 16 / 9 & ~7;
        if (_picture != null && _picture.width == w && _picture.height == h && _picture.IsCreated()) return;
        FreePicture();
        // The eyes see the monitor at half this size or less; the smaller copies (mips) keep it calm.
        var d = new RenderTextureDescriptor(w, h, GraphicsFormat.B10G11R11_UFloatPack32, 24) { msaaSamples = 1, useMipMap = true, autoGenerateMips = false };
        _picture = new RenderTexture(d) { name = "FM27VR_Monitor", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear, anisoLevel = 4, mipMapBias = -0.6f, wrapMode = TextureWrapMode.Clamp };
        _picture.Create();
        var old = RenderTexture.active;
        RenderTexture.active = _picture;
        GL.Clear(true, true, new Color(0.004f, 0.004f, 0.005f));
        RenderTexture.active = old;
        _picture.GenerateMips();
        ShowPicture();
        _last = -1f;
        Log.Info($"Pitch-side monitor picture {w} x {h}");
    }

    private void FreePicture()
    {
        if (_picture == null) return;
        _cam.targetTexture = null;
        _picture.Release();
        Object.Destroy(_picture);
        _picture = null;
    }

    /// <summary>Update: decides whether the monitor stands there and whether it gets a new picture in this frame.</summary>
    /// <param name="live">The match camera is filming. If not (between highlights), the last picture stays.</param>
    public void Prepare(bool stadium, bool live, Vector3 head, Quaternion headRot, float fovUp, float fovSide)
    {
        bool show = stadium && _placed && Settings.MonitorVisible.Value;
        if (show != Shown) { Shown = show; _all.SetActive(show); _last = -1f; }
        bool due = show && live && _synced && InView(head, headRot, fovUp, fovSide);
        if (due && _last >= 0f)
        {
            float every = 1f / Mathf.Clamp(Settings.MonitorRate.Value, 1f, 120f) * (_braked ? Brake : 1f);
            due = Time.unscaledTime - _last >= every - Time.unscaledDeltaTime * 0.5f;
        }
        if (due) _last = Time.unscaledTime;
        if (due == Due) return;
        Due = due;
        _cam.enabled = due;
    }

    // An emergency brake for computers that cannot keep up at all. A few lost frames, which happen in every lively scene,
    // are no reason: the headset covers those, while a monitor that stutters is plain to see.
    private const double Overload = 0.75, Fine = 0.9;
    private bool _braked;
    private int _windows;
    private long _judged;

    /// <summary>
    /// Called every few seconds with the share of the headset's frame rate that was reached. Returns true when the monitor
    /// draws fewer pictures from now on, so nothing else has to give way yet.
    /// </summary>
    public bool Ease(double reached)
    {
        long drawn = Pictures - _judged;
        _judged = Pictures;
        if (!Settings.AutoQuality.Value) { _braked = false; return false; }
        bool turn = _braked ? reached >= Fine : reached < Overload && drawn >= 40;
        _windows = turn ? _windows + 1 : 0;
        if (_windows < 3) return false;
        _windows = 0;
        _braked = !_braked;
        Log.Detail($"Monitor: {Settings.MonitorRate.Value / (_braked ? Brake : 1f):F0} pictures a second ({reached * 100:F0}% of the headset's frame rate)");
        return _braked;
    }

    private const float Brake = 1.5f;

    private bool InView(Vector3 head, Quaternion headRot, float fovUp, float fovSide)
    {
        Vector3 d = Quaternion.Inverse(headRot) * (_pos - head);
        float dist = d.magnitude, half = Settings.MonitorWidth.Value * 0.6f;
        if (dist < half) return true;
        if (Vector3.Dot(_rot * Vector3.forward, _pos - head) < 0f) return false;     // seen from behind
        float size = Mathf.Asin(half / dist) * Mathf.Rad2Deg + 4f;
        if (d.z <= 0.01f) return false;
        return Mathf.Atan2(Mathf.Abs(d.x), d.z) * Mathf.Rad2Deg < fovSide + size && Mathf.Atan2(Mathf.Abs(d.y), d.z) * Mathf.Rad2Deg < fovUp + size;
    }

    /// <summary>Right before drawing: the match camera's position of this very frame.</summary>
    public void Follow(Camera main)
    {
        var t = main.transform;
        _cam.transform.SetPositionAndRotation(t.position, t.rotation);
        _cam.fieldOfView = main.fieldOfView;
        _cam.nearClipPlane = main.nearClipPlane;
        _cam.farClipPlane = main.farClipPlane;
        _cam.aspect = 1f / Aspect;
    }

    public void Drawn()
    {
        _picture.GenerateMips();
        Pictures++;
    }

    // ------------------------------------------------------------------ place

    /// <summary>To the saved place, or if there is none, within a glance of where the player stands.</summary>
    public void Place(Vector3 stand, float eyeHeight)
    {
        Dress();
        Quaternion pitch = Quaternion.Euler(0f, _match.PitchYaw, 0f);
        if (Settings.MonitorPlaced.Value)
        {
            Vector3 p = _match.Spot + pitch * new Vector3(Settings.MonitorRight.Value, 0f, Settings.MonitorAhead.Value);
            Put(new Vector3(p.x, Settings.MonitorHeight.Value, p.z), pitch * Quaternion.Euler(Settings.MonitorTilt.Value, Settings.MonitorTurn.Value, 0f));
            return;
        }
        Vector3 at = stand + pitch * Quaternion.Euler(0f, 46f, 0f) * new Vector3(0f, 0f, 1.0f);
        at.y = 1.22f;
        Face(at, new Vector3(stand.x, eyeHeight, stand.z));
    }

    /// <summary>Puts the monitor somewhere, turned towards the player's eyes.</summary>
    public void Face(Vector3 at, Vector3 eyes)
    {
        float side = Mathf.Sign(_match.Spot.x);
        at.x = side * Mathf.Clamp(at.x * side, 34.4f, 60f);         // the pitch ends at 34 metres
        at.z = Mathf.Clamp(at.z, -60f, 60f);
        at.y = Mathf.Clamp(at.y, 0.35f, 4f);
        Vector3 d = at - eyes;
        float flat = new Vector2(d.x, d.z).magnitude;
        float turn = flat > 0.02f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : _rot.eulerAngles.y;
        float tilt = Mathf.Clamp(Mathf.Atan2(-d.y, flat) * Mathf.Rad2Deg, -50f, 65f);
        Put(at, Quaternion.Euler(tilt, turn, 0f));
    }

    /// <summary>Remembers the current place for all matches, relative to the manager's spot and the pitch.</summary>
    public void Remember()
    {
        Vector3 p = Quaternion.Inverse(Quaternion.Euler(0f, _match.PitchYaw, 0f)) * (_pos - _match.Spot), e = _rot.eulerAngles;
        Settings.Set(Settings.MonitorRight, Mathf.Round(p.x * 100f) / 100f);
        Settings.Set(Settings.MonitorAhead, Mathf.Round(p.z * 100f) / 100f);
        Settings.Set(Settings.MonitorHeight, Mathf.Round(_pos.y * 100f) / 100f);
        Settings.Set(Settings.MonitorTurn, Mathf.Round(Mathf.DeltaAngle(_match.PitchYaw, e.y) * 10f) / 10f);
        Settings.Set(Settings.MonitorTilt, Mathf.Round(Mathf.DeltaAngle(0f, e.x) * 10f) / 10f);
        Settings.Set(Settings.MonitorPlaced, true);
    }

    private void Put(Vector3 pos, Quaternion rot)
    {
        _pos = pos; _rot = rot; _placed = true;
        float w = Settings.MonitorWidth.Value;
        _slab.SetPositionAndRotation(pos, rot);
        _slab.localScale = new Vector3(w, w, w);
        // The pole carries the monitor from behind, wherever it is put.
        Vector3 back = pos + rot * new Vector3(0f, 0f, Thick * 0.5f * w + 0.008f);
        _pole.position = new Vector3(back.x, 0f, back.z);
        _pole.localScale = new Vector3(1f, back.y, 1f);
        _foot.position = new Vector3(back.x, 0f, back.z);
    }

    /// <summary>The picture as a panel in the player's room, for the pointer.</summary>
    public Panel InRoom(VrRig rig)
    {
        float w = Settings.MonitorWidth.Value * (1f + 2f * Bezel) / Settings.WorldScale.Value;
        return new Panel { Pos = rig.WorldToRoom(_pos), Rot = rig.WorldToRoom(_rot), W = w, H = w * Aspect };
    }

    // ------------------------------------------------------------------ model

    private MeshRenderer Part(string name, Mesh mesh)
    {
        var go = new GameObject("FM27VR_" + name) { layer = Layer };
        go.transform.SetParent(_all.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        return go.AddComponent<MeshRenderer>();
    }

    private sealed class Shape
    {
        public readonly List<Vector3> V = new(), N = new();
        public readonly List<Vector2> U = new();
        public readonly List<int> T = new();
        public int Add(Vector3 v, Vector3 n, Vector2 u = default) { V.Add(v); N.Add(n); U.Add(u); return V.Count - 1; }

        /// <summary>A triangle that is visible from the side its normals point to.</summary>
        public void Tri(int a, int b, int c)
        {
            bool turned = Vector3.Dot(Vector3.Cross(V[b] - V[a], V[c] - V[a]), N[a]) < 0f;
            T.Add(a); T.Add(turned ? c : b); T.Add(turned ? b : c);
        }
    }

    private Mesh Build(string name, Shape s)
    {
        var m = new Mesh { name = "FM27VR_" + name, hideFlags = HideFlags.HideAndDontSave };
        m.vertices = s.V.ToArray();
        m.normals = s.N.ToArray();
        m.uv = s.U.ToArray();
        m.triangles = s.T.ToArray();
        m.RecalculateBounds();
        _meshes.Add(m);
        return m;
    }

    /// <summary>A flat box with rounded corners, for a picture that is 1 wide.</summary>
    private Mesh Slab()
    {
        const int corner = 6;
        const float r = 0.03f, hw = 0.5f + Bezel, hh = Aspect * 0.5f + Bezel;
        var edge = new List<(Vector2 p, Vector2 n)>();
        for (int c = 0; c < 4; c++)
        for (int i = 0; i <= corner; i++)
        {
            float a = (c + i / (float)corner) * Mathf.PI * 0.5f;
            var n = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            edge.Add((new Vector2((c is 0 or 3 ? 1f : -1f) * (hw - r), (c is 0 or 1 ? 1f : -1f) * (hh - r)) + n * r, n));
        }
        var s = new Shape();
        foreach (float z in new[] { -0.5f * Thick, 0.5f * Thick })
        {
            var n = new Vector3(0f, 0f, Mathf.Sign(z));
            int mid = s.Add(new Vector3(0f, 0f, z), n), first = s.V.Count;
            foreach (var e in edge) s.Add(new Vector3(e.p.x, e.p.y, z), n);
            for (int i = 0; i < edge.Count; i++) s.Tri(mid, first + i, first + (i + 1) % edge.Count);
        }
        int rim = s.V.Count;
        foreach (var e in edge) { s.Add(new Vector3(e.p.x, e.p.y, -0.5f * Thick), e.n); s.Add(new Vector3(e.p.x, e.p.y, 0.5f * Thick), e.n); }
        for (int i = 0; i < edge.Count; i++)
        {
            int a = rim + i * 2, b = rim + (i + 1) % edge.Count * 2;
            s.Tri(a, b, b + 1);
            s.Tri(a, b + 1, a + 1);
        }
        return Build("Slab", s);
    }

    private Mesh PictureMesh()
    {
        const float h = Aspect * 0.5f, z = -0.5f * Thick - 0.0015f;
        var s = new Shape();
        var n = new Vector3(0f, 0f, -1f);
        int a = s.Add(new Vector3(-0.5f, -h, z), n, new Vector2(0f, 0f)), b = s.Add(new Vector3(-0.5f, h, z), n, new Vector2(0f, 1f));
        int c = s.Add(new Vector3(0.5f, h, z), n, new Vector2(1f, 1f)), d = s.Add(new Vector3(0.5f, -h, z), n, new Vector2(1f, 0f));
        s.Tri(a, b, c);
        s.Tri(a, c, d);
        return Build("Picture", s);
    }

    /// <summary>Stands on the ground, 1 high.</summary>
    private Mesh Cylinder(float r, int sides)
    {
        var s = new Shape();
        int top = s.Add(Vector3.up, Vector3.up);
        for (int i = 0; i < sides; i++)
        {
            float a = i * 2f * Mathf.PI / sides;
            var n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            s.Add(n * r + Vector3.up, Vector3.up);
            s.Add(n * r, n);
            s.Add(n * r + Vector3.up, n);
        }
        for (int i = 0; i < sides; i++)
        {
            int a = 1 + i * 3, b = 1 + (i + 1) % sides * 3;
            s.Tri(top, a, b);
            s.Tri(a + 1, b + 1, b + 2);
            s.Tri(a + 1, b + 2, a + 2);
        }
        return Build("Cylinder", s);
    }

    public void Destroy()
    {
        FreePicture();
        foreach (var m in _meshes) if (m != null) Object.Destroy(m);
        if (_screen != null) Object.Destroy(_screen);
        if (_body != null) Object.Destroy(_body);
    }
}
