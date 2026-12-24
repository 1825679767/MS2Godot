using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// The climb over a wall's top edge with frames of every length: the wall of field 2000023 at x -1125 (top 4800), climbed by the
/// own player from many heights with the up key held. StateClimb::MoveUp moves the whole frame's way while the hands (feet + 90)
/// have a wall (state.cpp:1505-1513), and StateClimb::FUN_1417bda60 then looks for it at feet + 54 (state.cpp:1254-1266): a frame
/// longer than 120 ms from just under the top finds none and the pc falls. Every climb here must end
/// standing on the top or its edge.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when it holds, else 1.
///   godot-mono --headless --path . res://tests/climb_top_hitch.tscn
/// </summary>
public partial class ClimbTopHitchCheck : Node
{
    const int FieldId = 2000023, Runs = 400, MaxSteps = 900;
    const float Top = 4800;
    /// <summary>A body that stands on the wall's edge rests on its round foot, up to 5 under the top in these runs.</summary>
    const float EdgeRest = 10;
    static readonly Vec3 Before = new(-1165, -3600, 3930);

    Player pc;
    int frame;

    public override void _Ready()
    {
        ColliderGroups.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.FindById(packs, FieldId).XBlock);
        var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.Cubes = CubeGrid.From(map);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = pc.Live = pc.CheckClimb = true;
        pc.BoundsMin = Vector3.One * -20000;
        pc.BoundsMax = Vector3.One * 20000;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 5) return;
        SetPhysicsProcess(false);
        bool ok = false;
        try { ok = Climbs(); }
        catch (Exception e) { GD.Print(e.ToString()); }
        GD.Print($"climb top hitch: {(ok ? "ok" : "FAIL")}");
        GetTree().Quit(ok ? 0 : 1);
    }

    bool Climbs()
    {
        const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
        var step = typeof(Player).GetMethod("Step", Own);
        var take = typeof(Player).GetMethod("TryClimb", Own);
        var wallHit = typeof(Player).GetField("wallHit", Own);
        var rnd = new Random(1);
        int over = 0;
        var bad = new List<string>();
        for (int run = 0; run < Runs; run++)
        {
            pc.ResetMotion();
            pc.Input2 = Vector2.Zero;
            pc.GlobalPosition = FieldBuilder.ToGodotPoint(Before + new Vec3(0, (run % 5 - 2) * 20, rnd.NextDouble() * 400));
            pc.SetRotZ(90);
            wallHit.SetValue(pc, true);
            if (!(bool)take.Invoke(pc, null)) { bad.Add($"run {run}: no climb"); continue; }
            pc.Input2 = new Vector2(0, 1);
            double dt = 0;
            float last = 0;
            for (int i = 0; i < MaxSteps && pc.State == Player.MoveState.Climb; i++)
            {
                last = CubeGrid.Ms2(pc.GlobalPosition).Z;
                dt = rnd.Next(4) == 0 ? 0.03 + rnd.NextDouble() * 0.22 : 1.0 / 60;
                step.Invoke(pc, new object[] { dt });
                pc.Anim.Advance(dt);
            }
            float landed = CubeGrid.Ms2(pc.GlobalPosition).Z;
            pc.Input2 = Vector2.Zero;
            for (int i = 0; i < 120; i++)
            {
                step.Invoke(pc, new object[] { 1.0 / 60 });
                pc.Anim.Advance(1.0 / 60);
            }
            float z = CubeGrid.Ms2(pc.GlobalPosition).Z;
            if (pc.State == Player.MoveState.Idle && z >= Top - EdgeRest) over++;
            else bad.Add($"run {run}: {pc.State} at {z:0.###} (climb left at {landed:0.###}) after a frame of {dt * 1000:0} ms from {last:0.###}");
        }
        GD.Print($"climb top hitch: {over} of {Runs} climbs over the top");
        foreach (var b in bad.Take(12)) GD.Print("  " + b);
        return bad.Count == 0;
    }
}
