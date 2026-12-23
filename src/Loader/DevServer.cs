using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Threading;

namespace FM27VR.Loader;

/// <summary>
/// Development aid, off unless Development.DevServerPort is set. Listens on 127.0.0.1 only. One command per line:
///   reload [core.dll] | unload | run script.dll [args] | core text
/// Commands run on Unity's main thread; the reply ends with a line containing only "\0".
/// </summary>
internal static class DevServer
{
    private sealed class Job { public string Text; public string Reply; public readonly ManualResetEventSlim Done = new(); }
    private static readonly ConcurrentQueue<Job> Jobs = new();

    public static void Start(int port)
    {
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start();
        new Thread(() => { while (true) { var c = l.AcceptTcpClient(); new Thread(() => Serve(c)) { IsBackground = true }.Start(); } }) { IsBackground = true, Name = "FM27VR dev" }.Start();
        Plugin.Logger.LogInfo($"Dev server on 127.0.0.1:{port}");
    }

    private static void Serve(TcpClient c)
    {
        try
        {
            using (c)
            using (var r = new StreamReader(c.GetStream(), new UTF8Encoding(false)))
            using (var w = new StreamWriter(c.GetStream(), new UTF8Encoding(false)))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    var j = new Job { Text = line };
                    Jobs.Enqueue(j);
                    if (!j.Done.Wait(120000)) j.Reply = "TIMEOUT (main thread busy)";
                    w.Write(j.Reply); w.Write("\n\0\n"); w.Flush();
                }
            }
        }
        catch (IOException) { }
    }

    public static void Pump()
    {
        while (Jobs.TryDequeue(out var j))
        {
            try { j.Reply = Execute(j.Text) ?? "ok"; }
            catch (Exception ex) { j.Reply = "EXCEPTION " + (ex is TargetInvocationException t ? t.InnerException : ex); }
            j.Done.Set();
        }
    }

    private static string Execute(string text)
    {
        var parts = text.Split('|');
        switch (parts[0].Trim())
        {
            case "ping": return "pong";
            case "reload": return Plugin.LoadCore(parts.Length > 1 ? parts[1] : Path.Combine(Plugin.PluginDir, "FM27VR.Core.dll"));
            case "unload": Plugin.UnloadCore(); return "unloaded";
            case "core": return Plugin.Core == null ? "no core" : Plugin.Core.Command(string.Join("|", parts.Skip(1)));
            case "run":
                var alc = new AssemblyLoadContext("script" + DateTime.Now.Ticks);
                alc.Resolving += (_, n) => Plugin.CoreAssembly != null && n.Name == "FM27VR.Core" ? Plugin.CoreAssembly : null;
                var asm = alc.LoadFromStream(new MemoryStream(File.ReadAllBytes(parts[1])));
                var m = asm.GetTypes().Select(t => t.GetMethod("Run", BindingFlags.Static | BindingFlags.Public)).First(x => x != null);
                return m.Invoke(null, new object[] { parts.Length > 2 ? string.Join("|", parts.Skip(2)) : "" })?.ToString();
            default: return "unknown command";
        }
    }
}
