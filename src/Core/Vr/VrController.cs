using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using FM27VR.Game;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;
using UnityEngine.Rendering;
using CameraList = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace FM27VR.Vr;

/// <summary>
/// Connects to the headset and drives every frame. One game frame = one headset frame:
///   Update                 OpenXR events, match detection, eye cameras on/off
///   begin of eye rendering xrWaitFrame and head poses (as late as possible), place the eyes, read the controllers
///   end of frame           (wait now if nothing was rendered) compose the layers, hand the frame over
/// xrBeginFrame / xrEndFrame run on Unity's render thread (see XrSession). Structure based on Vibelight Valley (MIT).
/// </summary>
public sealed class VrController
{
    private enum Phase { Waiting, Connecting, Running, Off }

    private Phase _phase = Phase.Waiting;
    private float _nextAttempt = 3f;
    private int _attempts, _errorsInARow;
    private volatile bool _connectDone, _steamVr, _stop;
    private XrBootstrap _connected;
    private Exception _connectError;
    private readonly string _dir;

    private XrSession _xr;
    private VrRig _rig;
    private Compositor _comp;
    private Interface _ui;
    private readonly MatchWatch _match = new();

    private readonly GpuTimer _gpu = new();
    private readonly Stopwatch _cpu = new();
    private double _cpuMs;

    private int _slot = -1, _slotFrame = -1;
    private bool _wantRecenter = true, _askedRecenter;      // asked: by the player, not because the headset was put on
    private (int w, int h) _eye;
    private int _aa = -1;
    private float _nextViewPoll, _statsAt;
    private long _lastWaits, _lastPictures;
    private double _lastWaitMs;
    private int _savedVSync = -1, _savedFps;
    private bool _savedRunInBackground, _wasActive;

    public VrController(string dir)
    {
        _dir = dir;
        PipelineHooks.BeginContext += OnBeginContext;
        RenderThread.Handler = OnRenderThread;
        new Thread(WatchSteamVr) { IsBackground = true, Name = "FM27VR SteamVR watch" }.Start();
    }

    /// <summary>Looks for a running SteamVR now and then, so that a normal flat session never starts it.</summary>
    private void WatchSteamVr()
    {
        int seen = 0;
        while (!_stop)
        {
            bool now = false;
            try
            {
                var p = Process.GetProcessesByName("vrserver");
                now = p.Length > 0;
                if (now && _runtime == null) _runtime = SteamVrRuntime(p[0]) ?? "";
                foreach (var x in p) x.Dispose();
            }
            catch { /* try again */ }
            seen = now ? seen + 1 : 0;
            _steamVr = seen >= 2;       // give a SteamVR that is just starting a moment
            Thread.Sleep(2000);
        }
    }

    private volatile string _runtime;

    /// <summary>
    /// SteamVR's OpenXR description file, next to the running server. Used for this game only, in case another program
    /// has made itself the PC's default OpenXR runtime.
    /// </summary>
    private static string SteamVrRuntime(Process server)
    {
        try
        {
            string bin = Path.GetDirectoryName(server.MainModule.FileName);
            string json = Path.GetFullPath(Path.Combine(bin, "..", "..", "steamxr_win64.json"));
            return File.Exists(json) ? json : null;
        }
        catch { return null; }
    }

    // ================================================================== lifecycle

    public void Update()
    {
        Log.Frame = Time.frameCount;
        Settings.Tick();
        switch (_phase)
        {
            case Phase.Waiting:
                if (Settings.Enabled.Value && Time.realtimeSinceStartup >= _nextAttempt && (_steamVr || !Settings.OnlyWithSteamVr.Value)) StartConnect();
                break;
            case Phase.Connecting:
                if (_connectDone) FinishConnect();
                break;
            case Phase.Running:
                RunningUpdate();
                break;
        }
    }

