using BepInEx.Configuration;

namespace FM27VR;

/// <summary>All options, stored in BepInEx\config\fm27vr.cfg. Most take effect immediately when changed in VR.</summary>
public static class Settings
{
    public static ConfigEntry<bool> Enabled, FixedStartHeight, ShowManager, MirrorToDesktop, PanelInMatch, SnapTurn, ShowHelp, OnlyWithSteamVr;
    public static ConfigEntry<bool> EyeShadows, FloodlightShadows, LensEffects, AutoQuality, PostProcessing, ShowAllStands, LightCrowd, VerboseLog;
    public static ConfigEntry<bool> MonitorVisible, MonitorPlaced, MonitorShadows;
    public static ConfigEntry<float> MonitorWidth, MonitorRight, MonitorAhead, MonitorHeight, MonitorTurn, MonitorTilt, MonitorRate;
    public static ConfigEntry<int> MonitorPictureHeight;
    public static ConfigEntry<float> EyeHeight, Along, Back, WorldScale;
    public static ConfigEntry<float> ScreenDistance, ScreenWidth, ScreenPitch, ScreenYaw, PanelDistance, PanelWidth, PanelPitch, PanelYaw;
    public static ConfigEntry<float> RenderScale, RefreshRate, LodBias, Exposure, Contrast, Saturation, WalkSpeed, TurnStep, PointerTilt;
    public static ConfigEntry<int> MaxEyePixels, AntiAliasing;
    public static ConfigEntry<string> DisabledEffects;

    private static ConfigFile _file;
    private static float _saveAt = -1f;

    /// <summary>Values changed from inside VR are written to disk a moment later, not on every frame of a movement.</summary>
    public static void Tick()
    {
        if (_saveAt < 0f || UnityEngine.Time.unscaledTime < _saveAt) return;
        _saveAt = -1f;
        try { _file.Save(); } catch (System.Exception ex) { Log.Limited("cfg", 3, $"Saving settings failed: {ex.Message}"); }
    }

