using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2Godot.Net;
using Ms2Godot.World;
using SkillMotion = Ms2.Formats.World.SkillMotion;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/remote_pc_force.tscn) of the force zones on the other PCs shown through RemoteLayer:
/// PCBase::vfunc_68 (pcbase.cpp:1763-1793) runs WorldService::FUN_141bc8420 (worldservice_1.cpp:5503-5608) in every PC's move,
/// so a zone pushes a shown player as it pushes the own one.
/// - Two players stand on a floor 500 and 400 from a region skill object whose motion pushes at 300/s (inner 100, outer 3000):
///   with the zone, each moves straight away from its centre at the zone's speed; without it they stand.
/// - The zone ends: the players stay where it left them, and the next UserSync record (an idle one at the place they were
///   pushed from, 100 or more away) puts each back there (CStateManager::FUN_1417dbd00): the zone sets no push control, so
///   the correction is not skipped (statemanager.cpp:598-610).
/// - A dead player (PCBase::IsDead) is not pushed.
/// - A shown player on a mount (FieldAddUser's ride): the ridee is a PCBase (ridee.h:39) whose own vfunc_68 runs the zone, so
///   the mount, and the rider on its seat, move straight away from the centre at the zone's speed.
/// - A shown player that climbs up a wall is pushed along it (StateClimb's moves are vfunc_68's, state.cpp:1433-1567), one that
///   hangs on it is not (no move).
/// - The zone step a shown player runs in every move (RemotePc.ForcePush) allocates nothing.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class RemotePcForceCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    RemoteLayer layer;
    RegionSkillObjects regions = new();
    static readonly int[] Ids = { 5, 6, 7 };
    // field axes (x, y, z up); 7 is dead
    static readonly System.Numerics.Vector3[] Starts = { new(500, 0, 0), new(0, -400, 0), new(-450, 0, 0) };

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
        // the climbers' wall: its face is along the zone's way out, 28 from their feet
        var wall = new StaticBody3D { CollisionLayer = 1, Position = new Vector3(1500, 1500, -(28 + 150)) };
        wall.SetMeta(FieldBuilder.GroupMeta, 0);
        var ws = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1500, 3000, 300) } };
        FieldBuilder.TagGround(ws, "stone");
        wall.AddChild(ws);
        field.AddChild(wall);
        layer = new RemoteLayer(field, builder, 1);
        // by name, so the check builds and fails without the port
        var hook = typeof(RemoteLayer).GetField("ForceRegionsOf");
        Check(hook != null, "the layer has no region force zones for the shown players (RemoteLayer.ForceRegionsOf)");
        hook?.SetValue(layer, (System.Func<RegionSkillObjects>)(() => regions));
        layer.ForcedPc = static () => null;
        // the mounted player: the first mount of the table with a seat, on the zone's far side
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
        var mu = new FieldAddUser { ObjectId = Mounted, Position = MountedStart, User = new UserBlock { Name = "r" + Mounted, CharacterId = 100 + Mounted, Gender = 1 } };
        mu.Stats[0].Health = 100; mu.Stats[2].Health = 100;
        mu.Ride = new RideOnAction(1, mountId, Mounted, false, 0, 0, 0, 0);
        layer.Tracker.Events.Enqueue(new UserAddedEvent(0, mu, false));
        for (int i = 0; i < Ids.Length; i++)
        {
            int id = Ids[i];
            var u = new FieldAddUser { ObjectId = id, Position = Starts[i], User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
            u.Stats[0].Health = 100; u.Stats[2].Health = id == 7 ? 0 : 100;   // no current hp: added dead (FUN_14166ce50(1))
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
        foreach (int id in new[] { Climber, Hanger })
        {
            var u = new FieldAddUser { ObjectId = id, Position = WallStart(id), User = new UserBlock { Name = "r" + id, CharacterId = 100 + id, Gender = 1 } };
            u.Stats[0].Health = u.Stats[2].Health = 100;
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));
        }
    }

    const int Climber = 9, Hanger = 10;
    static System.Numerics.Vector3 WallStart(int id) => new(id == Climber ? 1100 : 1500, 0, 1200);
    readonly System.Numerics.Vector3[] wallFrom = new System.Numerics.Vector3[2], wallTo = new System.Numerics.Vector3[2];
    bool sentUp;

    /// <summary>A climb record of the player where it is, facing the wall (+y), with the stick at <paramref name="up"/>.</summary>
    void ClimbRecord(int id, System.Numerics.Vector3 at, float up) =>
        layer.Tracker.Events.Enqueue(new UserMovedEvent(0, id, false, at, 180f, new StateSync
        {
            State = RemotePcStates.StateClimb, Position = new Vector3S((short)at.X, (short)at.Y, (short)at.Z), Rotation = 1800, Rotation2 = 1800,
            Flags = StateSync.Flag.Flag1 | StateSync.Flag.Flag3, Flag1Value = Player.ClimbSkillId, Flag3Value = 1,   // the climb skill, without which the state is refused
            Unknown1 = 2, Animation = SyncRecord.PackMove(0f, up, out _, out _), SyncNumber = 0x7fffffff,
        }));

    /// <summary>Both players hang on the wall, then the climber goes up: true once it does.</summary>
    bool OnTheWall()
    {
        if (frame == 5) { ClimbRecord(Climber, WallStart(Climber), 0f); ClimbRecord(Hanger, WallStart(Hanger), 0f); }
        if (PcOf(Climber) is not { } up || PcOf(Hanger) is not { } hang) return false;
        if (!sentUp && up.States.Sub == RemotePcStates.SubClimbHang && hang.States.Sub == RemotePcStates.SubClimbHang)
        {
            ClimbRecord(Climber, up.Position, 1f);
            sentUp = true;
        }
        return sentUp && up.States.Sub == RemotePcStates.SubClimbUp;
    }

    delegate Vector3 PushStep(float dt, out bool lifted);
    long pushBytes = -1;
    int frame, zoneEnd;
    float zoneTime;
    readonly System.Numerics.Vector3[] landed = new System.Numerics.Vector3[3], pushed = new System.Numerics.Vector3[3];
    const int Mounted = 8;
    static readonly System.Numerics.Vector3 MountedStart = new(0, 450, 0);
    int mountId;
    System.Numerics.Vector3 rideLanded, ridePushed;

    public override void _Process(double delta)
    {
        // the layer runs its own frame (it is in the tree, under this node), after this one with the same delta: a change made
        // here acts in the layer's frame of the same number, and the players read here are the last frame's
        frame++;
        if (zoneTime == 0f && !OnTheWall() && frame < 3000) return;
        if (frame < 60) return;   // the players land on the floor first
        if (zoneTime == 0f)
        {
            for (int i = 0; i < 2; i++)
            {
                wallFrom[i] = PcOf(Climber + i)?.Position ?? default;
                Check(PcOf(Climber + i)?.States is { Cur: RemotePcStates.StateClimb }, $"player {Climber + i} is not on the wall: {PcOf(Climber + i)?.States.Cur:x} {PcOf(Climber + i)?.States.Sub:x}");
            }
            for (int i = 0; i < Ids.Length; i++) landed[i] = PcOf(Ids[i])?.Position ?? default;
            rideLanded = RideeOf(Mounted)?.Position ?? default;
            // the zone: a region skill object at the field's origin whose motion 0 pushes out at 300/s
            regions.Add(new RegionSkillObject { Id = 1, Points = new[] { new Vec3(0, 0, 0) }, Attr = new SkillMotion { PushCylinder = new PushCylinder(300, 0, 3000, 100, 3000) } });
            zoneTime = (float)delta;
            return;
        }
        // the zone holds for half a second of the layer's frames, whatever the frame rate: a push of 150, past the 100 under
        // which an idle record does not move a PC
        if (zoneEnd == 0 && zoneTime < 0.5f)
        {
            zoneTime += (float)delta;
            if (pushBytes < 0 && PcOf(5) is { } p5
                && typeof(RemotePc).GetMethod("ForcePush", Private) is { } m)
            {
                var step = m.CreateDelegate<PushStep>(p5);
                pushBytes = CheckAlloc.Least(() => { for (int k = 0; k < 1000; k++) step(1f / 60f, out _); });
            }
            return;
        }
        if (zoneEnd == 0)
        {
            zoneEnd = frame;
            regions.Clear();
            for (int i = 0; i < Ids.Length; i++) pushed[i] = PcOf(Ids[i])?.Position ?? default;
            for (int i = 0; i < 2; i++) wallTo[i] = PcOf(Climber + i)?.Position ?? default;
            ridePushed = RideeOf(Mounted)?.Position ?? default;
            return;
        }
        if (frame == zoneEnd + 30)
        {
            for (int i = 0; i < 2; i++)
            {
                var stay = PcOf(Ids[i])?.Position ?? default;
                Check(System.Numerics.Vector3.Distance(stay, pushed[i]) < 1f, $"player {Ids[i]} moved on to {stay} after the zone ended at {pushed[i]}");
                // the sender's record: idle where it stands on its own client
                var p = landed[i];
                layer.Tracker.Events.Enqueue(new UserMovedEvent(0, Ids[i], false, p, 0f, new StateSync
                {
                    State = RemotePcStates.StateIdle, Position = new Vector3S((short)p.X, (short)p.Y, (short)p.Z), SyncNumber = 0x7fffffff,
                }));
            }
            return;
        }
        if (frame < zoneEnd + 60) return;

        // the zone's frames: about 300/s of them straight out
        for (int i = 0; i < 2; i++)
        {
            var away = landed[i] - System.Numerics.Vector3.Zero; away.Z = 0;
            away = System.Numerics.Vector3.Normalize(away);
            var move = pushed[i] - landed[i];
            float along = System.Numerics.Vector3.Dot(move, away);
            float side = (move - along * away).Length();
            GD.Print($"remote pc force: player {Ids[i]} from {landed[i]} pushed {along:0.#} out ({side:0.#} aside) in {zoneTime:0.00} s");
            Check(System.Math.Abs(along - 300f * zoneTime) < 15f && side < 2f,
                $"player {Ids[i]} was pushed {along:0.#} out and {side:0.#} aside in {zoneTime:0.00} s, not {300f * zoneTime:0.#} out");
            var back = PcOf(Ids[i])?.Position ?? default;
            Check(System.Numerics.Vector3.Distance(back, landed[i]) < 2f, $"player {Ids[i]}'s idle record did not put it back: at {back}, record {landed[i]}");
        }
        var climbed = wallTo[0] - wallFrom[0];
        var hung = wallTo[1] - wallFrom[1];
        GD.Print($"remote pc force: the climber went {climbed:0.#} in {zoneTime:0.00} s, the one that hangs {hung:0.#}");
        Check(System.Math.Abs(climbed.X - 300f * zoneTime) < 15f && System.Math.Abs(climbed.Y) < 2f && climbed.Z > 200f * zoneTime,
            $"the player climbing up the wall went {climbed:0.#} in {zoneTime:0.00} s, not {300f * zoneTime:0.#} along it and up");
        Check(hung.Length() < 1f, $"the player that hangs on the wall was moved {hung:0.#}");
        Check(pushBytes == 0, $"1000 zone steps of a shown player allocated {pushBytes} bytes");
        // the mount: its own move took the zone, and the rider sits on it
        var ridee = RideeOf(Mounted);
        Check(ridee != null, $"player {Mounted} has no mount (riding {mountId})");
        if (ridee != null)
        {
            var away = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(rideLanded.X, rideLanded.Y, 0));
            var move = ridePushed - rideLanded;
            float along = System.Numerics.Vector3.Dot(move, away);
            float side = (move - along * away).Length();
            GD.Print($"remote pc force: mount {mountId} of player {Mounted} from {rideLanded} pushed {along:0.#} out ({side:0.#} aside)");
            Check(System.Math.Abs(along - 300f * zoneTime) < 15f && side < 2f,
                $"the mount of player {Mounted} was pushed {along:0.#} out and {side:0.#} aside in {zoneTime:0.00} s, not {300f * zoneTime:0.#} out");
            var rider = PcOf(Mounted);
            Check(rider != null && System.Numerics.Vector3.Distance(rider.Position, ridee.Position) < 1f,
                $"the rider at {rider?.Position} is off its mount at {ridee.Position}");
        }

        var dead = PcOf(7);
        Check(dead != null && dead.States.Dead, "player 7 was not added dead");
        Check(System.Numerics.Vector3.Distance(pushed[2], landed[2]) < 1f, $"the dead player was pushed from {landed[2]} to {pushed[2]}");

        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "remote pc force: ok" : $"remote pc force: {fails.Count} FAILED");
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
