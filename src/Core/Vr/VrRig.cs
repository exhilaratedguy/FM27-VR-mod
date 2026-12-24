using System;
using System.Collections.Generic;
using FM27VR.Game;
using FM27VR.Gfx;
using FM27VR.Xr;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using CameraList = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;
using Object = UnityEngine.Object;

namespace FM27VR.Vr;

/// <summary>
/// The player's eyes in the stadium: two extra URP cameras placed from the headset poses, standing in the technical area.
///
///   eyeWorld = Feet + Yaw * (head position relative to the recentre origin * WorldScale)
///
/// The game's own match camera keeps moving as usual (so nothing in the game notices), but while VR shows the world it
/// draws nothing, which saves a complete render of the stadium. Based on the eye-camera rig of Vibelight Valley (MIT).
/// </summary>
public sealed class VrRig
{
    public readonly Camera[] Eyes = new Camera[2];
    private readonly UniversalAdditionalCameraData[] _eyeData = new UniversalAdditionalCameraData[2];
    public readonly RenderTexture[] Targets = new RenderTexture[2];
    private readonly GameObject _root;
    private readonly MatchWatch _match;
    public readonly PitchMonitor Monitor;
    private readonly int[] _eyeIds = new int[2];
    private int _w, _h;
    private float _nextSync;
    private int _syncedFor;
    private int _samples = 1;

    public bool Active { get; private set; }
    /// <summary>Called when the monitor's picture is done and at the latest right before an eye is drawn.</summary>
    public Action EyesNext;
    public Camera MatchCamera => _match.MainCamera;

    // Recentre origin: head pose in OpenXR LOCAL space (Unity handedness), yaw only.
    public Vector3 OriginPos { get; private set; }
    public Quaternion OriginYaw { get; private set; } = Quaternion.identity;
    public bool HasOrigin { get; private set; }

    // Where the player stands in the stadium.
    private Vector3 _stand;            // world position that corresponds to the recentre origin; y = grass
    private float _yaw;                // world direction of the recentre origin's forward
    private bool _placed;
    private int _spotVersion;
    private float _originEyeHeight = 1.72f;

    // Head this frame, for culling and turning.
    private Vector3 _headLocal;
    private Quaternion _headLocalRot = Quaternion.identity;
    private float _fovUp = 50f, _fovSide = 52f;

    public VrRig(int w, int h, MatchWatch match)
    {
        _match = match;
        _root = new GameObject("FM27VR_Rig");
        Object.DontDestroyOnLoad(_root);
        for (int i = 0; i < 2; i++)
        {
            var go = new GameObject(i == 0 ? "FM27VR_EyeL" : "FM27VR_EyeR");
            go.transform.SetParent(_root.transform, false);
            var cam = go.AddComponent<Camera>();
            _eyeData[i] = go.AddComponent<UniversalAdditionalCameraData>();
            cam.enabled = false;
            Eyes[i] = cam;
            _eyeIds[i] = cam.GetInstanceID();
        }
        Monitor = new PitchMonitor(_root.transform, match);
        Resize(w, h);
        PipelineHooks.BeginCamera += OnBeginCamera;
        PipelineHooks.EndCamera += OnEndCamera;
        PipelineHooks.BeginContext += OnBeginContext;
        PipelineHooks.EndContext += OnEndContext;
        CullingOverride.Rig = this;
        try { CreateNaturalLook(); } catch (Exception ex) { Log.Error("Lens effects cannot be switched off", ex); }
    }

    private const int LookLayer = 31;
    private VolumeProfile _look;
    private ChannelMixer _mixer;
    private LiftGammaGain _tone;
    private readonly List<VolumeComponent> _lens = new();