    public static void Set<T>(ConfigEntry<T> e, T value)
    {
        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(e.Value, value)) return;
        e.Value = value;
        _saveAt = UnityEngine.Time.unscaledTime + 1.5f;
    }

    /// <summary>For the development console: "Section.Key=value".</summary>
    public static string SetText(string text)
    {
        int eq = text.IndexOf('=');
        foreach (var kv in _file)
        {
            string name = kv.Key.Section + "." + kv.Key.Key;
            if (eq < 0) { if (name.Contains(text)) return name + "=" + kv.Value.GetSerializedValue(); continue; }
            if (!name.Equals(text[..eq], System.StringComparison.OrdinalIgnoreCase)) continue;
            kv.Value.SetSerializedValue(text[(eq + 1)..]);
            return name + "=" + kv.Value.GetSerializedValue();
        }
        return "no such setting";
    }

    public static void Init(ConfigFile c)
    {
        _file = c;
        c.SaveOnConfigSet = false;
        Enabled = c.Bind("General", "Enabled", true, "false = the game runs exactly as without this mod.");
        MirrorToDesktop = c.Bind("General", "MirrorToDesktop", true, "Show what the headset sees in the game window during matches.");
        ShowHelp = c.Bind("General", "ShowHelp", true, "Show the controls card next to the menu screen. Click it to close it; click the left stick to bring it back.");
        OnlyWithSteamVr = c.Bind("General", "OnlyWithSteamVR", true, "true = VR starts when SteamVR is running, now or later. false = the game starts SteamVR itself.");
        VerboseLog = c.Bind("General", "VerboseLog", false, "More detail in BepInEx\\plugins\\FM27VR\\logs\\fm27vr.log.");

        EyeHeight = c.Bind("Technical area", "EyeHeight", 1.72f, "Your eye height above the grass in metres when you recentre. Physically crouching or standing up still moves you.");
        FixedStartHeight = c.Bind("Technical area", "FixedStartHeight", true, "true = recentring puts your eyes at EyeHeight, whether you sit or stand. false = use your real height above your floor.");
        Along = c.Bind("Technical area", "Along", 0f, "Metres along the touchline from the manager's usual spot (saved when you walk with the stick).");
        Back = c.Bind("Technical area", "Back", 0f, "Metres further from the pitch than the manager's usual spot (saved when you walk with the stick).");
        ShowManager = c.Bind("Technical area", "ShowOwnManager", false, "Show your own manager's figure. Off by default because you are standing in their place.");
        WorldScale = c.Bind("Technical area", "WorldScale", 1f, new ConfigDescription("1 = life size.", new AcceptableValueRange<float>(0.2f, 5f)));

        ScreenDistance = c.Bind("Menu screen", "Distance", 2.3f, "Metres from you to the big menu screen.");
        ScreenWidth = c.Bind("Menu screen", "Width", 3.9f, "Width of the big menu screen in metres.");
        ScreenPitch = c.Bind("Menu screen", "Tilt", -3f, "Degrees above (+) or below (-) eye level.");
        ScreenYaw = c.Bind("Menu screen", "Turn", 0f, "Degrees to the right (+) or left (-).");

        PanelInMatch = c.Bind("Match panel", "VisibleAtKickOff", true, "Show the game's match interface as a floating panel when a match starts. B / Y toggles it.");
        PanelDistance = c.Bind("Match panel", "Distance", 1.5f, "Metres from you to the match panel.");
        PanelWidth = c.Bind("Match panel", "Width", 1.7f, "Width of the match panel in metres.");
        PanelPitch = c.Bind("Match panel", "Tilt", -31f, "Degrees above (+) or below (-) eye level.");
        PanelYaw = c.Bind("Match panel", "Turn", 0f, "Degrees to the right (+) or left (-).");

        MonitorVisible = c.Bind("Pitch-side monitor", "Visible", true, "A monitor in your technical area that shows the game's match camera. A / X toggles it when you do not point at the game's screen.");
        MonitorWidth = c.Bind("Pitch-side monitor", "Width", 0.62f, new ConfigDescription("Width of the picture in metres.", new AcceptableValueRange<float>(0.25f, 2.5f)));
        MonitorPlaced = c.Bind("Pitch-side monitor", "UseSavedPlace", false, "false = the monitor stands next to you. true = it stands at the place below (saved when you move it).");
        MonitorRight = c.Bind("Pitch-side monitor", "Right", 0f, "Metres to the right of the manager's usual spot, facing the pitch.");
        MonitorAhead = c.Bind("Pitch-side monitor", "Ahead", 0f, "Metres from the manager's usual spot towards the pitch.");
        MonitorHeight = c.Bind("Pitch-side monitor", "Height", 1.22f, "Height of the middle of the monitor above the grass in metres.");
        MonitorTurn = c.Bind("Pitch-side monitor", "Turn", 0f, "Degrees to the right (+) or left (-), compared to facing the pitch.");
        MonitorTilt = c.Bind("Pitch-side monitor", "Tilt", 0f, "Degrees the monitor leans back (+) or forward (-).");
        MonitorRate = c.Bind("Pitch-side monitor", "PicturesPerSecond", 45f, new ConfigDescription("How often the monitor's picture is refreshed while you can see it. Lower = less work for the PC.", new AcceptableValueRange<float>(1f, 120f)));
        MonitorPictureHeight = c.Bind("Pitch-side monitor", "PictureHeight", 540, new ConfigDescription("Sharpness of the monitor's picture in lines.", new AcceptableValueRange<int>(180, 1440)));
        MonitorShadows = c.Bind("Pitch-side monitor", "Shadows", false, "Player and stadium shadows in the monitor's picture. They cost a lot of the processor's time and can make the headset's picture stutter.");

        SnapTurn = c.Bind("Controls", "SnapTurn", true, "Right stick left/right turns you in steps. false = smooth turning.");
        TurnStep = c.Bind("Controls", "TurnStep", 30f, "Degrees per snap turn (or per second x3 when smooth).");
        WalkSpeed = c.Bind("Controls", "WalkSpeed", 1.4f, "Metres per second when walking in the technical area with the left stick.");

        PointerTilt = c.Bind("Controls", "PointerTilt", -45f, new ConfigDescription("Degrees the pointer is raised (+) or lowered (-) relative to what the controllers report, in case it feels wrong in your hand.", new AcceptableValueRange<float>(-90f, 90f)));

        AutoQuality = c.Bind("Performance", "AutoQuality", true, "Lower sharpness and shadow detail in small steps when the graphics card cannot keep up with the headset in matches.");
        RenderScale = c.Bind("Performance", "RenderScale", 0.8f, new ConfigDescription("Eye resolution relative to what SteamVR recommends. Lower = faster.", new AcceptableValueRange<float>(0.3f, 2f)));
        MaxEyePixels = c.Bind("Performance", "MaxEyePixels", 3300000, "Upper limit for the pixels per eye, so a high SteamVR resolution cannot overload the graphics card.");
        RefreshRate = c.Bind("Performance", "RefreshRate", 0f, "Ask the headset for this refresh rate in Hz, if SteamVR allows it. 0 = leave it as set in PICO Connect.");
        AntiAliasing = c.Bind("Performance", "AntiAliasing", 1, new ConfigDescription("Edge smoothing in the headset: 0 = off, 1 = SMAA, 2 = FXAA, 3 = as the game, 4 = 2x MSAA, 5 = 4x MSAA.", new AcceptableValueRange<int>(0, 5)));
        EyeShadows = c.Bind("Performance", "Shadows", true, "Player and stadium shadows in the headset.");
        FloodlightShadows = c.Bind("Performance", "FloodlightShadows", false, "Extra soft shadows from the floodlights. Hardly visible from the touchline, but costs about a tenth of the frame time.");
        PostProcessing = c.Bind("Performance", "PostProcessing", true, "Colour grading and bloom in the headset.");
        LensEffects = c.Bind("Performance", "LensEffects", false, "The flat camera's depth of field, blur, dark corners and film grain in the headset.");
        Exposure = c.Bind("Picture", "Brightness", 0.85f, new ConfigDescription("Brightness of the stadium in the headset. 1 = as the game sets it for its camera high above the pitch; from the touchline that is too bright.", new AcceptableValueRange<float>(0.3f, 2f)));
        Contrast = c.Bind("Picture", "Contrast", 1.08f, new ConfigDescription("1 = as the game.", new AcceptableValueRange<float>(0.7f, 1.5f)));
        Saturation = c.Bind("Picture", "Saturation", 1.06f, new ConfigDescription("Strength of the colours. 1 = as the game, 0 = black and white.", new AcceptableValueRange<float>(0f, 1.8f)));
        LodBias = c.Bind("Performance", "DetailDistance", 0f, "0 = automatic. Higher keeps detailed models further away.");
        DisabledEffects = c.Bind("Performance", "DisabledEffects", "RadiantRenderFeature;RadiantShadowMapRenderFeature;ShinySSRR", "Semicolon separated names of render effects to switch off in the headset (names are listed in fm27vr.log). The defaults are bounce light and screen reflections: hardly visible from the touchline, but expensive.");
        LightCrowd = c.Bind("Performance", "LightCrowd", true, "Draw the crowd in one pass instead of two. Looks the same with the default DisabledEffects.");
        ShowAllStands = c.Bind("Performance", "AlwaysShowStands", true, "Keep every stand and roof visible. The flat game hides those in front of its camera.");
        Log.VerboseEnabled = VerboseLog.Value;
        c.Save();
    }
}
