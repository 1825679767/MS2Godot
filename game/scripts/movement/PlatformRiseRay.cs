using Godot;
using Ms2.Ui;

namespace Ms2Godot.Movement;

/// <summary>The body's side of <see cref="PlatformRise"/> (PCBase::FUN_141678360), one for the own player, a remote one and a
/// ridee.</summary>
static class PlatformRiseRay
{
    /// <summary>One frame, before the state's move: true when a rising marker came up into the body, whose feet were then set
    /// on it; <paramref name="collider"/> and <paramref name="shape"/> are what the hit report takes.
    /// <paramref name="hitOwner"/> and <paramref name="hitSub"/> are the entity it holds now.</summary>
    public static bool Step(BreakableObjects markers, CharacterBody3D body, RayQuery ray, uint groups, ulong hitOwner, int hitSub,
                            out GodotObject collider, out int shape)
    {
        collider = null; shape = -1;
        if (markers == null || markers.Moving.Count == 0) return false;
        var feet = body.GlobalPosition;
        if (!PlatformRise.Under(markers, new Ms2.Formats.Model.Vec3(feet.X, -feet.Z, feet.Y))) return false;
        var from = feet + Vector3.Up * PlatformRise.Reach;
        if (ray.Nearest(body.GetWorld3D().DirectSpaceState, from, feet, body.GetRid(), groups) is not { } hit) return false;
        collider = GodotObject.InstanceFromId(hit.ColliderId);
        shape = hit.Shape;
        if (!ColliderTags.Owner(collider, shape, out ulong id, out int sub) || id == hitOwner && sub == hitSub) return false;
        if (PlatformRise.Lift(markers.Find(ColliderTags.Of(collider, shape).Breakable), from.Y - hit.Position.Y) is not { } y) return false;
        body.GlobalPosition = new Vector3(feet.X, y, feet.Z);
        return true;
    }
}
