using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/drop_shadow_cost.tscn) of the simple shadow under a dropped item: it lies on the ground of the throw
/// with the lift, follows the drop over a slope, fades and shrinks with the height, hides with its drop and goes with it; the
/// cost of 50 of them that bob at rest: the time and the bytes of a frame, and (on a real display) the draw calls; and drops of a
/// real drop layer, thrown as far as an interact object's row says between walls and on a narrow ledge: where they land, with their
/// shadow while the option shows the simple one. Quits with 0 when all hold, else 1.
/// </summary>
public partial class DropShadowCostCheck : Node3D
{
    const int Count = 50, Frames = 600;
    readonly List<DropShadow> shadows = new();
    readonly List<string> fails = new();
    int frame;
    ulong drawsWithout;

    public override void _Ready()
    {
        BlobShadow.Load(PackSet.Shared(Settings.DataDir));
        if (!BlobShadow.Ready) { GD.PrintErr("drop shadow: no shadow (texture missing?)"); GetTree().Quit(1); return; }
        var camera = new Camera3D { Position = new Vector3(0, 1500, 1500), Far = 10000 };
        AddChild(camera);
        camera.LookAt(Vector3.Zero);
        camera.MakeCurrent();
        Placement();
        Cost();
    }

    void Placement()
    {
        var s = new DropShadow(this, new Vector3(0, 100, 0), Vector3.Up, 50f, 3f);
        s.Follow(new Vector3(0, 100, 0), true);
        var ground = s.State;
        s.Follow(new Vector3(40, 300, 0), true);
        var high = s.State;
        // the row's lift 3 and the 10 of every square here (BlobShadow.Laid)
        Want(ground.Shown && Mathf.Abs(ground.At.Y - 113f) < 0.01f, $"on the ground at {ground.At}, want y 113");
        Want(Mathf.Abs(high.At.X - 40f) < 0.01f && Mathf.Abs(high.At.Y - 113f) < 0.01f, $"200 up at {high.At}, want (40, 113, 0)");
        Want(high.Side < ground.Side, $"200 up it is {high.Side} wide, on the ground {ground.Side}");
        s.Follow(new Vector3(40, 300, 0), false);
        Want(!s.State.Shown, "shown under a hidden drop");
        s.Free();

        // a slope of 45 degrees that rises with x: 100 along x the ground is 100 higher
        var slope = new DropShadow(this, Vector3.Zero, new Vector3(-1, 1, 0), 50f, 0f);
        slope.Follow(new Vector3(100, 150, 0), true);
        var want = new Vector3(100, 100, 0) + new Vector3(-1, 1, 0).Normalized() * 10f;
        Want(slope.State.At.DistanceTo(want) < 0.01f, $"on the slope at {slope.State.At}, want {want}");
        slope.Free();
    }

    void Want(bool ok, string what) { if (!ok) fails.Add(what); }

