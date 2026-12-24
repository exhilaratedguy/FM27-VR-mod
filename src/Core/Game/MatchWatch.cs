using System;
using System.Collections.Generic;
using FM.Match;
using FM.Match.Stadium;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FM27VR.Game;

/// <summary>Knows whether a 3D match is on screen and where the human manager's technical area is.</summary>
public sealed class MatchWatch
{
    public MatchPlaybackController Controller { get; private set; }
    public Camera MainCamera { get; private set; }
    public StadiumAPI Stadium { get; private set; }
    /// <summary>The stadium exists and can be shown.</summary>
    public bool WorldReady { get; private set; }
    /// <summary>
    /// The game shows a flat page instead of its 3D view: the overview between highlights (its camera is off then), or
    /// the 2D pitch. The stadium around the player stays, and the page belongs on the big screen.
    /// </summary>
    public bool FlatPage { get; private set; }

    // Technical area
    public Vector3 Spot { get; private set; }           // where the manager stands, on the grass
    public float PitchYaw { get; private set; } = 90f;  // direction from the spot towards the pitch
    public bool SpotKnown { get; private set; }
    /// <summary>Counts changes of the spot: the usual place is assumed until the match puts the managers on the grass.</summary>
    public int SpotVersion { get; private set; }
    private bool _spotReal;
    private float _readySince;

    private float _nextLook, _nextManagers;
    private Manager _me;
    private readonly List<Renderer> _hidden = new();
    private readonly HashSet<int> _hiddenIds = new();

    public void Update(bool vrActive)
    {
        float now = Time.unscaledTime;
        if (Controller == null || MainCamera == null || Stadium == null)
        {
            if (now >= _nextLook)
            {
                _nextLook = now + 0.5f;
                Controller = Object.FindAnyObjectByType<MatchPlaybackController>();
                MainCamera = null; Stadium = null;
                if (Controller != null)
                {
                    var c = Camera.main;
                    if (c != null && c.transform.IsChildOf(Controller.transform)) MainCamera = c;
                    Stadium = Object.FindAnyObjectByType<StadiumAPI>();
                }
            }
        }
        bool ready = Controller != null && MainCamera != null && Stadium != null && Stadium.HasInitialised();
        FlatPage = ready && (!MainCamera.isActiveAndEnabled || MainCamera.orthographic);
        // Before the managers are in place a missing camera means loading.
        if (FlatPage && !SpotKnown) ready = false;
        if (ready != WorldReady)
        {
            WorldReady = ready;
            Log.Info(ready ? "Match world ready" : "Match world gone");
            _readySince = now;
            if (!ready) { SpotKnown = _spotReal = false; _me = null; _hidden.Clear(); _hiddenIds.Clear(); }
        }
        if (!WorldReady) return;

        if (now >= _nextManagers)
        {
            _nextManagers = now + 0.5f;
            FindManager();
            if (vrActive && !Settings.ShowManager.Value) HideOwnFigure();
        }
        if (!vrActive || Settings.ShowManager.Value) ShowOwnFigure();
    }

    private void FindManager()
    {
        if (_me == null)
        {
            Manager any = null;
            foreach (var m in Object.FindObjectsByType<Manager>(FindObjectsSortMode.None))
            {
                any = m;
                if (m.m_isHuman) { _me = m; break; }
            }
            if (_me == null && any != null && !_spotReal) SetSpot(any.transform.position); // watching other teams
        }
        if (_me != null && !_spotReal) SetSpot(_me.transform.position);
        if (!SpotKnown && Time.unscaledTime - _readySince > 1f) Take(new Vector3(-35.6f, 0f, -3.1f), "usual place, until the managers are on the grass");
    }

    private void SetSpot(Vector3 manager)
    {
        // Managers appear at the origin until the match places them.
        if (Mathf.Abs(manager.x) < 25f) return;
        _spotReal = true;
        // When VR connects during a match, the manager may be sitting on the bench: stay in front of it.
        manager.x = Mathf.Clamp(manager.x, -36.4f, 36.4f);
        Take(manager, "manager stands here");
    }

    private void Take(Vector3 p, string why)
    {
        Spot = new Vector3(p.x, 0f, p.z);
        PitchYaw = p.x < 0 ? 90f : 270f;
        SpotKnown = true;
        SpotVersion++;
        Log.Info($"Technical area at {Spot}: {why}");
    }

    private void HideOwnFigure()
    {
        if (_me == null) return;
        foreach (var r in _me.GetComponentsInChildren<Renderer>(true))
        {
            if (!_hiddenIds.Add(r.GetInstanceID())) continue;
            if (r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            _hidden.Add(r);
        }
    }

    public void ShowOwnFigure()
    {
        if (_hiddenIds.Count == 0) return;
        foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
        _hidden.Clear();
        _hiddenIds.Clear();
    }
}
