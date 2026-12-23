extern alias sysinterop;
using System;
using System.Runtime.InteropServices;

namespace FM27VR;

/// <summary>The few Windows calls the mod needs: thread id, window focus, mouse and keyboard.</summary>
public static unsafe class Win32
{
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
    [DllImport("user32.dll")] private static extern bool EnumWindows(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int> cb, IntPtr l);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, char* s, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT* inputs, int size);

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint Type;
        // MOUSEINPUT
        [FieldOffset(8)] public int Dx; [FieldOffset(12)] public int Dy; [FieldOffset(16)] public int MouseData; [FieldOffset(20)] public uint MouseFlags;
        // KEYBDINPUT
        [FieldOffset(8)] public ushort Vk; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint KeyFlags;
    }

    private static IntPtr _window;
    private static IntPtr _found;

    /// <summary>The game's main window.</summary>
    public static IntPtr GameWindow
    {
        get
        {
            if (_window != IntPtr.Zero && IsWindowVisible(_window)) return _window;
            _found = IntPtr.Zero;
            EnumWindows(&OnWindow, IntPtr.Zero);
            return _window = _found;
        }
    }

    // Plain UnmanagedCallersOnly is ambiguous with Unity's copy of the attribute, hence the alias (see RenderThread).
    [sysinterop::System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvStdcall) })]
    private static int OnWindow(IntPtr h, IntPtr l)
    {
        GetWindowThreadProcessId(h, out uint pid);
        if (pid != GetCurrentProcessId() || !IsWindowVisible(h)) return 1;
        char* name = stackalloc char[64];
        int n = GetClassName(h, name, 64);
        if (new string(name, 0, n) != "UnityWndClass") return 1;
        _found = h;
        return 0;
    }

    public static bool GameHasFocus => GetForegroundWindow() == GameWindow;

    /// <summary>Brings the game window to the front so it receives the pointer's clicks and key presses.</summary>
    public static bool FocusGame()
    {
        IntPtr w = GameWindow;
        if (w == IntPtr.Zero) return false;
        IntPtr fg = GetForegroundWindow();
        if (fg == w) return true;
        if (IsIconic(w)) ShowWindow(w, 9);
        uint me = GetCurrentThreadId(), other = GetWindowThreadProcessId(fg, out _);
        bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
        BringWindowToTop(w);
        SetForegroundWindow(w);
        if (attached) AttachThreadInput(me, other, false);
        if (GetForegroundWindow() == w) return true;
        // Windows only lets the thread that received the last input take the foreground: a neutral key press makes us that.
        Key(0xE8, true); Key(0xE8, false);
        SetForegroundWindow(w);
        return GetForegroundWindow() == w;
    }

    /// <summary>Puts the Windows cursor at a position given as a fraction of the game picture (0,0 = top left).</summary>
    public static void MoveCursor(float u, float v)
    {
        IntPtr w = GameWindow;
        if (w == IntPtr.Zero || !GetClientRect(w, out RECT r)) return;
        var p = new POINT { X = (int)(u * (r.R - 1) + 0.5f), Y = (int)(v * (r.B - 1) + 0.5f) };
        ClientToScreen(w, ref p);
        SetCursorPos(p.X, p.Y);
    }

    /// <summary>Where the Windows cursor is in the game picture; false when it is outside the game window.</summary>
    public static bool CursorUv(out float u, out float v)
    {
        u = v = 0f;
        IntPtr w = GameWindow;
        if (w == IntPtr.Zero || !GetClientRect(w, out RECT r) || r.R < 2 || r.B < 2 || !GetCursorPos(out POINT p)) return false;
        var o = new POINT();
        ClientToScreen(w, ref o);
        u = (p.X - o.X) / (float)(r.R - 1); v = (p.Y - o.Y) / (float)(r.B - 1);
        return u >= 0f && u <= 1f && v >= 0f && v <= 1f;
    }

    private static void Mouse(uint flags, int data = 0)
    {
        var i = new INPUT { Type = 0, MouseFlags = flags, MouseData = data };
        SendInput(1, &i, sizeof(INPUT));
    }

    public static void LeftButton(bool down) => Mouse(down ? 0x0002u : 0x0004u);
    public static void RightButton(bool down) => Mouse(down ? 0x0008u : 0x0010u);
    public static void Wheel(int delta) => Mouse(0x0800u, delta);

    public static void Key(ushort vk, bool down)
    {
        var i = new INPUT { Type = 1, Vk = vk, KeyFlags = down ? 0u : 2u };
        SendInput(1, &i, sizeof(INPUT));
    }

    public static void TypeChar(char c)
    {
        var i = new INPUT { Type = 1, Scan = c, KeyFlags = 4u };
        SendInput(1, &i, sizeof(INPUT));
        i.KeyFlags = 6u;
        SendInput(1, &i, sizeof(INPUT));
    }
}
