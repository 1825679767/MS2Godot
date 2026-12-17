using System.Collections.Generic;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/guide_body.tscn) of a skill magic guide's own controller (<see cref="GuideBody"/>,
/// PCBase::vfunc_10, pcbase.cpp:905-925) under StateSkillMagicControl::vfunc_3's steps (stateskillmagiccontrol.cpp:83-100):
/// a wall stops it (the capsule's side at the wall), a 20 high step that the controller climbs leaves the create height
/// and the step goes back, flat ground keeps it steering at its speed, a pc's and an npc's body do not stop it (groups 2
/// and 4 are not in its 0x389), its maxDistance holds, and a force zone pushes a still guide; a freed body keeps its last feet. No game data. 0 B per step. Quits with 0 when all hold, else 1.
/// Run from game/: godot-mono --headless --path . res://tests/guide_body.tscn
/// </summary>
public partial class GuideBodyCheck : Node3D
{
    const int Me = 42;
    const float Speed = 450f, Range = 1200f, Dt = 1f / 60f;
    static readonly SkillData Skill = new() { MagicControlEnable = 1, MagicControlMoveSpeed = Speed, MagicControlMaxDistance = Range };
    static readonly Vector3 BoundsMin = new(-1e6f, -1e6f, -1e6f), BoundsMax = new(1e6f, 1e6f, 1e6f);

    readonly SkillMagicGuides guides = new();
    readonly List<string> fails = new();
    int frame, guideId;
    GuideBody stale;   // a body freed under a guide still steering (the field gone first)
    static readonly System.Numerics.Vector3 StaleAt = new(300, -800, 0);
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        // game (x, y ground, z up) -> Godot (x, z, -y)
        Box("Floor", 1u, new Vector3(0, -5, 0), new Vector3(4000, 10, 4000));                // z 0 everywhere
        Box("Wall", 1u, new Vector3(230, 150, 0), new Vector3(60, 300, 1000));               // x 200..260
        Box("Step", 1u, new Vector3(0, 10, -275), new Vector3(200, 20, 250));                // y 150..400, 20 high
        Box("Pc", MoveConfig.PcLayer, new Vector3(-200, 52.5f, 0), new Vector3(50, 105, 50));
        Box("Npc", MoveConfig.NpcLayer, new Vector3(-350, 52.5f, 0), new Vector3(50, 105, 50));
    }

    void Box(string name, uint layer, Vector3 center, Vector3 size)
    {
        var body = new StaticBody3D { Name = name, CollisionLayer = layer, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(body);
        body.GlobalPosition = center;
    }

    SkillMagicGuide Guide(System.Numerics.Vector3 at)
    {
        var g = guides.Create(++guideId, Me, true, at, new System.Numerics.Vector3(0, 1, 0),
            new GuideMagic(guideId, 1, 1, 0, 0, new List<(long, byte)>()), Skill, out _);
        g.Mover = GuideBody.Create(this, null, BoundsMin, BoundsMax, at);
        return g;
    }

    static void Steer(SkillMagicGuide g, System.Numerics.Vector3 dir, int frames)
    {
        for (int i = 0; i < frames; i++) g.Step(dir, dir, Dt);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frame < 3) return;                     // the boxes are in the space
        if (frame == 3) { Run(); return; }
        if (frame == 4)
        {
            int left = 0;
            foreach (var n in GetChildren()) if (n.Name.ToString().StartsWith("MagicGuideBody")) left++;
            Check(left == 0, $"the field's end frees every guide body ({left} left)");
            var moved = stale.Move(new System.Numerics.Vector3(10, 0, 0));
            Check(!stale.Alive && moved == StaleAt && stale.Feet == StaleAt,
                $"a freed body stays at its last feet {StaleAt}: alive {stale.Alive}, move {moved}, feet {stale.Feet}");
            GD.Print($"guide body check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
    }

    void Run()
    {
        var east = new System.Numerics.Vector3(1, 0, 0);
        var west = new System.Numerics.Vector3(-1, 0, 0);
        var north = new System.Numerics.Vector3(0, 1, 0);
        var south = new System.Numerics.Vector3(0, -1, 0);

        // a wall: 2 s east from x 0 toward the wall at x 200 stops with the capsule's side on it
        var a = Guide(System.Numerics.Vector3.Zero);
        Steer(a, east, 120);
        Check(System.MathF.Abs(a.Position.X - 175f) < 2f && System.MathF.Abs(a.Position.Z) <= SkillMagicGuide.HeightSlack,
            $"wall: stops at x 175, got {a.Position}");

        // a 20 high step at y 150: the controller climbs it (stepOffset 30), the height changes, the step goes back
        var b = Guide(System.Numerics.Vector3.Zero);
        Steer(b, north, 120);
        Check(b.Position.Y < 150f && b.Position.Y > 100f && System.MathF.Abs(b.Position.Z) <= SkillMagicGuide.HeightSlack,
            $"step: held below y 150 at height 0, got {b.Position}");
        var held = b.Position;
        Steer(b, north, 10);
        Check(b.Position == held, $"step: stays held ({held} -> {b.Position})");

        // flat ground through a pc's and an npc's body: 1 s west moves the full speed
        var c = Guide(System.Numerics.Vector3.Zero);
        Steer(c, west, 60);
        Check(System.MathF.Abs(c.Position.X + Speed) < 2f && System.MathF.Abs(c.Position.Y) < 0.5f && System.MathF.Abs(c.Position.Z) <= SkillMagicGuide.HeightSlack,
            $"flat: 1 s west past the pc and npc bodies is x -{Speed}, got {c.Position}");

        // the range: 4 s south stays under maxDistance
        var d = Guide(System.Numerics.Vector3.Zero);
        Steer(d, south, 240);
        Check(-d.Position.Y < Range && -d.Position.Y > Range - Speed * Dt - 2f, $"range: held under {Range}, got {d.Position}");

        // a force zone (an npc cast's push cylinder 100 west of it): with no key held the guide drifts east at VelH, as
        // vfunc_3's zero step still runs vfunc_68 and its FUN_141bc8420 push (pcbase.cpp:1771-1776)
        var f = Guide(new System.Numerics.Vector3(0, -800, 0));
        var zones = new List<Ms2.Formats.World.ForceZone.Source>
            { new(new System.Numerics.Vector3(-100, -800, 0), new Ms2.Formats.World.PushCylinder(300f, 0f, 500f, 0f, 300f)) };
        ((GuideBody)f.Mover).ForceNpcs = zones;
        Steer(f, System.Numerics.Vector3.Zero, 30);
        Check(System.MathF.Abs(f.Position.X - 300f * 30 * Dt) < 2f && System.MathF.Abs(f.Position.Y + 800f) < 0.5f
              && System.MathF.Abs(f.Position.Z) <= SkillMagicGuide.HeightSlack,
            $"force zone: 0.5 s still in a 300/s push is x {300f * 30 * Dt}, got {f.Position}");

        // 0 B per step through the controller
        var e = Guide(new System.Numerics.Vector3(0, -400, 0));
        Steer(e, west, 10);
        long least = long.MaxValue;
        for (int w = 0; w < 5; w++)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++) e.Step(i % 2 == 0 ? west : east, west, Dt);
            least = System.Math.Min(least, System.GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Check(least == 0, $"steps allocate nothing: least of 5 windows of 30 steps {least} B");

        stale = GuideBody.Create(this, null, BoundsMin, BoundsMax, System.Numerics.Vector3.Zero);
        stale.Place(StaleAt);
        stale.Dispose();
        guides.Clear();
    }
}
