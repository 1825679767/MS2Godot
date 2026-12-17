using System.Collections.Generic;
using Godot;

namespace Ms2Godot.Movement;

/// <summary>
/// A skill magic guide's own body (<see cref="Ms2.Ui.Skills.IGuideMover"/>): CSkillMagicControlGuide has no vfunc_10 of its
/// own, so PCBase::vfunc_10 (@0x14166b550, pcbase.cpp:905-925) makes its controller: GameObjectController::CreateController
/// at the create point with m_unk_620's height 105 and radius 25 (pcbase.cpp:785), then SetGroups(0x389), the groups its
/// moves meet (0, 3, 7, 8, 9: the field, not the pcs' group 2 or the npcs' 4). Its steps are PCBase::vfunc_68 with
/// bNoVelocity (StateSkillMagicControl::vfunc_3, stateskillmagiccontrol.cpp:94): no gravity or fall step, the controller's
/// up / side / down move (<see cref="NxController.Move"/>), back to the old feet when the result is not finite, then the
/// world box's slide. Game axes in and out (x, y ground, z up); no allocation per move.
/// The client's guide controller is on the pcs' group 2 (PCBase::vfunc_10 calls vfunc_109(1), SetCollisionGroup(2),
/// pcbase.cpp:2254-2260) and a fishing float on 5 (CFishingGuideObject::vfunc_11's vfunc_109(0), cubecraft_1.cpp:1053):
/// the pcs' 0x399 and the down rays' 0x389 hold neither, only an npc controller's 0x38d holds 2, and no npc here sweeps,
/// so this body stays on no layer. vfunc_68's nFlags take the guide's own buffs' ignore groups (GetIgnoreCollisionGroups,
/// pcbase.cpp:1771: m_unk_748 of the guide, which no buff targets), so none.
/// The force zones' push (FUN_141bc8420, :1772-1776) joins the step when <see cref="ForceRegions"/> / <see cref="ForceNpcs"/>
/// are set (the magic guide's; the field's zones and the npcs' casts, as the own player's).
/// </summary>
public sealed class GuideBody : Ms2.Ui.Skills.IGuideMover
{
    /// <summary>PCBase::vfunc_10's SetGroups(0x389): the groups the guide's moves meet.</summary>
    public const uint Groups = 0x389;

    /// <summary>The field's region skill objects (FUN_141bc8420's first zones); null for none.</summary>
    public Ms2.Formats.World.RegionSkillObjects ForceRegions;
    /// <summary>The npcs' cast zones (FUN_141bc8420's next ones), refilled each frame by the field's npcs; null for none.</summary>
    public IReadOnlyList<Ms2.Formats.World.ForceZone.Source> ForceNpcs;

    readonly CharacterBody3D body;
    readonly NxController nx;
    readonly Vector3 boundsMin, boundsMax;   // WorldService m_boundsMin / m_boundsMax, field axes
    System.Numerics.Vector3 last;            // the feet at the last move or place, kept once the body is freed

    GuideBody(CharacterBody3D body, NxController nx, Vector3 boundsMin, Vector3 boundsMax)
    {
        this.body = body;
        this.nx = nx;
        this.boundsMin = boundsMin;
        this.boundsMax = boundsMax;
    }

    /// <summary>The body under <paramref name="parent"/> (the field) with its feet at <paramref name="feet"/> (game axes):
    /// CreateController puts the capsule there with no sweep. <paramref name="faces"/> is the field's mesh face cache,
    /// <paramref name="boundsMin"/> / <paramref name="boundsMax"/> the field's box (<see cref="Player.BoundsMin"/>).</summary>
    public static GuideBody Create(Node parent, NxController.FaceGrids faces, Vector3 boundsMin, Vector3 boundsMax, System.Numerics.Vector3 feet)
    {
        var body = new CharacterBody3D { Name = "MagicGuideBody", CollisionLayer = 0, CollisionMask = Groups };
        var collision = new CollisionShape3D
        {
            Name = "Collision",
            Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height },
            Position = new Vector3(0, MoveConfig.Height / 2, 0),
        };
        body.AddChild(collision);
        parent.AddChild(body);
        body.GlobalPosition = ToGodot(feet);
        return new GuideBody(body, new NxController(body, collision, faces), boundsMin, boundsMax) { last = feet };
    }

    static Vector3 ToGodot(System.Numerics.Vector3 v) => new(v.X, v.Z, -v.Y);
    static System.Numerics.Vector3 ToGame(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>Whether the body is still in the scene (the field's end frees it with the field).</summary>
    public bool Alive => GodotObject.IsInstanceValid(body);

    /// <summary>The feet point now, game axes; the last one once the body is freed.</summary>
    public System.Numerics.Vector3 Feet => Alive ? ToGame(body.GlobalPosition) : last;

    /// <summary>
    /// PCBase::vfunc_68 (pcbase.cpp:1820-1866) for the guide's step: <paramref name="step"/> plus the force zones' push over
    /// <paramref name="dt"/> seconds (FUN_141bc8420 at the feet, :1771-1776; a guide is never dead; a rising zone's bNoVelocity
    /// changes nothing as the guide passes 1), the controller's move by it when it is not ZERO (:1822), back to the old feet when the result is not finite (:1825-1828), then the world box: feet outside
    /// its x or y sides, or above its top, take the move back on those axes with one more controller move (FUN_141bd36f0,
    /// :1842-1862; the up / down part dropped while the move goes down). Returns the feet point; a freed body (the field
    /// already gone) does not move and returns its last feet.
    /// </summary>
    public System.Numerics.Vector3 Move(System.Numerics.Vector3 step, float dt = 0f)
    {
        if (!Alive) return last;
        var old = body.GlobalPosition;
        if (dt > 0f && (ForceRegions != null && ForceRegions.Objects.Count > 0 || ForceNpcs is { Count: > 0 })
            && Ms2.Formats.World.ForceZone.Step(ToGame(old), false, dt, ForceRegions, ForceNpcs, out var push, out _))
            step += push;
        var delta = ToGodot(step);
        if (delta != Vector3.Zero) nx.Move(delta);
        var p = body.GlobalPosition;
        if (!p.IsFinite()) { body.GlobalPosition = old; return last = ToGame(old); }
        float fx = p.X, fy = -p.Z, fz = p.Y;
        var mask = Vector3.Zero;
        if (fx < boundsMin.X || !(fx <= boundsMax.X)) mask.X = 1;
        if (fy < boundsMin.Y || !(fy <= boundsMax.Y)) mask.Z = 1;
        if (!(fz <= boundsMax.Z)) mask.Y = 1;
        if (mask.Y != 0 && delta.Y < 0) mask.Y = 0;
        var slide = -delta * mask;
        if (slide != Vector3.Zero && slide.IsFinite())
        {
            var prev = body.GlobalPosition;
            nx.Move(slide);
            if (!body.GlobalPosition.IsFinite()) body.GlobalPosition = prev;
        }
        return last = ToGame(body.GlobalPosition);
    }

    /// <summary>PCBase::vfunc_19: the body at <paramref name="feet"/> (game axes), no sweep.</summary>
    public void Place(System.Numerics.Vector3 feet)
    {
        last = feet;
        if (Alive) body.GlobalPosition = ToGodot(feet);
    }

    /// <summary>The guide's remove or the field's end: the controller is released with the object.</summary>
    public void Dispose()
    {
        if (Alive) body.QueueFree();
    }
}
