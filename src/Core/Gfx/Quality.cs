using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace FM27VR.Gfx;

/// <summary>
/// Keeps the stadium view at the headset's frame rate. Level 0 is what the settings ask for; each further level gives up
/// a little sharpness and shadow detail. The level only ever goes back up once, so the picture does not swing to and fro.
/// </summary>
public static class Quality
{
    public const int Last = 3;
    public static int Level { get; private set; }
    public static float Scale => Level switch { 1 => 0.9f, 2 => 0.8f, 3 => 0.65f, _ => 1f };

    private static double _minPeriodMs;
    private static int _slow, _easy;
    private static bool _triedUp;

    /// <summary>Called every few seconds with the averages of a stadium scene.</summary>
    public static void Judge(double gpuMs, double fps, double periodMs)
    {
        if (!Settings.AutoQuality.Value) { Level = 0; return; }
        if (periodMs > 5 && (_minPeriodMs <= 0 || periodMs < _minPeriodMs)) _minPeriodMs = periodMs;
        if (_minPeriodMs <= 0 || gpuMs <= 0) return;
        // SteamVR's own work and the video encoder of a wireless headset need the rest of the frame.
        bool heavy = gpuMs > _minPeriodMs - 1.5;
        bool missing = fps < 0.9 * 1000.0 / _minPeriodMs;
        _slow = heavy || (missing && Level == 0) ? _slow + 1 : 0;
        _easy = !missing && gpuMs < _minPeriodMs * 0.62 ? _easy + 1 : 0;
        if ((_slow >= 2 || gpuMs > _minPeriodMs * 1.35) && Level < Last) Change(+1, gpuMs, fps);
        else if (_easy >= 12 && Level > 0 && !_triedUp) { _triedUp = true; Change(-1, gpuMs, fps); }
    }

    private static void Change(int by, double gpuMs, double fps)
    {
        Level += by;
        _slow = _easy = 0;
        Log.Info($"Picture quality level {Level} of {Last} (0 = full): {fps:F0} fps, graphics card {gpuMs:F1} ms of {_minPeriodMs:F1} ms");
    }

    // ------------------------------------------------------------------ shadow settings of the game, only while VR shows the stadium

    private static UniversalRenderPipelineAsset _asset;
    private static bool _lights;
    private static int _cascades, _size, _applied = -1;

    public static void ApplyShadows(bool on)
    {
        int want = on ? (Level >= 1 ? 2 : 1) + (Settings.FloodlightShadows.Value ? 10 : 0) : -1;
        if (want == _applied && (_asset != null || want < 0)) return;
        if (_asset != null)
        {
            _asset.m_AdditionalLightShadowsSupported = _lights;
            _asset.shadowCascadeCount = _cascades;
            _asset.mainLightShadowmapResolution = _size;
            _asset = null;
        }
        _applied = want;
        if (!on) return;
        _asset = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
        if (_asset == null) return;
        _lights = _asset.m_AdditionalLightShadowsSupported;
        _cascades = _asset.shadowCascadeCount;
        _size = _asset.mainLightShadowmapResolution;
        if (!Settings.FloodlightShadows.Value) _asset.m_AdditionalLightShadowsSupported = false;
        if (Level >= 1)
        {
            _asset.shadowCascadeCount = System.Math.Min(2, _cascades);
            _asset.mainLightShadowmapResolution = System.Math.Min(2048, _size);
        }
    }
}
