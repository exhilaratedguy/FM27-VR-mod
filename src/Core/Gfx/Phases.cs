using System.Diagnostics;
using System.Text;

namespace FM27VR.Gfx;

/// <summary>Where the time of a frame goes, averaged between two log lines. Marks are cheap; safe from both threads.</summary>
public static class Phases
{
    public enum P { Logic, Culling, Eyes, Rest, Between, RtBegin, RtEyes, RtCopy, RtEnd, RtIdle, Count }
    private static readonly double[] Sum = new double[(int)P.Count], Max = new double[(int)P.Count];
    private static readonly long[] N = new long[(int)P.Count];
    private static long _main, _render;

    private static void Add(P p, long from, long to)
    {
        if (from == 0) return;
        double ms = (to - from) * 1000.0 / Stopwatch.Frequency;
        int i = (int)p;
        Sum[i] += ms; N[i]++;
        if (ms > Max[i]) Max[i] = ms;
        if (ms > 150) Log.Limited("pause " + p, 60, $"Pause of {ms:F0} ms in {p}", 'I');
    }

    /// <summary>Main thread: the time since the previous main-thread mark belongs to this phase.</summary>
    public static void Main(P p) { long t = Stopwatch.GetTimestamp(); Add(p, _main, t); _main = t; }
    public static void Render(P p) { long t = Stopwatch.GetTimestamp(); Add(p, _render, t); _render = t; }

    public static string Take()
    {
        var sb = new StringBuilder();
        for (int i = 0; i < (int)P.Count; i++)
        {
            if (N[i] > 0) sb.Append($"{(P)i} {Sum[i] / N[i]:F1}/{Max[i]:F0} ");
            Sum[i] = Max[i] = 0; N[i] = 0;
        }
        return sb.ToString();
    }
}
