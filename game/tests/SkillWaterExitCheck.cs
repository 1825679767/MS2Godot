using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/skill_water_exit.tscn) of the own skill state's water exit: StateSkill::vfunc_3 @0x1417e6820
/// (stateskill.cpp:605-614) tests the body's hit report first in the state's update (PCBase::FUN_141675ed0, pcbase.cpp:4328:
/// an entity of kind 8) and on water sends SendSkillMode4 and leaves for StateSwim (vfunc_7(0x1b)). Knight ShieldRush
/// (10100091, a 450 rush) starts on land 100 short of a water floor and rushes into it:
/// - the HUD's leave (<see cref="Player.SkillLeavesForWater"/>, the mode 4 send) runs once, in the step the body is on water;
/// - the sequence stops there and the body is in the swim state;
/// - the rush does not carry on over the water (the body stops well short of the rush's 450).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class SkillWaterExitCheck : Node3D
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
        Floor(new Vector3(0, 0, -1200), "", false);   // the rush (client +x) runs along Godot +z
        Floor(new Vector3(0, 0, 1200), "water", true);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.GlobalPosition = new Vector3(0, 160, -100);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    // a floor 2400 x 2400 with its top at y 150, as MoveEffectsCheck builds them
    void Floor(Vector3 at, string material, bool water)
    {
        var sb = new StaticBody3D { Position = at + new Vector3(0, 75, 0) };
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2400, 150, 2400) } };
        FieldBuilder.TagGround(cs, material);
        if (water) cs.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        sb.AddChild(cs);
        AddChild(sb);
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    void Run()
    {
        for (int i = 0; i < 30; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }   // land
        Expect(!pc.OnWater, "the body starts on water");
        var table = Ms2.Formats.World.SkillTable.For(packs);
        var m = table.Motion(ShieldRush, 1, 0);
        var st = table.StateMove(ShieldRush);
        Expect(m != null, "ShieldRush motion missing");
        if (m == null) return;
        var move = new CastMove(m.MoveType, m.KeyMove, m.MoveDistance, m.MoveAngle, st.MoveType, st.MovingInMovekey, st.MagicControl,
            new System.Numerics.Vector3(1, 0, 0), m.IgnoreCollisionGroups);
        Expect(pc.PlaySkillSequence(Sequence, 1, move, 0), $"{Sequence} did not play");
        var start = pc.GlobalPosition;
        int leaves = 0;
        float? leftAt = null;
        pc.SkillLeavesForWater = () => { leaves++; leftAt ??= pc.GlobalPosition.Z; };
        int steps = 0;
        for (; steps < 90 && pc.SkillSequence != null; steps++)
        {
            step.Invoke(pc, new object[] { (double)Dt });
            pc.Anim.Advance(Dt);
        }
        var end = pc.GlobalPosition;
        Expect(leaves == 1, $"the HUD's leave ran {leaves} times");
        Expect(pc.SkillSequence == null, "the sequence still plays on the water");
        Expect(pc.State == Player.MoveState.Swim, $"the body is in {pc.State}, not the swim");
        Expect(pc.OnWater, "the body ended off the water");
        Expect(end.Z - start.Z < 300, $"the rush carried on {end.Z - start.Z:0} over the water");
        Expect(leftAt is float x && x >= 0, $"the leave ran at z {leftAt}, before the water");
        GD.Print($"skill water exit: left at z {(leftAt ?? float.NaN):0} after {steps} steps, state {pc.State}, moved {end.Z - start.Z:0}, {leaves} leave(s)");
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        SetProcess(false);
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        foreach (var f in fails) GD.Print($"skill water exit: FAIL {f}");
        GD.Print($"skill water exit: {(fails.Count == 0 ? "OK" : "FAIL")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
