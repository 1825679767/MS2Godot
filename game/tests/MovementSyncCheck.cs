using System.Collections.Generic;
using System.Linq;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/movement_sync.tscn) of MyPC's movement and its sync out.
/// - Sync direction: the record's m_vel3c is the move buffer's input (m_pos98 = Unk_PCMove::GetMoveDirection,
///   unit_141682f80.cpp:313-335: x +1 left, y +1 forward), packed by FUN_140836250 (statesyncobject.cpp:202-220). The
///   receiver turns it by the sender's camera (PCBase::CalcMoveDirection, pcbase.cpp:2828-2840). With the camera turned a
///   quarter, the right key must still send x -1, y 0 (flags 0 + 8) and the forward key x 0, y +1 (flags 1 + 12).
/// - The controller (NxController, MyPC's and the remotes' body): a walking body's sweeps, and resting and landing
///   bodies' (whose sweeps end in the end test), allocate at most 8 B per move;
///   bodies jumping on a 200 m floor box and on a mesh terrain never fall through, nor bodies crossing one-sided walls from
///   behind on that box.
/// - A skill move's ignored groups (Move's nExcludeGroups) go on the body's mask when the skill starts and come off when it
///   ends: two mask writes for the whole move, not two around each move and its slide.
/// - Riding: the game tick makes the mount's records (scenestategame.cpp:1362-1368), which go out as RideSync
///   (StateRideeController::vfunc_0, state.cpp:537-562); the rider's own records are cleared at the ride on (MyPC::vfunc_120,
///   mypc.cpp:3298), so none of them goes out after the ride off.
/// - The server's sync number (CNetworkService::OnSyncNumber) clears the body's records on foot; while riding it clears the
///   rider's (empty), and the mount's records stay.
/// - Pushed while riding: a force zone moving the mount in its own move sets the ridee's m_bDF8 (Ridee::vfunc_110,
///   ridee.cpp:631-633; pcbase.cpp:1771-1775, 1820-1822), which forces a RideSync record on every frame it moves; a hit's
///   push moves the mount with the rider's push control and then calls the rider's vfunc_110 (pcbase.cpp:3735-3741), MyPC's
///   m_b15d5 (mypc.cpp:1052-1054), which the mount's record test does not read (ridee.cpp:924): no RideSync for it, and the
///   flag waits for the rider's own records after the ride off (mypc.cpp:2308-2314).
/// - Carried by a moving platform (PCBase::vfunc_68's ride, pcbase.cpp:1797-1817): a carry that joins the frame's move calls
///   vfunc_110 (:1820-1823), MyPC's m_b15d5 on foot (mypc.cpp:1052-1054, read at :2308-2314) and the ridee's m_bDF8 on a mount
///   (ridee.cpp:631-633), so a body standing on a platform moving sideways sends a record on every frame it moves; an upward
///   carry of a still body is set at once (vfunc_19) with no move and no vfunc_110 (:1778-1780), so it sends none.
/// - On a fall-return cube the record's cell (m_nA0, mypc.cpp:2353-2366) is the cube's Position cell, not the feet's. On a
///   global Mushking Royale field every entity stood on marks the record, with the cell 150 below the feet.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class MovementSyncCheck : Node3D
{
    readonly Movement.NxController.FaceGrids faceGrids = new();   // the scene is the field: one mesh face cache for its bodies (Field.FaceGrids)
    int frames;
    Player runner;
    readonly List<Ms2.Net.Packets.StateSync> sent = new();

    public override void _Ready()
    {
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        var visual = new Node3D();
        var anim = new AnimationPlayer();
        visual.AddChild(anim);
        runner = Player.Create(visual, anim, faceGrids);
        AddChild(runner);
        runner.SetProcess(false);
        runner.SetPhysicsProcess(false);
        runner.ScriptDriven = true;
        runner.Live = true;
        runner.BoundsMin = new Vector3(-2000, -2000, -1000);   // the field's world box (field axes x, -z, y)
        runner.BoundsMax = new Vector3(2000, 2000, 1000);
        runner.StateSyncOut += list => { foreach (var (r, _) in list) sent.Add(r); };
    }

    // walks with the given input for half a second and returns the move flags of the last walk record sent
    int Walk(Vector2 input)
    {
        var step = typeof(Player).GetMethod("Step", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        sent.Clear();
        runner.Input2 = input;
        for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
        runner.Input2 = Vector2.Zero;
        for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
        int flags = -1;
        foreach (var r in sent) if (r.Animation != 9) flags = r.Animation;   // 9 = no input (x 0 = 1, y 0 = +8)
        return flags;
    }

    // GMS2 walk cadence: half a second of walking at 60 fps sends an unchanged walk record about every TrafficLimitMs
    // (recorded GMS2 client: about 100 ms; direction, yaw and state changes go at once), not one per frame (KMS2 client)
    bool WalkCadence()
    {
        var step = typeof(Player).GetMethod("Step", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        int Count(bool byAge)
        {
            runner.WalkRecordByAge = byAge;
            sent.Clear();
            runner.Input2 = new Vector2(0, 1);
            for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
            runner.Input2 = Vector2.Zero;
            for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
            runner.WalkRecordByAge = false;
            return sent.Count(r => r.State == 2);
        }
        int perFrame = Count(false), byAge = Count(true);
        bool ok = perFrame >= 20 && byAge is >= 3 and <= 8;
        GD.Print($"movement sync check: walking half a second sent {perFrame} walk record(s) per frame, {byAge} on the GMS2 cadence: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // mypc.cpp:2331: Unknown1 is the camera mode type when the record is made, not when it goes out. Walking on the GMS2 cadence
    // keeps a record about 100 ms before it is sent; the mode switches to the home camera's 17 half way, and a record sent after the
    // switch whose age reaches back before it must still carry the follower's 2.
    bool CameraModeAtMake()
    {
        var step = typeof(Player).GetMethod("Step", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        int mode = 2;
        runner.CameraModeType = () => mode;
        runner.WalkRecordByAge = true;
        sent.Clear();
        runner.Input2 = new Vector2(0, 1);
        int checkedOld = 0, wrong = 0, atSwitch = 0;
        for (int i = 0; i < 60; i++)
        {
            if (i == 30) mode = 17;
            int before = sent.Count;
            step.Invoke(runner, new object[] { 1.0 / 60 });
            for (int k = before; k < sent.Count; k++)
            {
                var r = sent[k];
                double madeAt = i - r.Unknown3 / 1000.0 * 60.0;       // the frame the record was made
                if (i >= 30 && madeAt < 29.5) { checkedOld++; if (r.Unknown1 != 2) wrong++; }
                else if (i >= 30 && r.Unknown1 == 17) atSwitch++;
            }
        }
        runner.Input2 = Vector2.Zero;
        runner.WalkRecordByAge = false;
        runner.CameraModeType = null;
        bool ok = checkedOld > 0 && wrong == 0 && atSwitch > 0;
        GD.Print($"movement sync check: {checkedOld} record(s) made before the camera mode switch and sent after it, {wrong} with the new id; {atSwitch} made after it with 17: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // walks on a bare mount (no model: the seat is the visual) and off it again, counting the packets of each kind
    bool RideSync()
    {
        int ride = 0, foot = 0;
        runner.RideSyncOut += list => ride += list.Count;
        runner.StateSyncOut += list => foot += list.Count;
        Walk(new Vector2(0, 1));
        bool heldBefore = RiderRecords(out _) > 0;
        foot = 0;
        runner.RideOn(new Mount { Data = new Movement.RideData { Id = 1, RunSpeed = 5 }, Visual = new Node3D() });
        Walk(new Vector2(0, 1));
        int rideOn = ride, footOn = foot;
        runner.RideOff();
        // MyPC::vfunc_120 clears the rider's own records at the ride on (ClearRecords, mypc.cpp:3298): none comes back
        // with the ride off, and its first record on foot is a new one
        int heldAfter = RiderRecords(out _);
        Walk(new Vector2(0, 1));
        bool ok = heldBefore && rideOn > 0 && footOn == 0 && heldAfter == 0 && ride == rideOn && foot > 0;
        GD.Print($"movement sync check: riding sent {rideOn} RideSync and {footOn} UserSync record(s); rider records held"
                 + $" before the ride {heldBefore}, after the ride off {heldAfter}; on foot again {ride - rideOn} and {foot}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // CNetworkService::OnSyncNumber clears MyPC's own controller's records (networkservice.cpp:803, MyPC::GetStateController
    // mypc.cpp:1628): on foot the body's; while riding the rider's, empty since the ride on (MyPC::vfunc_120), so the mount's
    // records it holds then stay
    bool SyncNumberRiding()
    {
        Walk(new Vector2(0, 1));
        int foot = RiderRecords(out _);
        runner.OnSyncNumber();
        int footAfter = RiderRecords(out _);
        runner.RideOn(new Mount { Data = new Movement.RideData { Id = 1, RunSpeed = 5 }, Visual = new Node3D() });
        Walk(new Vector2(0, 1));
        int riding = RiderRecords(out _);
        runner.OnSyncNumber();
        int ridingAfter = RiderRecords(out _);
        runner.RideOff();
        int off = RiderRecords(out _);
        bool ok = foot > 0 && footAfter == 0 && riding > 0 && ridingAfter == riding && off == 0;
        GD.Print($"movement sync check: sync number on foot {foot} -> {footAfter} record(s), riding {riding} -> {ridingAfter},"
                 + $" after the ride off {off}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // the rider's controller's current record (1) and queued ones
    int RiderRecords(out int queuedCount)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var cur = typeof(Player).GetField("current", F).GetValue(runner);
        queuedCount = ((System.Collections.ICollection)typeof(Player).GetField("queued", F).GetValue(runner)).Count;
        return (cur != null ? 1 : 0) + queuedCount;
    }

    // a zone, then a hit's push, on a bare mount standing still, counting the RideSync records of their frames
    bool RidePush()
    {
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var step = typeof(Player).GetMethod("Step", Private);
        void Frames(int n) { for (int i = 0; i < n; i++) step.Invoke(runner, new object[] { 1.0 / 60 }); }
        var held = typeof(Player).GetField("syncPushed", Private);
        int ride = 0, foot = 0;
        runner.RideSyncOut += list => ride += list.Count;
        runner.StateSyncOut += list => foot += list.Count;
        runner.RideOn(new Mount { Data = new Movement.RideData { Id = 1, RunSpeed = 5 }, Visual = new Node3D() });
        Frames(60);
        ride = 0;
        Frames(30);
        int idle = ride;
        // a zone 200 behind the mount (field axes x, y, z up) pushing out at 300/s
        var g = runner.GlobalPosition;
        var regions = new Ms2.Formats.World.RegionSkillObjects();
        regions.Add(new Ms2.Formats.World.RegionSkillObject
        {
            Id = 1, Points = new[] { new Ms2.Formats.Model.Vec3(g.X - 200, -g.Z, g.Y) },
            Attr = new Ms2.Formats.World.SkillMotion { PushCylinder = new Ms2.Formats.World.PushCylinder(300, 0, 3000, 100, 350) },
        });
        runner.ForceRegions = regions;
        ride = 0;
        Frames(30);
        int zone = ride;
        float zoneMoved = runner.GlobalPosition.X - g.X;
        bool zoneHeld = (bool)held.GetValue(runner);
        runner.ForceRegions = null;
        Frames(10);
        // a hit's push along +x for 0.3 s
        var p0 = runner.GlobalPosition;
        runner.Push.Dir = new System.Numerics.Vector3(1, 0, 0);
        runner.Push.Speed = 1f;
        runner.Push.Duration = 0.3f;
        runner.Push.SetCurve(0);
        ride = 0;
        Frames(18);
        int push = ride;
        float pushMoved = runner.GlobalPosition.X - p0.X;
        bool pushHeld = (bool)held.GetValue(runner);
        Frames(10);
        foot = 0;
        runner.RideOff();
        Frames(1);
        bool offHeld = (bool)held.GetValue(runner);
        // the ride on cleared the rider's records (ClearRecords, mypc.cpp:3298), so the forced first record after the ride off is
        // the controller's current one, unsent until the next record or the traffic limit (StateLocalController::vfunc_0, state.cpp:483-505)
        var made = typeof(Player).GetField("current", Private).GetValue(runner);
        bool ok = idle == 0 && zoneMoved > 100f && zone >= 25 && !zoneHeld && pushMoved > 1f && push == 0 && pushHeld && made != null && foot == 0 && !offHeld;
        GD.Print($"movement sync check: mount standing sent {idle} RideSync record(s) in 30 frames; a zone moved it {zoneMoved:0.#} with {zone}"
                 + $" (rider's flag {zoneHeld}); a hit's push moved it {pushMoved:0.#} with {push} (rider's flag {pushHeld}); on foot"
                 + $" the first frame made a record {made != null}, sent {foot} UserSync record(s) (flag {offHeld}): {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // field (x, y, z) to Godot (x, z, -y)
    static Vector3 FieldToGodot(Ms2.Formats.Model.Vec3 v) => new((float)v.X, (float)v.Z, (float)-v.Y);

    // A moving NIF breakable as a field's platform (PlatformNpcCheck's): 600 along dir in 2 s after a 1 s start wait, with its
    // box (1200 x 20 x 1200, top at the marker) as FieldBreakables makes it: the marker's name on the shape as its entity.
    (Ms2.Ui.BreakableObjects Markers, Ms2.Ui.BreakableObjects.Marker Marker, StaticBody3D Box) MakePlatform(string id, string dir)
    {
        var raw = new Ms2.Formats.World.XEntity { Id = id, ModelName = "MS2BreakableNIF", Name = id };
        raw.Props["Position"] = "100, 200, 300";
        raw.Props["Rotation"] = "0, 0, 0";
        raw.Props["moveDirection"] = dir;
        raw.Props["moveDistance"] = "600";
        raw.Props["moveDuration"] = "2";
        raw.Props["moveStopDurationS"] = "1";
        raw.Props["moveStopDurationE"] = "5";
        raw.Props["moveRoundType"] = "2";
        var flat = new Ms2.Formats.World.FlatModel { Name = "MS2BreakableNIF" };
        flat.Mixins.Add("MS2Breakable");
        var markers = new Ms2.Ui.BreakableObjects();
        markers.AttachField(new[] { new Ms2.Formats.World.FieldEntity { Raw = raw, Flat = flat } });
        var box = new StaticBody3D { Name = "Box_" + id, CollisionLayer = 1, CollisionMask = 0 };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1200, 20, 1200) } };
        shape.SetMeta(FieldBuilder.BreakableMeta, id);
        box.AddChild(shape);
        AddChild(box);
        return (markers, markers.Find(id), box);
    }

    // A body standing on a platform, on foot and on a mount, through the platform's start wait and its first 0.5 s of moving:
    // the records of the last 30 still frames and of the 30 moving frames, and how far the body went along the move
    bool PlatformPushSync()
    {
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var step = typeof(Player).GetMethod("Step", Private);
        int foot = 0, ride = 0;
        runner.StateSyncOut += list => foot += list.Count;
        runner.RideSyncOut += list => ride += list.Count;
        var home = runner.GlobalPosition;
        int n = 0;
        (int Idle, int Moving, float Travel, bool OnBox) Stand(string dir, bool mounted)
        {
            var p = MakePlatform("platform_sync_" + n++, dir);
            runner.Platforms = p.Markers;
            p.Markers.Update(0, 0);
            p.Box.GlobalPosition = FieldToGodot(p.Marker.Position) + new Vector3(0, -10, 0);
            p.Box.ForceUpdateTransform();
            runner.GlobalPosition = FieldToGodot(p.Marker.Position) + new Vector3(0, 0.5f, 0);
            runner.ResetMotion();
            if (mounted) runner.RideOn(new Mount { Data = new Movement.RideData { Id = 1, RunSpeed = 5 }, Visual = new Node3D() });
            int Count() => mounted ? ride : foot;
            int idle = 0, moving = 0;
            Vector3 start = default;
            // WorldService's tick: the markers move before the actors (worldservice_1.cpp:9648-9655), the box follows (OnMoved);
            // the platform starts at 1000 ms: frames 33..49 stand still; frame 50 makes a record, so the record test's one-second
            // term on foot falls after the window and the forced record's send (the traffic limit) before it; frames 63..92 move
            const int Ms = 1000 / 60;
            for (int i = 0; i < 93; i++)
            {
                long ms = (long)i * Ms;
                p.Markers.Update(ms, (int)ms);
                p.Box.GlobalPosition = FieldToGodot(p.Marker.Position) + new Vector3(0, -10, 0);
                p.Box.ForceUpdateTransform();
                if (i == 63) start = runner.GlobalPosition;
                if (i == 50) runner.ForceSyncStep();
                int before = Count();
                step.Invoke(runner, new object[] { 1.0 / 60 });
                if (i >= 33 && i < 50) idle += Count() - before;
                else if (i >= 63) moving += Count() - before;
            }
            var travel = runner.GlobalPosition - start;
            bool onBox = Mathf.Abs(runner.GlobalPosition.Y - FieldToGodot(p.Marker.Position).Y) < 2f;
            if (mounted) runner.RideOff();
            runner.Platforms = null;
            p.Box.Free();
            return (idle, moving, dir.StartsWith("0, 0") ? travel.Y : travel.X, onBox);
        }
        var footSide = Stand("1, 0, 0", false);
        var footUp = Stand("0, 0, 1", false);
        var rideSide = Stand("1, 0, 0", true);
        var rideUp = Stand("0, 0, 1", true);
        runner.GlobalPosition = home;
        runner.ResetMotion();
        for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
        // 30 frames of 1/60 s at 300/s: 150 (the first moving frame may still be in the start wait)
        bool Carried((int Idle, int Moving, float Travel, bool OnBox) r) => r.Idle == 0 && r.OnBox && r.Travel > 130f;
        bool ok = Carried(footSide) && footSide.Moving >= 25 && Carried(footUp) && footUp.Moving == 0
                  && Carried(rideSide) && rideSide.Moving >= 25 && Carried(rideUp) && rideUp.Moving == 0;
        string Line((int Idle, int Moving, float Travel, bool OnBox) r) => $"{r.Idle} still / {r.Moving} moving, went {r.Travel:0.#} (on the box {r.OnBox})";
        GD.Print($"movement sync check: on a platform, UserSync on foot sideways {Line(footSide)}, upward {Line(footUp)};"
                 + $" RideSync on a mount sideways {Line(rideSide)}, upward {Line(rideUp)}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // Ridee::UpdateRunEffects on a bare mount with the attack key held: standing sets the flag (idle sub 0xc) with the
    // pressX idle effects; walking with the EP runs at runXSpeed with sub 0x17 and the run loop effect; without the EP the
    // flag clears after the 1 s of the last EP check, with one notice in 5 s; the walk keeps 0x17; the key up clears it.
    bool RunX()
    {
        var step = typeof(Player).GetMethod("Step", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        double clock = 0;
        void Frames(int n) { for (int i = 0; i < n; i++) { step.Invoke(runner, new object[] { 1.0 / 60 }); clock += 1.0 / 60; } }
        var subs = new List<(byte State, byte Sub)>();
        runner.RideSyncOut += list => { foreach (var (r, _) in list) subs.Add((r.State, r.SubState)); };
        var played = new List<string>();
        int notices = 0;
        long ep = 20;
        bool key = true;
        runner.AttackKeyDown = () => key;
        runner.CurrentEp = () => ep;
        runner.FieldUsesEp = () => true;
        runner.PlayRideEffect = played.Add;
        var layer = new object();
        var lives = new List<double>();       // each kept effect's end: 0.8 s after its start
        var stopped = new List<int>();
        runner.RideEffectScope = () => layer;
        runner.KeepRideEffect = (path, _) => { played.Add(path); lives.Add(clock + 0.8); return lives.Count; };
        runner.RideEffectLive = id => clock < lives[id - 1];
        runner.StopRideEffect = stopped.Add;
        runner.RunXNoEp += () => notices++;
        runner.RideAbilityRate = t => t == Player.RunXSpeedAbility ? 0.1f : 0.5f;   // runSpeed != runXSpeed: 0xa5's rate
        runner.RideOn(new Mount
        {
            Data = new Movement.RideData
            {
                Id = 1, RunSpeed = 5, RunXSpeed = 8, RunXConsumeEp = 10, PressXEffectIdle = "idle", PressXEffectIdleNonstop = "idleLoop",
                PressXEffectRun = "run", PressXEffectRunNonstop = "runLoop",
            },
            Visual = new Node3D(),
        });
        Frames(60);    // standing a second: the idle effect once, the idle loop at 0 and, the first one over, at 0.8 s
        bool idle = runner.RunX && subs.Count > 0 && subs[^1] == (1, 0xc)
            && played.Count(p => p == "idle") == 1 && played.Count(p => p == "idleLoop") == 2;
        subs.Clear(); played.Clear();
        runner.Input2 = new Vector2(0, 1);
        Frames(25);
        var vel = (Vector3)typeof(Player).GetField("kVel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(runner);
        float speed = new Vector2(vel.X, vel.Z).Length();
        bool run = runner.RunX && subs.Count > 0 && subs[^1] == (2, 0x17) && Mathf.Abs(speed - 880f) < 1f
            && played.Count(p => p == "run") == 0 && played.Count(p => p == "runLoop") == 1;   // the flag stays set from the idle: no pressXEffectRun
        ep = 0;
        Frames(120);   // the last EP check was at the walk's first frame: clear after 1 s, one notice
        bool noEp = !runner.RunX && notices == 1 && subs[^1] == (2, 0x17);
        key = false;
        runner.Input2 = Vector2.Zero;
        Frames(10);
        bool up = !runner.RunX && subs[^1].Sub == 1;
        runner.Input2 = new Vector2(0, 1);
        Frames(10);    // the plain run (sub 0x18): GetRunSpeed, runSpeed times 1 + 0xae's rate
        vel = (Vector3)typeof(Player).GetField("kVel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(runner);
        float plain = new Vector2(vel.X, vel.Z).Length();
        bool plainOk = subs[^1] == (2, 0x18) && Mathf.Abs(plain - 750f) < 1f;
        runner.Input2 = Vector2.Zero;
        runner.RideOff();
        bool freed = lives.Count > 0 && stopped.OrderBy(x => x).SequenceEqual(Enumerable.Range(1, lives.Count));   // each once, the last ones by the ride off
        runner.KeepRideEffect = null; runner.RideEffectLive = null; runner.StopRideEffect = null; runner.RideEffectScope = null;
        runner.AttackKeyDown = null; runner.CurrentEp = null; runner.FieldUsesEp = null; runner.PlayRideEffect = null; runner.RideAbilityRate = null;
        bool ok = idle && run && noEp && up && plainOk && freed;
        GD.Print($"movement sync check: RunX standing {idle}, running at {speed:0.#} {run}, without the EP {noEp} ({notices} notice(s)), key up {up}, plain run at {plain:0.#} {plainOk}, {lives.Count} kept effects all released {freed}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames < 3) return;
        SetPhysicsProcess(false);
        try { Run(); }
        catch (System.Exception e) { GD.Print($"movement sync check: {e.InnerException ?? e}: FAIL"); GetTree().Quit(1); }
    }

    // bare controllers, as the players' and the remotes' bodies: the PC capsule, its group and its groups
    List<(CharacterBody3D b, Movement.NxController nx)> Bodies(int count, float x0)
    {
        var bodies = new List<(CharacterBody3D, Movement.NxController)>();
        for (int i = 0; i < count; i++)
        {
            var b = new CharacterBody3D { CollisionLayer = Movement.MoveConfig.PcLayer, CollisionMask = Movement.MoveConfig.PcGroups };
            var cs = new CollisionShape3D
            {
                Shape = new CapsuleShape3D { Radius = Movement.MoveConfig.Radius, Height = Movement.MoveConfig.Height },
                Position = new Vector3(0, Movement.MoveConfig.Height / 2, 0),
            };
            b.AddChild(cs);
            AddChild(b);
            b.GlobalPosition = new Vector3(x0 + i * 300, 25, 0);
            bodies.Add((b, new Movement.NxController(b, cs, faceGrids)));
        }
        return bodies;
    }

    // Eight bodies walk and jump on a 200 m floor box (field boxes come that large: GeneratePhysXBox, whitebox sizes): a new
    // heading every 60 frames, a jump every 150, gravity each frame. GodotPhysics3D's cast misses such a box now and then
    // (its GJK distance test reports the capsule's motion separate), and a landing went through the floor.
    bool Landings(StaticBody3D floor)
    {
        var rng = new System.Random(7);
        var bodies = Bodies(8, 0);
        int falls = 0, firstFrame = -1;
        for (int i = 0; i < bodies.Count; i++)
        {
            var (b, nx) = bodies[i];
            float vy = 0;
            var h = Vector3.Zero;
            for (int f = 0; f < 6000; f++)
            {
                if (f % 60 == 0)
                {
                    double a = rng.NextDouble() * Mathf.Tau;
                    float sp = (float)rng.NextDouble() * 12f;
                    h = new Vector3(Mathf.Cos((float)a) * sp, 0, Mathf.Sin((float)a) * sp);
                }
                if (f % 150 == 75) vy = 10f + (float)rng.NextDouble() * 10f;
                vy -= 0.6f + (float)rng.NextDouble() * 0.01f;
                if ((nx.Move(h + new Vector3(0, vy, 0)) & Movement.NxController.Hit.Down) != 0) vy = 0;
                if (b.GlobalPosition.Y < -1f)
                {
                    falls++;
                    if (firstFrame < 0) firstFrame = f;
                    break;
                }
            }
            b.QueueFree();
        }
        bool ok = falls == 0;
        GD.Print($"movement sync check: jump landings on a 200 m floor box, {falls} of {bodies.Count} bodies fell through (first at frame {firstFrame}): {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // Eight bodies resting on the 200 m floor box under gravity, and eight landing on it again and again (dropped from 1 to
    // 3 m, falling until they rest): managed bytes and time per move, after a warm-up. Each move's sweep ends overlapping the
    // box often, so the end test runs on most of them; it must decide from the probe's own result objects. A walking body's
    // free steps never reach it, so MoveAllocations cannot see this.
    bool RestingAllocations()
    {
        var bodies = Bodies(8, -6000);
        var vy = new float[bodies.Count];
        var rest = new int[bodies.Count];
        for (int i = 0; i < bodies.Count; i++) bodies[i].b.GlobalPosition = new Vector3(-6000 + i * 300, 1, -3000);
        long restBytes = 0, landBytes = 0;
        int restMoves = 0, landMoves = 0;
        var swRest = new System.Diagnostics.Stopwatch();
        var swLand = new System.Diagnostics.Stopwatch();
        const int warm = 120, frames = 720;
        for (int f = 0; f < warm + frames; f++)
            for (int i = 0; i < bodies.Count; i++)
            {
                var (_, nx) = bodies[i];
                vy[i] -= 0.6f;
                long a0 = System.GC.GetAllocatedBytesForCurrentThread();
                if (f >= warm) swRest.Start();
                if ((nx.Move(new Vector3(0, vy[i], 0)) & Movement.NxController.Hit.Down) != 0) vy[i] = 0;
                swRest.Stop();
                if (f >= warm) { restBytes += System.GC.GetAllocatedBytesForCurrentThread() - a0; restMoves++; }
            }
        float lowRest = float.MaxValue;
        foreach (var (b, _) in bodies) { lowRest = Mathf.Min(lowRest, b.GlobalPosition.Y); b.QueueFree(); }
        bodies = Bodies(8, -6000);
        for (int i = 0; i < bodies.Count; i++) { bodies[i].b.GlobalPosition = new Vector3(-6000 + i * 300, 100 + i * 25, -2000); vy[i] = 0; rest[i] = 0; }
        int landings = 0;
        float lowLand = float.MaxValue;
        for (int f = 0; f < warm + frames; f++)
            for (int i = 0; i < bodies.Count; i++)
            {
                var (b, nx) = bodies[i];
                vy[i] -= 0.6f;
                long a0 = System.GC.GetAllocatedBytesForCurrentThread();
                if (f >= warm) swLand.Start();
                var hit = nx.Move(new Vector3(0, vy[i], 0));
                swLand.Stop();
                if (f >= warm) { landBytes += System.GC.GetAllocatedBytesForCurrentThread() - a0; landMoves++; }
                lowLand = Mathf.Min(lowLand, b.GlobalPosition.Y);
                if ((hit & Movement.NxController.Hit.Down) != 0) { vy[i] = 0; rest[i]++; }
                if (rest[i] >= 10)
                {
                    landings++;
                    rest[i] = 0;
                    b.GlobalPosition = new Vector3(b.GlobalPosition.X, 100 + (f * 7 + i * 31) % 200, b.GlobalPosition.Z);
                }
            }
        foreach (var (b, _) in bodies) b.QueueFree();
        float perRest = restBytes / (float)restMoves, perLand = landBytes / (float)landMoves;
        bool ok = perRest <= 8f && perLand <= 8f && lowRest > -1f && lowLand > -1f;
        GD.Print($"movement sync check: resting bodies allocate {perRest:0.0} B per move (cap 8), {swRest.Elapsed.TotalMilliseconds * 1000 / restMoves:0.0} us per move; " +
                 $"landing bodies ({landings} landings) {perLand:0.0} B per move (cap 8), {swLand.Elapsed.TotalMilliseconds * 1000 / landMoves:0.0} us per move; " +
                 $"lowest feet {Mathf.Min(lowRest, lowLand):0.00}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // A body walks a fixed square over the floor, a step box and a wall box: managed bytes per move, after a warm-up lap.
    bool MoveAllocations()
    {
        var step = new StaticBody3D { Position = new Vector3(5000, 10, 0) };
        step.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(200, 20, 200) } });
        AddChild(step);
        var wall = new StaticBody3D { Position = new Vector3(5000, 100, 400) };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 200, 40) } });
        AddChild(wall);
        var (b, nx) = Bodies(1, 4800)[0];
        Vector3[] dirs = { new(6, -1, 0), new(0, -1, 6), new(-6, -1, 0), new(0, -1, -6) };
        long bytes = 0;
        var sw = new System.Diagnostics.Stopwatch();
        const int lap = 480;
        for (int f = 0; f < 2 * lap; f++)
        {
            long a0 = System.GC.GetAllocatedBytesForCurrentThread();
            if (f >= lap) sw.Start();
            nx.Move(dirs[f / 120 % 4]);
            sw.Stop();
            long used = System.GC.GetAllocatedBytesForCurrentThread() - a0;
            if (f >= lap) bytes += used;
        }
        float perMove = bytes / (float)lap;
        bool ok = perMove <= 8f;
        GD.Print($"movement sync check: a walking body allocates {perMove:0.0} B per move (cap 8), {sw.Elapsed.TotalMilliseconds * 1000 / lap:0.0} us per move, feet at {b.GlobalPosition.Y:0.00}: {(ok ? "OK" : "FAIL")}");
        // the same lap with groups left out of the sweeps (after a controller hit)
        nx.IgnoreGroups = Movement.MoveConfig.ControllerHitIgnore;
        bytes = 0;
        sw.Reset();
        for (int f = 0; f < lap; f++)
        {
            long a0 = System.GC.GetAllocatedBytesForCurrentThread();
            sw.Start();
            nx.Move(dirs[f / 120 % 4]);
            sw.Stop();
            bytes += System.GC.GetAllocatedBytesForCurrentThread() - a0;
        }
        nx.IgnoreGroups = 0;
        float perIgnored = bytes / (float)lap;
        bool okIgnored = perIgnored <= 8f;
        GD.Print($"movement sync check: with ignored groups {perIgnored:0.0} B per move (cap 8), {sw.Elapsed.TotalMilliseconds * 1000 / lap:0.0} us per move: {(okIgnored ? "OK" : "FAIL")}");
        b.QueueFree();
        return ok && okIgnored && SkillMoveMaskWrites(dirs);
    }

    // A skill move (a motion with ignoreCollisionGroups, Move's nExcludeGroups) of many steps, each a move and its slide:
    // the body's mask is written when the skill's groups go on and when they come off, not per move. The old way (the
    // ignore groups set around each move) is timed beside it on a second body: two mask writes per move.
    bool SkillMoveMaskWrites(Vector3[] dirs)
    {
        const int steps = 240, rounds = 5;
        const uint exclude = Movement.MoveConfig.NpcLayer;
        var (b, nx) = Bodies(1, 4950)[0];          // both on the step box (PCs do not block PCs: 0x399 has no group 2)
        var (b2, nx2) = Bodies(1, 4950)[0];
        uint groups = b2.CollisionMask;
        var sw = new System.Diagnostics.Stopwatch();
        var swOld = new System.Diagnostics.Stopwatch();
        int writes = 0;
        bool held = true, back = true;
        for (int r = 0; r < rounds; r++)        // the two ways alternate from the same start, so neither has the warm cache
        {
            b.GlobalPosition = b2.GlobalPosition = new Vector3(4950, 25, 0);
            for (int f = 0; f < 30; f++) { nx.Move(dirs[0]); nx2.Move(dirs[0]); }
            int w0 = nx.MaskWrites;
            sw.Start();
            for (int f = 0; f < steps; f++) { nx.Move(dirs[f / 60 % 4], exclude); nx.Move(Vector3.Zero, exclude); }
            sw.Stop();
            held &= b.CollisionMask == (Movement.MoveConfig.PcGroups & ~exclude);
            nx.Move(dirs[0]);
            writes = System.Math.Max(writes, nx.MaskWrites - w0);
            back &= b.CollisionMask == Movement.MoveConfig.PcGroups;
            swOld.Start();
            for (int f = 0; f < steps; f++)
                for (int m = 0; m < 2; m++)
                {
                    b2.CollisionMask = groups & ~exclude;
                    nx2.Move(m == 0 ? dirs[f / 60 % 4] : Vector3.Zero);
                    b2.CollisionMask = groups;
                }
            swOld.Stop();
        }
        b.QueueFree();
        b2.QueueFree();
        bool ok = writes == 2 && held && back;
        GD.Print($"movement sync check: a {steps}-step skill move writes the body mask {writes} time(s) (2: on and off; set around " +
                 $"each move it is {4 * steps}), {sw.Elapsed.TotalMilliseconds * 1000 / (steps * rounds):0.0} us per step against " +
                 $"{swOld.Elapsed.TotalMilliseconds * 1000 / (steps * rounds):0.0} us with the mask set around each move: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // Eight bodies drop onto a bumpy mesh terrain rising to a slope (1 m cells, two-sided, no floor under it) and walk and
    // jump on it: the sweep's probes and its gap closing on mesh triangles.
    bool MeshLandings()
    {
        var rng = new System.Random(3);
        var ground = new StaticBody3D { Position = new Vector3(20000, 0, 0) };
        static float H(int i, int j) => (i * 7919 + j * 104729) % 97 * 0.4f + (i > 10 ? (i - 10) * 15f : 0);
        var faces = new Vector3[30 * 30 * 6];
        int n = 0;
        for (int i = 0; i < 30; i++)
            for (int j = 0; j < 30; j++)
            {
                Vector3 a = new(i * 100, H(i, j), j * 100), b = new((i + 1) * 100, H(i + 1, j), j * 100);
                Vector3 c = new(i * 100, H(i, j + 1), (j + 1) * 100), d = new((i + 1) * 100, H(i + 1, j + 1), (j + 1) * 100);
                faces[n++] = a; faces[n++] = c; faces[n++] = b; faces[n++] = b; faces[n++] = c; faces[n++] = d;
            }
        var mesh = new ConcavePolygonShape3D { BackfaceCollision = true };
        mesh.SetFaces(faces);
        ground.AddChild(new CollisionShape3D { Shape = mesh });
        AddChild(ground);
        var bodies = Bodies(8, 0);
        int falls = 0, firstFrame = -1;
        for (int i = 0; i < bodies.Count; i++)
        {
            var (b, nx) = bodies[i];
            b.GlobalPosition = new Vector3(21200 + i * 100, 400, 1200 + i * 80);   // above the terrain's top, 339
            float vy = 0;
            var h = Vector3.Zero;
            for (int f = 0; f < 600; f++)
            {
                if (f % 60 == 0)
                {
                    double a = rng.NextDouble() * Mathf.Tau;
                    float sp = (float)rng.NextDouble() * 2f;
                    h = new Vector3(Mathf.Cos((float)a) * sp, 0, Mathf.Sin((float)a) * sp);
                }
                if (f % 150 == 75) vy = 10f + (float)rng.NextDouble() * 10f;
                vy -= 0.6f;
                if ((nx.Move(h + new Vector3(0, vy, 0)) & Movement.NxController.Hit.Down) != 0) vy = 0;
                if (b.GlobalPosition.Y < -1f)
                {
                    falls++;
                    if (firstFrame < 0) firstFrame = f;
                    break;
                }
            }
            b.QueueFree();
        }
        ground.QueueFree();
        bool ok = falls == 0;
        GD.Print($"movement sync check: landings on a mesh terrain, {falls} of {bodies.Count} bodies fell through (first at frame {firstFrame}): {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // A one-sided mesh (as the field's, FieldBuilder) of triangles facing n: a triangle (a, b, c) faces (c - a) x (b - a)
    // (the shape holds v0, v2, v1).
    static ConcavePolygonShape3D OneSided(params (Vector3 centre, Vector3 n, float half)[] quads)
    {
        var faces = new Vector3[quads.Length * 6];
        int k = 0;
        foreach (var (o, n, r) in quads)
        {
            var u = (Mathf.Abs(n.Y) > 0.5f ? Vector3.Right : Vector3.Up) * r;
            var v = n.Cross(u);
            Vector3 p0 = o - u - v, p1 = o + u - v, p2 = o + u + v, p3 = o - u + v;
            foreach (var (a, b0, c0) in new[] { (p0, p1, p2), (p0, p2, p3) })
            {
                var (b, c) = (c0 - a).Cross(b0 - a).Dot(n) > 0 ? (b0, c0) : (c0, b0);
                faces[k++] = a; faces[k++] = b; faces[k++] = c;
            }
        }
        return new ConcavePolygonShape3D { Data = faces, BackfaceCollision = false };
    }

    // One-sided meshes count from the front only, as the client's triangle sweeps cull back faces: a body falls through a
    // platform facing down, walks out of a closed prop of outward faces, and jumps up through a platform facing up onto it.
    bool OneSidedMeshes()
    {
        var at = new Vector3(-8000, 0, -8000);
        var props = new StaticBody3D { Position = at };
        props.AddChild(new CollisionShape3D { Shape = OneSided((new Vector3(0, 150, 0), Vector3.Down, 300)) });
        props.AddChild(new CollisionShape3D { Shape = OneSided((new Vector3(1000, 150, 0), Vector3.Up, 300)) });
        var box = new List<(Vector3, Vector3, float)>();
        foreach (var n in new[] { Vector3.Up, Vector3.Down, Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back })
            box.Add((new Vector3(2000, 50, 0) + n * 50, n, 50));
        props.AddChild(new CollisionShape3D { Shape = OneSided(box.ToArray()) });
        AddChild(props);
        var bodies = Bodies(3, 0);

        // landing from above on the platform facing down: through it, onto the floor
        var (b0, nx0) = bodies[0];
        b0.GlobalPosition = at + new Vector3(0, 300, 0);
        float vy = 0;
        for (int f = 0; f < 120; f++) { vy -= 0.6f; if ((nx0.Move(new Vector3(0, vy, 0)) & Movement.NxController.Hit.Down) != 0) vy = 0; }
        float down = b0.GlobalPosition.Y;
        bool okDown = down > -1f && down < 5f;

        // standing inside the closed prop and walking out of it
        var (b1, nx1) = bodies[1];
        b1.GlobalPosition = at + new Vector3(2000, 1, 0);
        for (int f = 0; f < 60; f++) nx1.Move(new Vector3(4, -1, 0));
        float outX = b1.GlobalPosition.X - (at.X + 2000);
        bool okOut = outX > 200f;

        // jumping up through the platform facing up: onto its top
        var (b2, nx2) = bodies[2];
        b2.GlobalPosition = at + new Vector3(1000, 1, 0);
        vy = 20f;
        for (int f = 0; f < 120; f++) { vy -= 0.6f; if ((nx2.Move(new Vector3(0, vy, 0)) & Movement.NxController.Hit.Down) != 0) vy = 0; }
        float up = b2.GlobalPosition.Y;
        bool okUp = up > 145f && up < 160f;

        foreach (var (b, _) in bodies) b.QueueFree();
        props.QueueFree();
        bool ok = okDown && okOut && okUp;
        GD.Print($"movement sync check: one-sided meshes, feet {down:0.0} under a platform facing down (on the floor), {outX:0.0} walked out of a closed prop, feet {up:0.0} after jumping up through a platform facing up at 150: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // One-sided walls crossed from behind on the 200 m floor box: 80 walls facing +X every 200 cm, eight bodies walking +X
    // at 4-8 per frame under gravity, started on a wall, between walls, and with jumps. The client's triangle sweeps cull back
    // faces (the body walks through, inside the wall for a few moves) and its box sweep does not miss the floor
    // (CharacterController.cpp:297-374), so no body falls through. Then a body standing 10 cm through a wall, gravity only.
    bool OneSidedWalls(StaticBody3D floor)
    {
        const float z0 = 6000, x0 = -8000;
        var walls = new StaticBody3D();
        var quads = new (Vector3, Vector3, float)[80];
        for (int w = 0; w < quads.Length; w++) quads[w] = (new Vector3(x0 + w * 200, 300, z0), Vector3.Right, 600);
        walls.AddChild(new CollisionShape3D { Shape = OneSided(quads) });
        AddChild(walls);
        var rng = new System.Random(11);
        var line = new System.Text.StringBuilder();
        bool ok = true;
        long wallBytes = 0;
        int wallMoves = 0;
        var swWall = new System.Diagnostics.Stopwatch();
        foreach (var (name, dx, jumps) in new[] { ("on a wall", 0f, false), ("between walls", 100f, false), ("on a wall with jumps", 0f, true) })
        {
            var bodies = Bodies(8, 0);
            int falls = 0, firstFrame = -1;
            float least = float.MaxValue;
            for (int i = 0; i < bodies.Count; i++)
            {
                var (b, nx) = bodies[i];
                b.GlobalPosition = new Vector3(x0 + 200 * (i % 4) + dx, 1, z0 - 400 + i * 100);
                float x = b.GlobalPosition.X, sp = 4f + (float)rng.NextDouble() * 4f, vy = 0;
                for (int f = 0; f < 1800; f++)
                {
                    if (jumps && f % 150 == 75) vy = 10f + (float)rng.NextDouble() * 10f;
                    vy -= 0.6f;
                    long a0 = System.GC.GetAllocatedBytesForCurrentThread();
                    swWall.Start();
                    var hit = nx.Move(new Vector3(sp, vy, 0));
                    swWall.Stop();
                    wallBytes += System.GC.GetAllocatedBytesForCurrentThread() - a0;
                    wallMoves++;
                    if ((hit & Movement.NxController.Hit.Down) != 0) vy = 0;
                    if (b.GlobalPosition.Y < -1f)
                    {
                        falls++;
                        if (firstFrame < 0 || f < firstFrame) firstFrame = f;
                        break;
                    }
                }
                least = Mathf.Min(least, b.GlobalPosition.X - x);
                b.QueueFree();
            }
            bool okCase = falls == 0 && least > 2000f;
            ok &= okCase;
            line.Append($"{name} {falls} of 8 fell (first at frame {firstFrame}), least walked {least:0}; ");
        }
        // a body standing in a wall, gravity only: 8 bodies, from 10 cm into its back to 10 cm past its centre and into its front
        var standing = Bodies(8, 0);
        float low = float.MaxValue;
        int sunk = 0;
        for (int i = 0; i < standing.Count; i++)
        {
            var (b4, nx4) = standing[i];
            float wall = x0 + 200 * (2 + i), r = Movement.MoveConfig.Radius;
            float[] into = { -r + 10, -r / 2, -10, 0, 10, r / 2, r - 10, r - 1 };
            b4.GlobalPosition = new Vector3(wall + into[i], 25, z0 + 100 * (i - 4));
            float vy4 = 0, lowI = float.MaxValue;
            for (int f = 0; f < 300; f++)
            {
                vy4 -= 0.6f;
                if ((nx4.Move(new Vector3(0, vy4, 0)) & Movement.NxController.Hit.Down) != 0) vy4 = 0;
                lowI = Mathf.Min(lowI, b4.GlobalPosition.Y);
            }
            if (lowI <= -1f) sunk++;
            low = Mathf.Min(low, lowI);
            b4.QueueFree();
        }
        walls.QueueFree();
        bool ok4 = sunk == 0;
        ok &= ok4;
        GD.Print($"movement sync check: one-sided walls crossed from behind on a 200 m floor box, {line}standing in a wall, gravity only, {sunk} of 8 fell, lowest feet {low:0.0}; walking {wallBytes / (float)wallMoves:0.0} B per move, {swWall.Elapsed.TotalMilliseconds * 1000 / wallMoves:0.0} us per move: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // The shapes under the spawn of field 02020140_bf, as the field builds them (dumped from the running game, kept to the bit):
    // 150 cm cubes of one chunk body, three as one-sided 12-triangle meshes (the spawn stands on one's top face, its tip on
    // that face's diagonal) and the rest as boxes. Kind, basis columns X Y Z, origin.
    static readonly (char kind, float[] xf)[] SpawnCubes =
    {
        ('B', new[] { 1.1924881E-08f, 4.371139E-08f, 1f, 1f, -5.2125306E-16f, -1.1924881E-08f, 0f, 1f, -4.371139E-08f, -8250f, 8775f, 7949.9995f }),
        ('M', new[] { 1f, 0f, 0f, 0f, -4.371139E-08f, -1f, 0f, 1f, -4.371139E-08f, -8250f, 8700f, 8099.9995f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8250f, 8775f, 8250f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8400f, 8625f, 8250f }),
        ('M', new[] { 1f, 0f, 0f, 0f, -4.371139E-08f, -1f, 0f, 1f, -4.371139E-08f, -8400f, 8700f, 8099.9995f }),
        ('B', new[] { -1f, 3.821371E-15f, 8.742278E-08f, 8.742278E-08f, 4.371139E-08f, 1f, 0f, 1f, -4.371139E-08f, -8550f, 8625f, 8099.9995f }),
        ('B', new[] { -1f, 3.821371E-15f, 8.742278E-08f, 8.742278E-08f, 4.371139E-08f, 1f, 0f, 1f, -4.371139E-08f, -8550f, 8775f, 7949.9995f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 8625f, 8250f }),
        ('B', new[] { -1f, 3.821371E-15f, 8.742278E-08f, 8.742278E-08f, 4.371139E-08f, 1f, 0f, 1f, -4.371139E-08f, -8550f, 8775f, 8250f }),
        ('B', new[] { 1f, 0f, 0f, 0f, -4.371139E-08f, -1f, 0f, 1f, -4.371139E-08f, -8400f, 8775f, 8250f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 8175.0005f, 8250f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 8025.0005f, 8250f }),
        ('M', new[] { -1f, -5.3531012E-24f, -1.2246469E-16f, -1.2246469E-16f, 4.371139E-08f, 1f, 0f, 1f, -4.371139E-08f, -8400f, 8700f, 7949.9995f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 7875.0005f, 8250f }),
        ('B', new[] { 1f, 0f, 0f, 0f, -4.371139E-08f, -1f, 0f, 1f, -4.371139E-08f, -8550f, 8775f, 8099.9995f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 8325f, 8250f }),
        ('B', new[] { -4.371139E-08f, -4.371139E-08f, -1f, -1f, 1.9106855E-15f, 4.371139E-08f, 0f, 1f, -4.371139E-08f, -8550f, 8475f, 8250f }),
    };
    static readonly Vector3[] CubeFaces =
    {
        new(75, 75, 150), new(75, -75, 0), new(75, -75, 150), new(75, -75, 0), new(75, 75, 150), new(75, 75, 0),
        new(-75, -75, 0), new(75, -75, 150), new(75, -75, 0), new(-75, -75, 150), new(75, 75, 150), new(75, -75, 150),
        new(75, 75, 0), new(-75, -75, 0), new(75, -75, 0), new(-75, 75, 150), new(75, 75, 0), new(75, 75, 150),
        new(-75, -75, 150), new(-75, 75, 0), new(-75, 75, 150), new(-75, 75, 0), new(-75, -75, 150), new(-75, -75, 0),
        new(75, -75, 150), new(-75, -75, 0), new(-75, -75, 150), new(-75, -75, 0), new(75, 75, 0), new(-75, 75, 0),
        new(75, 75, 0), new(-75, 75, 150), new(-75, 75, 0), new(75, 75, 150), new(-75, -75, 150), new(-75, 75, 150),
    };

    // A body standing on the 02020140_bf spawn, falling by every length from 0.5 to 30 in 1/1024 steps (gravity's moves).
    // GodotPhysics3D's cast misses the mesh cube's top face for some lengths (its GJK distance on the triangle edge under the
    // tip reports the motion separate; 2.6133 in the field), so the move ended inside the cube and the next one fell through
    // it, out of the world. The client's sweep does not miss a triangle under the capsule (CharacterController.cpp:297-374).
    bool SpawnCubeStands()
    {
        var chunk = new StaticBody3D { CollisionLayer = 512 };
        var face = new ConcavePolygonShape3D { Data = CubeFaces, BackfaceCollision = false };
        var box = new BoxShape3D { Size = new Vector3(150, 150, 150) };
        foreach (var (kind, f) in SpawnCubes)
            chunk.AddChild(new CollisionShape3D
            {
                Shape = kind == 'M' ? face : box,
                Transform = new Transform3D(new Basis(new Vector3(f[0], f[1], f[2]), new Vector3(f[3], f[4], f[5]), new Vector3(f[6], f[7], f[8])), new Vector3(f[9], f[10], f[11])),
            });
        AddChild(chunk);
        var (b, nx) = Bodies(1, 0)[0];
        var spawn = new Vector3(-8400, 8851, 8100);
        b.GlobalPosition = spawn;
        int moves = 0, sank = 0;
        float firstLen = -1, low = float.MaxValue;
        for (int k = 0; k <= 29 * 1024; k++)
        {
            float len = 0.5f + k / 1024f;
            nx.Move(new Vector3(0, -len, 0));
            moves++;
            float y = b.GlobalPosition.Y;
            low = Mathf.Min(low, y);
            if (y < 8849f)
            {
                sank++;
                if (firstLen < 0) firstLen = len;
                b.GlobalPosition = spawn;
            }
        }
        b.QueueFree();
        chunk.QueueFree();
        bool ok = sank == 0;
        GD.Print($"movement sync check: 02020140_bf spawn on its mesh cube, {moves} falls from 0.5 to 29.5, {sank} sank into the cube (first at length {firstLen:0.####}), lowest feet {low:0.##}: {(ok ? "OK" : "FAIL")}");
        return ok;
    }

    // mypc.cpp:2353-2366: standing on a fall-return cube, the record's m_nA0 is the cell of the cube's own Position
    // (FUN_1408a13d0 of the prop's position, :2364), not of the feet: on top of a cube the feet are a cell higher
    bool FallReturnCell()
    {
        // a block 300 high without the fall-return mark, its Position at the bottom: the Korean rule leaves it out
        bool survival = StandCell("a block without the mark", 300, -1, null, out _) == int.MaxValue
            & StandCell("the block on a survival field", 300, -1, () => true, out float feet) == ShapeTag.CellOf(1000, 0, feet - 150)
            & StandCell("the block on another field", 300, -1, () => false, out _) == int.MaxValue;
        return StandCell("a fall-return cube", 150, 7, null, out _) == ShapeTag.CellOf(1000, 0, 0) && survival;
    }

    /// <summary>StateClimb::FUN_1417bc010: the climb's rays meet groups 0 and 9, on a survival field of the global client group 9 alone.</summary>
    bool ClimbGroups()
    {
        var probe = typeof(Player).GetProperty("Probe", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        bool ok = true;
        foreach (int group in new[] { 0, 9 })
        {
            var bodies = new FieldBodies();
            AddChild(bodies);
            var wall = bodies.Create(1u, 0, group);
            var at = new Vector3(1000, 0, 3000);
            bodies.Add(wall, new BoxShape3D { Size = new Vector3(150, 300, 150) }, new Transform3D(Basis.Identity, at + new Vector3(0, 150, 100)), new ShapeTag(""));
            runner.TestMove(new Transform3D(Basis.Identity, at), Vector3.Back * 50f);   // the new body enters the space with a motion test
            foreach (bool? survival in new bool?[] { null, false, true })
            {
                runner.SurvivalGround = survival is { } s ? () => s : null;
                bool met = ((Ms2Godot.Movement.ClimbProbe)probe.GetValue(runner)).WallNormal(at, Vector3.Back) != null, want = group == 9 || survival != true;
                if (met != want) { ok = false; GD.Print($"movement sync check: climb ray, wall of group {group}, survival field {survival}: met {met}, want {want}: FAIL"); }
            }
            RemoveChild(bodies);
            bodies.QueueFree();
        }
        runner.SurvivalGround = null;
        return ok;
    }

    int StandCell(string what, float height, int fallReturn, System.Func<bool> survival, out float y)
    {
        runner.SurvivalGround = survival;
        var step = typeof(Player).GetMethod("Step", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        var bodies = new FieldBodies();
        AddChild(bodies);
        var cube = bodies.Create(1u, 0, 9);
        int cell = ShapeTag.CellOf(1000, 0, 0);   // the cube's Position: field (1000, 0, 0), its bottom face
        bodies.Add(cube, new BoxShape3D { Size = new Vector3(150, height, 150) }, new Transform3D(Basis.Identity, new Vector3(1000, height / 2, 0)),
            new ShapeTag("", FallReturn: fallReturn, Cell: cell));
        runner.GlobalPosition = new Vector3(1000, height + 10, 0);
        runner.ResetMotion();
        sent.Clear();
        for (int i = 0; i < 90; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
        int got = sent.Count > 0 ? sent[^1].SyncNumber : -1;
        y = runner.GlobalPosition.Y;
        runner.SurvivalGround = null;
        RemoveChild(bodies);
        bodies.QueueFree();
        runner.GlobalPosition = Vector3.Zero;
        runner.ResetMotion();
        for (int i = 0; i < 30; i++) step.Invoke(runner, new object[] { 1.0 / 60 });
        GD.Print($"movement sync check: on {what} (feet y {y:0.#}) the record's cell is {got}, the cube's {cell}");
        return got;
    }

    void Run()
    {
        bool fallCell = FallReturnCell() & ClimbGroups();
        runner.CameraYaw = Mathf.Pi / 2;
        int right = Walk(new Vector2(1, 0)), forward = Walk(new Vector2(0, 1));
        bool dir = right == 8 && forward == 13;
        GD.Print($"movement sync check: camera a quarter turned, right key flags {right}, forward key flags {forward}: {(dir ? "OK" : "FAIL")}");
        bool ride = RideSync();
        bool syncRiding = SyncNumberRiding();
        bool cadence = WalkCadence();
        bool camMode = CameraModeAtMake();
        bool runX = RunX();
        bool ridePush = RidePush();
        bool platformPush = PlatformPushSync();
        var floor = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20000, 100, 20000) } });
        AddChild(floor);
        bool spawn = SpawnCubeStands();
        bool land = Landings(floor);
        bool alloc = MoveAllocations();
        bool restAlloc = RestingAllocations();
        bool meshLand = MeshLandings();
        bool oneSided = OneSidedMeshes();
        bool walls = OneSidedWalls(floor);
        bool graze = StartOverlapAndGrazing();
        bool ok = fallCell && dir && ride && syncRiding && cadence && camMode && runX && ridePush && platformPush && spawn && land && alloc && restAlloc && meshLand && oneSided && walls && graze;
        GetTree().Quit(ok ? 0 : 1);
    }

    // Synthetic checks for NxController start-overlap edge deflection (mesh & box, EndInside / TriangleContactNormal /
    // BoxContactNormal) and CastMargin grazing safety (50 cm corridor, tiled box wall seams, two-sided mesh back-face,
    // and falling along stacked box seams without fake mid-air Hit.Down).
    bool StartOverlapAndGrazing()
    {
        bool ok = true;
        var root = new Node3D();
        AddChild(root);

        // 1. Start-overlap edge deflection: mesh and box, capsule 5 cm inside lower segment (-X face at x=20),
        // top hemisphere 4 cm under upper segment (y=150..300). Analytic single-step upward move (0, 7.5, 0):
        // hits edge (20, 150) at d=4, stops at d-skin=3, normal (-0.8, -0.6), CollisionResponse unnormalized tangent
        // (-0.48, 0.64) * 4.5 -> (-2.1600, +2.8800) -> total (-2.1600, +5.8800).
        foreach (bool useMesh in new[] { true, false })
        {
            var at = new Vector3(0f, 500f, useMesh ? 14000f : 15000f);
            var sb = new StaticBody3D { Position = at };
            for (int seg = 0; seg < 2; seg++)
            {
                float cy = seg * 150f + 75f;
                if (useMesh)
                {
                    var q = new List<(Vector3, Vector3, float)>();
                    foreach (var n in new[] { Vector3.Up, Vector3.Down, Vector3.Left, Vector3.Right, Vector3.Forward, Vector3.Back })
                        q.Add((new Vector3(95f, cy, 0f) + n * 75f, n, 75f));
                    sb.AddChild(new CollisionShape3D { Shape = OneSided(q.ToArray()) });
                }
                else
                {
                    sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(150, 150, 150) }, Position = new Vector3(95f, cy, 0f) });
                }
            }
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(0f, 51f, 0f);
            nx.Move(new Vector3(0f, 7.5f, 0f));
            var d = b.GlobalPosition - (at + new Vector3(0f, 51f, 0f));
            bool okCase = Mathf.Abs(d.X + 2.16f) < 0.005f && Mathf.Abs(d.Y - 5.88f) < 0.005f;
            ok &= okCase;
            GD.Print($"movement sync check: start-overlap {(useMesh ? "mesh" : "box")} edge deflection d=({d.X:0.####}, {d.Y:0.####}): {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 2. Tight 50.0000 cm corridor: left stacked boxes (inner face x=-25), right one-sided wall facing -X (x=+25).
        // Upward grazing moves followed by +X presses must keep the capsule inside the corridor (never clip through x=+25).
        {
            var at = new Vector3(0f, 500f, 16000f);
            var sb = new StaticBody3D { Position = at };
            for (int seg = 0; seg < 3; seg++)
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(150, 150, 300) }, Position = new Vector3(-100f, seg * 150f + 75f, 0f) });
            sb.AddChild(new CollisionShape3D { Shape = OneSided((new Vector3(25f, 225f, 0f), Vector3.Left, 300f)) });
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(0f, 69.5f, 0f);
            for (int f = 0; f < 30; f++) nx.Move(new Vector3(0f, 7.5f, 0f));
            float xUp = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(4f, 0f, 0f));
            float xPress = b.GlobalPosition.X - at.X;
            bool okCase = Mathf.Abs(xUp) < 0.002f && Mathf.Abs(xPress) < 0.01f;
            ok &= okCase;
            GD.Print($"movement sync check: 50 cm corridor graze xUp={xUp:0.#####} xAfterPress={xPress:0.#####}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 3. Tiled box wall seams walking straight parallel into a 90 deg corner (x = -25.00000 and -25.00005):
        // zero spurious lateral step at the box seams and reaches the corner cleanly.
        foreach (float xStart in new[] { -25.00000f, -25.00005f })
        {
            var at = new Vector3(0f, 500f, xStart == -25f ? 17000f : 19000f);
            var sb = new StaticBody3D { Position = at };
            sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 100, 1200) }, Position = new Vector3(0f, -50f, 300f) });
            for (int i = 0; i < 5; i++)
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(150, 300, 150) }, Position = new Vector3(75f, 150f, i * 150f + 75f) });
            sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(300, 300, 150) }, Position = new Vector3(-75f, 150f, 600f) });
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(xStart, 1f, 0f);
            float prevX = b.GlobalPosition.X, maxLat = 0f;
            for (int f = 0; f < 140; f++)
            {
                nx.Move(new Vector3(0f, -2f, 4f));
                float dx = Mathf.Abs(b.GlobalPosition.X - prevX);
                if (f > 5 && dx > maxLat) maxLat = dx;
                prevX = b.GlobalPosition.X;
            }
            float endZ = b.GlobalPosition.Z - at.Z;
            bool okCase = maxLat < 1e-4f && endZ > 498f;
            ok &= okCase;
            GD.Print($"movement sync check: tiled box wall seam (x0={xStart:0.#####}) maxLatStep={maxLat:0.#####} endZ={endZ:0.##}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 4. Grazing the back side of a two-sided mesh (BackfaceCollision=true): vertical wall at x=+25 with winding +X
        // and horizontal seam face at y=150 (as on stacked box-shaped meshes); capsule rises along the -X back side
        // at x=0. Grazing must not flip the outward normal (-X) to the inward FaceNormal (+X).
        {
            var at = new Vector3(0f, 500f, 21000f);
            var sb = new StaticBody3D { Position = at };
            var wall = OneSided(
                (new Vector3(25f, 225f, 0f), Vector3.Right, 75f),
                (new Vector3(25f, 375f, 0f), Vector3.Right, 75f),
                (new Vector3(100f, 150f, 0f), Vector3.Up, 75f));
            wall.BackfaceCollision = true;
            sb.AddChild(new CollisionShape3D { Shape = wall });
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(0f, 73.7f, 0f);
            float y0 = b.GlobalPosition.Y;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(0f, 7.5f, 0f));
            float xUp = b.GlobalPosition.X - at.X, yUp = b.GlobalPosition.Y - y0;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(4f, 0f, 0f));
            float xPress = b.GlobalPosition.X - at.X;
            bool okCase = Mathf.Abs(xUp) <= 0.002f && yUp >= 149f && Mathf.Abs(xPress) <= 0.01f;
            ok &= okCase;
            GD.Print($"movement sync check: two-sided back-face graze xUp={xUp:0.#####} yUp={yUp:0.##} xAfterPress={xPress:0.#####}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 5. Falling straight down along stacked 150 cm box seams at x = -25.00000: must not trigger fake mid-air Hit.Down
        // at horizontal seams and must reach the floor at y = 40 cleanly.
        {
            var at = new Vector3(0f, 500f, 22000f);
            var sb = new StaticBody3D { Position = at };
            sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(600, 80, 600) }, Position = new Vector3(0f, 0f, 0f) });
            for (int seg = 0; seg < 3; seg++)
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(150, 150, 300) }, Position = new Vector3(75f, seg * 150f + 75f, 0f) });
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(-25f, 340f, 0f);
            int midAirDown = 0;
            for (int f = 0; f < 50; f++)
            {
                float yBefore = b.GlobalPosition.Y - at.Y;
                var hit = nx.Move(new Vector3(0f, -7.5f, 0f));
                if (yBefore > 50f && (hit & Movement.NxController.Hit.Down) != 0) midAirDown++;
            }
            float endY = b.GlobalPosition.Y - at.Y;
            bool okCase = midAirDown == 0 && Mathf.Abs(endY - 40f) < 2f;
            ok &= okCase;
            GD.Print($"movement sync check: stacked box fall seam midAirDown={midAirDown} endY={endY:0.##}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 6. Tight 50.0000 cm box+box corridor (stacked 50x150x600 boxes on both X=-25 and X=+25): up, down, forward,
        // press right, press left must keep |x| < 0.01 throughout (never walk through either solid box wall).
        {
            var at = new Vector3(0f, 500f, 23500f);
            var sb = new StaticBody3D { Position = at };
            for (int seg = 0; seg < 3; seg++)
            {
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(50, 150, 600) }, Position = new Vector3(-50f, seg * 150f + 75f, 0f) });
                sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(50, 150, 600) }, Position = new Vector3(50f, seg * 150f + 75f, 0f) });
            }
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(0f, 70f, 0f);
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(0f, 7.5f, 0f));
            float xUp = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(0f, -7.5f, 0f));
            float xDown = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(0f, 0f, 4f));
            float xFwd = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(4f, 0f, 0f));
            float xR = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(-4f, 0f, 0f));
            float xL = b.GlobalPosition.X - at.X;
            bool okCase = Mathf.Abs(xUp) < 0.01f && Mathf.Abs(xDown) < 0.01f && Mathf.Abs(xFwd) < 0.01f &&
                          Mathf.Abs(xR) < 0.01f && Mathf.Abs(xL) < 0.01f;
            ok &= okCase;
            GD.Print($"movement sync check: 50 cm box+box corridor xUp={xUp:0.#####} xDown={xDown:0.#####} xFwd={xFwd:0.#####} xR={xR:0.#####} xL={xL:0.#####}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        // 7. Proud-seam one-sided mesh walls (Wall 1 at X=+25 Z=0..150, Wall 2 proud inward at X=25-step Z=150..300):
        // walking across the seam and pressing +X into Wall 2 must never let the grazing retry drive unshifted current
        // into Wall 2 and walk through it.
        float[] proudSteps = { 0.001f, 0.002f, 0.005f };
        for (int si = 0; si < proudSteps.Length; si++)
        {
            float step = proudSteps[si];
            var at = new Vector3(0f, 500f, 25000f + si * 1000f);
            var sb = new StaticBody3D { Position = at };
            sb.AddChild(new CollisionShape3D { Shape = OneSided(
                (new Vector3(25f, 120f, 75f), Vector3.Left, 75f),
                (new Vector3(25f - step, 120f, 225f), Vector3.Left, 75f)) });
            root.AddChild(sb);
            var (b, nx) = Bodies(1, 0)[0];
            b.GlobalPosition = at + new Vector3(0f, 50f, 50f);
            for (int f = 0; f < 40; f++) nx.Move(new Vector3(0f, 0f, 4f));
            float xWalk = b.GlobalPosition.X - at.X;
            for (int f = 0; f < 20; f++) nx.Move(new Vector3(4f, 0f, 0f));
            float xPress = b.GlobalPosition.X - at.X;
            bool okCase = xPress < 0.1f;
            ok &= okCase;
            GD.Print($"movement sync check: proud-seam one-sided wall (step={step:0.###}) xWalk={xWalk:0.#####} xPress={xPress:0.#####}: {(okCase ? "OK" : "FAIL")}");
            b.QueueFree();
        }

        root.QueueFree();
        return ok;
    }
}
