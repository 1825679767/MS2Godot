using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Movement;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/door_break.tscn) that a broken vibrate object lets the player through (riyukuro/MS2Godot#229).
/// Pyratalos's room (02000311) is closed to the east by iron doors (ke_fi_prop_irondoor_a01_, the xblock's brokenDefence 90,
/// brokenTick 6000, resetTimer 6000000): the boss's phase-2 cast (50100787 level 13/14, BrokenOffence 99) breaks them
/// (Vibrator::Cast, entityvibrator.cpp:153-224), and MakePhysxActor (:332-425) puts each broken object's own collision in
/// group 5 (CollisionSet(Entry, false); RemovePhysXActor for a GeneratePhysX one), which the pc's capsule does not meet
/// (PC::vfunc_10 SetGroups(0x399), pc.cpp:805). It stays so until brokenTick + resetTimer.
/// - the doorway walk: a pc capsule (MoveConfig.PcGroups) moved through the doorway from the room is stopped at the door
///   while the doors stand, and passes once every breakable object within 600 of the doorway is broken, both while the
///   debris flies and after the brokenTick (the objects faded out, not yet back);
/// - every breakable object on the field (brokenTick &gt; 0 with its own collider) broken in one frame: none of their bodies
///   is left in a group the pc meets.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
///   godot-mono --headless --path . res://tests/door_break.tscn
/// </summary>
public partial class DoorBreakCheck : Node
{
    const int FieldId = 2000311;
    const float Lift = 40f;                       // over the floor's seams; the doors stand far higher
    static readonly Vec3 Doorway = new(2850, 0, 4501);
    static readonly Vec3[] Path = { new(2250, -650, 4501), new(2650, -200, 4501), new(2850, 0, 4501), new(3000, 150, 4501), new(3300, 450, 4501) };

    readonly List<string> fails = new();
    Transform3D world;
    FieldBuilder fb;
    FieldMap map;
    FieldVibrates model;
    FieldVibrateDraws draws;
    CharacterBody3D pc;
    Dictionary<ulong, FieldEntity> owner;
    double clock = 1000;
    int frame, phase;

    static Vector3 Raw(Vec3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    static Vibrate Cast(string id, int serial, Vec3 from) =>
        new(0, id, 1, 50100787, 14, 0, 0, new Vector3S((short)from.X, (short)from.Y, (short)from.Z), serial, "", "", 0);

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    void Build()
    {
        ColliderGroups.Clear();
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var fd = FieldData.FindById(packs, FieldId) ?? throw new InvalidOperationException($"no field {FieldId}");
        map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        foreach (var _ in fb.BuildSteps(map)) { }
        AddChild(fb.World);
        world = fb.World.GlobalTransform;
        model = new FieldVibrates { Random01 = () => 0f, RandomBit = () => 1 };
        model.AttachField(map.Entities, 0);
        draws = new FieldVibrateDraws(model, fb.VibrateMeshDraws, fb.VibrateFadeDraws, fb.VibrateColliders)
        {
            Gravity = map.OfModel("MS2PhysXScene").Any() ? MoveConfig.FieldGravity(map) : null,
        };
        AddChild(draws.Fader);
        owner = fb.VibrateColliders.Where(x => x.Value.Body != null).ToDictionary(x => x.Value.Body.GetInstanceId(), x => x.Key);
        float r = MoveConfig.Radius, h = MoveConfig.Height;
        pc = new CharacterBody3D { CollisionLayer = MoveConfig.PcLayer, CollisionMask = MoveConfig.PcGroups };
        pc.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = r, Height = h }, Position = new Vector3(0, h / 2, 0) });
        AddChild(pc);
    }

    /// <summary>The capsule moved along <see cref="Path"/> (feet <see cref="Lift"/> up): null when it gets to the end, else where
    /// it stopped and what stopped it.</summary>
    string Walk()
    {
        var up = (world.Basis * new Vector3(0, 0, 1)).Normalized();
        var at = world * Raw(Path[0]) + up * Lift;
        for (int i = 1; i < Path.Length; i++)
        {
            var to = world * Raw(Path[i]) + up * Lift;
            while (at.DistanceTo(to) > 0.5f)
            {
                var step = (to - at).LimitLength(10f);
                var hit = new KinematicCollision3D();
                if (pc.TestMove(new Transform3D(Basis.Identity, at), step, hit))
                {
                    var p = world.AffineInverse() * hit.GetPosition();
                    var obj = hit.GetCollider();
                    string what = obj is FieldBody b
                        ? (owner.TryGetValue(b.GetInstanceId(), out var e) ? $"vibrate {e.Raw.Name} ({e.ModelName}) group {b.Group}" : $"field body group {b.Group} ({b.Tag(hit.GetColliderShapeIndex()).Ground ?? "no ground"})")
                        : obj?.GetType().Name ?? "nothing";
                    return $"stopped at {p.X:F0},{p.Y:F0},{p.Z:F0} by {what}";
                }
                at += step;
            }
        }
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (model == null) return;
        clock += 1000.0 / 60;
        model.Update((uint)clock);
        if (++frame < 3) return;
        try { Step(); }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    void Step()
    {
        switch (phase)
        {
            case 0:
            {
                var walk = Walk();
                GD.Print($"door break check: doors standing: {walk ?? "passed"}");
                if (walk == null || !walk.Contains("vibrate")) fails.Add($"doors standing: the walk was not stopped by a door ({walk ?? "passed"})");
                int serial = 1, n = 0;
                var near = model.Sorted.Where(x => x.Entity.Number("brokenTick") > 0 && fb.VibrateColliders.ContainsKey(x.Entity)
                    && Raw(x.Position - Doorway) is var d && new Vector2(d.X, d.Y).Length() < 600).ToList();
                foreach (var x in near)
                {
                    var from = new Vec3(x.Position.X - 100, x.Position.Y - 100, x.Position.Z);   // from the room's side
                    var o = model.Apply(Cast(x.Name, serial++, from), 99, (uint)clock);
                    if (o == FieldVibrates.Outcome.Broke) n++;
                    else fails.Add($"doorway: {x.Name} ({x.Entity.ModelName}): the cast gave {o}");
                }
                GD.Print($"door break check: {n} of {near.Count} breakable objects within 600 of the doorway broken "
                    + $"({string.Join(",", near.Select(x => x.Entity.ModelName).Distinct())})");
                phase = 1; frame = 0;
                break;
            }
            case 1 when frame >= 30:
            case 2 when frame >= 480:
            {
                var walk = Walk();
                string when = phase == 1 ? "debris flying (0.5 s)" : "after the brokenTick (8 s)";
                GD.Print($"door break check: doors broken, {when}: {walk ?? "passed"}");
                if (walk != null) fails.Add($"doors broken, {when}: {walk}");
                if (phase == 1) { phase = 2; break; }
                WholeField();
                Done();
                break;
            }
        }
    }

    /// <summary>Every breakable object with its own collider broken: none left in a group the pc meets.</summary>
    void WholeField()
    {
        int serial = 1000, broke = 0, left = 0;
        var all = model.Sorted.Where(x => x.Entity.Number("brokenTick") > 0 && fb.VibrateColliders.ContainsKey(x.Entity)).ToList();
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var x in all)
        {
            var from = new Vec3(x.Position.X - 100, x.Position.Y, x.Position.Z);
            var o = model.Apply(Cast(x.Name, serial++, from), 1_000_000, (uint)clock);
            if (o is not (FieldVibrates.Outcome.Broke or FieldVibrates.Outcome.StillBroken)) { fails.Add($"field: {x.Name}: the cast gave {o}"); continue; }
            broke++;
            var body = fb.VibrateColliders[x.Entity].Body;
            if ((body.CollisionLayer & MoveConfig.PcGroups) != 0)
            {
                left++;
                fails.Add($"field: {x.Name} ({x.Entity.ModelName}) broken, its body still in layer 0x{body.CollisionLayer:x}");
            }
            string k = x.Entity.Bool("GeneratePhysX") ? "GeneratePhysX box" : "NIF prop";
            kinds[k] = kinds.GetValueOrDefault(k) + 1;
        }
        GD.Print($"door break check: whole field: {broke} of {all.Count} breakable objects broken "
            + $"({string.Join(", ", kinds.Select(x => $"{x.Value} {x.Key}"))}), {left} left where the pc meets them");
    }

    void Done()
    {
        draws?.Detach();
        model = null;
        GD.Print($"door break check: {(fails.Count == 0 ? "OK" : "FAIL")}");
        foreach (var f in fails) GD.Print("  " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