    /// <summary>
    /// The game's cameras blur, darken the corners and add film effects for the flat picture. Eyes do that themselves,
    /// so a volume that only the headset's cameras see switches these effects off. The same volume corrects the colours:
    /// the game's look is made for cameras high above the pitch. From the touchline the grass, seen at a flat angle, is
    /// brighter and paler. The two effects used for that are not used by the game, so its own changes with the weather
    /// and the time of day stay.
    /// </summary>
    private void CreateNaturalLook()
    {
        var go = new GameObject("FM27VR_NaturalLook") { layer = LookLayer };
        go.transform.SetParent(_root.transform, false);
        _look = ScriptableObject.CreateInstance<VolumeProfile>();
        _look.hideFlags = HideFlags.HideAndDontSave;
        var b = _look.Add(Il2CppType.Of<Beautify.Universal.Beautify>(), false).Cast<Beautify.Universal.Beautify>();
        No(b.depthOfField); No(b.filmGrainEnabled); No(b.frame); No(b.outline);
        Zero(b.blurIntensity); Zero(b.chromaticAberrationIntensity); Zero(b.vignettingOuterRing); Zero(b.vignettingInnerRing);
        Zero(b.vignettingFade); Zero(b.vignettingBlink); Zero(b.sunFlaresIntensity); Zero(b.lensDirtIntensity); Zero(b.anamorphicFlaresIntensity);
        var dof = _look.Add(Il2CppType.Of<DepthOfField>(), false).Cast<DepthOfField>();
        dof.mode.overrideState = true; dof.mode.value = DepthOfFieldMode.Off;
        Zero(_look.Add(Il2CppType.Of<MotionBlur>(), false).Cast<MotionBlur>().intensity);
        Zero(_look.Add(Il2CppType.Of<Vignette>(), false).Cast<Vignette>().intensity);
        Zero(_look.Add(Il2CppType.Of<ChromaticAberration>(), false).Cast<ChromaticAberration>().intensity);
        Zero(_look.Add(Il2CppType.Of<LensDistortion>(), false).Cast<LensDistortion>().intensity);
        Zero(_look.Add(Il2CppType.Of<PaniniProjection>(), false).Cast<PaniniProjection>().distance);
        Zero(_look.Add(Il2CppType.Of<FilmGrain>(), false).Cast<FilmGrain>().intensity);
        foreach (var c in _look.components) _lens.Add(c);
        _mixer = _look.Add(Il2CppType.Of<ChannelMixer>(), true).Cast<ChannelMixer>();
        _tone = _look.Add(Il2CppType.Of<LiftGammaGain>(), false).Cast<LiftGammaGain>();
        _tone.gamma.overrideState = _tone.gain.overrideState = true;
        TuneLook();
        var v = go.AddComponent<Volume>();
        v.isGlobal = true;
        v.priority = 100000f;
        v.sharedProfile = _look;

        static void Zero(VolumeParameter<float> p) { p.overrideState = true; p.value = 0f; }
        static void No(VolumeParameter<bool> p) { p.overrideState = true; p.value = false; }
    }

    private void TuneLook()
    {
        if (_tone == null) return;
        foreach (var c in _lens) c.active = !Settings.LensEffects.Value;
        // Saturation: every channel moves away from the brightness of the colour. Grey stays grey.
        float s = Settings.Saturation.Value, r = 0.2126f * (1f - s) * 100f, g = 0.7152f * (1f - s) * 100f, b = 0.0722f * (1f - s) * 100f, own = s * 100f;
        _mixer.redOutRedIn.value = r + own; _mixer.redOutGreenIn.value = g; _mixer.redOutBlueIn.value = b;
        _mixer.greenOutRedIn.value = r; _mixer.greenOutGreenIn.value = g + own; _mixer.greenOutBlueIn.value = b;
        _mixer.blueOutRedIn.value = r; _mixer.blueOutGreenIn.value = g; _mixer.blueOutBlueIn.value = b + own;
        // Contrast around middle grey: out = (gain * in) ^ contrast.
        float contrast = Settings.Contrast.Value;
        _tone.gamma.value = new Vector4(1f, 1f, 1f, 1f / contrast - 1f);
        _tone.gain.value = new Vector4(1f, 1f, 1f, Settings.Exposure.Value * Mathf.Pow(0.18f, 1f / contrast - 1f) - 1f);
    }

    /// <summary>New eye resolution. The caller must have fenced the render thread.</summary>
    public void Resize(int w, int h)
    {
        _w = w; _h = h;
        _samples = Settings.AntiAliasing.Value switch { 4 => 2, 5 => 4, _ => 1 };
        for (int i = 0; i < 2; i++)
        {
            if (Targets[i] != null) { Targets[i].Release(); Object.Destroy(Targets[i]); }
            var d = new RenderTextureDescriptor(w, h, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, 24) { msaaSamples = _samples, useMipMap = false, sRGB = true };
            Targets[i] = new RenderTexture(d) { name = i == 0 ? "FM27VR_EyeL" : "FM27VR_EyeR", hideFlags = HideFlags.HideAndDontSave };
            Targets[i].Create();
            Eyes[i].targetTexture = Targets[i];
        }
        _nextSync = 0;
        Log.Info($"Eyes render at {w} x {h}, {_samples}x MSAA");
    }

