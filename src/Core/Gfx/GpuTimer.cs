using System;

namespace FM27VR.Gfx;

/// <summary>Measures how long the graphics card works on one frame. Render thread only.</summary>
public sealed unsafe class GpuTimer
{
    private const int N = 6;
    private readonly IntPtr[] _disjoint = new IntPtr[N], _start = new IntPtr[N], _end = new IntPtr[N];
    private readonly bool[] _pending = new bool[N];
    private int _i;
    private bool _open;
    public double TotalMs, MaxMs;
    public long Count;

    public void Begin(IntPtr device, IntPtr context)
    {
        if (_disjoint[0] == IntPtr.Zero)
            for (int k = 0; k < N; k++) { _disjoint[k] = D3D11.CreateQuery(device, 3); _start[k] = D3D11.CreateQuery(device, 2); _end[k] = D3D11.CreateQuery(device, 2); }
        for (int k = 0; k < N; k++) if (_pending[k]) Read(context, k);
        if (_pending[_i] || _open) return;
        D3D11.Begin(context, _disjoint[_i]);
        D3D11.End(context, _start[_i]);
        _open = true;
    }

    public void End(IntPtr context)
    {
        if (!_open) return;
        D3D11.End(context, _end[_i]);
        D3D11.End(context, _disjoint[_i]);
        _pending[_i] = true;
        _i = (_i + 1) % N;
        _open = false;
    }

    private struct Disjoint { public ulong Frequency; public int IsDisjoint; }

    private void Read(IntPtr context, int k)
    {
        Disjoint d; ulong a, b;
        if (!D3D11.GetData(context, _disjoint[k], &d, 16) || !D3D11.GetData(context, _start[k], &a, 8) || !D3D11.GetData(context, _end[k], &b, 8)) return;
        _pending[k] = false;
        if (d.IsDisjoint != 0 || b < a || d.Frequency == 0) return;
        double ms = (b - a) * 1000.0 / d.Frequency;
        TotalMs += ms; Count++;
        if (ms > MaxMs) MaxMs = ms;
    }

    /// <summary>Average and maximum since the last call.</summary>
    public (double avg, double max) Take()
    {
        var r = (Count > 0 ? TotalMs / Count : 0, MaxMs);
        TotalMs = MaxMs = 0; Count = 0;
        return r;
    }

    public void Destroy()
    {
        for (int k = 0; k < N; k++) { D3D11.Release(_disjoint[k]); D3D11.Release(_start[k]); D3D11.Release(_end[k]); _disjoint[k] = _start[k] = _end[k] = IntPtr.Zero; }
    }
}
