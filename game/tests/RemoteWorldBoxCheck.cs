using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_world_box.tscn) of the world box on the other PCs shown through RemoteLayer:
/// PCBase::vfunc_68 (pcbase.cpp:1840-1860) runs WorldService::FUN_141bd36f0 (worldservice_1.cpp:7072-7083) after every PC's
/// controller move, so a shown player's move is slid back at the box's sides as the own player's is.
/// - In a box of x and y -300..300, top 50: a player moved 10 a frame along +x stops at the x side, one along -y at the y
///   side; a player moved up 20 a frame stays under the top; a mount (a Ridee is a PCBase, ridee.h:39) moved along +x stops
///   at the x side with its rider on it.
/// - The top lowered under the floor: a player moved up stays on the floor (every move up is taken back), and a player in
///   the air still falls to the floor (the up/down part is kept while the move goes down).
/// - The box step a shown player runs in every move (RemotePc.MoveInBox) allocates nothing.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemoteWorldBoxCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    (Vector3 Min, Vector3 Max) box = (new Vector3(-300, -300, -1000), new Vector3(300, 300, 50));
    const int RunX = 5, RunY = 6, Up = 7, Mounted = 8;
    // field axes (x, y, z up)
    static readonly (int Id, System.Numerics.Vector3 At)[] Starts =
    {
        (RunX, new(0, 100, 0)), (RunY, new(-100, 0, 0)), (Up, new(-150, 150, 0)), (Mounted, new(0, -150, 0)),
    };
    int mountId;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var field = new FieldStub(packs);
        AddChild(field);
        var floor = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(0, -50, 0) };
        floor.SetMeta(FieldBuilder.GroupMeta, 0);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } };
        FieldBuilder.TagGround(cs, "stone");
        floor.AddChild(cs);
        field.AddChild(floor);
        layer = new RemoteLayer(field, builder, 1);
        // by name, so the check builds and fails without the port
        var hook = typeof(RemoteLayer).GetField("FieldWorldBox");
        Check(hook != null, "the layer has no world box for the shown players (RemoteLayer.FieldWorldBox)");
        hook?.SetValue(layer, (System.Func<(Vector3 Min, Vector3 Max)?>)(() => box));
        layer.ForcedPc = static () => null;
        foreach (var e in packs.List("Xml"))
        {
            if (!e.StartsWith("riding/", System.StringComparison.OrdinalIgnoreCase)
                || !int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int rideId)) continue;
            try
            {
                var m = Mount.Load(packs, builder, rideId);
                bool seat = m.SeatBone >= 0;
                m.Visual.Free();
                if (seat) { mountId = rideId; break; }
            }
            catch (System.Exception) { }
        }
        Check(mountId != 0, "no mount with a seat in the riding table");
        foreach (var (id, at) in Starts)
        {
            var u = new FieldAddUser { ObjectId = id, Position = at, User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
            u.Stats[0].Health = 100; u.Stats[2].Health = 100;
            if (id == Mounted) u.Ride = new RideOnAction(1, mountId, Mounted, false, 0, 0, 0, 0);
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
    }

    delegate void BoxMove(Vector3 delta, float dt, uint exclude);
    int frame;
    float upTop = float.MinValue, lowTop = float.MinValue, airStart;
    long boxBytes = -1;
    double boxUs = -1, insideUs = -1, moveUs = -1;

    static void Step(RemotePc pc, System.Numerics.Vector3 move, float dt) => pc?.Move(move, dt, false, false, 0);

    public override void _Process(double delta)
    {
        // the layer runs its own frame after this one: the players read here are the last frame's
        frame++;
        float dt = (float)delta;
        if (frame < 60) return;   // the players land on the floor first
        if (frame <= 120)
        {
            Step(PcOf(RunX), new(10, 0, 0), dt);
            Step(PcOf(RunY), new(0, -10, 0), dt);
            Step(RideeOf(Mounted), new(10, 0, 0), dt);
            if (frame <= 70) Step(PcOf(Up), new(0, 0, 20), dt);
            if (PcOf(Up) is { } up) upTop = System.Math.Max(upTop, up.Position.Z);
            return;
        }
        if (frame == 121)
        {
            var x = PcOf(RunX)?.Position ?? default;
            var y = PcOf(RunY)?.Position ?? default;
            var r = RideeOf(Mounted)?.Position ?? default;
            GD.Print($"remote world box: +x player at {x}, -y player at {y}, mount at {r}, the up player's top {upTop:0.#}");
            Check(x.X <= 310 && x.X >= 270, $"the player moved along +x is at x {x.X:0.#}, not stopped at the box side 300");
            Check(y.Y >= -310 && y.Y <= -270, $"the player moved along -y is at y {y.Y:0.#}, not stopped at the box side -300");
            Check(upTop <= 75, $"the player moved up reached z {upTop:0.#}, over the box top 50");
            Check(r.X <= 310 && r.X >= 270, $"the mount moved along +x is at x {r.X:0.#}, not stopped at the box side 300");
            var rider = PcOf(Mounted);
            Check(rider != null && System.Numerics.Vector3.Distance(rider.Position, r) < 1f, $"the rider at {rider?.Position} is off its mount at {r}");
            // the step's cost and allocation on the player at the side (its move out is taken back every call)
            if (PcOf(RunX) is { } p5 && typeof(RemotePc).GetMethod("MoveInBox", Private) is { } m)
            {
                var step = m.CreateDelegate<BoxMove>(p5);
                var cm = typeof(RemotePc).GetMethod("ControllerMove", Private).CreateDelegate<BoxMove>(p5);
                boxBytes = CheckAlloc.Least(() => { for (int k = 0; k < 1000; k++) step(new Vector3(1, 0, 0), 1f / 60f, 0); });
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int k = 0; k < 1000; k++) step(new Vector3(1, 0, 0), 1f / 60f, 0);
                boxUs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                // inside the box: back off the side, then steps of +1 and -1 that stay in (one move, no take-back)
                step(new Vector3(-10, 0, 0), 1f / 60f, 0);
                long insideBytes = CheckAlloc.Least(() => { for (int k = 0; k < 1000; k++) step(new Vector3((k & 1) == 0 ? 1 : -1, 0, 0), 1f / 60f, 0); });
                boxBytes = System.Math.Max(boxBytes, insideBytes);
                t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int k = 0; k < 1000; k++) step(new Vector3((k & 1) == 0 ? 1 : -1, 0, 0), 1f / 60f, 0);
                insideUs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int k = 0; k < 1000; k++) cm(new Vector3(1, 0, 0), 1f / 60f, 0);
                moveUs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }
            // the top under the floor: the next moves up are all taken back; a falling one keeps its fall
            box.Max.Z = 1000;
            Step(PcOf(Up), new(0, 0, 200), dt);   // into the air, then the low top: the next frames fall under it
            airStart = PcOf(Up)?.Position.Z ?? 0;
            box.Max.Z = -500;
            return;
        }
        if (frame <= 150)
        {
            Step(PcOf(RunX), new(0, 0, 20), dt);
            if (PcOf(RunX) is { } p) lowTop = System.Math.Max(lowTop, p.Position.Z);
            return;
        }
        var fell = PcOf(Up)?.Position ?? default;
        GD.Print($"remote world box: low top: the up player's top {lowTop:0.#}; the airborne one from z {airStart:0.#} to {fell.Z:0.#}");
        Check(lowTop <= 5, $"the player moved up under a top below the floor reached z {lowTop:0.#}");
        Check(fell.Z <= 5, $"the player in the air under a top below the floor is at z {fell.Z:0.#}, not fallen to the floor");
        GD.Print($"remote world box: 1000 box steps {boxUs:0.###} ms at the side (move + take-back), {insideUs:0.###} ms inside ({moveUs:0.###} ms for the 1000 same controller moves without the box), {boxBytes} bytes");
        Check(boxBytes == 0, $"1000 box steps of a shown player allocated {boxBytes} bytes");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote world box: ok" : $"remote world box: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    /// <summary>A shown player's mount: the private Remote record's Ridee.</summary>
    RemotePc RideeOf(int id)
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        if (!users.Contains(id)) return null;
        var r = users[id];
        return r == null ? null : (RemotePc)r.GetType().GetField("Ridee").GetValue(r);
    }

    /// <summary>A shown player's body: the private Remote record's Pc.</summary>
    RemotePc PcOf(int id)
    {
        var users = (IDictionary)typeof(RemoteLayer).GetField("users", Private).GetValue(layer);
        if (!users.Contains(id)) return null;
        var r = users[id];
        return r == null ? null : (RemotePc)r.GetType().GetField("Pc").GetValue(r);
    }
}
