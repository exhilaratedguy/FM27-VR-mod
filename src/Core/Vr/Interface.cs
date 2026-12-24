using BepInEx.Configuration;
using FM27VR.Gfx;
using FM27VR.Xr;
using UnityEngine;

namespace FM27VR.Vr;

/// <summary>
/// Everything flat in VR: the game's screen, laser, cursor, controls card, keyboard, messages; and what the controller
/// buttons do. Two layouts of the game's screen: a big one for menus and a smaller, lower one during a match.
/// </summary>
public sealed class Interface
{
    private readonly VrRig _rig;
    private readonly GameScreen _screen;
    private readonly Pointer _pointer = new();
    private readonly Keyboard _keyboard;
    private readonly Cards _cards;
    private readonly Coverage _coverage = new();

    private int _thin;
    private bool _told2D;
    private bool _world, _wasWorld, _flatPage, _wasFlat, _big = true, _panelWanted, _helpOpen;
    private float _bigSince;
    private Panel _panel;

    // buttons
    private readonly float[] _secondaryAt = { -1f, -1f };
    private readonly bool[] _secondaryUsed = new bool[2], _stickClick = new bool[2], _primary = new bool[2];
    private bool _snapReady = true;

    // moving the screen
    private bool _grabbing;
    private Vector2 _grabRay, _grabPanel;

    // the pitch-side monitor
    private bool _onMonitor, _carrying;
    private float _carryAt;
    private Quaternion _carryTurn;

    public bool RecenterWanted;
    public string LastShown { get; private set; } = "";

    public Interface(XrSession xr, VrRig rig)
    {
        _rig = rig;
        _screen = new GameScreen(xr);
        _screen.EnsureSize();
        _keyboard = new Keyboard(xr);
        _cards = new Cards(xr);
        _helpOpen = Settings.ShowHelp.Value;
        _panelWanted = Settings.PanelInMatch.Value;
    }

