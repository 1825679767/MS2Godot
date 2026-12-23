using Ms2.Formats.Model;

namespace Ms2.Ui;

/// <summary>
/// PCBase::FUN_141678360 (@0x141678360, pcbase.cpp:4060-4092), which every PC and every ridee runs once a frame
/// (PC::vfunc_53 pc.cpp:4433, Ridee::vfunc_53 ridee.cpp:1148): a field marker that rises into the body from below lifts it
/// onto its top. The client casts a ray of 50 from 50 above the feet straight down; when it hits an entity other than the
/// one the hit report holds, and that is a marker with an upward velocity, the feet go to the marker's top + 10 at the hit
/// point and the hit report takes the entity, so the body rides it from then on (<see cref="PlatformCarry"/>).
/// Here <see cref="Under"/> first asks the few markers that move at all, so a body with no rising marker at its feet casts
/// no ray.
/// </summary>
public static class PlatformRise
{
    /// <summary>The ray's start above the feet and its length.</summary>
    public const float Reach = 50f;
    /// <summary>The feet above the marker's top.</summary>
    public const float Above = 10f;

    /// <summary>Whether a rising marker's top may lie on the ray from <see cref="Reach"/> above <paramref name="feet"/> (field
    /// units) down to them: some plain comparisons per moving marker, no ray and no allocation. The horizontal test takes the
    /// circle around the box, whatever way it is turned; the ray decides.</summary>
    public static bool Under(BreakableObjects markers, Vec3 feet)
    {
        if (markers == null) return false;
        var moving = markers.Moving;
        for (int i = 0; i < moving.Count; i++)
        {
            var m = moving[i];
            if (!(m.Velocity.Z > 0) || !m.HasBox) continue;
            double top = Top(m);
            // a unit of room on both ends for the physics shape's float position
            if (top < feet.Z - 1 || top > feet.Z + Reach + 1) continue;
            double dx = m.Position.X - feet.X, dy = m.Position.Y - feet.Y;
            if (dx * dx + dy * dy <= (m.Size.X * m.Size.X + m.Size.Y * m.Size.Y) * 0.25 + 1) return true;
        }
        return false;
    }

    /// <summary>GetPtPos().z + GetPtSize().z.</summary>
    public static double Top(BreakableObjects.Marker m) => m.Position.Z + m.Size.Z;

    /// <summary>The height the feet go to for the ray's hit on <paramref name="marker"/>, <paramref name="distance"/> from its
    /// start; null when the marker does not rise or lies too far.</summary>
    public static float? Lift(BreakableObjects.Marker marker, float distance) =>
        marker != null && marker.Velocity.Z > 0 && distance <= Reach ? (float)Top(marker) + Above : null;
}
