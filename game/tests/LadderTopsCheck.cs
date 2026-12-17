using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ladder_tops.tscn) of every ladder top on real fields: the minigame courses whose ladders end with
/// no cube above them, and an overworld town. On each field, every top segment of a ladder (no segment found above its up probe,
/// PC::FUN_141659b80) is taken from its base and climbed with the up key held. StateLadder::UpdateClimb (stateladder.cpp:389-423)
/// applies the climb step only while a segment is found or into the landing; at the top FUN_1417d99e0 casts down from 75 ahead of
/// the feet and 500 above them, unlimited (stateladder.cpp:580-597, physxhelper.cpp:200-201):
/// - no hit: returns 0 (:398-399), the pc stays at the top in sub 0x2b;
/// - a hit more than 150 from the feet, or the capsule overlapping at it: sub 0x2a (:404-405, :419), the pc stays at the top;
/// - else the landing (0x2d, :414-416), begun at the top, and the pc ends off the ladder on the ground within 150 of it.
/// "At the top": the feet have passed the last point where the up probe (feet + 90) is on the segment, by at most one climb step,
/// and hold still with the key held. The class of each top is read from the field's own colliders with the same ray.
/// Fields: MS2_LADDER_FIELDS (comma separated xblocks) or the default list. Needs MS2_DATA and MS2_NIFXML (or local.cfg).
/// Quits with 0 when every top holds, else 1.
/// </summary>
public partial class LadderTopsCheck : Node3D
{
    static readonly string[] DefaultFields = { "61000004_me", "81000001_item", "61000006_me", "61000010_me", "02000001_tw_tria" };
    const float Dt = 1f / 60;

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly RayQuery ray = RayQuery.CastRay(0x201);
    PackSet packs;
    ModelBuilder builder;
    Player pc;
    MethodInfo step, take;
    FieldInfo subField;
    string[] fields;
    int fieldIndex, wait;
    Node3D world;
    FieldMap map;
    readonly Dictionary<string, int> totals = new();

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        take = typeof(Player).GetMethod("TryLadder", BindingFlags.Instance | BindingFlags.NonPublic);
        subField = typeof(Player).GetField("lsub", BindingFlags.Instance | BindingFlags.NonPublic);
        var env = System.Environment.GetEnvironmentVariable("MS2_LADDER_FIELDS");
        fields = string.IsNullOrEmpty(env) ? DefaultFields : env.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public override void _Process(double delta)
    {
        try
        {
            if (world == null)
            {
                if (fieldIndex == fields.Length) { Finish(); return; }
                map = FieldMap.Load(packs, new FlatLibrary(packs), fields[fieldIndex]);
                var fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                foreach (var _ in fb.BuildSteps(map)) { }
                world = fb.World;
                AddChild(world);
                wait = 3;   // the colliders are in the physics space from the next frames on
                return;
            }
            if (--wait > 0) return;
            Tops(fields[fieldIndex]);
        }
        catch (Exception e) { fails.Add($"{fields[Math.Min(fieldIndex, fields.Length - 1)]}: {e.InnerException ?? e}"); }
        if (world != null) { RemoveChild(world); world.QueueFree(); world = null; }
        fieldIndex++;
    }