    void Cost()
    {
        for (int i = 0; i < Count; i++)
        {
            var s = new DropShadow(this, new Vector3(i % 10 * 80 - 360, 0, i / 10 * 80 - 160), Vector3.Up, 50f, 3f);
            s.Follow(new Vector3(i % 10 * 80 - 360, 5, i / 10 * 80 - 160), false);
            shadows.Add(s);
        }
        for (int f = 0; f < 60; f++) Bob(f);
        long bytes = System.GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int f = 0; f < Frames; f++) Bob(f);
        double us = Stopwatch.GetElapsedTime(t0).TotalMicroseconds / Frames;
        long per = (System.GC.GetAllocatedBytesForCurrentThread() - bytes) / Frames;
        GD.Print($"drop shadow: {Count} bobbing drops {us:F1} us and {per} B a frame, no ray");
        Want(per == 0, $"{per} B a frame");
        Show(false);
    }

    void Bob(int f)
    {
        for (int i = 0; i < shadows.Count; i++)
            shadows[i].Follow(new Vector3(i % 10 * 80 - 360, 15f + 10f * Mathf.Sin((f + i) * 0.1f), i / 10 * 80 - 160), true);
    }

    void Show(bool on)
    {
        for (int i = 0; i < shadows.Count; i++)
            shadows[i].Follow(new Vector3(i % 10 * 80 - 360, on ? 15 : 25, i / 10 * 80 - 160), on);
    }

    const int Thrown = 12, Wall = 100, RowDistance = 300, Interact = 0x21;
    static readonly Vector3 Room = new(5000, 0, 0), Ledge = new(8000, 0, 0);
    DropLayer layer;
    bool landed;
    double waited;

    // a room of four walls at 100 whose drops fly 300 and more out, and a ledge of 60 by 60, 400 above the ground
    void Throw()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        FieldShadows.Begin(packs, 0);
        FieldShadows.ApplyLevel(packs, 2);
        Box(Room + new Vector3(0, -5, 0), new Vector3(2000, 10, 2000));
        for (int i = 0; i < 4; i++)
        {
            var side = new Vector3(i == 0 ? 1 : i == 1 ? -1 : 0, 0, i == 2 ? 1 : i == 3 ? -1 : 0);
            Box(Room + side * (Wall + 5) + new Vector3(0, 500, 0), new Vector3(side.X != 0 ? 10 : 400, 1000, side.Z != 0 ? 10 : 400));
        }
        Box(Ledge + new Vector3(0, -5, 0), new Vector3(60, 10, 60));
        Box(Ledge + new Vector3(0, -405, 0), new Vector3(2000, 10, 2000));
        var field = new FieldStub(packs);
        AddChild(field);
        layer = new DropLayer(field, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), 1, _ => true, _ => false, _ => null)
        {
            InteractAt = _ => new InteractObjectRow { DropDistance = RowDistance },
        };
    }

    void Box(Vector3 at, Vector3 size)
    {
        var body = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0, Position = at };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(body);
    }

    static FieldAddItem Drop(int id, Vector3 at) => new()
    {
        ObjectId = id, ItemId = 20000001, Amount = 1, Rarity = 1, OwnerType = 2, DropKind = Interact,
        Position = new System.Numerics.Vector3(at.X, -at.Z, at.Y),
    };

    int Shadows()
    {
        int n = 0;
        foreach (var c in layer.GetChildren()) if (c is MeshInstance3D && !c.IsQueuedForDeletion()) n++;
        return n;
    }

    // true once the drops lie and all was tested
    bool Landed()
    {
        waited += GetProcessDeltaTime();
        if (frame == 30)
            for (int i = 0; i < Thrown; i++) { layer.Add(Drop(100 + i, Room)); layer.Add(Drop(200 + i, Ledge)); }
        if (frame < 31) { waited = 0; return false; }
        if (waited < 4) return false;
        Want(layer.Count == 2 * Thrown, $"{layer.Count} drops, {layer.Skipped} skipped, {layer.NoModel} without a model");
        float farthest = 0, off = 0;
        for (int i = 0; i < Thrown; i++)
        {
            if (layer.GetNodeOrNull<Node3D>($"Drop{100 + i}") is not { } room || layer.GetNodeOrNull<Node3D>($"Drop{200 + i}") is not { } ledge) continue;
            var a = room.Position - Room; var b = ledge.Position - Ledge;
            farthest = Mathf.Max(farthest, Mathf.Max(Mathf.Abs(a.X), Mathf.Abs(a.Z)));
            off = Mathf.Max(off, new Vector2(b.X, b.Z).Length());
            Want(a.Y > 0 && a.Y < 100, $"a drop in the room lies {a.Y} above its ground");
            Want(b.Y > 0 && b.Y < 100, $"a drop on the ledge lies {b.Y} above it");
        }
        GD.Print($"drop shadow: {Thrown} throws of {RowDistance} between walls at {Wall} land up to {farthest:F1} out, on a ledge {off:F1}; {Shadows()} shadows");
        // 30 before the wall along the throw, so 30 or less along a side of the room
        Want(farthest > 50 && farthest < Wall, $"the drops between the walls land up to {farthest} out");
        Want(off < 1, $"a drop on the ledge lands {off} beside its place");
        Want(Shadows() == 2 * Thrown, $"{Shadows()} shadows under {2 * Thrown} drops");
        var packs = PackSet.Shared(Settings.DataDir);
        // the row dropItem of both data sets, 0 1 1 2 1: the simple shadow from level 1, the real one instead of it from level 3
        foreach (int level in new[] { 0, 1, 4, 3, 2 })
        {
            FieldShadows.ApplyLevel(packs, level);
            layer._Process(0);
            int want = level is 1 or 2 ? 2 * Thrown : 0;
            Want(Shadows() == want, $"{Shadows()} shadows at option {level}, want {want}");
            Want(FieldShadows.RealShadow(GraphicOptionTable.DropItem) == level >= 3, $"the real shadow at option {level}");
        }
        layer.Remove(100);
        Want(Shadows() == 2 * Thrown - 1, $"{Shadows()} shadows after one drop went");
        return true;
    }

    public override void _Process(double delta)
    {
        frame++;
        if (frame == 10)
        {
            drawsWithout = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            Show(true);
        }
        else if (frame == 20)
        {
            ulong with = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
            GD.Print($"drop shadow: {drawsWithout} draw calls without, {with} with {Count} shadows");
            foreach (var s in shadows) s.Free();
        }
        else if (frame == 22)
        {
            int left = 0;
            foreach (var c in GetChildren()) if (c is MeshInstance3D) left++;
            Want(left == 0, $"{left} shadows left after their drops went");
            try { Throw(); } catch (Exception e) { fails.Add(e.ToString()); }
        }
        else if (frame > 22 && fails.Count == 0 && !landed) landed = Landed();
        if (frame > 22 && (landed || fails.Count > 0))
        {
            foreach (var f in fails) GD.PrintErr("drop shadow: " + f);
            GD.Print(fails.Count == 0 ? "drop shadow: OK" : "drop shadow: FAIL");
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
    }
}
