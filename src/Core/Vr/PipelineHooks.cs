using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using CameraList = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace FM27VR.Vr;

/// <summary>Unity's render pipeline callbacks as plain .NET events, installed once and removed cleanly.</summary>
public static class PipelineHooks
{
    public static event Action<CameraList> BeginContext, EndContext;
    public static event Action<Camera> BeginCamera, EndCamera;

    // IL2CPP holds these delegates; the managed references keep them alive.
    private static Il2CppSystem.Action<ScriptableRenderContext, CameraList> _bctx, _ectx;
    private static Il2CppSystem.Action<ScriptableRenderContext, Camera> _bcam, _ecam;

    public static void Install()
    {
        _bctx = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, CameraList>>(new Action<ScriptableRenderContext, CameraList>((_, l) => Safe(BeginContext, l, "begin context")));
        _ectx = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, CameraList>>(new Action<ScriptableRenderContext, CameraList>((_, l) => Safe(EndContext, l, "end context")));
        _bcam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(new Action<ScriptableRenderContext, Camera>((_, c) => Safe(BeginCamera, c, "begin camera")));
        _ecam = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(new Action<ScriptableRenderContext, Camera>((_, c) => Safe(EndCamera, c, "end camera")));
        RenderPipelineManager.add_beginContextRendering(_bctx);
        RenderPipelineManager.add_endContextRendering(_ectx);
        RenderPipelineManager.add_beginCameraRendering(_bcam);
        RenderPipelineManager.add_endCameraRendering(_ecam);
    }

    public static void Remove()
    {
        if (_bctx == null) return;
        RenderPipelineManager.remove_beginContextRendering(_bctx);
        RenderPipelineManager.remove_endContextRendering(_ectx);
        RenderPipelineManager.remove_beginCameraRendering(_bcam);
        RenderPipelineManager.remove_endCameraRendering(_ecam);
        _bctx = _ectx = null; _bcam = _ecam = null;
        BeginContext = null; EndContext = null; BeginCamera = null; EndCamera = null;
    }

    private static void Safe<T>(Action<T> a, T arg, string where)
    {
        if (a == null) return;
        try { a(arg); }
        catch (Exception ex) { Log.Limited(where, 10, $"{where}: {ex}", 'E'); }
    }

    /// <summary>The game's extra full-screen render passes (first renderer of the active URP asset).</summary>
    public static List<ScriptableRendererFeature> Features()
    {
        var list = new List<ScriptableRendererFeature>();
        var urp = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
        if (urp == null) return list;
        foreach (var d in urp.m_RendererDataList)
        {
            if (d == null || d.rendererFeatures == null) continue;
            foreach (var f in d.rendererFeatures) if (f != null) list.Add(f);
        }
        return list;
    }
}