    void Finish()
    {
        SetProcess(false);
        var sb = new System.Text.StringBuilder();
        foreach (var (k, v) in totals) sb.Append($" {k} {v}");
        GD.Print($"ladder tops: {fields.Length} fields, totals:{sb}");
        GD.Print($"ladder tops: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    /// <summary>The top's class by the field's colliders, as UpdateClimb reads it at the feet <paramref name="feet"/>.</summary>
    string ClassAt(Vector3 feet, Vector3 forward)
    {
        var from = feet + forward * MoveConfig.LadderTopProbe + new Vector3(0, 500, 0);
        if (ray.NearestDown(GetWorld3D().DirectSpaceState, from, 0f, pc.GetRid(), 0x201) is not { } hit) return "open";
        var tp = hit.Position + new Vector3(0, 5, 0);
        return (feet - tp).Length() > MoveConfig.LadderTopReach ? (tp.Y < feet.Y ? "far-below" : "far-above") : "near";
    }

    void Tops(string xblock)
    {
        var climbs = Climbables.From(map);
        // trigger ladders start off until a trigger script turns them on (TriggerObjectRope): climbed here as if on
        foreach (var c in climbs.All) c.Usable = true;
        pc.Climbs = climbs;
        var counts = new SortedDictionary<string, int>();
        int n = 0;
        foreach (var l in climbs.All)
        {
            if (l.IsRope) continue;
            // a top segment: from the feet where its up probe leaves it, no segment is found above
            var leave = l.Base + new Vector3(0, MoveConfig.LadderSpan - MoveConfig.LadderProbeUp + 1, 0);
            if (climbs.Find(leave, 1, l) != null) continue;
            n++;
            pc.Input2 = Vector2.Zero;
            pc.EnterIdleOrFall(true);
            pc.GlobalPosition = l.Base;
            if (!(bool)take.Invoke(pc, new object[] { 1 })) { fails.Add($"{xblock} {l.Name}: no hold from its base {l.Base}"); continue; }
            Steps(20);
            var forward = Climbables.Direction(l.YawDeg + 180f);
            pc.Input2 = new Vector2(0, 1);
            float landFrom = float.NaN;   // the feet where the landing began
            for (int i = 0; i < 600 && pc.State == Player.MoveState.Ladder; i++)
            {
                Steps(1);
                if (float.IsNaN(landFrom) && pc.State == Player.MoveState.Ladder && subField.GetValue(pc).ToString() == "UpLand") landFrom = pc.GlobalPosition.Y;
            }
            float stopAt = l.Base.Y + MoveConfig.LadderSpan - MoveConfig.LadderProbeUp;
            string cls;
            if (pc.State == Player.MoveState.Ladder)
            {
                float y1 = pc.GlobalPosition.Y;
                Steps(60);
                var p = pc.GlobalPosition;
                string sub = subField.GetValue(pc).ToString();
                cls = ClassAt(p, forward);
                // a near hit with the pc held is the capsule overlapping there (:419)
                if (cls == "near") cls = "overlap";
                string want = cls == "open" ? "Up" : "Idle";
                if (Mathf.Abs(p.Y - y1) > 0.01f || p.Y <= stopAt || p.Y > stopAt + MoveConfig.LadderStep || sub != want)
                    fails.Add($"{xblock} {l.Name} ({cls}): held at y {p.Y:0.##} sub {sub}, moved {p.Y - y1:0.##} in 60 frames; want still in ({stopAt}, {stopAt + MoveConfig.LadderStep}] sub {want}");
            }
            else
            {
                // the landing: it begins at the top, and the pc ends on the ground within reach of it (:404)
                pc.Input2 = Vector2.Zero;
                Steps(60);
                var p = pc.GlobalPosition;
                cls = "land";
                if (pc.State is not (Player.MoveState.Idle or Player.MoveState.Land) || !(landFrom > stopAt && landFrom <= stopAt + MoveConfig.LadderStep)
                    || p.Y > landFrom + MoveConfig.LadderTopReach)
                    fails.Add($"{xblock} {l.Name} (land): began at y {landFrom:0.##}, {pc.State} at {p}; want begun in ({stopAt}, {stopAt + MoveConfig.LadderStep}], standing within {MoveConfig.LadderTopReach} above it");
            }
            counts[cls] = counts.GetValueOrDefault(cls) + 1;
            totals[cls] = totals.GetValueOrDefault(cls) + 1;
        }
        var sb = new System.Text.StringBuilder();
        foreach (var (k, v) in counts) sb.Append($" {k} {v}");
        GD.Print($"ladder tops: {xblock}: {n} tops:{sb}");
        if (n == 0) fails.Add($"{xblock}: no ladder top");
    }
}