    // ------------------------------------------------------------------ per frame, main thread

    public void Prepare(bool wanted)
    {
        RestoreMainCamera();
        for (int i = 0; i < 2; i++) if (!Targets[i].IsCreated()) Targets[i].Create();

        bool flat = _match.FlatPage;
        bool on = wanted && _match.WorldReady && _match.SpotKnown && (!flat || _syncedFor == _match.MainCamera.GetInstanceID());
        if (on && (!_placed || _spotVersion != _match.SpotVersion)) PlaceAtSpot();
        if (!_match.WorldReady) _placed = false;
        if (on && !flat && (Time.unscaledTime >= _nextSync || _syncedFor != _match.MainCamera.GetInstanceID()))
        {
            SyncFrom(_match.MainCamera);
            _syncedFor = _match.MainCamera.GetInstanceID();
            _nextSync = Time.unscaledTime + 1f;
        }
        if (on != Active)
        {
            Active = on;
            Eyes[0].enabled = Eyes[1].enabled = on;
            Log.Info($"Stadium view {(on ? "ON" : "off")}");
        }
        Monitor.Prepare(on, !flat, HeadWorld, HeadWorldRot, _fovUp, _fovSide);
    }

    /// <summary>Copies the match camera's look (layers, sky, post-processing) onto both eyes.</summary>
    private void SyncFrom(Camera main)
    {
        var src = main.GetComponent<UniversalAdditionalCameraData>();
        TuneLook();
        int aa = Settings.AntiAliasing.Value;
        if (Quality.Level >= 2 && aa is 1 or 3) aa = 2;
        for (int i = 0; i < 2; i++)
        {
            var e = Eyes[i];
            e.CopyFrom(main);
            e.ResetCullingMatrix();
            e.ResetWorldToCameraMatrix();
            // CopyFrom copies everything, including things the eyes must not inherit.
            e.tag = "Untagged";
            e.targetTexture = Targets[i];
            e.depth = main.depth - 2 + i;
            e.allowDynamicResolution = false;
            e.allowMSAA = _samples > 1;
            e.rect = new Rect(0, 0, 1, 1);
            e.clearFlags = CameraClearFlags.Skybox;
            // Not the interface; but the surroundings on the layer that the match camera leaves out: roofs, benches, the monitor.
            e.cullingMask = e.cullingMask & ~(1 << 5) | 1 << PitchMonitor.Layer;
            e.useOcclusionCulling = false;  // baked for the flat game's camera positions
            var d = _eyeData[i];
            d.renderType = CameraRenderType.Base;
            d.renderPostProcessing = Settings.PostProcessing.Value;
            d.antialiasing = aa switch
            {
                1 => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                2 => AntialiasingMode.FastApproximateAntialiasing,
                3 => src != null ? src.antialiasing : AntialiasingMode.None,
                _ => AntialiasingMode.None,
            };
            // Temporal methods smear with head motion and need motion vectors per eye.
            if (d.antialiasing == AntialiasingMode.TemporalAntiAliasing) d.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            d.antialiasingQuality = AntialiasingQuality.High;
            d.renderShadows = Settings.EyeShadows.Value;
            if (src == null) continue;
            d.requiresDepthTexture = src.requiresDepthTexture;
            d.requiresColorTexture = src.requiresColorTexture;
            d.volumeLayerMask = src.volumeLayerMask | 1 << LookLayer;
            d.volumeTrigger = src.volumeTrigger != null ? src.volumeTrigger : null;
            d.stopNaN = src.stopNaN;
            d.dithering = src.dithering;
        }
        Monitor.SyncFrom(main, src);
    }

    // ------------------------------------------------------------------ standing, walking, turning

    public void Recenter(in XrPosef head, float? realEyeHeight)
    {
        OriginPos = XrMath.ToUnity(head.Position);
        OriginYaw = XrMath.YawOnly(XrMath.ToUnity(head.Orientation));
        _originEyeHeight = Settings.FixedStartHeight.Value || realEyeHeight is null or < 0.6f or > 2.4f ? Settings.EyeHeight.Value : realEyeHeight.Value;
        HasOrigin = true;
        Log.Info($"Recentred at {OriginPos}, facing {OriginYaw.eulerAngles.y:F0} deg, eye height {_originEyeHeight:F2} m");
        if (_match.SpotKnown) PlaceAtSpot();
    }

