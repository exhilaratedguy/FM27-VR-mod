using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using UnityEngine;

namespace FM27VR.Loader;

/// <summary>What the VR core needs from its host. The core lives in its own DLL so it can be reloaded during development.</summary>
public interface ICoreModule
{
    void Start();
    void Stop();
    string Command(string text);
}

[BepInPlugin(Guid, Name, Version)]
public sealed class Plugin : BasePlugin
{
    public const string Guid = "fm27vr", Name = "FM27 VR", Version = "1.1.0";

    public static Plugin Instance { get; private set; }
    public static string PluginDir { get; private set; }
    public static ManualLogSource Logger { get; private set; }
    public static ConfigFile Cfg { get; private set; }
    public static ICoreModule Core { get; private set; }

    private static string _corePath;

    public override void Load()
    {
        Instance = this;
        Logger = Log;
        Cfg = Config;
        PluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        _corePath = Path.Combine(PluginDir, "FM27VR.Core.dll");
        int port = Config.Bind("Development", "DevServerPort", 0, "0 = off. Local-only command port used while developing the mod.").Value;
        AddComponent<HostBehaviour>();
        if (port > 0) DevServer.Start(port);
        HostBehaviour.FirstTick = () => LoadCore(_corePath);
    }

    public static string LoadCore(string path)
    {
        UnloadCore();
        if (!File.Exists(path)) { Logger.LogWarning($"VR core not found: {path}"); return "core not found: " + path; }
        try
        {
            // Loaded from memory: the file on disk stays replaceable.
            var alc = new AssemblyLoadContext("FM27VR.Core." + DateTime.Now.Ticks);
            var asm = alc.LoadFromStream(new MemoryStream(File.ReadAllBytes(path)));
            CoreAssembly = asm;
            var type = asm.GetTypes().First(t => !t.IsAbstract && typeof(ICoreModule).IsAssignableFrom(t));
            Core = (ICoreModule)Activator.CreateInstance(type);
            Core.Start();
            return $"core started ({File.GetLastWriteTime(path):HH:mm:ss})";
        }
        catch (Exception ex) { Logger.LogError($"VR core failed to start: {ex}"); Core = null; return ex.ToString(); }
    }

    public static System.Reflection.Assembly CoreAssembly { get; private set; }

    public static void UnloadCore()
    {
        if (Core == null) return;
        try { Core.Stop(); } catch (Exception ex) { Logger.LogError($"VR core stop: {ex}"); }
        Core = null;
        HostBehaviour.ClearHandlers();
    }
}

/// <summary>The only type this mod registers with IL2CPP: forwards Unity's callbacks to plain .NET events.</summary>
public sealed class HostBehaviour : MonoBehaviour
{
    public HostBehaviour(IntPtr p) : base(p) { }

    public static HostBehaviour Instance;
    public static Action FirstTick;
    public static event Action Tick, LateTick, EndOfFrame, Quitting;
    private static int _errors;

    public static void ClearHandlers() { Tick = null; LateTick = null; EndOfFrame = null; Quitting = null; }

    private void Awake()
    {
        Instance = this;
        DontDestroyOnLoad(gameObject);
        gameObject.hideFlags = HideFlags.HideAndDontSave;
    }

    private void Start() => StartCoroutine(EndOfFrameLoop().WrapToIl2Cpp());

    private void Update()
    {
        if (FirstTick != null) { var f = FirstTick; FirstTick = null; Safe(f, "start"); }
        DevServer.Pump();
        Safe(Tick, "update");
    }

    private void LateUpdate() => Safe(LateTick, "late update");

    private IEnumerator EndOfFrameLoop()
    {
        var wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            Safe(EndOfFrame, "end of frame");
        }
    }

    private void OnApplicationQuit() { Safe(Quitting, "quit"); Plugin.UnloadCore(); }

    private static void Safe(Action a, string where)
    {
        if (a == null) return;
        try { a(); }
        catch (Exception ex) { if (_errors++ < 60) Plugin.Logger.LogError($"[{where}] {ex}"); }
    }
}
