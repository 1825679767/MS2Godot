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
        GD.Print($"skill move vector: moveType 0 kept {kept}, moveType 2 took {input}, chained {chained}, early sync {early}");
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
