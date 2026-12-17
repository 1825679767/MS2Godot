using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless bench (res://tests/ground_probe_perf.tscn; game data, MS2_GROUND_PERF_FIELD, default 02000001_tw_tria): the
/// cost of Player.ProbeGround's airborne down cast on a real field, the one unlimited ray it cast before (Player.Ray of
/// MoveConfig.UnlimitedRay) against the split cast it casts now (Player.RayDown, RayQuery.CastDownSplit). The ground points
/// are the field's top faces on a 31 x 31 grid of 200 units (a short ray from 20,000 above); each is probed from 0.5, 3, 8,
/// 60, 400 and 2,000 above, both casts timed in turns, 100 calls each. Prints per height the microseconds per call and the
/// points whose ground the cast misses, and the split cast's managed bytes. Quits with 0, or 1 when the split cast misses
/// a point or allocates.
/// </summary>
public partial class GroundProbePerfCheck : Node3D
{
    static readonly float[] Heights = { 0.5f, 3f, 8f, 60f, 400f, 2000f };
    const int Reps = 100, Grid = 15;
    const float Step = 200f, Top = 20000f;
    const uint Groups = ClimbProbe.GroundGroups;
    string field;
    Player pc;
    int frame;

    public override void _Ready()
    {
        field = System.Environment.GetEnvironmentVariable("MS2_GROUND_PERF_FIELD") is { Length: > 0 } f ? f : "02000001_tw_tria";
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var map = FieldMap.Load(packs, new FlatLibrary(packs), field);
        AddChild(new FieldBuilder(packs, AssetIndex.For(packs), builder).Build(map));
        var vis = new Node3D();
        var anim = new AnimationPlayer();
        vis.AddChild(anim);
        pc = Player.Create(vis, anim, new NxController.FaceGrids());
        pc.BoundsMin = new Vector3(-50000, -50000, -50000);
        pc.BoundsMax = new Vector3(50000, 50000, 50000);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        AddChild(pc);
        pc.GlobalPosition = new Vector3(0, Top * 2, 0);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 3) return;
        SetPhysicsProcess(false);
        int rc;
        try { rc = Run(); }
        catch (Exception e)
        {
            GD.PrintErr($"ground probe perf: FAIL {(e is TargetInvocationException { InnerException: { } i } ? i : e)}");
            rc = 1;
        }
        GetTree().Quit(rc);
    }

    delegate (Vector3 pos, Vector3 normal)? RayFn(Vector3 from, Vector3 dir, float len, uint groups);
    delegate (Vector3 pos, Vector3 normal)? RayDownFn(Vector3 from, float len, uint groups);

    int Run()
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
        var old = (RayFn)typeof(Player).GetMethod("Ray", F, new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(uint) })
            .CreateDelegate(typeof(RayFn), pc);
        var split = (RayDownFn)typeof(Player).GetMethod("RayDown", F).CreateDelegate(typeof(RayDownFn), pc);
        var ground = new List<Vector3>();
        for (int i = -Grid; i <= Grid; i++)
            for (int j = -Grid; j <= Grid; j++)
                if (old(new Vector3(i * Step, Top, j * Step), Vector3.Down, Top * 2, Groups) is var (p, _)) ground.Add(p);
        GD.Print($"ground probe perf: {field}: {ground.Count} ground points of {(2 * Grid + 1) * (2 * Grid + 1)}");
        if (ground.Count == 0) { GD.PrintErr("ground probe perf: FAIL no ground"); return 1; }
        // warm both paths
        foreach (var g in ground)
        {
            old(g + Vector3.Up * 60, Vector3.Down, MoveConfig.UnlimitedRay, Groups);
            split(g + Vector3.Up * 60, 0f, Groups);
        }
        int fails = 0;
        double sumOld = 0, sumSplit = 0;
        long splitBytes = 0;
        foreach (float h in Heights)
        {
            long tOld = 0, tSplit = 0;
            int missOld = 0, missSplit = 0;
            for (int k = 0; k < ground.Count; k++)
            {
                var from = ground[k] + Vector3.Up * h;
                // the hit of each cast must be this point's top face (a face between it and the origin is a hit too)
                if (old(from, Vector3.Down, MoveConfig.UnlimitedRay, Groups) is not var (po, _) || po.Y < ground[k].Y - 0.01f) missOld++;
                if (split(from, 0f, Groups) is not var (ps, _) || ps.Y < ground[k].Y - 0.01f) missSplit++;
                for (int turn = 0; turn < 2; turn++)
                {
                    bool oldCast = ((k + turn) & 1) == 0;
                    long b0 = GC.GetAllocatedBytesForCurrentThread();
                    long t0 = Stopwatch.GetTimestamp();
                    if (oldCast) for (int r = 0; r < Reps; r++) old(from, Vector3.Down, MoveConfig.UnlimitedRay, Groups);
                    else for (int r = 0; r < Reps; r++) split(from, 0f, Groups);
                    long dt = Stopwatch.GetTimestamp() - t0;
                    if (oldCast) tOld += dt;
                    else { tSplit += dt; splitBytes += GC.GetAllocatedBytesForCurrentThread() - b0; }
                }
            }
            double calls = (double)ground.Count * Reps;
            double usOld = tOld * 1e6 / Stopwatch.Frequency / calls, usSplit = tSplit * 1e6 / Stopwatch.Frequency / calls;
            sumOld += usOld; sumSplit += usSplit;
            GD.Print($"ground probe perf: {field} h={h}: one unlimited ray {usOld:0.000} us/call, missed {missOld}; "
                + $"split cast {usSplit:0.000} us/call, missed {missSplit}");
            fails += missSplit;
        }
        GD.Print($"ground probe perf: {field} mean over heights: one unlimited ray {sumOld / Heights.Length:0.000} us/call, "
            + $"split cast {sumSplit / Heights.Length:0.000} us/call; split cast managed bytes {splitBytes}");
        if (splitBytes != 0) fails++;
        GD.Print(fails == 0 ? "ground probe perf: ok" : $"ground probe perf: FAIL ({fails})");
        return fails == 0 ? 0 : 1;
    }
}
