using System;
using FM.Graphics;
using FM.Graphics.Crowd;
using HarmonyLib;
using UnityEngine;

namespace FM27VR.Vr;

/// <summary>
/// The game only draws the spectators and the detailed grass its own camera can see. While the player stands in the
/// stadium, that camera briefly takes the player's view (both eyes plus a margin) during exactly those two selections.
/// When the pitch-side monitor gets a new picture, the spectators are selected twice: for the monitor, then for the eyes.
/// </summary>
public static class CullingOverride
{
    public static VrRig Rig;
    private static Harmony _harmony;

    private struct State { public bool Set; public Vector3 Pos; public Quaternion Rot; public float Fov, Aspect, Near, Far; public bool OwnCulling, Flat, Off; public Matrix4x4 Culling; }
    private static State _s;

    public static void Install()
    {
        _harmony = new Harmony("fm27vr.culling");
        Patch(typeof(CrowdController), nameof(CrowdController.LateUpdate), nameof(BeforeCrowd));
        Patch(typeof(DetailedGrassController), nameof(DetailedGrassController.LateUpdate), nameof(Before));
    }

    private static void Patch(Type type, string method, string before)
    {
        try
        {
            _harmony.Patch(AccessTools.Method(type, method),
                prefix: new HarmonyMethod(typeof(CullingOverride), before),
                finalizer: new HarmonyMethod(typeof(CullingOverride), nameof(After)));
        }
        catch (Exception ex) { Log.Error($"Hook {type.Name}.{method} failed; spectators or grass may be missing at the edges", ex); }
    }

    public static void Remove() { Rig = null; _crowd = null; _render = null; _forMonitor = false; _harmony?.UnpatchSelf(); _harmony = null; }

    private static Camera Cam() => Rig is { Active: true } ? Rig.MatchCamera : null;

    private static CrowdController _crowd;
    private static CrowdRenderIndirect _render;
    private static bool _forMonitor;

    public static void BeforeCrowd(CrowdController __instance)
    {
        _forMonitor = false;
        if (Rig is { Active: true, Monitor.Due: true })
        {
            if (_crowd != __instance || _render == null || _render.Pointer != __instance.m_crowdRender?.Pointer)
            {
                _crowd = __instance;
                _render = __instance.m_crowdRender?.TryCast<CrowdRenderIndirect>();
            }
            // The game's camera now selects for itself, which is also right for the monitor.
            if (_render != null) { _s.Set = false; _forMonitor = true; return; }
        }
        Before();
    }

    /// <summary>The monitor is drawn, the eyes are next: selects the spectators again, now for the player.</summary>
    public static void CrowdForEyes()
    {
        if (!_forMonitor) return;
        _forMonitor = false;
        Before();
        try { _render.UpdateRenderBuffers(0f, true); }
        finally { After(); }
    }

    public static void Before()
    {
        _s.Set = false;
        var c = Cam();
        if (c == null) return;
        var t = c.transform;
        Matrix4x4 natural = c.projectionMatrix * c.worldToCameraMatrix;
        _s = new State { Set = true, Pos = t.position, Rot = t.rotation, Fov = c.fieldOfView, Aspect = c.aspect, Near = c.nearClipPlane, Far = c.farClipPlane, Culling = c.cullingMatrix, Flat = c.orthographic, Off = !c.enabled };
        _s.OwnCulling = Different(natural, _s.Culling);
        Rig.CoverBothEyes(out var pos, out var rot, out float fov, out float aspect);
        if (_s.OwnCulling) c.ResetCullingMatrix();
        t.SetPositionAndRotation(pos, rot);
        if (_s.Flat) c.orthographic = false;
        if (_s.Off) c.enabled = true;       // between highlights; without it nobody would be in the stands
        c.fieldOfView = fov;
        c.aspect = aspect;
        c.nearClipPlane = 0.05f;
    }

    public static void After()
    {
        if (!_s.Set) return;
        _s.Set = false;
        var c = Cam();
        if (c == null) return;
        c.transform.SetPositionAndRotation(_s.Pos, _s.Rot);
        if (_s.Off) c.enabled = false;
        if (_s.Flat) c.orthographic = true;
        c.fieldOfView = _s.Fov;
        c.ResetAspect();
        c.nearClipPlane = _s.Near;
        c.farClipPlane = _s.Far;
        if (_s.OwnCulling) c.cullingMatrix = _s.Culling;
    }

    private static bool Different(in Matrix4x4 a, in Matrix4x4 b)
    {
        float d = Mathf.Abs(a.m00 - b.m00) + Mathf.Abs(a.m11 - b.m11) + Mathf.Abs(a.m03 - b.m03) + Mathf.Abs(a.m13 - b.m13) + Mathf.Abs(a.m22 - b.m22);
        return d > 0.01f;
    }
}
