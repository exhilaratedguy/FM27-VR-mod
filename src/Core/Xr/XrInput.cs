using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FM27VR.Xr;

[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionSetCreateInfo { public int Type; public void* Next; public fixed byte Name[64]; public fixed byte LocalizedName[128]; public uint Priority; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionCreateInfo { public int Type; public void* Next; public fixed byte Name[64]; public int ActionType; public uint CountSubactionPaths; public ulong* SubactionPaths; public fixed byte LocalizedName[128]; }
[StructLayout(LayoutKind.Sequential)] public struct XrActionSuggestedBinding { public ulong Action, Binding; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrInteractionProfileSuggestedBinding { public int Type; public void* Next; public ulong InteractionProfile; public uint Count; public XrActionSuggestedBinding* Bindings; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrSessionActionSetsAttachInfo { public int Type; public void* Next; public uint Count; public ulong* ActionSets; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionSpaceCreateInfo { public int Type; public void* Next; public ulong Action, SubactionPath; public XrPosef PoseInActionSpace; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionStateGetInfo { public int Type; public void* Next; public ulong Action, SubactionPath; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionStateBoolean { public int Type; public void* Next; public uint Current, Changed; public long LastChange; public uint IsActive; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionStateFloat { public int Type; public void* Next; public float Current; public uint Changed; public long LastChange; public uint IsActive; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionStateVector2f { public int Type; public void* Next; public float X, Y; public uint Changed; public long LastChange; public uint IsActive; }
[StructLayout(LayoutKind.Sequential)] public struct XrActiveActionSet { public ulong ActionSet, SubactionPath; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrActionsSyncInfo { public int Type; public void* Next; public uint Count; public XrActiveActionSet* Active; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrInteractionProfileState { public int Type; public void* Next; public ulong InteractionProfile; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrHapticActionInfo { public int Type; public void* Next; public ulong Action, SubactionPath; }
[StructLayout(LayoutKind.Sequential)] public unsafe struct XrHapticVibration { public int Type; public void* Next; public long Duration; public float Frequency, Amplitude; }

/// <summary>One controller, sampled once per frame.</summary>
public struct HandState
{
    public bool PoseValid;
    public XrPosef Aim;                 // LOCAL space, -Z points along the pointer
    public float Trigger, Grip, StickX, StickY;
    public bool Primary, Secondary;     // A/B on the right, X/Y on the left
    public bool StickClick;
}

/// <summary>
/// OpenXR actions for both controllers. Bindings are suggested for the PICO 4 (Ultra) controllers and for the common
/// alternatives; SteamVR picks the profile that fits the connected controllers (PICO's driver identifies as Touch-compatible).
/// </summary>
public sealed unsafe class XrInput
{
    public readonly HandState[] Hands = new HandState[2];   // 0 = left, 1 = right
    public string LeftProfile { get; private set; } = "none";
    public string RightProfile { get; private set; } = "none";

    private readonly ulong _instance, _session, _localSpace;
    private ulong _set, _aim, _trigger, _grip, _stick, _primary, _secondary, _stickClick, _haptic;
    private readonly ulong[] _handPath = new ulong[2];
    private readonly ulong[] _aimSpace = new ulong[2];

    private static delegate* unmanaged[Stdcall]<ulong, byte*, ulong*, XrResult> _stringToPath;
    private static delegate* unmanaged[Stdcall]<ulong, ulong, uint, uint*, byte*, XrResult> _pathToString;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionSetCreateInfo*, ulong*, XrResult> _createActionSet;
    private static delegate* unmanaged[Stdcall]<ulong, XrResult> _destroyActionSet;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionCreateInfo*, ulong*, XrResult> _createAction;
    private static delegate* unmanaged[Stdcall]<ulong, XrInteractionProfileSuggestedBinding*, XrResult> _suggest;
    private static delegate* unmanaged[Stdcall]<ulong, XrSessionActionSetsAttachInfo*, XrResult> _attach;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionSpaceCreateInfo*, ulong*, XrResult> _createActionSpace;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionsSyncInfo*, XrResult> _sync;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateBoolean*, XrResult> _getBool;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateFloat*, XrResult> _getFloat;
    private static delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateVector2f*, XrResult> _getVec2;
    private static delegate* unmanaged[Stdcall]<ulong, ulong, XrInteractionProfileState*, XrResult> _getProfile;
    private static delegate* unmanaged[Stdcall]<ulong, XrHapticActionInfo*, XrHapticVibration*, XrResult> _applyHaptic;

    private const int Boolean = 1, Float = 2, Vector2 = 3, Pose = 4, Vibration = 100;

    public XrInput(ulong instance, ulong session, ulong localSpace)
    {
        _instance = instance; _session = session; _localSpace = localSpace;
        LoadFunctions();
        _handPath[0] = Path("/user/hand/left");
        _handPath[1] = Path("/user/hand/right");

        var sci = new XrActionSetCreateInfo { Type = 28 };
        XrStr.Write(sci.Name, 64, "fm27vr");
        XrStr.Write(sci.LocalizedName, 128, "FM27 VR");
        ulong set = 0;
        XrApi.Check(_createActionSet(_instance, &sci, &set), "xrCreateActionSet");
        _set = set;

        _aim = Action("aim", "Pointer", Pose);
        _trigger = Action("click", "Click", Float);
        _grip = Action("grip", "Grip", Float);
        _stick = Action("stick", "Scroll, walk and turn", Vector2);
        _primary = Action("primary", "A / X button", Boolean);
        _secondary = Action("secondary", "B / Y button", Boolean);
        _stickClick = Action("stick_click", "Stick click", Boolean);
        _haptic = Action("haptic", "Vibration", Vibration);

        // Touch first: it is the profile SteamVR's PICO driver is compatible with.
        Suggest("/interaction_profiles/oculus/touch_controller", Full("trigger/value", "squeeze/value", "thumbstick", "x/click", "y/click", "a/click", "b/click"));
        Suggest("/interaction_profiles/bytedance/pico4_controller", Full("trigger/value", "squeeze/value", "thumbstick", "x/click", "y/click", "a/click", "b/click"));
        Suggest("/interaction_profiles/bytedance/pico_neo3_controller", Full("trigger/value", "squeeze/value", "thumbstick", "x/click", "y/click", "a/click", "b/click"));
        Suggest("/interaction_profiles/valve/index_controller", Full("trigger/value", "squeeze/value", "thumbstick", "a/click", "b/click", "a/click", "b/click"));
        Suggest("/interaction_profiles/htc/vive_controller", Hands_((h, l) =>
        {
            l.Add((_aim, $"/user/hand/{h}/input/aim/pose")); l.Add((_trigger, $"/user/hand/{h}/input/trigger/value"));
            l.Add((_stick, $"/user/hand/{h}/input/trackpad")); l.Add((_secondary, $"/user/hand/{h}/input/menu/click"));
            l.Add((_primary, $"/user/hand/{h}/input/squeeze/click")); l.Add((_haptic, $"/user/hand/{h}/output/haptic"));
        }));
        Suggest("/interaction_profiles/khr/simple_controller", Hands_((h, l) =>
        {
            l.Add((_aim, $"/user/hand/{h}/input/aim/pose")); l.Add((_trigger, $"/user/hand/{h}/input/select/click"));
            l.Add((_secondary, $"/user/hand/{h}/input/menu/click")); l.Add((_haptic, $"/user/hand/{h}/output/haptic"));
        }));

        for (int i = 0; i < 2; i++)
        {
            var ai = new XrActionSpaceCreateInfo { Type = 38, Action = _aim, SubactionPath = _handPath[i], PoseInActionSpace = XrPosef.Identity };
            ulong sp = 0;
            XrApi.Check(_createActionSpace(_session, &ai, &sp), "xrCreateActionSpace");
            _aimSpace[i] = sp;
        }
        ulong s = _set;
        var at = new XrSessionActionSetsAttachInfo { Type = 60, Count = 1, ActionSets = &s };
        XrApi.Check(_attach(_session, &at), "xrAttachSessionActionSets");
        Log.Info("Controller input ready");
    }

    private List<(ulong, string)> Full(string trigger, string grip, string stick, string lp, string ls, string rp, string rs) => Hands_((h, l) =>
    {
        bool left = h == "left";
        l.Add((_aim, $"/user/hand/{h}/input/aim/pose"));
        l.Add((_trigger, $"/user/hand/{h}/input/{trigger}"));
        l.Add((_grip, $"/user/hand/{h}/input/{grip}"));
        l.Add((_stick, $"/user/hand/{h}/input/{stick}"));
        l.Add((_stickClick, $"/user/hand/{h}/input/{stick}/click"));
        l.Add((_primary, $"/user/hand/{h}/input/{(left ? lp : rp)}"));
        l.Add((_secondary, $"/user/hand/{h}/input/{(left ? ls : rs)}"));
        l.Add((_haptic, $"/user/hand/{h}/output/haptic"));
    });

    private static List<(ulong, string)> Hands_(Action<string, List<(ulong, string)>> add)
    {
        var l = new List<(ulong, string)>();
        add("left", l); add("right", l);
        return l;
    }

    private static IntPtr Fn(ulong inst, string name)
    {
        IntPtr fn = IntPtr.Zero;
        byte[] b = System.Text.Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* p = b) XrApi.Check(XrApi.xrGetInstanceProcAddr(inst, p, &fn), name);
        return fn;
    }

    private void LoadFunctions()
    {
        _stringToPath = (delegate* unmanaged[Stdcall]<ulong, byte*, ulong*, XrResult>)Fn(_instance, "xrStringToPath");
        _pathToString = (delegate* unmanaged[Stdcall]<ulong, ulong, uint, uint*, byte*, XrResult>)Fn(_instance, "xrPathToString");
        _createActionSet = (delegate* unmanaged[Stdcall]<ulong, XrActionSetCreateInfo*, ulong*, XrResult>)Fn(_instance, "xrCreateActionSet");
        _destroyActionSet = (delegate* unmanaged[Stdcall]<ulong, XrResult>)Fn(_instance, "xrDestroyActionSet");
        _createAction = (delegate* unmanaged[Stdcall]<ulong, XrActionCreateInfo*, ulong*, XrResult>)Fn(_instance, "xrCreateAction");
        _suggest = (delegate* unmanaged[Stdcall]<ulong, XrInteractionProfileSuggestedBinding*, XrResult>)Fn(_instance, "xrSuggestInteractionProfileBindings");
        _attach = (delegate* unmanaged[Stdcall]<ulong, XrSessionActionSetsAttachInfo*, XrResult>)Fn(_instance, "xrAttachSessionActionSets");
        _createActionSpace = (delegate* unmanaged[Stdcall]<ulong, XrActionSpaceCreateInfo*, ulong*, XrResult>)Fn(_instance, "xrCreateActionSpace");
        _sync = (delegate* unmanaged[Stdcall]<ulong, XrActionsSyncInfo*, XrResult>)Fn(_instance, "xrSyncActions");
        _getBool = (delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateBoolean*, XrResult>)Fn(_instance, "xrGetActionStateBoolean");
        _getFloat = (delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateFloat*, XrResult>)Fn(_instance, "xrGetActionStateFloat");
        _getVec2 = (delegate* unmanaged[Stdcall]<ulong, XrActionStateGetInfo*, XrActionStateVector2f*, XrResult>)Fn(_instance, "xrGetActionStateVector2f");
        _getProfile = (delegate* unmanaged[Stdcall]<ulong, ulong, XrInteractionProfileState*, XrResult>)Fn(_instance, "xrGetCurrentInteractionProfile");
        _applyHaptic = (delegate* unmanaged[Stdcall]<ulong, XrHapticActionInfo*, XrHapticVibration*, XrResult>)Fn(_instance, "xrApplyHapticFeedback");
    }

    private ulong Path(string s)
    {
        ulong p = 0;
        byte[] b = System.Text.Encoding.ASCII.GetBytes(s + "\0");
        fixed (byte* c = b) XrApi.Check(_stringToPath(_instance, c, &p), "xrStringToPath " + s);
        return p;
    }

    private ulong Action(string name, string label, int type)
    {
        ulong* sub = stackalloc ulong[2];
        sub[0] = _handPath[0]; sub[1] = _handPath[1];
        var ci = new XrActionCreateInfo { Type = 29, ActionType = type, CountSubactionPaths = 2, SubactionPaths = sub };
        XrStr.Write(ci.Name, 64, name);
        XrStr.Write(ci.LocalizedName, 128, label);
        ulong a = 0;
        XrApi.Check(_createAction(_set, &ci, &a), "xrCreateAction " + name);
        return a;
    }

    private void Suggest(string profile, List<(ulong action, string path)> bindings)
    {
        try
        {
            var arr = new XrActionSuggestedBinding[bindings.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = new XrActionSuggestedBinding { Action = bindings[i].action, Binding = Path(bindings[i].path) };
            fixed (XrActionSuggestedBinding* p = arr)
            {
                var sb = new XrInteractionProfileSuggestedBinding { Type = 51, InteractionProfile = Path(profile), Count = (uint)arr.Length, Bindings = p };
                XrResult r = _suggest(_instance, &sb);
                if (r < 0) Log.Detail($"Controller profile {profile} not accepted by the runtime: {XrApi.ResultName(r)}");
            }
        }
        catch (Exception ex) { Log.Detail($"Controller profile {profile}: {ex.Message}"); }
    }

    /// <summary>Reads both controllers for the given display time. Main thread, once per frame.</summary>
    public void Update(long time)
    {
        var active = new XrActiveActionSet { ActionSet = _set };
        var si = new XrActionsSyncInfo { Type = 61, Count = 1, Active = &active };
        XrResult r = _sync(_session, &si);
        if (r != XrResult.Success)
        {
            // SESSION_NOT_FOCUSED: the SteamVR dashboard is open. Report idle controllers.
            Hands[0] = default; Hands[1] = default;
            if (r < 0) Log.Limited("syncactions", 5, $"xrSyncActions -> {XrApi.ResultName(r)}");
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            var h = new HandState
            {
                Trigger = GetFloat(_trigger, i), Grip = GetFloat(_grip, i),
                Primary = GetBool(_primary, i), Secondary = GetBool(_secondary, i), StickClick = GetBool(_stickClick, i),
            };
            var gi = new XrActionStateGetInfo { Type = 58, Action = _stick, SubactionPath = _handPath[i] };
            var v = new XrActionStateVector2f { Type = 25 };
            if (_getVec2(_session, &gi, &v) >= 0 && v.IsActive != 0) { h.StickX = v.X; h.StickY = v.Y; }

            var loc = new XrSpaceLocation { Type = XrStructureType.SpaceLocation };
            if (time != 0 && XrApi.xrLocateSpace(_aimSpace[i], _localSpace, time, &loc) >= 0
                && (loc.LocationFlags & 3) == 3)
            {
                h.PoseValid = true;
                h.Aim = loc.Pose;
            }
            Hands[i] = h;
        }
    }

    private bool GetBool(ulong action, int hand)
    {
        var gi = new XrActionStateGetInfo { Type = 58, Action = action, SubactionPath = _handPath[hand] };
        var s = new XrActionStateBoolean { Type = 23 };
        return _getBool(_session, &gi, &s) >= 0 && s.IsActive != 0 && s.Current != 0;
    }

    private float GetFloat(ulong action, int hand)
    {
        var gi = new XrActionStateGetInfo { Type = 58, Action = action, SubactionPath = _handPath[hand] };
        var s = new XrActionStateFloat { Type = 24 };
        return _getFloat(_session, &gi, &s) >= 0 && s.IsActive != 0 ? s.Current : 0f;
    }

    public void Pulse(int hand, float seconds, float amplitude)
    {
        var hi = new XrHapticActionInfo { Type = 59, Action = _haptic, SubactionPath = _handPath[hand] };
        var hv = new XrHapticVibration { Type = 13, Duration = (long)(seconds * 1e9), Amplitude = amplitude };
        _applyHaptic(_session, &hi, &hv);
    }

    public void LogProfiles()
    {
        LeftProfile = Profile(0);
        RightProfile = Profile(1);
        Log.Info($"Controllers: left={LeftProfile} right={RightProfile}");
    }

    private string Profile(int hand)
    {
        var st = new XrInteractionProfileState { Type = 53 };
        if (_getProfile(_session, _handPath[hand], &st) < 0 || st.InteractionProfile == 0) return "none";
        byte* buf = stackalloc byte[256];
        uint n = 0;
        return _pathToString(_instance, st.InteractionProfile, 256, &n, buf) >= 0 ? XrStr.Read(buf, 256) : "?";
    }

    public void Dispose()
    {
        for (int i = 0; i < 2; i++) if (_aimSpace[i] != 0) { XrApi.xrDestroySpace(_aimSpace[i]); _aimSpace[i] = 0; }
        if (_set != 0) { _destroyActionSet(_set); _set = 0; }
    }
}
