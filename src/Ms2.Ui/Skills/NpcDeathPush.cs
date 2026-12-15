using System.Numerics;
using Ms2.Formats.World;

namespace Ms2.Ui.Skills;

/// <summary>
/// The dead body a killing hit throws (CNpc::MakeDeadPhysXActor, unit_14108e1e0_npcactorandvibrate.cpp:1695-1789), in client
/// space and game units (cm): a box of the npc's collision size whose centre starts at <paramref name="Centre"/>, turned
/// <paramref name="TurnZ"/> radians about z, launched at <paramref name="Velocity"/> (units/s) under the scene's gravity.
/// <paramref name="HasBody"/> is false when a collision size is not above 0 (PhysX makes no actor for a box without mass;
/// INFERRED). <paramref name="PushUp"/> is the skill's up push after the random rate, which decides the up action.
/// </summary>
public readonly record struct NpcPushLaunch(Vector3 Centre, Vector3 HalfExtents, float TurnZ, Vector3 Velocity, float PushUp,
    bool HasBody);

/// <summary>
/// What one damage record gives the death push: the skill row of a cast's or a splash's record below 0 (m_spSkillRow, the
/// record's level; <paramref name="Skill"/> null for a skill the table lacks: no row), its attack's direction (m_nD80,
/// <paramref name="Direction"/> null without the attack, kept as it was), and a cast's hit direction <paramref name="Hit"/>
/// (vfunc_33's kHit, <see cref="Ms2.Ui.Hud.DamageHitEffects.AimDirection"/>; a splash does not change the basis).
/// </summary>
public readonly record struct NpcHitPush(SkillPush? Skill, int? Direction, Vector3 Hit);

/// <summary>
/// The npc death push (CNpc::MakeDeadPhysXActor @0x141096f00 and its callers CNpc::vfunc_33 / vfunc_35): which kills throw the
/// body, the launch, the dead action it picks again, and when our body is released.
/// </summary>
public static class NpcDeathPush
{
    /// <summary>Client constant NPCRandomDeadPushRate: the push varies by up to this part either way.</summary>
    public const float RandomRate = 0.1f;

    /// <summary>
    /// The most push bodies alive at once. The client keeps every body until the npc goes (8 collision groups by a serial,
    /// :1698/:1760); ours go after the landing, and a death over this count dies where it stands (the action is still picked).
    /// </summary>
    public const int MaxBodies = 64;

    /// <summary>
    /// The release: PhysX 2.8's sleep (the body's default energy test, which for a body whose turn is frozen, NX_BF_FROZEN_ROT,
    /// is a speed under 0.1 m/s, <see cref="PhysXScene.SleepSpeed"/>, held for the wake counter's 0.4 s) or
    /// <see cref="MaxFlightMs"/> after the throw. The client never releases the body before the npc
    /// goes (CNpc::vfunc_53 keeps moving the npc to it, :2373); ours is released once it rests and the npc stays where it was put.
    /// </summary>
    public const float SleepSpeed = PhysXScene.SleepSpeed;
    public const uint SleepMs = PhysXScene.WakeMs, MaxFlightMs = 3000;

    /// <summary>The push box's PhysX group: FUN_141097b40(6) (:1775) moves the box's shapes to group 6.</summary>
    public const int BoxGroup = 6;

    /// <summary>
    /// The groups whose shapes the push box meets: all of ours (0-10: the ground and field groups 0, 3, 7, 8, 9, the pc's
    /// controller 2, an npc's controller 4 alive and 5 dead or out, the other push boxes 6, the vibrate debris 10). The client
    /// sets no group pair flag and no filter equation (no setGroupCollisionFlag, setFilterOps, setFilterBool or
    /// setFilterConstant call), so the PhysX 2.8.4 runtime the client loads (PhysXCore64.dll) keeps its scene's defaults: the
    /// scene ctor (@0x1801d4140, at 0x1801d4ac3-0x1801d4b0b) sets the filter ops to AND, AND, AND, both constants to 0, the
    /// bool to false and every one of the 32x32 group pair flags to 1, and the pair filter (@0x180012060) collides when
    /// ((G0 AND K0) AND (G1 AND K1)) != 0 equals that bool: 0 == false, so every pair collides whatever the groupsMask. The
    /// box's s_aDeadGroupMask bit (:217, :1760) filters nothing: the boxes bump each other, and every controller's kinematic
    /// capsule (the CCT's proxy actor, NxCharacter CapsuleController.cpp, collision kept on for dynamic shapes) pushes them.
    /// </summary>
    public const uint BoxMask = 0x7FF;

    /// <summary>Whether a shape of <paramref name="group"/> and the push box collide (<see cref="BoxMask"/>).</summary>
    public static bool BoxMeets(int group) => group is >= 0 and < 32 && (BoxMask >> group & 1) != 0;

    /// <summary>
    /// Whether a controller's move with these active groups stops at a push box (NxController::move's activeGroups; the pc
    /// 0x389 and 0x399, an npc 0x38d: pcbase.cpp:917, pc.cpp:805, unit_14108e1e0_npcactorandvibrate.cpp:540). None holds
    /// group 6, so a pc or npc walks through a corpse while its proxy capsule pushes the box: one way.
    /// </summary>
    public static bool SweepStops(uint activeGroups) => (activeGroups >> BoxGroup & 1) != 0;

    /// <summary>
    /// The hit basis CNpc::vfunc_33 keeps from every cast record (m_unkD88, :1882-1890): identity for a zero
    /// <paramref name="hit"/>, else the columns right = hit x Z (unit), forward = -(right x Z) (unit), Z.
    /// </summary>
    public static void Basis(Vector3 hit, out Vector3 right, out Vector3 forward)
    {
        if (hit == Vector3.Zero)
        {
            right = Vector3.UnitX;
            forward = Vector3.UnitY;
            return;
        }
        right = UnitCross(hit, Vector3.UnitZ);
        forward = -UnitCross(right, Vector3.UnitZ);
    }

