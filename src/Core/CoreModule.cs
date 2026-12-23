using System.IO;
using FM27VR.Loader;
using FM27VR.Vr;

namespace FM27VR;

/// <summary>Entry point: created by the loader plugin after the game's first frame.</summary>
public sealed class CoreModule : ICoreModule
{
    private VrController _vr;
    private UnityEngine.Application.LogCallback _gameLog;

    public void Start()
    {
        Log.Init(Path.Combine(Plugin.PluginDir, "logs"), Plugin.Logger);
        Settings.Init(Plugin.Cfg);
        Log.Info($"FM27 VR {Plugin.Version}, game {UnityEngine.Application.version}, Unity {UnityEngine.Application.unityVersion}, {UnityEngine.SystemInfo.graphicsDeviceName}");
        if (!Settings.Enabled.Value) { Log.Info("VR is switched off in the settings file"); return; }
        // The game closes itself after any script error, with a message box that cannot be seen in the headset.
        _gameLog = (System.Action<string, string, UnityEngine.LogType>)OnGameLog;
        UnityEngine.Application.add_logMessageReceived(_gameLog);
        PipelineHooks.Install();
        CullingOverride.Install();
        _vr = new VrController(Plugin.PluginDir);
        HostBehaviour.Tick += _vr.Update;
        HostBehaviour.EndOfFrame += _vr.EndOfFrame;
    }

    private static void OnGameLog(string text, string stack, UnityEngine.LogType type)
    {
        if (type == UnityEngine.LogType.Exception) Log.Limited("game", 20, $"The game reported an error: {text}\n{stack}", 'E');
    }

    public void Stop()
    {
        if (_gameLog != null) UnityEngine.Application.remove_logMessageReceived(_gameLog);
        _gameLog = null;
        if (_vr != null)
        {
            HostBehaviour.Tick -= _vr.Update;
            HostBehaviour.EndOfFrame -= _vr.EndOfFrame;
            _vr.Stop();
            _vr = null;
            CullingOverride.Remove();
            PipelineHooks.Remove();
        }
        Log.Close();
    }

    public string Command(string text) => _vr == null ? "VR is off" : _vr.Command(text);
}
