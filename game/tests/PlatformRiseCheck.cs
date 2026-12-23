using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/platform_rise.tscn) of a platform that comes up from below into a standing body
/// (PCBase::FUN_141678360, pcbase.cpp:4060-4092), on 02000142's lift box, which rises 1200 over 5 s. Three bodies stand on thin
/// ledges the box passes through on its way: one runs <see cref="Movement.PlatformRiseRay"/> as Player and RemotePc do, one
/// moves without it (printed for comparison only), one stands beside the box's way and must be left alone. The first must
/// be on the box from the frame its top passes the feet, ride it up and never be inside it.
/// Fixed 33 ms clock, one step a drawn frame. Also prints what a step costs with no platform near, and that it allocates nothing.
/// Quits with 0 when it holds, else 1. Needs MS2_DATA.
/// </summary>
public partial class PlatformRiseCheck : Node
{
    const int FieldId = 2000142;
    const string LiftName = "e3868ecfeb3042bda4e289658f3b58e6";
    const int FrameMs = 33;
    const float Gravity = 1.5f, LedgeUp = 400f;

    sealed class Walker
    {
        public string Name; public bool Rises;
        public CharacterBody3D Body; public Movement.NxController Nx;
        public readonly PlatformCarry Carry = new();
        public readonly RayQuery Ray = RayQuery.CastRay();
        public ulong Owner; public int Sub = -1; public string Marker;
        public float Vy, Deepest; public int Lifts;

        public void Touch(GodotObject collider, int shape)
        {
            if (!ColliderTags.Owner(collider, shape, out Owner, out Sub)) { Marker = null; return; }
            Marker = ColliderTags.Of(collider, shape).Breakable;
        }
    }

    readonly List<string> fails = new();
    readonly Movement.NxController.FaceGrids faceGrids = new();
    readonly List<Walker> walkers = new();
    BreakableObjects markers;
    FieldBreakables draws;
    BreakableObjects.Marker lift;
    int frame, clock, after;
    double ledge;
    bool done;

    public override void _Ready()
    {
        try { Build(); }
        catch (Exception e) { fails.Add(e.ToString()); }
    }

    double Top() => PlatformRise.Top(lift);

