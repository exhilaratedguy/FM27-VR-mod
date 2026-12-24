using System;
using System.Collections.Generic;
using FM.Graphics.StadiumBuilder;
using FM27VR.Gfx;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FM27VR.Game;

/// <summary>
/// The stadium is made to be seen from the television gantry. While the player stands in it, three things are changed
/// (and put back when VR ends): the roof the game removes in front of its camera is shown, the orange sheen of the
/// grass at flat angles is turned down, and the crowd skips a preparation pass that only the switched-off lighting
/// effects use, which halves its cost.
/// </summary>
public static class StadiumLook
{
    private static bool _on;
    private static float _nextCheck;
    private static Stadium _stadium;
    private sealed class Stand { public StadiumStand Source; public Renderer Probe; public readonly List<(Renderer r, bool shadowOnly, int layer)> Shown = new(); }
    private static List<Stand> _stands;
    /// <summary>The match camera does not draw this layer, so what is shown again here stays out of its way and of the pitch-side monitor.</summary>
    private const int EyesOnly = 27;
    private static readonly List<(Material m, float v)> Sheen = new();
    private static readonly List<Material> Crowd = new();
    private static readonly int SheenId = Shader.PropertyToID("_FuzzyIntensity");
    private static int _recheck;

    public static void Update(bool on)
    {
        if (on != _on)
        {
            _on = on;
            if (on) { _recheck = 3; _nextCheck = 0f; } else Restore();
        }
        Quality.ApplyShadows(on);
        if (!on || Time.unscaledTime < _nextCheck) return;
        _nextCheck = Time.unscaledTime + 0.4f;
        if (_stadium == null) { _stadium = Object.FindAnyObjectByType<Stadium>(); _stands = null; if (_stadium == null) return; }
        Roof();
        if (_recheck <= 0) return;
        _recheck--;
        Grass();
        CrowdPass();
    }

    /// <summary>
    /// The game hides the roofs that would block its own camera (they keep only their shadow) and remembers what it hid
    /// per stand. That list is only read here: the game stops with an error if its list does not match its own calls.
    /// </summary>
    private static void Roof()
    {
        if (!Settings.ShowAllStands.Value) return;
        if (_stands == null)
        {
            _stands = new List<Stand>();
            var all = _stadium;
            foreach (var root in new[] { all.m_leftStandsRoot, all.m_topLeftStandsRoot, all.m_topStandsRoot, all.m_topRightStandsRoot, all.m_rightStandsRoot, all.m_bottomRightStandsRoot, all.m_bottomStandsRoot, all.m_bottomLeftStandsRoot })
                if (root != null)
                    foreach (var s in root.GetComponentsInChildren<StadiumStand>(true)) _stands.Add(new Stand { Source = s });
        }
        foreach (var s in _stands)
        {
            if (s.Source == null) continue;
            var hidden = s.Source.CullingModeMapping;
            if (hidden == null || hidden.Count == 0) { if (s.Shown.Count > 0) Forget(s); continue; }
            if (s.Probe != null && s.Probe.enabled && s.Probe.shadowCastingMode != ShadowCastingMode.ShadowsOnly) continue;
            Show(s, hidden);
        }
    }

    private static void Show(Stand s, Il2CppSystem.Collections.Generic.Dictionary<int, ICullFromCameraContainer.CullingMode> hidden)
    {
        int n = 0;
        Forget(s);
        foreach (var r in s.Source.RenderersToCull)
        {
            if (r == null || !hidden.ContainsKey(r.GetInstanceID())) continue;
            bool shadowOnly = r.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
            if (shadowOnly) r.shadowCastingMode = ShadowCastingMode.On;
            else if (!r.enabled) r.enabled = true;
            else continue;
            s.Shown.Add((r, shadowOnly, r.gameObject.layer));
            r.gameObject.layer = EyesOnly;
            s.Probe = r;
            n++;
        }
        foreach (var l in s.Source.FloodlightUpdatersToCull) if (l != null && !l.enabled) l.enabled = true;
        Log.Detail($"Roof shown again: {s.Source.name}, {n} parts");
    }

    private static void Forget(Stand s)
    {
        foreach (var (r, _, layer) in s.Shown) if (r != null) r.gameObject.layer = layer;
        s.Shown.Clear();
        s.Probe = null;
    }

    private static void HideAgain(Stand s)
    {
        if (s.Source == null || s.Shown.Count == 0) return;
        var shown = s.Shown.ToArray();
        Forget(s);
        var hidden = s.Source.CullingModeMapping;
        if (hidden == null || hidden.Count == 0) return;
        foreach (var (r, shadowOnly, _) in shown)
        {
            if (r == null || !hidden.ContainsKey(r.GetInstanceID())) continue;
            if (shadowOnly) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; else r.enabled = false;
        }
        foreach (var l in s.Source.FloodlightUpdatersToCull) if (l != null) l.enabled = false;
    }

    private static void Grass()
    {
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (r.gameObject.layer != 26) continue;
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || !m.HasProperty(SheenId) || Sheen.Exists(x => x.m == m)) continue;
                float v = m.GetFloat(SheenId);
                Sheen.Add((m, v));
                m.SetFloat(SheenId, Mathf.Min(v, 0.05f));
            }
        }
    }

    private static void CrowdPass()
    {
        if (!Settings.LightCrowd.Value) return;
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (m == null || m.shader == null || !m.shader.name.StartsWith("SI/Graphics/Crowd/", StringComparison.Ordinal) || !m.GetShaderPassEnabled("DepthNormals")) continue;
            m.SetShaderPassEnabled("DepthNormals", false);
            Crowd.Add(m);
        }
    }

    private static void Restore()
    {
        foreach (var (m, v) in Sheen) if (m != null) m.SetFloat(SheenId, v);
        Sheen.Clear();
        foreach (var m in Crowd) if (m != null) m.SetShaderPassEnabled("DepthNormals", true);
        Crowd.Clear();
        if (_stadium != null && _stands != null) foreach (var s in _stands) HideAgain(s);
        _stadium = null;
        _stands = null;
    }
}