    /// <summary>Puts the player at their saved place in the technical area, facing the pitch.</summary>
    public void PlaceAtSpot()
    {
        if (!_match.SpotKnown) return;
        float side = Mathf.Sign(_match.Spot.x);
        _stand = new Vector3(_match.Spot.x + side * Settings.Back.Value, 0f, _match.Spot.z + Settings.Along.Value);
        _yaw = _match.PitchYaw;
        _placed = true;
        _spotVersion = _match.SpotVersion;
        Monitor.Place(_stand, _originEyeHeight);
    }

    /// <summary>Walks in the direction the player looks; stays inside the technical area.</summary>
    public void Walk(float strafe, float forward)
    {
        if (!Active || !_placed) return;
        float headYaw = _yaw + XrMath.YawOnly(_headLocalRot).eulerAngles.y;
        Vector3 step = Quaternion.Euler(0f, headYaw, 0f) * new Vector3(strafe, 0f, forward) * (Settings.WalkSpeed.Value * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
        float side = Mathf.Sign(_match.Spot.x);
        Vector3 p = _stand + step;
        float outwards = Mathf.Clamp((p.x - _match.Spot.x) * side, -1.4f, 3f);
        float along = Mathf.Clamp(p.z - _match.Spot.z, -14f, 14f);
        _stand = new Vector3(_match.Spot.x + side * outwards, 0f, _match.Spot.z + along);
        Settings.Set(Settings.Back, Mathf.Round(outwards * 100f) / 100f);
        Settings.Set(Settings.Along, Mathf.Round(along * 100f) / 100f);
    }

    /// <summary>Turns the stadium around the player's head.</summary>
    public void Turn(float degrees)
    {
        if (!_placed) return;
        Vector3 flat = new(_headLocal.x, 0f, _headLocal.z);
        Vector3 head = _stand + Quaternion.Euler(0f, _yaw, 0f) * flat;
        _yaw = Mathf.Repeat(_yaw + degrees, 360f);
        _stand = head - Quaternion.Euler(0f, _yaw, 0f) * flat;
    }

    // ------------------------------------------------------------------ poses

    /// <summary>
    /// Called right before rendering: places both eyes from the predicted headset views. The views' field of view is
    /// widened to a symmetric one (written back, so the compositor knows), because several effects assume a centred lens.
    /// </summary>
    public void ApplyViews(ref XrView v0, ref XrView v1)
    {
        if (!Active) return;
        float scale = Settings.WorldScale.Value;
        Quaternion inv = Quaternion.Inverse(OriginYaw);
        Quaternion yaw = Quaternion.Euler(0f, _yaw, 0f);
        Vector3 basePos = _stand + new Vector3(0f, _originEyeHeight * scale, 0f);
        v0.Fov = XrMath.Symmetric(v0.Fov);
        v1.Fov = XrMath.Symmetric(v1.Fov);
        for (int i = 0; i < 2; i++)
        {
            XrView v = i == 0 ? v0 : v1;
            Vector3 local = inv * (XrMath.ToUnity(v.Pose.Position) - OriginPos);
            Quaternion rot = inv * XrMath.ToUnity(v.Pose.Orientation);
            _headLocal = i == 0 ? local : (_headLocal + local) * 0.5f;
            _headLocalRot = rot;
            Vector3 world = basePos + yaw * (local * scale);
            if (world.y < 0.15f) world.y = 0.15f;       // never below the grass
            var eye = Eyes[i];
            eye.transform.SetPositionAndRotation(world, yaw * rot);
            float near = 0.06f * scale, far = 2500f;
            eye.nearClipPlane = near;
            eye.farClipPlane = far;
            eye.fieldOfView = 2f * v.Fov.AngleUp * Mathf.Rad2Deg;
            eye.aspect = Mathf.Tan(v.Fov.AngleRight) / Mathf.Tan(v.Fov.AngleUp);
            eye.projectionMatrix = XrMath.Projection(v.Fov, near, far);
            _fovUp = v.Fov.AngleUp * Mathf.Rad2Deg;
            _fovSide = v.Fov.AngleRight * Mathf.Rad2Deg;
        }
        HeadWorld = (Eyes[0].transform.position + Eyes[1].transform.position) * 0.5f;
        HeadWorldRot = Eyes[0].transform.rotation;
    }

    public Vector3 HeadWorld { get; private set; }
    public Quaternion HeadWorldRot { get; private set; } = Quaternion.identity;
    public Vector3 HeadLocal => _headLocal;
    public Quaternion HeadLocalRot => _headLocalRot;

    /// <summary>One view that covers both eyes with a margin for head movement; crowd and grass are selected with it.</summary>
    public void CoverBothEyes(out Vector3 pos, out Quaternion rot, out float fovY, out float aspect)
    {
        const float margin = 9f;
        rot = HeadWorldRot;
        pos = HeadWorld - rot * Vector3.forward * 0.08f;
        float up = Mathf.Min(_fovUp + margin, 80f), side = Mathf.Min(_fovSide + margin, 80f);
        fovY = 2f * up;
        aspect = Mathf.Tan(side * Mathf.Deg2Rad) / Mathf.Tan(up * Mathf.Deg2Rad);
    }

    // ------------------------------------------------------------------ poses on the game's match camera while VR shows the world

    private struct Saved { public int Mask; public CameraClearFlags Clear; public Color Bg; public bool Hdr, Msaa, Post, Shadows, Depth, Col; public AntialiasingMode AA; }
    private Camera _stripped;
    private Saved _saved;

    /// <summary>True when the game's camera drew nothing this frame: the window then only holds the interface.</summary>
    public bool MainCameraStripped { get; private set; }

    /// <summary>
    /// Set while the game's 2D pitch is really visible on its flat page. Pages like the team talk hide it completely,
    /// and drawing it for nothing would cost a third of the graphics card.
    /// </summary>
    public bool Keep2D;

    private void OnBeginContext(CameraList cams)
    {
        if (!Active || _stripped != null) return;
        bool only2D = _match.FlatPage && Keep2D;
        var c = _match.MainCamera;
        if (c == null) return;
        int id = c.GetInstanceID();
        bool here = false;
        for (int i = 0; i < cams.Count && !here; i++) here = cams[i] != null && cams[i].GetInstanceID() == id;
        if (!here) return;
        if (Monitor.Due) Monitor.Follow(c);
        var ad = c.GetComponent<UniversalAdditionalCameraData>();
        _saved = new Saved
        {
            Mask = c.cullingMask, Clear = c.clearFlags, Bg = c.backgroundColor, Hdr = c.allowHDR, Msaa = c.allowMSAA,
            Post = ad.renderPostProcessing, Shadows = ad.renderShadows, Depth = ad.requiresDepthTexture, Col = ad.requiresColorTexture, AA = ad.antialiasing,
        };
        _stripped = c;
        ad.renderShadows = false;
        ad.antialiasing = AntialiasingMode.None;
        if (only2D) return;
        c.cullingMask = 0;
        c.clearFlags = CameraClearFlags.SolidColor;
        c.backgroundColor = new Color(0f, 0f, 0f, 0f);
        c.allowHDR = false;
        c.allowMSAA = false;
        ad.renderPostProcessing = false;
        ad.requiresDepthTexture = false;
        ad.requiresColorTexture = false;
        MainCameraStripped = true;
    }

    private void OnEndContext(CameraList cams) => RestoreMainCamera();

    private void RestoreMainCamera()
    {
        var c = _stripped;
        _stripped = null;
        if (c == null) return;
        c.cullingMask = _saved.Mask;
        c.clearFlags = _saved.Clear;
        c.backgroundColor = _saved.Bg;
        c.allowHDR = _saved.Hdr;
        c.allowMSAA = _saved.Msaa;
        var ad = c.GetComponent<UniversalAdditionalCameraData>();
        if (ad == null) return;
        ad.renderPostProcessing = _saved.Post;
        ad.antialiasing = _saved.AA;
        ad.renderShadows = _saved.Shadows;
        ad.requiresDepthTexture = _saved.Depth;
        ad.requiresColorTexture = _saved.Col;
    }

    public void NewFrame() => MainCameraStripped = false;

    // ------------------------------------------------------------------ per-camera render effects

    private readonly List<ScriptableRendererFeature> _suspended = new();
    private string _disabledRaw;
    private string[] _disabled = Array.Empty<string>();
    private List<ScriptableRendererFeature> _features;
    private float _savedLod = -1f;

    private bool IsEye(Camera c) { int id = c.GetInstanceID(); return id == _eyeIds[0] || id == _eyeIds[1]; }

    private void OnBeginCamera(Camera cam)
    {
        bool eye = IsEye(cam), monitor = !eye && Monitor.Is(cam);
        if (eye) { EyesNext?.Invoke(); CullingOverride.CrowdForEyes(); }
        if (!eye && !monitor && (_stripped == null || cam.GetInstanceID() != _stripped.GetInstanceID())) return;
        RestoreEffects();
        if (_features == null || _features.Count == 0 || _features[0] == null)
        {
            _features = PipelineHooks.Features();
            Log.Detail("Render effects: " + string.Join("; ", _features.ConvertAll(f => f.name + (f.isActive ? "" : " (off)"))));
        }
        if (!eye && !monitor && MainCameraStripped)
        {
            // This camera draws nothing, so none of the effects are needed.
            foreach (var f in _features) if (f != null && f.isActive) { f.SetActive(false); _suspended.Add(f); }
            return;
        }
        string raw = Settings.DisabledEffects.Value ?? "";
        if (raw != _disabledRaw)
        {
            _disabledRaw = raw;
            _disabled = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }
        foreach (var f in _features)
            if (f != null && f.isActive && (Listed(_disabled, f) || monitor && Listed(PitchMonitor.NotNeeded, f))) { f.SetActive(false); _suspended.Add(f); }

        if (!eye) return;
        // Objects look smaller through the eyes' wide field of view and would drop to low detail too early.
        float factor = Settings.LodBias.Value > 0f ? Settings.LodBias.Value : 1.6f;
        _savedLod = QualitySettings.lodBias;
        QualitySettings.lodBias = _savedLod * factor;
    }

    private static bool Listed(string[] names, ScriptableRendererFeature f) => Array.Exists(names, n => n.Equals(f.name, StringComparison.OrdinalIgnoreCase));

    private void OnEndCamera(Camera cam)
    {
        RestoreEffects();
        if (!Monitor.Is(cam)) return;
        Monitor.Drawn();
        EyesNext?.Invoke();
    }

    private void RestoreEffects()
    {
        foreach (var f in _suspended) if (f != null) f.SetActive(true);
        _suspended.Clear();
        if (_savedLod >= 0f) { QualitySettings.lodBias = _savedLod; _savedLod = -1f; }
    }

    // ------------------------------------------------------------------ between the player's room and the stadium

    private Vector3 RoomOrigin => _stand + new Vector3(0f, _originEyeHeight * Settings.WorldScale.Value, 0f);
    public Vector3 RoomToWorld(Vector3 p) => RoomOrigin + Quaternion.Euler(0f, _yaw, 0f) * (p * Settings.WorldScale.Value);
    public Vector3 WorldToRoom(Vector3 p) => Quaternion.Euler(0f, -_yaw, 0f) * (p - RoomOrigin) / Settings.WorldScale.Value;
    public Quaternion WorldToRoom(Quaternion q) => Quaternion.Euler(0f, -_yaw, 0f) * q;

    // ------------------------------------------------------------------ flat panels

    /// <summary>A pose in front of the recentre origin, in OpenXR LOCAL space.</summary>
    public XrPosef Room(Vector3 local, Quaternion rot) =>
        new() { Position = XrMath.ToXr(OriginPos + OriginYaw * local), Orientation = XrMath.ToXr((OriginYaw * rot).normalized) };

    public Vector3 ToRoomPoint(Vector3 p) => Quaternion.Inverse(OriginYaw) * (p - OriginPos);

    /// <summary>The inverse: an OpenXR pose relative to the recentre origin.</summary>
    public void ToRoom(in XrPosef p, out Vector3 local, out Quaternion rot)
    {
        Quaternion inv = Quaternion.Inverse(OriginYaw);
        local = inv * (XrMath.ToUnity(p.Position) - OriginPos);
        rot = inv * XrMath.ToUnity(p.Orientation);
    }

    public void Destroy()
    {
        CullingOverride.Rig = null;
        PipelineHooks.BeginCamera -= OnBeginCamera;
        PipelineHooks.EndCamera -= OnEndCamera;
        PipelineHooks.BeginContext -= OnBeginContext;
        PipelineHooks.EndContext -= OnEndContext;
        RestoreEffects();
        RestoreMainCamera();
        for (int i = 0; i < 2; i++)
        {
            if (Eyes[i] != null) Eyes[i].targetTexture = null;
            if (Targets[i] != null) { Targets[i].Release(); Object.Destroy(Targets[i]); }
        }
        Monitor.Destroy();
        if (_root != null) Object.Destroy(_root);
        if (_look != null) Object.Destroy(_look);
    }
}