    void Build()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        string xblock = FieldData.XBlockOf(packs, FieldId);
        var map = FieldMap.Load(packs, new FlatLibrary(packs), xblock);
        markers = new BreakableObjects { Pick = _ => 0 };
        markers.AttachField(map.Entities);
        lift = markers.Find(LiftName);
        if (lift == null || !lift.Moves || !lift.HasBox) { fails.Add($"{xblock}: no moving box marker {LiftName}"); return; }
        var world = new Node3D { Name = "World", Transform = FieldBuilder.ZupToYup };
        var colliders = new Node3D { Name = "Colliders" };
        world.AddChild(colliders);
        AddChild(world);
        draws = new FieldBreakables(markers, new Dictionary<FieldEntity, List<(MultiMesh, int)>>(),
                                    new Dictionary<FieldEntity, List<FieldBuilder.FadeDraw>>(), colliders);
        ledge = Top() + LedgeUp;
        float apart = (float)lift.Size.X / 4;
        GD.Print($"platform rise check: box {lift.Size.X:0} x {lift.Size.Y:0} x {lift.Size.Z:0}, ledges {LedgeUp:0} above its top");
        Add("with the lift", true, -apart);
        Add("without it", false, apart);
        Add("beside the way", true, (float)lift.Size.X * 2);
    }

    void Add(string name, bool rises, float dx)
    {
        var at = new Vector3((float)lift.Position.X + dx, (float)ledge, (float)-lift.Position.Y);
        var slab = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0, Position = at + Vector3.Down };
        slab.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(60, 2, 60) } });
        AddChild(slab);
        var w = new Walker { Name = name, Rises = rises };
        w.Body = new CharacterBody3D { CollisionLayer = Movement.MoveConfig.PcLayer, CollisionMask = Movement.MoveConfig.PcGroups };
        var cs = new CollisionShape3D
        {
            Shape = new CapsuleShape3D { Radius = Movement.MoveConfig.Radius, Height = Movement.MoveConfig.Height },
            Position = new Vector3(0, Movement.MoveConfig.Height / 2, 0),
        };
        w.Body.AddChild(cs);
        AddChild(w.Body);
        w.Body.GlobalPosition = at + Vector3.Up;
        w.Nx = new Movement.NxController(w.Body, cs, faceGrids) { ShapeHit = w.Touch };
        walkers.Add(w);
    }

    public override void _Process(double delta)
    {
        if (done) return;
        if (fails.Count > 0) { Done(); return; }
        if (++frame < 3) return;
        try { Step(); }
        catch (Exception e) { fails.Add(e.ToString()); Done(); }
    }

    void Step()
    {
        clock += FrameMs;
        double was = Top();
        markers.UpdateOnce((ulong)frame, clock, clock);
        bool rising = Top() > was;
        foreach (var w in walkers)
        {
            if (w.Rises && Movement.PlatformRiseRay.Step(markers, w.Body, w.Ray, Movement.MoveConfig.DownRayGroups, w.Owner, w.Sub, out var col, out int shape))
            { w.Touch(col, shape); w.Lifts++; w.Vy = 0; }
            w.Carry.Step(markers, w.Marker, out var d);
            var g = new Vector3((float)d.X, (float)d.Z, (float)-d.Y);
            var move = Vector3.Zero;
            if (PlatformCarry.SetsAtOnce(d)) w.Body.GlobalPosition += g; else move = g;
            w.Vy -= Gravity;
            if ((w.Nx.Move(move + new Vector3(0, w.Vy, 0)) & Movement.NxController.Hit.Down) != 0) w.Vy = 0;
            if (rising && Top() > ledge) w.Deepest = Math.Max(w.Deepest, (float)Top() - w.Body.GlobalPosition.Y);
        }
        if (rising && Top() > ledge - 40 && Top() < ledge + 200)
            GD.Print($"platform rise check: frame {frame} top {Top() - ledge:+0.0;-0.0} feet" + string.Concat(walkers.ConvertAll(w => $"  {w.Name} {w.Body.GlobalPosition.Y - ledge:+0.0;-0.0}")));
        if (Top() > ledge + 300 && ++after > 5) { Cost(); Done(); }
        else if (frame > 1200) { fails.Add("the lift never passed the ledges"); Done(); }
    }

    /// <summary>The step's price for a body no platform is near, the usual case of every PC and every frame.</summary>
    void Cost()
    {
        var w = walkers[2];
        const int N = 20000;
        void Run() { for (int i = 0; i < N; i++) Movement.PlatformRiseRay.Step(markers, w.Body, w.Ray, Movement.MoveConfig.DownRayGroups, w.Owner, w.Sub, out _, out _); }
        Run();
        long bytes = GC.GetAllocatedBytesForCurrentThread(), t = System.Diagnostics.Stopwatch.GetTimestamp();
        Run();
        double us = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds / N;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GD.Print($"platform rise check: {us:0.00} us a step beside {markers.Moving.Count} moving markers, {bytes} B over {N} steps");
        if (bytes > 0) fails.Add($"{bytes} B allocated over {N} steps");
    }

    void Done()
    {
        if (done) return;
        done = true;
        if (fails.Count == 0)
        {
            var up = walkers[0];
            // the frame the top passes the feet: the marker moves first, then the body, so nothing stays inside
            if (up.Lifts != 1) fails.Add($"{up.Lifts} lifts, want 1");
            if (up.Deepest > 1f) fails.Add($"feet {up.Deepest:0.0} inside the box");
            if (up.Marker != lift.Name) fails.Add("the body does not ride the box it was lifted onto");
            var by = walkers[2];
            if (by.Lifts != 0 || Math.Abs(by.Body.GlobalPosition.Y - ledge) > 2) fails.Add("the body beside the way was moved");
            GD.Print($"platform rise check: deepest in the box: with the lift {up.Deepest:0.0}, without it {walkers[1].Deepest:0.0}");
        }
        draws?.Detach();
        GD.Print($"platform rise check: {(fails.Count == 0 ? "OK" : "FAIL")}");
        foreach (var f in fails) GD.Print("platform rise check: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