    /// <summary>Creating the OpenXR instance can take seconds, so it runs on its own thread.</summary>
    private void StartConnect()
    {
        if (!GfxDevice.Acquire()) { _phase = Phase.Off; Log.Error("VR is off: the game does not run on Direct3D 11"); return; }
        _attempts++;
        _phase = Phase.Connecting;
        _connectDone = false;
        if (_steamVr && !string.IsNullOrEmpty(_runtime) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("XR_RUNTIME_JSON")))
        {
            Environment.SetEnvironmentVariable("XR_RUNTIME_JSON", _runtime);
            Log.Info("OpenXR runtime for this game: " + _runtime);
        }
        if (_attempts <= 5) Log.Info($"SteamVR found, connecting to the headset (attempt {_attempts})");
        new Thread(() =>
        {
            try { _connected = XrBootstrap.Create(_dir, false); }
            catch (Exception ex) { _connectError = ex; }
            _connectDone = true;
        }) { IsBackground = true, Name = "FM27VR connect" }.Start();
    }

    private void FinishConnect()
    {
        if (_connectError != null)
        {
            Log.Limited("connect", 5, $"No headset yet: {_connectError.Message}");
            if (_attempts == 1) Log.Detail(_connectError.ToString());
            _connectError = null;
            Retry(5f);
            return;
        }
        var boot = _connected;
        _connected = null;
        try
        {
            if (boot.GraphicsRequirements.AdapterLuid != GfxDevice.Adapter.Luid)
                Log.Warn("The headset runs on a different graphics card than the game");
            _eye = EyeSize(boot.Views);
            _xr = XrSession.Create(boot, GfxDevice.Device, _eye);
            _rig = new VrRig(_eye.w, _eye.h, _match) { EyesNext = _xr.IssueBegin };
            _comp = new Compositor(_eye.w, _eye.h, _xr.ColorFormat);
            _ui = new Interface(_xr, _rig);
            _wantRecenter = true;
            _errorsInARow = 0;
            _aa = Settings.AntiAliasing.Value;
            _phase = Phase.Running;
            Log.Info($"VR running, eye size {_eye.w} x {_eye.h} (SteamVR recommends {boot.Views[0].RecommendedImageRectWidth} x {boot.Views[0].RecommendedImageRectHeight})");
        }
        catch (Exception ex)
        {
            Log.Error("VR session setup failed", ex);
            TearDown();
            boot.Dispose();
            Retry(10f);
        }
    }

    private void Retry(float seconds)
    {
        _phase = Phase.Waiting;
        _nextAttempt = Time.realtimeSinceStartup + seconds;
    }

    /// <summary>What SteamVR recommends times RenderScale, never more pixels than MaxEyePixels.</summary>
    private static (int w, int h) EyeSize(XrViewConfigurationView[] v)
    {
        double w = Math.Max(v[0].RecommendedImageRectWidth, v[1].RecommendedImageRectWidth) * Settings.RenderScale.Value * Quality.Scale;
        double h = Math.Max(v[0].RecommendedImageRectHeight, v[1].RecommendedImageRectHeight) * Settings.RenderScale.Value * Quality.Scale;
        double over = w * h / (Math.Max(500000, Settings.MaxEyePixels.Value) * (double)(Quality.Scale * Quality.Scale));
        if (over > 1) { w /= Math.Sqrt(over); h /= Math.Sqrt(over); }
        return (Math.Clamp((int)w, 256, (int)v[0].MaxImageRectWidth) & ~7, Math.Clamp((int)h, 256, (int)v[0].MaxImageRectHeight) & ~7);
    }

    private void CheckEyeSize()
    {
        if (Time.realtimeSinceStartup < _nextViewPoll) return;
        _nextViewPoll = Time.realtimeSinceStartup + 1f;
        var want = EyeSize(_xr.Boot.QueryViews());
        if (want == _eye && _aa == Settings.AntiAliasing.Value) return;
        if (_slot >= 0 || !RenderThread.WaitForFence()) return;
        Log.Info($"Eye size {_eye.w} x {_eye.h} -> {want.w} x {want.h}");
        if (want != _eye) { _xr.ResizeEyes(want.w, want.h); _comp.Resize(want.w, want.h); }
        _rig.Resize(want.w, want.h);
        _eye = want;
        _aa = Settings.AntiAliasing.Value;
    }

    /// <summary>The headset sets the pace: no monitor sync, no frame limit, and keep running without window focus.</summary>
    private void Pace(bool vr)
    {
        if (vr)
        {
            if (_savedVSync < 0)
            {
                _savedVSync = QualitySettings.vSyncCount;
                _savedFps = Application.targetFrameRate;
                _savedRunInBackground = Application.runInBackground;
                Log.Detail($"Game pacing was vsync={_savedVSync} limit={_savedFps} background={_savedRunInBackground} interval={OnDemandRendering.renderFrameInterval}");
                if (Screen.fullScreenMode == FullScreenMode.ExclusiveFullScreen)
                {
                    Log.Info("Exclusive full screen does not work with VR; switching to a borderless window");
                    Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
                }
            }
            // The game sets these again when screens change.
            if (QualitySettings.vSyncCount != 0) { _savedVSync = QualitySettings.vSyncCount; QualitySettings.vSyncCount = 0; }
            if (Application.targetFrameRate != -1) { _savedFps = Application.targetFrameRate; Application.targetFrameRate = -1; }
            if (OnDemandRendering.renderFrameInterval != 1) OnDemandRendering.renderFrameInterval = 1;
            if (!Application.runInBackground) Application.runInBackground = true;
        }
        else if (_savedVSync >= 0)
        {
            QualitySettings.vSyncCount = _savedVSync;
            Application.targetFrameRate = _savedFps;
            Application.runInBackground = _savedRunInBackground;
            _savedVSync = -1;
        }
    }

    private float _nextAwake;

    /// <summary>
    /// VR controllers do not count as input for Windows. When it switches the monitor off, the game's window waits up to
    /// a tenth of a second per picture, and so would the headset.
    /// </summary>
    private void KeepMonitorOn()
    {
        if (!Seen || Time.realtimeSinceStartup < _nextAwake) return;
        _nextAwake = Time.realtimeSinceStartup + 30f;
        Win32.SetThreadExecutionState(0x3);     // ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED: restarts the idle timers once
    }

    private bool Seen => _xr.State is XrSessionState.Visible or XrSessionState.Focused;

    private void RunningUpdate()
    {
        _cpu.Restart();
        Phases.Main(Phases.P.Between);
        if (!_xr.PollEvents())
        {
            Log.Info("The headset connection ended; the game continues on the monitor");
            TearDown();
            Retry(12f);
            return;
        }
        if (_xr.RecenterRequested) { _xr.RecenterRequested = false; _wantRecenter = true; }
        if (_ui.RecenterWanted) { _ui.RecenterWanted = false; _wantRecenter = _askedRecenter = true; }
        Hotkeys();
        Pace(_xr.Running);
        KeepMonitorOn();
        CheckEyeSize();
        if (_slot < 0) _ui.EnsureSize();
        _rig.NewFrame();
        _match.Update(_rig.Active);
        _rig.Prepare(_xr.Running && Seen && _rig.HasOrigin);
        StadiumLook.Update(_rig.Active);
        Stats();
    }

    private readonly bool[] _keys = new bool[4];

    /// <summary>For playing with mouse and keyboard: Ctrl+F9 recentre, Ctrl+F10 panel, Ctrl+F11 controls card, Ctrl+F12 monitor.</summary>
    private void Hotkeys()
    {
        bool ctrl = Win32.GetAsyncKeyState(0x11) < 0 && Win32.GameHasFocus;
        if (Pressed(0, ctrl && Win32.GetAsyncKeyState(0x78) < 0)) _wantRecenter = _askedRecenter = true;
        if (Pressed(1, ctrl && Win32.GetAsyncKeyState(0x79) < 0)) _ui.PanelWanted = !_ui.PanelWanted;
        if (Pressed(2, ctrl && Win32.GetAsyncKeyState(0x7A) < 0)) { if (_ui.HelpOpen) _ui.CloseHelp(); else _ui.HelpOpen = true; }
        if (Pressed(3, ctrl && Win32.GetAsyncKeyState(0x7B) < 0)) _ui.ToggleMonitor();
    }

    private bool Pressed(int i, bool down) { bool p = down && !_keys[i]; _keys[i] = down; return p; }

    // ================================================================== frame

    private bool InFrameLoop => _phase == Phase.Running && _xr != null && _xr.Running;

    private void OnBeginContext(CameraList cams)
    {
        if (!InFrameLoop || !_rig.Active || _slotFrame == Time.frameCount) return;
        int id = _rig.Eyes[0].GetInstanceID();
        for (int i = 0; i < cams.Count; i++)
        {
            var c = cams[i];
            if (c == null || c.GetInstanceID() != id) continue;
            try { WaitAndBegin(true); } catch (Exception ex) { Failed("frame start", ex); }
            return;
        }
    }

    private void WaitAndBegin(bool world)
    {
        if (_slot >= 0)
        {
            // A frame that was never finished; the headset would stall without its end.
            ref FrameRecord stale = ref _xr.Frame(_slot);
            stale.SubmitProjection = false;
            stale.QuadCount = 0;
            _xr.IssueEnd(_slot);
            Log.Limited("flush", 5, $"Finished a left-over headset frame (from game frame {stale.UnityFrame})");
        }
        _slotFrame = Time.frameCount;
        Phases.Main(Phases.P.Logic);
        _cpu.Stop();
        _slot = _xr.WaitFrame(out var rec);
        _cpu.Start();
        Phases.Main(Phases.P.Rest);
        if (_slot < 0) return;

        if (rec.PosesValid && _wantRecenter && _xr.LocateHead(rec.DisplayTime, out var head))
        {
            _rig.Recenter(head, null);
            _ui.Straighten(_askedRecenter);
            _wantRecenter = _askedRecenter = false;
        }
        rec.UnityFrame = Time.frameCount;
        rec.SubmitProjection = world && rec.PosesValid && rec.ShouldRender && _rig.HasOrigin;
        if (world && rec.PosesValid) _rig.ApplyViews(ref rec.View0, ref rec.View1);
        _xr.Store(_slot, rec);
        if (!world || !_rig.Monitor.Due) _xr.IssueBegin();      // otherwise as soon as the monitor's picture is drawn
        try
        {
            _xr.Input?.Update(rec.DisplayTime);
            if (_rig.HasOrigin) _ui.Input(_xr.Input, _rig.Active, _match.FlatPage);
        }
        catch (Exception ex) { Failed("controllers", ex); }
    }

    public void EndOfFrame()
    {
        if (!InFrameLoop) return;
        Phases.Main(Phases.P.Eyes);
        try
        {
            if (_slotFrame != Time.frameCount) WaitAndBegin(false);
            if (_slot < 0) return;
            ref FrameRecord f = ref _xr.Frame(_slot);
            try
            {
                if (f.SubmitProjection) _comp.SubmitEyes(ref f, _rig);
                _ui.Compose(ref f, f.SubmitProjection, _rig.MainCameraStripped);
                if (f.SubmitProjection && _rig.MainCameraStripped && Settings.MirrorToDesktop.Value && _ui.Screen.Direct) _comp.Mirror(_rig.Targets[0], _ui.Picture);
            }
            finally
            {
                _xr.IssueEnd(_slot);
                _slot = -1;
            }
            Phases.Main(Phases.P.Rest);
            _cpuMs += _cpu.Elapsed.TotalMilliseconds;
            _errorsInARow = 0;
        }
        catch (Exception ex) { Failed("frame end", ex); }
    }

    /// <summary>Render thread: no game objects here.</summary>
    private void OnRenderThread(RenderThread.Op op, int slot)
    {
        var xr = _xr;
        if (xr == null) return;
        if (op == RenderThread.Op.BeginFrame) { Phases.Render(Phases.P.RtIdle); xr.RT_BeginFrame(slot); Phases.Render(Phases.P.RtBegin); _gpu.Begin(GfxDevice.Device, GfxDevice.Context); }
        else if (op == RenderThread.Op.CaptureWindow) _ui?.Screen.RT_Capture(GfxDevice.Context);
        else if (op == RenderThread.Op.EndFrame)
        {
            _gpu.End(GfxDevice.Context);
            Phases.Render(Phases.P.RtEyes);
            xr.RT_EndFrame(slot, GfxDevice.Context);
            Phases.Render(Phases.P.RtEnd);
            _ui?.Coverage.RT_Tick(GfxDevice.Device, GfxDevice.Context);
        }
    }

    /// <summary>One bad frame is skipped; if every frame fails, VR ends and the game continues flat.</summary>
    private void Failed(string where, Exception ex)
    {
        Log.Limited("err " + where, 15, $"{where}: {ex}", 'E');
        if (++_errorsInARow < 200) return;
        Log.Error("VR is switched off after repeated errors. The game continues on the monitor.");
        TearDown();
        _phase = Phase.Off;
    }

    public string StatsLine { get; private set; } = "";

    private void Stats()
    {
        float now = Time.realtimeSinceStartup;
        if (now < _statsAt) return;
        const float every = 5f;
        long n = _xr.Waits - _lastWaits;
        double wait = n > 0 ? (_xr.WaitMsTotal - _lastWaitMs) / n : 0;
        var gpu = _gpu.Take();
        double fps = n / (every + now - _statsAt);
        bool live = _rig.Active && !_match.FlatPage;     // the 2D pitch costs extra, but nothing moves around the player then
        double reached = Quality.Reached(fps, _xr.LastPredictedPeriod / 1e6);
        if (live && _wasActive && !_rig.Monitor.Ease(reached)) Quality.Judge(gpu.avg, fps);     // the monitor gives way first
        _wasActive = live;
        double cpu = _cpuMs / Math.Max(1, n); _cpuMs = 0;
        StatsLine = $"{fps:F1} fps, gpu {gpu.avg:F1} (max {gpu.max:F1}) ms, cpu {cpu:F1} ms, headset period {_xr.LastPredictedPeriod / 1e6:F1} ms, spare {wait:F1} ms, {_xr.State}, stadium={_rig.Active} shown=[{_ui.LastShown}] cover={_ui.CoverFraction:F2} failed={_xr.EndFailures} discarded={_xr.Discarded} monitor={(_rig.Monitor.Pictures - _lastPictures) / (every + now - _statsAt):F0}/s";
        _lastPictures = _rig.Monitor.Pictures;
        _statsAt = now + every;
        _lastWaits = _xr.Waits; _lastWaitMs = _xr.WaitMsTotal;
        StatsLine += "\n  " + Phases.Take();
        Log.Detail(StatsLine);
        GfxDevice.CheckRemoved("stats");
    }

    public void TearDown()
    {
        _phase = Phase.Off;
        try
        {
            _match.ShowOwnFigure();
            StadiumLook.Update(false);
            if (_slot >= 0) { _xr?.IssueEnd(_slot); _slot = -1; }
            RenderThread.WaitForFence();
            _xr?.Dispose();
            _ui?.Destroy();
            _rig?.Destroy();
            _comp?.Destroy();
            _gpu.Destroy();
            Pace(false);
        }
        catch (Exception ex) { Log.Error("Ending VR", ex); }
        _ui = null; _xr = null; _rig = null; _comp = null;
        _slot = -1;
    }

    public void Stop()
    {
        _stop = true;
        PipelineHooks.BeginContext -= OnBeginContext;
        if (_xr != null) TearDown();
        RenderThread.Handler = null;
        _phase = Phase.Off;
    }

    // ================================================================== development commands

    public string Command(string text)
    {
        int sp = text.IndexOf(' ');
        string cmd = sp < 0 ? text : text[..sp], arg = sp < 0 ? "" : text[(sp + 1)..];
        if (cmd == "set") return Settings.SetText(arg);
        if (cmd == "status") return $"phase={_phase} steamvr={_steamVr} world={_match.WorldReady} spot={_match.SpotKnown}\n{StatsLine}\ndt={Time.smoothDeltaTime * 1000:F1} ms";
        if (_phase != Phase.Running) return "VR is not running: " + _phase;
        switch (cmd)
        {
            case "geo": return _ui.Geometry();
            case "recenter": _wantRecenter = true; _askedRecenter = arg != "auto"; return "ok";
            case "panel": _ui.PanelWanted = arg != "off"; return "ok";
            case "help": _ui.HelpOpen = arg != "off"; return "ok";
            case "keyboard": _ui.KeyboardOpen = arg != "off"; return "ok";
            case "say": _ui.Say(arg, 10f); return "ok";
            case "place": _rig.PlaceAtSpot(); return "ok";
            case "features":
                var sb = new StringBuilder();
                foreach (var f in PipelineHooks.Features()) sb.AppendLine($"{f.name} ({f.GetIl2CppType().Name}) active={f.isActive}");
                return sb.ToString();
            default: return "?";
        }
    }
}
