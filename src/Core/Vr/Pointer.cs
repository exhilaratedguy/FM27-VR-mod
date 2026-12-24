using System;
using FM27VR.Xr;
using UnityEngine;

namespace FM27VR.Vr;

/// <summary>
/// Turns the controllers into the game's mouse. Aim at the floating screen: trigger = left click, A / X = right click,
/// stick = scroll. The real Windows mouse cursor is used, so hovering, dragging and tooltips behave exactly as on a desk.
/// </summary>
public sealed class Pointer
{
    public int Hand { get; private set; } = 1;       // the hand that points: the one whose trigger was pulled last
    public bool OnScreen { get; private set; }
    public bool HandValid { get; private set; }
    public Vector3 Origin { get; private set; }
    public Vector3 Direction { get; private set; } = Vector3.forward;
    public float Length { get; private set; } = 1f;
    public Vector2 Uv { get; private set; }
    /// <summary>True in the frame the trigger goes down, wherever it points.</summary>
    public bool Clicked { get; private set; }
    public bool TriggerDown { get; private set; }

    private bool _left, _right;                      // buttons currently held down in Windows
    private readonly bool[] _trig = new bool[2];
    private Vector2 _smooth, _pressedAt;
    private bool _hadHit, _locked;
    private float _wheel;

    /// <summary>Step 1: read the hands and compute the ray.</summary>
    /// <param name="keepHand">The pointing hand holds something; the other trigger does not take over.</param>
    public void Aim(XrInput input, VrRig rig, bool keepHand)
    {
        Clicked = false;
        for (int i = 0; i < 2; i++)
        {
            bool down = input.Hands[i].Trigger > (_trig[i] ? 0.35f : 0.6f);
            if (down && !_trig[i])
            {
                Clicked = true;
                if (!_left && !_right && !keepHand) { if (Hand != i) _hadHit = false; Hand = i; }
            }
            _trig[i] = down;
        }
        if (!input.Hands[Hand].PoseValid && input.Hands[1 - Hand].PoseValid && !_left) { Hand = 1 - Hand; _hadHit = false; }
        ref HandState h = ref input.Hands[Hand];
        TriggerDown = _trig[Hand];
        HandValid = h.PoseValid;
        if (!HandValid) return;
        rig.ToRoom(h.Aim, out Vector3 origin, out Quaternion rot);
        Origin = origin;
        Direction = rot * (Quaternion.Euler(-Settings.PointerTilt.Value, 0f, 0f) * Vector3.forward);
    }

    /// <summary>Marks the ray as resting on one of the mod's own panels.</summary>
    public void RestOn(float distance) { Length = distance; OnOwnCard = true; }
    public bool OnOwnCard { get; private set; }

    /// <summary>Step 2: operate the game's screen, unless something else has the pointer.</summary>
    public void Drive(XrInput input, in Panel screen, bool screenVisible)
    {
        ref HandState h = ref input.Hands[Hand];
        OnScreen = OnOwnCard = false;
        if (!HandValid) { Release(); return; }
        if (screenVisible) Length = 1.2f;
        if (screenVisible && screen.Hit(Origin, Direction, out Vector2 uv, out float distance))
        {
            OnScreen = true;
            Length = distance;
            Steady(uv);
        }
        else _hadHit = false;

        if (!OnScreen)
        {
            Release();
            return;
        }

        Win32.MoveCursor(Uv.x, Uv.y);
        if (TriggerDown != _left)
        {
            if (TriggerDown) { if (!Clicked && !_left) return; Win32.FocusGame(); _pressedAt = Uv; _locked = true; input.Pulse(Hand, 0.02f, 0.4f); }
            _left = TriggerDown;
            Win32.LeftButton(_left);
            if (!_left) _locked = false;
        }
        if (h.Primary != _right)
        {
            if (h.Primary) { Win32.FocusGame(); input.Pulse(Hand, 0.02f, 0.3f); }
            _right = h.Primary;
            Win32.RightButton(_right);
        }
        Scroll(h.StickY);
    }

    /// <summary>
    /// Takes the shake out of a hand-held pointer without making it lag, and holds it still while a click starts, so
    /// that pulling the trigger does not slip off a small button. Moving further than a little starts a drag.
    /// </summary>
    private void Steady(Vector2 uv)
    {
        if (!_hadHit) { _smooth = uv; _hadHit = true; }
        float move = (uv - _smooth).magnitude;
        float k = Mathf.Clamp01(0.08f + move * 45f);
        _smooth = Vector2.Lerp(_smooth, uv, 1f - Mathf.Pow(1f - k, Mathf.Clamp(Time.unscaledDeltaTime * 90f, 0.5f, 4f)));
        if (_locked)
        {
            if ((_smooth - _pressedAt).magnitude < 0.012f) { Uv = _pressedAt; return; }
            _locked = false;
        }
        Uv = _smooth;
    }

    private void Scroll(float stick)
    {
        if (Mathf.Abs(stick) < 0.25f) { _wheel = 0f; return; }
        float speed = (Mathf.Abs(stick) - 0.2f) * 1.25f;
        _wheel += Mathf.Sign(stick) * speed * speed * 9f * Time.unscaledDeltaTime;
        int notches = (int)_wheel;
        if (notches == 0) return;
        _wheel -= notches;
        Win32.FocusGame();
        Win32.Wheel(notches * 120);
    }

    /// <summary>Never leave a mouse button stuck when the pointer leaves the screen or VR ends.</summary>
    public void Release()
    {
        if (_left) { Win32.LeftButton(false); _left = false; }
        if (_right) { Win32.RightButton(false); _right = false; }
        _locked = false;
    }
}
