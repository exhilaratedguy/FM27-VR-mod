using FM27VR.Xr;
using UnityEngine;

namespace FM27VR.Vr;

/// <summary>A flat rectangle in the player's room (relative to the recentre origin, Unity axes: +Z is ahead).</summary>
public struct Panel
{
    public Vector3 Pos;
    public Quaternion Rot;      // +Z points away from the player, so the picture faces them
    public float W, H;

    public bool Hit(Vector3 origin, Vector3 dir, out Vector2 uv, out float distance)
    {
        uv = default; distance = 0f;
        Vector3 n = Rot * Vector3.forward;
        float d = Vector3.Dot(dir, n);
        if (d < 1e-3f) return false;                 // from behind or parallel
        distance = Vector3.Dot(Pos - origin, n) / d;
        if (distance < 0.02f) return false;
        Vector3 l = Quaternion.Inverse(Rot) * (origin + dir * distance - Pos);
        uv = new Vector2(l.x / W + 0.5f, 0.5f - l.y / H);
        return uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
    }

    public Vector3 Point(Vector2 uv, float lift = 0f) => Pos + Rot * new Vector3((uv.x - 0.5f) * W, (0.5f - uv.y) * H, -lift);
}