    /// <summary>
    /// MakeDeadPhysXActor's launch, in the client's order of CRT draws. Without a skill row (<paramref name="skill"/> null)
    /// the body hops 0.2 m and nothing is drawn. With one: up = skill up % * npc up, back = skill back % * npc back, then back
    /// and up each times 1 + FUN_14109ace0() * rate (a rand in [-1, 1], back drawn first); both nearly 0 (|x| &lt; 1e-6) ends
    /// here (null, no body and no new action). Then the turn of the throw by the attack's direction
    /// (<paramref name="direction"/>, m_nD80): 2 n * 30 degrees, 1 -n * 30, with n = rand() % 3 &gt; 1 ? rand() % 3 : 1;
    /// 3 n = rand() % 3, n * 30 degrees, negated when rand() % 2; any other value no turn. The height is 0.2 m plus up, the
    /// distance the back push (metres). Without a scene (<paramref name="gravity"/> null) it ends after the draws (null).
    /// The body: time to the top t = sqrt(2 up / g) (g the scene's gravity down, m/s²), up speed t g, flat speed
    /// back / (2 t) along basis * MakeZRotation(angle) * Y = right sin a + forward cos a; its centre the npc's position
    /// (<paramref name="position"/>) up by half the collision height + 5, turned by the npc's rotation z
    /// (<paramref name="rotZDeg"/>, degrees).
    /// </summary>
    public static NpcPushLaunch? Make(SkillPush? skill, float npcUp, float npcBack, int direction, Vector3 right,
        Vector3 forward, Vector3 position, float rotZDeg, Vector3 collision, float? gravity, Func<int> rand,
        float rate = RandomRate)
    {
        float up = 0.2f, back = 0f, pushUp = 0f, pushBack = 0f, angle = 0f;
        if (skill is { } s)
        {
            pushUp = s.Up * 0.01f * npcUp;
            pushBack = s.Back * 0.01f * npcBack;
            pushBack *= 1f + Random(rand) * rate;
            pushUp *= 1f + Random(rand) * rate;
            if (MathF.Abs(pushBack) < 1e-6f && MathF.Abs(pushUp) < 1e-6f) return null;
            if (direction is 1 or 2)
            {
                int n = rand() % 3 > 1 ? rand() % 3 : 1;
                angle = n * 30f * (direction == 1 ? -1f : 1f);
            }
            else if (direction == 3)
            {
                angle = rand() % 3 * 30f;
                if (rand() % 2 != 0) angle = -angle;
            }
        }
        back += pushBack;
        up += pushUp;
        if (gravity is not { } gUnits) return null;
        float g = -gUnits * 0.01f;
        float a = angle * 3.1415927f / 180f;
        var half = collision * 0.5f;
        bool body = collision.X > 0f && collision.Y > 0f && collision.Z > 0f && g > 0f;
        var velocity = Vector3.Zero;
        if (body)
        {
            float time = MathF.Sqrt(up * 2f / g);
            var dir = right * MathF.Sin(a) + forward * MathF.Cos(a);
            velocity = (dir * (back / (time * 2f)) + new Vector3(0, 0, time * g)) * 100f;
        }
        return new NpcPushLaunch(position + new Vector3(0, 0, half.Z + 5f), half, rotZDeg * 3.1415927f / 180f, velocity, pushUp,
            body);
    }

    /// <summary>
    /// The dead action MakeDeadPhysXActor picks after the body (:1777-1786): a random default action ("Dead_A" for none), then
    /// when the up push is above 0 a random up action (drawn only for a non-empty list) that <paramref name="model"/> has
    /// (<paramref name="hasSequence"/>, NiActorManager::FindSequenceID) replaces it.
    /// </summary>
    public static string PickDeadAction<T>(NpcRow row, float pushUp, T model, Func<T, string, bool> hasSequence, Func<int> rand)
    {
        var action = row.RandomDeadDefaultAction(rand);
        if (pushUp > 0f)
        {
            var up = row.RandomDeadUpAction(rand);
            if (up.Length != 0 && hasSequence(model, up)) action = up;
        }
        return action;
    }

    /// <summary>
    /// True when the body moving at <paramref name="velocity"/> (units/s; the game passes the frame's displacement over the
    /// frame time, with a vertical part within 2 g dt dropped: the solver lifts a box that hits the floor out of the contact's
    /// skin for a few steps) is released at
    /// <paramref name="now"/> (ms): slow
    /// (under <see cref="SleepSpeed"/>) since <paramref name="slowSince"/> for <see cref="SleepMs"/>, or
    /// <see cref="MaxFlightMs"/> after <paramref name="made"/>. <paramref name="slowSince"/> is -1 while moving.
    /// </summary>
    public static bool Landed(Vector3 velocity, long now, long made, ref long slowSince)
    {
        if (velocity.LengthSquared() >= SleepSpeed * SleepSpeed) slowSince = -1;
        else if (slowSince < 0) slowSince = now;
        return slowSince >= 0 && now - slowSince >= SleepMs || now - made > MaxFlightMs;
    }

    /// <summary>FUN_14109ace0: -1 + 2 * rand() / 32767.</summary>
    static float Random(Func<int> rand) => -1f + 2f * rand() / 32767f;

    /// <summary>efd::Point3::UnitCross: the cross product, unit (zero stays zero).</summary>
    static Vector3 UnitCross(Vector3 a, Vector3 b) => SkillHit.Unitize(Vector3.Cross(a, b));
}
