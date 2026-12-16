using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2Godot.Movement;

/// <summary>
/// Ladder and rope entities of a field (models with the Ladder or Rope mixin), in Godot space.
/// PC::FUN_141659b80 tests each one: its base is Position + RotationToDirection(Rotation) * ExtrudeOffset, and it is
/// usable when Climbable is set.
/// </summary>
public sealed class Climbables
{
    public sealed class Climb
    {
        public string Name;
        public bool IsRope;
        public Vector3 Position;      // entity position, Godot space
        public float YawDeg;          // entity Rotation.z
        public float Extrude;         // ExtrudeOffset
        public bool Usable;           // Climbable (0x4df0c0de); a rope / ladder trigger event sets it (world/FieldTriggers)
        public FieldEntity Entity;
        public Rid Body;              // the body of its NIF meshes (FieldBuilder.ClimbBodies); none when it has no mesh
        // The bodies of its vertical stack (every climbable of its kind and yaw whose base lies within StackReach of its own,
        // its own included), distinct: what a jump off it rises through (NxController.IgnoreClimb). One body for most
        // stacks (the group's ClimbBody); a body per segment for trigger and vibrate ladders, two for a stack across two
        // collision groups. Null when none has a mesh. Gathered at load; the up pass reads it with no allocation.
        public Rid[] StackBodies;
        public Vector3 Base => Position + Direction(YawDeg) * Extrude;
    }

    public readonly List<Climb> All = new();

    /// <summary>How far apart two segments' bases may lie across the ground and still be one stack (Climb.StackBodies).</summary>
    public const float StackReach = 10f;

    /// <summary>GameObject::RotationToDirection: -Y turned by -z degrees (MS2 axes), as a Godot vector.</summary>
    public static Vector3 Direction(float yawDeg)
    {
        float r = Mathf.DegToRad(yawDeg);
        return FieldBuilder.ToGodotPoint(new Vec3(Math.Sin(r), -Math.Cos(r), 0));
    }

    /// <summary>A ladder or rope entity: a model with the Ladder or Rope mixin.</summary>
    public static bool IsClimbable(FieldEntity e) =>
        e.HasMixin("Ladder") || e.ModelName == "Ladder" || e.HasMixin("Rope") || e.ModelName == "Rope";

    public static Climbables From(FieldMap map, IReadOnlyDictionary<FieldEntity, FieldBody> bodies = null)
    {
        var c = new Climbables();
        foreach (var e in map.Entities)
        {
            if (!IsClimbable(e)) continue;
            bool ladder = e.HasMixin("Ladder") || e.ModelName == "Ladder";
            bool rope = e.HasMixin("Rope") || e.ModelName == "Rope";
            c.All.Add(new Climb
            {
                Name = e.Name,
                IsRope = rope && !ladder,
                Position = FieldBuilder.ToGodotPoint(e.Position),
                YawDeg = (float)e.RotationDeg.Z,
                Extrude = (float)e.Number("ExtrudeOffset"),
                Usable = e.Bool("Climbable"),
                Entity = e,
                Body = bodies != null && bodies.TryGetValue(e, out var b) ? b.Rid : default,
            });
        }
        c.GatherStacks();
        return c;
    }

    /// <summary>
    /// Climb.StackBodies for every climbable. Retail ropes have no PhysX meshes (0 of 8266 on the KMS data, 0 of 8029 on
    /// GMS2), so a rope's stack is null and a rope jump has nothing to pass through; ladders only set it (Player.LadderUpdate).
    /// </summary>
    void GatherStacks()
    {
        var one = new Dictionary<Rid, Rid[]>();   // a stack of one body shares one array
        var found = new List<Rid>();
        foreach (var l in All)
        {
            found.Clear();
            var b = l.Base;
            foreach (var o in All)
            {
                if (!o.Body.IsValid || o.IsRope != l.IsRope || o.YawDeg != l.YawDeg) continue;
                var ob = o.Base;
                if (new Vector2(ob.X - b.X, ob.Z - b.Z).Length() > StackReach) continue;
                if (!found.Contains(o.Body)) found.Add(o.Body);
            }
            if (found.Count == 0) continue;
            if (found.Count > 1) { l.StackBodies = found.ToArray(); continue; }
            if (!one.TryGetValue(found[0], out var arr)) one[found[0]] = arr = new[] { found[0] };
            l.StackBodies = arr;
        }
    }

    /// <summary>
    /// PC::FUN_141659b80 for the ladder model: side 1 = from below / beside (probe 90 above the feet, 50 reach),
    /// side 2 = from the top (probe 75 below, 70 reach); the probe height must lie within 150 above the base.
    /// </summary>
    public Climb Find(Vector3 feet, int side, Climb sameYawAs = null)
    {
        var my = feet;
        float reach = MoveConfig.LadderReach;
        if (side == 2) { my.Y -= MoveConfig.LadderProbeDown; reach = MoveConfig.LadderReachDown; }
        else my.Y += MoveConfig.LadderProbeUp;
        foreach (var l in All)
        {
            if (l.IsRope) continue;   // ladders only; ropes: FindRope
            var b = l.Base;
            if (new Vector2(my.X - b.X, my.Z - b.Z).Length() >= reach) continue;
            if (my.Y < b.Y || my.Y > b.Y + MoveConfig.LadderSpan) continue;
            if (!l.Usable) continue;
            // StateLadder::FUN_1417d8b20: a following segment must have the same rotation
            if (sameYawAs != null && l != sameYawAs && l.YawDeg != sameYawAs.YawDeg) continue;
            return l;
        }
        return null;
    }

    /// <summary>
    /// PC::FUN_141659b80 for the rope model: side 2 probes 75 below the feet with a 70 reach, any other side
    /// <paramref name="height"/> above with a 50 reach (90 to take hold, 150 / 90 for the next segment in StateRope).
    /// </summary>
    public Climb FindRope(Vector3 feet, int side, float height = 90f)
    {
        var my = feet;
        float reach = MoveConfig.LadderReach;
        if (side == 2) { my.Y -= MoveConfig.LadderProbeDown; reach = MoveConfig.LadderReachDown; }
        else my.Y += height;
        foreach (var l in All)
        {
            if (!l.IsRope) continue;
            var b = l.Base;
            if (new Vector2(my.X - b.X, my.Z - b.Z).Length() >= reach) continue;
            if (my.Y < b.Y || my.Y > b.Y + MoveConfig.LadderSpan) continue;
            if (!l.Usable) continue;
            return l;
        }
        return null;
    }
}
