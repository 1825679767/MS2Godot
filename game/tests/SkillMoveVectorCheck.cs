using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/skill_move_vector.tscn) of the own body's move vector (GameObject m_pos98) in the skill state:
/// - the state's enter zeroes it (StateSkill::vfunc_4, stateskill.cpp:438);
/// - the server's sync of the running cast sets it (OnSkillSync, scenestategame.cpp:3397: MyPC::vfunc_22, mypc.cpp:987-994,
///   <see cref="Player.SetMoveVector"/>) and a skill outside stateAttr moveType 2 / 3 keeps it, with the move keys held
///   (StateSkill::vfunc_8 writes the move input only for those, stateskill.cpp:642-647);
/// - a moveType 2 skill takes the move input each frame over it;
/// - a skill chained straight from a moveType 2 one zeroes it again on its enter, and a sync that comes before the skill
///   state's first step keeps its move (the enter's zero is done at the enter, not on a later step).
/// - a side key held turns the body (the target yaw) in a moveType 3 skill, and in a moveType 2 one without feature 0xca;
///   with the feature a moveType 2 skill holds the cast's yaw (StateSkill::vfunc_18, stateskill.cpp:730-738).
/// - a moveType 2 / 3 frame's second step that does not move still runs the fall time (a timer, GetFallTime), and the cast's
///   end, a teleport, death, revival and the ride off leave no second move pending.
/// Knight ShieldRush's sequence (10100091) plays both, its move record with moveType 0 and then 2.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SkillMoveVectorCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    PackSet packs;
    int frames;
    const float Dt = 1f / 60;
    const int ShieldRush = 10100091;
    const string Sequence = "Knight_ShieldRush_A";

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, 75, 0) };
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(6000, 150, 6000) } };
        FieldBuilder.TagGround(cs, "");
        sb.AddChild(cs);
        AddChild(sb);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-3000, -2000, -3000);
        pc.BoundsMax = new Vector3(3000, 2000, 3000);
        pc.GlobalPosition = new Vector3(0, 160, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Steps(int n, Vector2 keys)
    {
        for (int i = 0; i < n; i++) { pc.Input2 = keys; step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Run()
    {
        Steps(30, Vector2.Zero);   // land
        var table = Ms2.Formats.World.SkillTable.For(packs);
        var m = table.Motion(ShieldRush, 1, 0);
        var st = table.StateMove(ShieldRush);
        Expect(m != null, "ShieldRush motion missing");
        if (m == null) return;
        CastMove Move(int skillMoveType) => new(m.MoveType, m.KeyMove, m.MoveDistance, m.MoveAngle, skillMoveType, st.MovingInMovekey,
            st.MagicControl, new System.Numerics.Vector3(1, 0, 0), m.IgnoreCollisionGroups);
        var keys = new Vector2(0, 1);   // forward held: the move input (0, 1, 0)
        var server = new Vector3(1, 0, 0);

        Steps(2, keys);
        Expect(pc.MoveVector != Vector3.Zero, "the walk's move vector is zero with a key held");
        Expect(pc.PlaySkillSequence(Sequence, 1, Move(0), 0), $"{Sequence} did not play");
        Steps(2, keys);
        Expect(pc.MoveVector == Vector3.Zero, $"moveType 0: the enter left the move vector {pc.MoveVector}");
        pc.SetMoveVector(server);
        Steps(3, keys);
        Expect(pc.MoveVector == server, $"moveType 0: the server's move became {pc.MoveVector} with the keys held");
        var kept = pc.MoveVector;
        pc.CancelSkillSequence();
        Steps(40, Vector2.Zero);

        Expect(pc.PlaySkillSequence(Sequence, 1, Move(2), 0), $"{Sequence} (moveType 2) did not play");
        Steps(2, keys);
        pc.SetMoveVector(server);
        Steps(1, keys);
        var input = pc.MoveVector;
        Expect(input == new Vector3(0, 1, 0), $"moveType 2: the move vector is {input}, not the move input (0, 1, 0)");

        // a chain or next motion: the moveType 2 skill goes straight into a moveType 0 one (no idle frame between); that
        // skill state's enter zeroes the move vector too
        Expect(pc.PlaySkillSequence(Sequence, 1, Move(0), 0), $"{Sequence} (chained moveType 0) did not play");
        Steps(2, keys);
        var chained = pc.MoveVector;
        Expect(chained == Vector3.Zero, $"chained moveType 0: the enter left the last skill's move vector {chained}");
        pc.CancelSkillSequence();
        Steps(40, Vector2.Zero);

        // the server's sync before the first step of the skill state: the enter's zero came first, the sync's move stays
        Steps(2, keys);
        Expect(pc.PlaySkillSequence(Sequence, 1, Move(0), 0), $"{Sequence} (early sync) did not play");
        pc.SetMoveVector(server);
        Steps(2, keys);
        var early = pc.MoveVector;
        Expect(early == server, $"early sync: the server's move became {early} on the skill state's first steps");
        pc.CancelSkillSequence();
        Steps(40, Vector2.Zero);

        // MyPC::vfunc_53's UpdateTargetYawFromLook (mypc.cpp:2955-2956) under StateSkill::vfunc_18 (stateskill.cpp:730-738): a side
        // key held turns a moveType 3 skill's body (and a moveType 2 one's without feature 0xca); with the feature a moveType 2
        // skill holds the cast's yaw
        float Turn(int moveType, bool feature)
        {
            Player.SkillFeature0xca = feature;
            Steps(20, keys);
            Steps(40, Vector2.Zero);
            float r0 = pc.TargetRotZ;
            Expect(pc.PlaySkillSequence(Sequence, 1, AirMove(moveType), r0), $"{Sequence} (moveType {moveType} turn) did not play");
            Steps(3, new Vector2(1, 0));
            float turned = Mathf.Abs(Mathf.Wrap(pc.TargetRotZ - r0, -180f, 180f));
            pc.CancelSkillSequence();
            Steps(40, Vector2.Zero);
            return turned;
        }
        float turn3 = Turn(3, true), turn2 = Turn(2, false), held2 = Turn(2, true);
        Player.SkillFeature0xca = null;
        Expect(Mathf.Abs(turn3 - 90f) < 1f, $"moveType 3 with a side key: the target yaw turned {turn3}, not 90");
        Expect(Mathf.Abs(turn2 - 90f) < 1f, $"moveType 2 without feature 0xca and a side key: the target yaw turned {turn2}, not 90");
        Expect(held2 < 0.01f, $"moveType 2 with feature 0xca and a side key: the target yaw turned {held2}, not held");

        // a moveType 2 / 3 skill's input move is a second vfunc_68 (stateskill.cpp:2866-2874) with its own controller step,
        // so a cast in the air falls by two gravity steps a frame, a zero input step included; moveType 0 by one. ShieldRush is
        // a movingInMovekey skill, whose record has no time left here (no second step, :2867), so the cast drops that flag
        CastMove AirMove(int skillMoveType) => new(m.MoveType, m.KeyMove, m.MoveDistance, m.MoveAngle, skillMoveType, false,
            st.MagicControl, new System.Numerics.Vector3(1, 0, 0), m.IgnoreCollisionGroups);
        float Drop(int moveType)
        {
            pc.GlobalPosition = new Vector3(0, 1000, 0);   // well inside the bounds (BoundsMax.Y 2000 clamps)
            // the warp keeps the last ground hit, whose standing-still skip (pcbase.cpp:1778-1780) would hold the body: clear the
            // controller's collision flags as a fall start does (ClearCollisionFlags)
            var hit = typeof(Player).GetField("nxHit", BindingFlags.Instance | BindingFlags.NonPublic);
            hit.SetValue(pc, System.Enum.ToObject(hit.FieldType, 0));
            Steps(1, Vector2.Zero);
            Expect(pc.PlaySkillSequence(Sequence, 1, AirMove(moveType), 0), $"{Sequence} (moveType {moveType} in the air) did not play");
            float y0 = pc.GlobalPosition.Y;
            Steps(5, Vector2.Zero);
            float d = y0 - pc.GlobalPosition.Y;
            pc.CancelSkillSequence();
            Steps(60, Vector2.Zero);
            return d;
        }
        float drop0 = Drop(0), drop2 = Drop(2);
        var inputMoves = typeof(Player).GetField("skillInputMoves", BindingFlags.Instance | BindingFlags.NonPublic);
        float HeldFall()
        {
            const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
            var integrate = typeof(Player).GetMethod("IntegrateStep", F);
            var air = typeof(Player).GetField("airTime", F);
            var hit = typeof(Player).GetField("nxHit", F);
            pc.GlobalPosition = new Vector3(0, 1000, 0);
            hit.SetValue(pc, System.Enum.ToObject(hit.FieldType, 0));
            // a rising zone whose top is the body's feet (field axes x, y, z up): it lifts by 0 and holds the body (bNoVelocity)
            pc.ForceNpcs.Add(new Ms2.Formats.World.ForceZone.Source(new System.Numerics.Vector3(0, 0, 700),
                new Ms2.Formats.World.PushCylinder(0, 200, 500, 0, 300)));
            Expect(pc.PlaySkillSequence(Sequence, 1, AirMove(2), 0), $"{Sequence} (moveType 2 at a zone's top) did not play");
            air.SetValue(pc, 0f);
            for (int i = 0; i < 10; i++)
            {
                inputMoves.SetValue(pc, true);
                integrate.Invoke(pc, new object[] { Dt, new Vector3(1, 0, 0), 0u, false });   // the motion's move
                integrate.Invoke(pc, new object[] { Dt, Vector3.Zero, 0u, true });            // no key held: no move
            }
            float t = (float)air.GetValue(pc);
            Expect(Mathf.Abs(pc.GlobalPosition.Y - 1000) < 0.01f, $"the rising zone's top did not hold the body: y {pc.GlobalPosition.Y}");
            pc.ForceNpcs.Clear();
            pc.CancelSkillSequence();
            Steps(60, Vector2.Zero);
            return t;
        }
        // the second step adds at least g dt^2 / 2 a frame (FUN_1412407f0's fall step with the fall time at 0)
        float least = 5 * 0.5f * -MoveConfig.SceneGravity * Dt * Dt * 0.9f;
        Expect(drop2 - drop0 >= least, $"moveType 2 in the air: fell {drop2} vs moveType 0's {drop0}, not a second gravity step (>= {least} more)");
        // both calls read the frame's one fall time (a timer, GetFallTime), so the second step is the first again: twice the drop
        Expect(Mathf.Abs(drop2 - 2 * drop0) < 0.05f * drop0, $"moveType 2 in the air: fell {drop2}, not twice moveType 0's {drop0} (one fall time a frame)");
        // the fall time is a timer: a moveType 2 / 3 frame whose second step does not move (:1822, a rising zone's top with no
        // key held) still runs it by the frame's dt, though the first step put it back for the second
        float held = HeldFall();
        Expect(Mathf.Abs(held - 10 * Dt) < Dt / 2, $"moveType 2 at a rising zone's top, a second step that does not move: the fall time ran {held}, not {10 * Dt}");
        // the cast's end, a teleport, death, revival and the ride off leave no second move (or its fall-time hold) pending
        var cleared = new List<string>();
        void Cleared(string what, System.Action path)
        {
            Expect(pc.PlaySkillSequence(Sequence, 1, AirMove(2), 0), $"{Sequence} ({what}) did not play");
            Steps(1, new Vector2(1, 0));
            inputMoves.SetValue(pc, true);
            path();
            if (pc.SkillInputMovePending) Expect(false, $"{what} left the skill's second move pending");
            else cleared.Add(what);
            pc.CancelSkillSequence();
            Steps(20, Vector2.Zero);
        }
        Cleared("cancel", pc.CancelSkillSequence);
        Cleared("teleport", pc.ResetMotion);
        Cleared("death", () => pc.EnterDead(false, 0));
        Cleared("revival", pc.EnterRevival);
        pc.LeaveDeath();
        Steps(20, Vector2.Zero);
        pc.RideOn(new Mount { Data = new RideData { Id = 1, RunSpeed = 5 }, Visual = new Node3D() });
        Steps(2, Vector2.Zero);
        inputMoves.SetValue(pc, true);
        pc.RideOff();
        if (pc.SkillInputMovePending) Expect(false, "the ride off left the skill's second move pending");
        else cleared.Add("ride off");
        GD.Print($"skill move vector: turn 3: {turn3} 2: {turn2} 2+0xca: {held2}; moveType 0 kept {kept}, moveType 2 took {input}, chained {chained}, early sync {early}, air drop 0: {drop0} 2: {drop2}; held fall time {held}; cleared by {string.Join(", ", cleared)}");
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        SetProcess(false);
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.Print($"skill move vector: FAIL {f}");
        GD.Print($"skill move vector: {(fails.Count == 0 ? "OK" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