    public Coverage Coverage => _coverage;
    public GameScreen Screen => _screen;
    public RenderTexture Picture => _screen.Picture;
    public float CoverFraction => _coverage.Fraction;
    public bool PanelWanted { get => _panelWanted; set => _panelWanted = value; }
    public bool HelpOpen { get => _helpOpen; set => _helpOpen = value; }
    public bool KeyboardOpen { get => _keyboard.Visible; set => _keyboard.Visible = value; }
    /// <summary>Development: pointer and screen geometry.</summary>
    public string Geometry()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        Vector3 o = _pointer.Origin, d = _pointer.Direction, e = _panel.Rot.eulerAngles, p = _panel.Pos;
        return string.Format(c, "{{\"on\":{0},\"card\":{1},\"uv\":[{2:F4},{3:F4}],\"o\":[{4:F4},{5:F4},{6:F4}],\"d\":[{7:F4},{8:F4},{9:F4}],\"p\":[{10:F4},{11:F4},{12:F4}],\"e\":[{13:F2},{14:F2}],\"w\":{15:F3},\"h\":{16:F3},\"big\":{17},\"shown\":\"{18}\"}}",
            _pointer.OnScreen ? "true" : "false", _pointer.OnOwnCard ? "true" : "false", _pointer.Uv.x, _pointer.Uv.y, o.x, o.y, o.z, d.x, d.y, d.z, p.x, p.y, p.z, e.x, e.y, _panel.W, _panel.H, _big ? "true" : "false", LastShown);
    }

    public void Say(string s, float seconds = 3f) => _cards.Say(s, seconds);
    public void EnsureSize() => _screen.EnsureSize();

    // ------------------------------------------------------------------ placement

    private static Panel Place(float distance, float yaw, float pitch, float width, float aspect)
    {
        var rot = Quaternion.Euler(-pitch, yaw, 0f);
        return new Panel { Pos = rot * Vector3.forward * distance, Rot = rot, W = width, H = width * aspect };
    }

    private Panel BigScreen() => Place(Settings.ScreenDistance.Value, Settings.ScreenYaw.Value, Settings.ScreenPitch.Value, Settings.ScreenWidth.Value, _screen.Aspect);
    private Panel MatchPanel() => Place(Settings.PanelDistance.Value, Settings.PanelYaw.Value, Settings.PanelPitch.Value, Settings.PanelWidth.Value, _screen.Aspect);

    /// <summary>50 degrees to each side; anything larger cannot be seen at once.</summary>
    private static float Widest(ConfigEntry<float> distance) => Mathf.Max(0.8f, 2.4f * distance.Value);

    /// <summary>
    /// Recentring takes the game's screens along. They hang relative to the player, so one that was dragged out of view
    /// once would come back in that same odd place forever.
    /// </summary>
    /// <param name="asked">
    /// True: the player recentred, both screens go straight ahead at their usual height. False: the headset was put on;
    /// a place the player chose stays as long as it is in view.
    /// </param>
    public void Straighten(bool asked)
    {
        _grabbing = false;
        Straighten(asked, Settings.ScreenYaw, Settings.ScreenPitch, Settings.ScreenWidth, Settings.ScreenDistance);
        Straighten(asked, Settings.PanelYaw, Settings.PanelPitch, Settings.PanelWidth, Settings.PanelDistance);
        if (asked) Say("Recentred", 1.5f);
    }

    private static void Straighten(bool asked, ConfigEntry<float> yaw, ConfigEntry<float> pitch, ConfigEntry<float> width, ConfigEntry<float> distance)
    {
        if (asked || Mathf.Abs(yaw.Value) > 35f || pitch.Value is < -60f or > 35f)
        {
            Settings.Set(yaw, (float)yaw.DefaultValue);
            Settings.Set(pitch, (float)pitch.DefaultValue);
        }
        float widest = Widest(distance);
        if (width.Value > widest) Settings.Set(width, Mathf.Min((float)width.DefaultValue, widest));
    }

    private static Panel HelpCard() => Place(1.35f, 0f, 0f, Cards.HelpW, Cards.HelpH / Cards.HelpW);
    private static Panel KeyboardCard() => Place(1.0f, 0f, -36f, Keyboard.W, Keyboard.H / Keyboard.W);

    /// <summary>In a match, full-screen pages of the game (tactics, team talk) get the big screen, live play the small panel.</summary>
    private void ChooseLayout()
    {
        if (_flatPage != _wasFlat) { _wasFlat = _flatPage; _coverage.Forget(); _thin = 0; _rig.Keep2D = false; }
        if (_world && _flatPage && !_rig.Keep2D && _coverage.Fraction is >= 0f and < 0.9f && ++_thin > 20)
        {
            _rig.Keep2D = true;
            if (!_told2D) Say("Pick a 3D camera for real players.", 7f);
            _told2D = true;
        }
        if (!_world || _flatPage) { _big = true; _bigSince = Time.unscaledTime; return; }
        float c = _coverage.Fraction;
        if (c < 0f) return;
        bool want = _big ? c > 0.42f : c > 0.55f;
        if (want == _big) { _bigSince = Time.unscaledTime; return; }
        if (_pointer.TriggerDown || _grabbing || Time.unscaledTime - _bigSince < 0.25f) return;
        _big = want;
        _bigSince = Time.unscaledTime;
        Log.Detail($"Layout: {(want ? "big screen" : "match panel")} (coverage {c:F2})");
    }

    private bool ScreenVisible => _big || _panelWanted;

    // ------------------------------------------------------------------ controllers, once per frame after the poses are known

    /// <param name="flatPage">The game shows a full page, whatever the window's coverage says.</param>
    public void Input(XrInput input, bool world, bool flatPage)
    {
        _world = world;
        _flatPage = flatPage;
        if (world && !_wasWorld) { _told2D = false; _panelWanted = Settings.PanelInMatch.Value; _coverage.Forget(); }
        _wasWorld = world;
        ChooseLayout();
        _panel = _big ? BigScreen() : MatchPanel();
        if (input == null) return;

        _pointer.Aim(input, _rig, keepHand: _grabbing || _carrying);
        for (int i = 0; i < 2; i++) Buttons(input, i);
        Grab(input);

        bool free = true;
        if (_keyboard.Visible && _pointer.HandValid)
        {
            var k = KeyboardCard();
            if (k.Hit(_pointer.Origin, _pointer.Direction, out var uv, out float d))
            {
                free = false;
                _pointer.Drive(input, _panel, false);
                _pointer.RestOn(d);
                if (_pointer.Clicked) { _keyboard.Click(uv); input.Pulse(_pointer.Hand, 0.015f, 0.35f); }
            }
        }
        if (free && _helpOpen && _pointer.HandValid)
        {
            var h = HelpCard();
            if (h.Hit(_pointer.Origin, _pointer.Direction, out _, out float d))
            {
                free = false;
                _pointer.Drive(input, _panel, false);
                _pointer.RestOn(d);
                if (_pointer.Clicked) { CloseHelp(); input.Pulse(_pointer.Hand, 0.02f, 0.4f); }
            }
        }
        if (free) _pointer.Drive(input, _panel, ScreenVisible && !_grabbing && !_carrying);
        Carry(input, free);
        Move(input);
    }

    public void CloseHelp()
    {
        _helpOpen = false;
        Settings.Set(Settings.ShowHelp, false);
    }

    private void Buttons(XrInput input, int i)
    {
        ref HandState h = ref input.Hands[i];
        float now = Time.unscaledTime;

        // B / Y: short press toggles the match panel, long press recentres.
        if (h.Secondary)
        {
            if (_secondaryAt[i] < 0f) { _secondaryAt[i] = now; _secondaryUsed[i] = false; }
            else if (!_secondaryUsed[i] && now - _secondaryAt[i] > 0.6f)
            {
                _secondaryUsed[i] = true;
                RecenterWanted = true;
                input.Pulse(i, 0.06f, 0.6f);
            }
        }
        else if (_secondaryAt[i] >= 0f)
        {
            if (!_secondaryUsed[i] && _world)
            {
                _panelWanted = !_panelWanted;
                input.Pulse(i, 0.02f, 0.3f);
                if (!_panelWanted && !_big) Say("Panel hidden. B or Y brings it back.", 2.5f);
            }
            _secondaryAt[i] = -1f;
        }

        if (h.Primary && !_primary[i] && _world && !(_pointer.OnScreen && _pointer.Hand == i)) { ToggleMonitor(); input.Pulse(i, 0.02f, 0.3f); }
        _primary[i] = h.Primary;

        if (h.StickClick && !_stickClick[i])
        {
            if (i == 1) _keyboard.Visible = !_keyboard.Visible;
            else if (_helpOpen) CloseHelp();
            else _helpOpen = true;
            input.Pulse(i, 0.02f, 0.3f);
        }
        _stickClick[i] = h.StickClick;
    }

    /// <summary>Grip: carry the screen around on a sphere around the player; the stick makes it larger or smaller.</summary>
    private void Grab(XrInput input)
    {
        ref HandState h = ref input.Hands[_pointer.Hand];
        bool grip = _pointer.HandValid && h.Grip > (_grabbing ? 0.4f : 0.7f);
        Vector3 d = _pointer.Direction;
        var ray = new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg);
        ConfigEntry<float> yaw = _big ? Settings.ScreenYaw : Settings.PanelYaw, pitch = _big ? Settings.ScreenPitch : Settings.PanelPitch;
        ConfigEntry<float> width = _big ? Settings.ScreenWidth : Settings.PanelWidth, distance = _big ? Settings.ScreenDistance : Settings.PanelDistance;
        if (grip && !_grabbing)
        {
            if (_carrying || !ScreenVisible || !_panel.Hit(_pointer.Origin, d, out _, out _)) return;
            _grabbing = true;
            _pointer.Release();
            _grabRay = ray;
            _grabPanel = new Vector2(yaw.Value, pitch.Value);
            input.Pulse(_pointer.Hand, 0.03f, 0.5f);
        }
        if (!grip) { _grabbing = false; return; }
        Settings.Set(yaw, Mathf.Round(Mathf.DeltaAngle(0f, _grabPanel.x + Mathf.DeltaAngle(_grabRay.x, ray.x)) * 10f) / 10f);
        Settings.Set(pitch, Mathf.Round(Mathf.Clamp(_grabPanel.y + ray.y - _grabRay.y, -70f, 60f) * 10f) / 10f);
        if (Mathf.Abs(h.StickY) > 0.3f)
            Settings.Set(width, Mathf.Clamp(width.Value * (1f + h.StickY * 0.9f * Mathf.Min(Time.unscaledDeltaTime, 0.05f)), 0.6f, Widest(distance)));
        _panel = _big ? BigScreen() : MatchPanel();
    }

    public void ToggleMonitor()
    {
        bool show = !Settings.MonitorVisible.Value;
        Settings.Set(Settings.MonitorVisible, show);
        if (!show) Say("Monitor hidden. A or X brings it back.", 2.5f);
    }

    /// <summary>
    /// Grip on the pitch-side monitor: it follows the pointer and keeps facing the player. The stick pushes it away, pulls
    /// it closer (up / down) and makes it smaller or larger (left / right). The other hand's stick still walks or turns.
    /// </summary>
    private void Carry(XrInput input, bool free)
    {
        _onMonitor = false;
        var m = _rig.Monitor;
        ref HandState h = ref input.Hands[_pointer.Hand];
        bool can = _world && m.Shown && _pointer.HandValid;
        if (_carrying && (!can || h.Grip < 0.4f)) { _carrying = false; m.Remember(); }
        if (!can) return;
        Vector3 o = _pointer.Origin, d = _pointer.Direction;
        if (!_carrying)
        {
            var p = m.InRoom(_rig);
            if (!free || _grabbing || _pointer.OnScreen || !p.Hit(o, d, out _, out float at)) return;
            _onMonitor = true;
            _pointer.RestOn(at);
            if (h.Grip < 0.7f) return;
            _carrying = true;
            _carryAt = (p.Pos - o).magnitude;
            _carryTurn = Quaternion.FromToRotation(d, p.Pos - o);
            input.Pulse(_pointer.Hand, 0.03f, 0.5f);
        }
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (Mathf.Abs(h.StickY) > Mathf.Abs(h.StickX)) _carryAt = Mathf.Clamp(_carryAt * (1f + Dead(h.StickY) * 1.6f * dt), 0.35f, 12f);
        else if (Dead(h.StickX) != 0f) Settings.Set(Settings.MonitorWidth, Mathf.Clamp(Settings.MonitorWidth.Value * (1f + Dead(h.StickX) * 0.9f * dt), 0.25f, 2.5f));
        m.Face(_rig.RoomToWorld(o + _carryTurn * d * _carryAt), _rig.HeadWorld);
        _pointer.RestOn(_carryAt);
    }

    /// <summary>
    /// Left stick walks, right stick turns. While one hand holds the screen or the monitor, its stick is busy with that and
    /// the other hand's keeps working; if that is the right one, it also walks forwards and back.
    /// </summary>
    private void Move(XrInput input)
    {
        if (!_world) return;
        ref HandState l = ref input.Hands[0];
        ref HandState r = ref input.Hands[1];
        int busy = _grabbing || _carrying ? _pointer.Hand : -1;
        if (busy != 0 && !(_pointer.OnScreen && _pointer.Hand == 0))
        {
            float x = Dead(l.StickX), y = Dead(l.StickY);
            if (x != 0f || y != 0f) _rig.Walk(x, y);
        }
        if (busy == 1) { _snapReady = false; return; }      // letting go with the stick pushed must not turn the player
        bool sideways = Mathf.Abs(r.StickX) > Mathf.Abs(r.StickY);
        if (busy == 0 && !sideways && Dead(r.StickY) != 0f) _rig.Walk(0f, Dead(r.StickY));
        if (Settings.SnapTurn.Value)
        {
            if (Mathf.Abs(r.StickX) < 0.4f) _snapReady = true;
            else if (_snapReady && Mathf.Abs(r.StickX) > 0.7f && Mathf.Abs(r.StickX) > Mathf.Abs(r.StickY) * 1.3f)
            {
                _snapReady = false;
                _rig.Turn(Mathf.Sign(r.StickX) * Settings.TurnStep.Value);
            }
        }
        else if (sideways) _rig.Turn(Dead(r.StickX) * Settings.TurnStep.Value * 3f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
    }

    private static float Dead(float v) => Mathf.Abs(v) < 0.18f ? 0f : Mathf.Sign(v) * (Mathf.Abs(v) - 0.18f) / 0.82f;

    // ------------------------------------------------------------------ pictures, end of frame

    public void Compose(ref FrameRecord f, bool world, bool stripped)
    {
        if (!f.ShouldRender) return;
        bool captured = _screen.Capture();
        // Only a window without the stadium in it tells the interface apart.
        if (captured && world && stripped) _coverage.Sample(_screen.Picture);
        if (!_rig.HasOrigin) return;

        var head = _rig.ToRoomPoint((XrMath.ToUnity(f.View0.Pose.Position) + XrMath.ToUnity(f.View1.Pose.Position)) * 0.5f);
        bool visible = ScreenVisible && captured;
        LastShown = "";
        if (!world)
        {
            _cards.SubmitFloor(ref f, _rig.Room(new Vector3(0f, -FloorBelow, 0.4f), Quaternion.Euler(90f, 0f, 0f)));
            LastShown += "floor ";
        }
        if (visible)
        {
            _screen.Submit(ref f, _rig.Room(_panel.Pos, _panel.Rot), _panel.W, blend: world && stripped);
            LastShown += _big ? "screen " : "panel ";
        }
        if (_helpOpen) { var h = HelpCard(); _cards.SubmitHelp(ref f, _rig.Room(h.Pos, h.Rot)); LastShown += "help "; }
        if (_keyboard.Visible) { var k = KeyboardCard(); _keyboard.Submit(ref f, _rig.Room(k.Pos, k.Rot)); LastShown += "keyboard "; }
        if (_cards.ToastVisible) { var t = Place(1.2f, 0f, -14f, Cards.ToastW, Cards.ToastH / Cards.ToastW); _cards.SubmitToast(ref f, _rig.Room(t.Pos, t.Rot)); LastShown += "message "; }

        bool onOwn = false;
        if (_pointer.HandValid && (visible || _helpOpen || _keyboard.Visible || _onMonitor || _carrying))
        {
            Vector3 a = _pointer.Origin + _pointer.Direction * 0.06f, b = _pointer.Origin + _pointer.Direction * Mathf.Max(0.1f, _pointer.Length);
            Beam(ref f, a, b, head);
            if (_pointer.OnOwnCard) { onOwn = true; Dot(ref f, b, head); }
        }
        if (visible && !onOwn)
        {
            if (_pointer.OnScreen) Dot(ref f, _panel.Point(_pointer.Uv), head);
            else if (Win32.CursorUv(out float u, out float v)) Dot(ref f, _panel.Point(new Vector2(u, v)), head);
        }
    }

    private static float FloorBelow => Settings.FixedStartHeight.Value ? 1.25f : 1.6f;

    /// <summary>A thin strip along the ray, turned towards the eyes.</summary>
    private void Beam(ref FrameRecord f, Vector3 a, Vector3 b, Vector3 head)
    {
        Vector3 dir = b - a, mid = (a + b) * 0.5f;
        float len = dir.magnitude;
        if (len < 0.05f) return;
        dir /= len;
        Vector3 away = mid - head;                              // the picture's +Z points away from the viewer
        away -= dir * Vector3.Dot(away, dir);
        if (away.sqrMagnitude < 1e-6f) return;
        Vector3 up = Vector3.Cross(away.normalized, dir);
        _cards.SubmitBeam(ref f, _rig.Room(mid, Quaternion.LookRotation(away.normalized, up)), len);
    }

    private void Dot(ref FrameRecord f, Vector3 p, Vector3 head)
    {
        Vector3 d = p - head;
        float dist = d.magnitude;
        if (dist < 0.1f) return;
        d /= dist;
        // Slightly in front of the surface, constant apparent size.
        _cards.SubmitDot(ref f, _rig.Room(p - d * 0.02f, Quaternion.LookRotation(d, Vector3.up)), 0.017f * dist);
    }

    public void Destroy()
    {
        _pointer.Release();
        _coverage.Destroy();
        _screen.Destroy();
        _keyboard.Destroy();
        _cards.Destroy();
    }
}
