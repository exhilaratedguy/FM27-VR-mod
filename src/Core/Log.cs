using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace FM27VR;

/// <summary>
/// Thread-safe log file next to the plugin. Flushed on every line so the tail survives a crash, and safe to call from
/// the render thread (it never touches game objects). Info and above also go to the BepInEx log.
/// Based on the logger of Vibelight Valley (MIT).
/// </summary>
public static class Log
{
    private static readonly object Sync = new();
    private static StreamWriter _writer;
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static BepInEx.Logging.ManualLogSource _bep;
    private static int _mainThreadId;
    private static readonly ConcurrentDictionary<string, int> Throttle = new();

    /// <summary>Unity frame number, updated by the main thread every frame.</summary>
    public static volatile int Frame;
    public static bool VerboseEnabled;
    public static string LogPath { get; private set; }

    public static void Init(string dir, BepInEx.Logging.ManualLogSource bep)
    {
        _bep = bep;
        _mainThreadId = Environment.CurrentManagedThreadId;
        Directory.CreateDirectory(dir);
        LogPath = Path.Combine(dir, "fm27vr.log");
        try { if (File.Exists(LogPath)) File.Copy(LogPath, Path.Combine(dir, "fm27vr.previous.log"), true); } catch { /* not important */ }
        try
        {
            var fs = new FileStream(LogPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
        }
        catch (Exception ex) { bep?.LogWarning($"Cannot write {LogPath}: {ex.Message}"); }
        Info($"==== FM27 VR log opened {DateTime.Now:yyyy-MM-dd HH:mm:ss} ====");
    }

    public static void Close()
    {
        lock (Sync) { try { _writer?.Dispose(); } catch { } _writer = null; }
    }

    private static void Write(char level, string msg, bool mirror)
    {
        string thread = Environment.CurrentManagedThreadId == _mainThreadId ? "main" : $"t{Environment.CurrentManagedThreadId}";
        string line = $"{DateTime.Now:HH:mm:ss.fff} +{Clock.ElapsedMilliseconds,8} [{thread,-5}] f{Frame,-7} {level} {msg}";
        lock (Sync) { try { _writer?.WriteLine(line); } catch { /* disk full etc. */ } }
        if (!mirror || _bep == null) return;
        try
        {
            switch (level)
            {
                case 'E': _bep.LogError(msg); break;
                case 'W': _bep.LogWarning(msg); break;
                default: _bep.LogInfo(msg); break;
            }
        }
        catch { /* never let logging break the game */ }
    }

    public static void Verbose(string msg) { if (VerboseEnabled) Write('V', msg, false); }
    public static void Info(string msg) => Write('I', msg, true);
    public static void Warn(string msg) => Write('W', msg, true);
    public static void Error(string msg) => Write('E', msg, true);
    public static void Error(string context, Exception ex) => Write('E', $"{context}: {ex}", true);

    /// <summary>File only: details that would clutter the BepInEx console.</summary>
    public static void Detail(string msg) => Write('I', msg, false);

    /// <summary>Logs at most <paramref name="max"/> times per key.</summary>
    public static void Limited(string key, int max, string msg, char level = 'W')
    {
        int n = Throttle.AddOrUpdate(key, 1, (_, v) => v + 1);
        if (n <= max) { if (level != 'V' || VerboseEnabled) Write(level, msg, level != 'V'); }
        else if (n == max + 1) Write(level, $"(further '{key}' messages suppressed)", false);
    }

    public static void Block(string title, string body) => Write('I', $"{title}:\n{body}", false);
}
