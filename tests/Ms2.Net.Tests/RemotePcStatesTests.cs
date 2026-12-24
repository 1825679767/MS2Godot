using System.Numerics;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The remote PC's sync replay (Replay.SyncRecord, Replay.RemotePcStates, Replay.GroundEffectGate) against the client's
/// CStateManager (statemanager.cpp) and states, on a fake body: flat ground at z 0 (water for x above <see cref="Body.WaterFromX"/>),
/// GameObjectController's jump (StartJump: v0 = sqrt(2 * 2h * -g)) and fall (dz = g t dt + g dt^2 / 2) integration.
/// </summary>
public class RemotePcStatesTests {
    internal sealed class Body : IRemotePc {
        public Vector3 Position { get; set; }
        public float RotationZ { get; set; }
        /// <summary>Each GameObject::vfunc_21 with all three angles (degrees).</summary>
        public readonly List<Vector3> Angles = new();
        public void SetRotation(Vector3 angles) { Angles.Add(angles); RotationZ = angles.Z; }
        public float WaterFromX = float.MaxValue;
        public bool OnGround { get; private set; }
        bool hitWater;                                   // the hit report's entity is water
        public bool OnWater => hitWater;
        public string Material = "";                     // m_str958
        float fallTime; bool fallRunning;
        public bool InAirFor(int ms) => fallRunning && FallDelay.PassedMs(fallTime, ms);
        public bool Jumping { get; private set; }
        float v0, jumpT, jumpH;
        public bool Rising => Jumping && jumpT < JumpApexTime;
        public float JumpApexTime => v0 / -Gravity;
        public int FallTimeMs => (int) (fallTime * 1000f);
        Vector3 kVel;
        public void StopJump() { Jumping = false; fallTime = 0; fallRunning = false; }
        /// <summary>The hit report clears so far (FUN_140cfaf30), and the count when the last marker ray ran.</summary>
        public int Clears, ClearsAtMarkerRay = -1;
        public void ClearHits() { OnGround = false; hitWater = false; Clears++; }
        public void StartJump(float height, Vector3 dir, float speed) { v0 = MathF.Sqrt(2f * 2f * height * -Gravity); jumpT = 0; jumpH = 0; Jumping = true; kVel = dir * speed; }
        public void RewindAir(float s) {
            fallTime = MathF.Max(0, fallTime - s);
            jumpT = MathF.Max(0, jumpT - s);
            jumpH = v0 * jumpT + 0.5f * Gravity * jumpT * jumpT;
        }
        public void SetVelocity(Vector3 v) => kVel = v;
        public readonly List<(Vector3 move, uint exclude)> Moves = new();   // each vfunc_68 with its nFlags
        public readonly List<(bool keepDrift, bool noVelocity)> MoveFlags = new();
        public void Move(Vector3 move, float dt, bool keepDrift, bool noVelocity, uint exclude) {
            Moves.Add((move, exclude));
            MoveFlags.Add((keepDrift, noVelocity));
            var d = move;
            if (noVelocity) { }
            else if (Jumping) {
                jumpT += dt;
                float h = v0 * jumpT + 0.5f * Gravity * jumpT * jumpT;
                d.Z += h - jumpH; jumpH = h;
                if (keepDrift) { d.X += kVel.X * dt; d.Y += kVel.Y * dt; }
            } else if (fallRunning || Position.Z > 0) {
                d.Z += Gravity * fallTime * dt + 0.5f * Gravity * dt * dt;
                if (keepDrift && move == Vector3.Zero && InAirFor(0)) { d.X += kVel.X * dt; d.Y += kVel.Y * dt; }
            }
            var p = Position + d;
            if (p.Z <= 0 && d.Z <= 0) {
                p.Z = 0; OnGround = true; hitWater = p.X >= WaterFromX;
                if (!(Jumping && jumpT <= dt)) { Jumping = false; fallTime = 0; fallRunning = false; }
            } else {
                OnGround = false;
                if (!fallRunning) { fallRunning = true; fallTime = 0; }
                fallTime += dt;
            }
            Position = p;
        }
        public int LandRefreshes, Refreshes;
        public void LandRefresh() { LandRefreshes++; hitWater = Position.X >= WaterFromX; RefreshGround(); }
        public void RefreshGround() { Refreshes++; Material = hitWater ? "water" : "default"; }
        public readonly List<(string action, string ground)> Effects = new();
        public void PlayEffects(string action) => Effects.Add((action, Material));
        public int Current = -1; public readonly List<int> Played = new();
        public readonly List<(int action, float rate, bool restart)> PlayLog = new();
        public readonly List<int> SetFirstPlayed = new();
        /// <summary>Each play with the state the machine was in (<see cref="StateNow"/>) and whether it asked the set name first.</summary>
        public readonly List<(int action, int state, bool setFirst)> PlayedIn = new();
        public Func<int> StateNow;
        public bool IsAction(int action) => Current == action;
        public bool HasAction(int action) => true;
        public bool PlayingSetSequence { get; set; }
        public bool PlayAction(int action, float rate, bool restart, bool setNameFirst = false) { PlayLog.Add((action, rate, restart)); PlayedIn.Add((action, StateNow?.Invoke() ?? -1, setNameFirst)); if (setNameFirst) SetFirstPlayed.Add(action); if (Current != action || restart) Played.Add(action); Current = action; return true; }
        public float Gait(float speed, float run, float walk, out bool isRun) { isRun = speed > walk; return (speed == run ? 1f : speed / run) * ScaleAnimRate; }
        public float WalkSpeed => 120f;
        public float RunSpeed => 350f;
        public float RowRunSpeed => 350f;
        public float RunXSpeed => 520f;
        public float SwimSpeed => 350f;
        public bool WaterRunner { get; set; }
        public float MoveSpeedRate { get; set; } = 1f;
        public float ScaleAnimRate { get; set; } = 1f;
        float animSpeed = 1f;
        public float? AnimSpeedReadOverride;
        public int AnimSpeedReads;
        public float AnimSpeed { get { AnimSpeedReads++; return AnimSpeedReadOverride ?? animSpeed; } set => animSpeed = value; }
        public float Gravity => -3460.2074f;
        public float JumpHeight => 100f;
        public float AirSpeedScale => 1f;
        public float TurnSpeed => 1800f;
        public bool BattleStance { get; set; }
        public bool CarriesGuide2 { get; set; }
        public HoldTarget Hold;
        public (int id, string node) HoldAsked;
        public HoldTarget FindHoldTarget(int id, string node) { HoldAsked = (id, node); return Hold; }
        public HoldTarget Grab;
        public (int id, string node) GrabAsked;
        public HoldTarget FindGrabTarget(int id, string node) { GrabAsked = (id, node); return Grab; }
        public readonly List<string> Sequences = new();
        public bool PlaySequence(string name, float rate) { if (Sequences.Count == 0 || Sequences[^1] != name) Sequences.Add(name); Current = -1; EntryAction = -1; return true; }
        /// <summary>The action table entries played by name (action, index, rate); the last one's action stays
        /// <see cref="EntryAction"/> until another sequence plays.</summary>
        public readonly List<(int action, int index, float rate)> Entries = new();
        public int EntryAction = -1;
        /// <summary>The (action, index) entries the body lacks: PlayActionEntry plays nothing for them (false).</summary>
        public readonly HashSet<(int, int)> MissingEntries = new();
        public bool PlayActionEntry(int action, int index, float rate) {
            if (MissingEntries.Contains((action, index))) return false;
            PlaySequence($"entry_{action:x}_{index}", rate); Entries.Add((action, index, rate)); EntryAction = action; return true;
        }
        public readonly Dictionary<string, float> CastKeys = new();
        public float CastKeyTime(string key) => CastKeys.TryGetValue(key, out float t) ? t : -1f;
        public float CastLength { get; set; } = -1f;
        public readonly List<float> Seeks = new();
        public void SeekCast(float time) => Seeks.Add(time);
        public bool Ledge;
        public readonly List<(Vector3 dir, float dist, float height, float up)> LedgeAsked = new();
        public bool LedgeAhead(Vector3 dir, float dist, float height, float up) { LedgeAsked.Add((dir, dist, height, up)); return Ledge; }
        public bool Pushed { get; set; }
        public readonly Dictionary<string, Vector3> Markers = new();      // FindMarkerByName
        public bool FindMarker(string name, out Vector3 position) => Markers.TryGetValue(name, out position);
        public (string Name, Vector3 Position)? Anchored;                    // FUN_141678290
        public void AnchorMarker(string name, Vector3 position) => Anchored = (name, position);
        public bool CameraLetsTurn { get; set; } = true;
        public bool InCubeMode { get; set; }
        public string SwimKf { get; set; }
        public int Gender { get; set; }
        public bool PlayNamed(string name, float rate) { PlaySequence(name, rate); NamedRates.Add(rate); return true; }
        public readonly List<float> NamedRates = new();
        public bool IsNamed(string name) => Current == -1 && Sequences.Count > 0 && Sequences[^1] == name;
        /// <summary>The crawl names are CRAWL_CRAWLING's (0x21) in the action table.</summary>
        public bool SequenceOfAction(int action) => Current == action || Current == -1 && EntryAction == action
            || action == 0x21 && Current == -1 && Sequences.Count > 0 && Sequences[^1].StartsWith("Prostrate_Crawl", StringComparison.Ordinal);
        public readonly Dictionary<string, float> PlayingKeys = new();
        public float PlayingKeyTime(string key) => PlayingKeys.TryGetValue(key, out float t) ? t : -1f;
        /// <summary>FUN_14166e0a0: the playing sequence stops, so the next PlayAnimationById of it plays it again.</summary>
        public int Stops;
        public void StopAnimation() { Stops++; Current = -1; }
        public int Rests;
        public void RestFace() => Rests++;
        /// <summary>The ladder top's down ray: <see cref="Top"/> wherever it starts (<see cref="CastFrom"/>).</summary>
        public Vector3? Top; public Vector3 CastFrom;
        public Vector3? CastDown(Vector3 from, uint groups) { CastFrom = from; return Top; }
        /// <summary>StateClimb's wall tests as set: the wall ahead the take finds, a wall in front of the hands, a cube to
        /// either side, a climbable wall ahead with a clear top, the facing of a wall at +54.</summary>
        public (Vector3 Feet, float RotZ)? WallAhead;
        public bool WallFront, SideLeft, SideRight, Climbable, TopClear;
        public float? Facing;
        public (Vector3 Feet, float RotZ)? ClimbWallAhead(Vector3 feet, float rotZ) => WallAhead;
        public bool ClimbWallInFront(Vector3 feet, float rotZ) => WallFront;
        public bool ClimbSideCube(Vector3 feet, float rotZ, bool left) => left ? SideLeft : SideRight;
        public bool ClimbableWallAhead(Vector3 feet, float rotZ) => Climbable;
        public bool ClimbTopClear(Vector3 feet, float rotZ) => TopClear;
        public float? ClimbWallFacing(Vector3 feet, float rotZ) => Facing;
        /// <summary>StateClimb::FUN_1417bd6c0's rays as set: the marker hit down from the feet and up from the hands (its
        /// velocity z and the hit distance), with each ray's origin.</summary>
        public (float Vz, float Dist)? MarkerDown, MarkerUp;
        public readonly List<(Vector3 from, bool up)> MarkerRays = new();
        public bool ClimbMarkerRay(Vector3 from, bool up, out float velocityZ, out float dist) {
            MarkerRays.Add((from, up));
            ClearsAtMarkerRay = Clears;
            var hit = up ? MarkerUp : MarkerDown;
            (velocityZ, dist) = hit ?? (0f, 0f);
            return hit != null;
        }
    }

    /// <summary>One rope (index 0) at <see cref="At"/>: the take finds it (kind 3), the next segment up (kind 1) and down (kind 2)
    /// as <see cref="Up"/> / <see cref="Down"/> say; no ladder.</summary>
    sealed class Ropes : IRemoteClimbs {
        public Vector3 At; public bool Usable = true, Up = true, Down = true, None, Ladder;
        public float YawDeg, ExtrudeBy;
        public readonly List<(int kind, bool rope, float height)> Asked = new();
        public int Find(Vector3 feet, int kind, bool rope, float height) {
            Asked.Add((kind, rope, height));
            if (None || rope == Ladder) return -1;
            return kind == 3 || kind == 1 && Up || kind == 2 && Down ? 0 : -1;
        }
        public Vector3 Position(int climb) => At;
        bool IRemoteClimbs.Usable(int climb) => Usable;
        public float Yaw(int climb) => YawDeg;
        public float Extrude(int climb) => ExtrudeBy;
    }

    // the default field camera's Euler rotation (CameraMathTests: hangle 45, vangle 30), its flat view direction (1, 1)/sqrt 2
    static readonly Vector3 Cam = new(90, 45, -40);

    internal static SyncRecord Rec(int state, int sub, Vector3 pos, Vector2 move, float timeS, float yaw = 0, Vector3? cam = null, int skill = 0, int hold = 0, string holdNode = null, byte[] tail = null, string anim = null, int level = 0) {
        var s = new StateSync {
            State = (byte) state, SubState = (byte) sub, Position = new Vector3S((short) pos.X, (short) pos.Y, (short) pos.Z),
            Rotation = (short) (yaw * 10), Rotation2 = (short) (yaw * 10), Unknown1 = 2, Unknown3 = (short) (timeS * 1000), SyncNumber = 0x7fffffff,
        };
        if (skill != 0) { s.Flags |= StateSync.Flag.Flag1; s.Flag1Value = skill; }   // m_n64, optional bit 0
        if (level != 0) { s.Flags |= StateSync.Flag.Flag3; s.Flag3Value = (short) level; }   // m_n6c, optional bit 2
        if (hold != 0) { s.Flags |= StateSync.Flag.Flag6; s.Flag6Value = hold; s.Flag6Text = holdNode; }   // m_n90 / m_str98, optional bit 5
        if (tail != null) s.SpecialTail = tail;                                                            // a special state's fields
        if (anim != null) { s.Flags |= StateSync.Flag.Animation; s.AnimationName = anim; }                 // m_str70, optional bit 3
        var c = cam ?? Cam;
        s.Speed = new Vector3S((short) c.X, (short) c.Y, (short) c.Z);
        int ax = move.X == -1 ? 0 : move.X == 0 ? 1 : move.X == 1 ? 2 : -1, ay = move.Y == -1 ? 0 : move.Y == 0 ? 1 : move.Y == 1 ? 2 : -1;
        if (ax >= 0 && ay >= 0) s.Animation = (byte) (ax + 4 * (ay + 1)); else { s.Animation = 0x80; s.Float1 = move.X; s.Float2 = move.Y; }
        // through the wire: the client's reader, not the object we built
        var w = new ByteWriter(); s.Write(w);
        return SyncRecord.From(StateSync.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
    }

    static void Run(RemotePcStates sm, float seconds, float dt = 1 / 60f) { for (float t = 0; t < seconds - 1e-4f; t += dt) sm.Update(dt); }

    [Test] public void RecordReadsTheClientsUnits() {
        // StateSyncObject::vfunc_2 + FUN_1408365d0: rotations /10, time /1000, the direction flags unpacked (x 0/1/2, y 4/8/12)
        var r = Rec(2, 0x18, new Vector3(100, -200, 300), new Vector2(1, 1), 0.05f, yaw: 123.4f);
        Assert.That(r.State, Is.EqualTo(2)); Assert.That(r.Sub, Is.EqualTo(0x18));
        Assert.That(r.Position, Is.EqualTo(new Vector3(100, -200, 300)));
        Assert.That(r.RotationZ, Is.EqualTo(123.4f).Within(1e-4)); Assert.That(r.TargetYaw, Is.EqualTo(123.4f).Within(1e-4));
        Assert.That(r.Time, Is.EqualTo(0.05f).Within(1e-6));
        Assert.That(r.Move, Is.EqualTo(new Vector2(1, 1)));
        Assert.That(r.CameraEuler, Is.EqualTo(Cam)); Assert.That(r.CameraMode, Is.EqualTo(2));
        Assert.That(SyncRecord.UnpackMove(0x80, 0.6f, -0.8f), Is.EqualTo(new Vector2(0.6f, -0.8f)));
        Assert.That(SyncRecord.UnpackMove(0 + 4, 0, 0), Is.EqualTo(new Vector2(-1, -1)));
        Assert.That(SyncRecord.UnpackMove(1 + 8, 0, 0), Is.EqualTo(Vector2.Zero));
        Assert.That(SyncRecord.UnpackMove(3 + 0, 0, 0), Is.EqualTo(Vector2.Zero));   // 3 and 0 name no value: both stay 0
    }

    [Test] public void MoveFlagsCoverTheNineKeyDirections() {
        // FUN_140836250 / FUN_1408365d0 (statesyncobject.cpp:202-220, 243-257) over GetMoveDirection's keys
        // (unit_141682f80.cpp:313-335: left x +1, right x -1, up y +1, down y -1, camera relative)
        var table = new (string Keys, Vector2 Move, byte Flags)[]
        {
            ("none", new(0, 0), 9), ("right", new(-1, 0), 8), ("down-right", new(-1, -1), 4), ("down", new(0, -1), 5),
            ("down-left", new(1, -1), 6), ("left", new(1, 0), 10), ("up-left", new(1, 1), 14), ("up", new(0, 1), 13),
            ("up-right", new(-1, 1), 12),
        };
        foreach (var (keys, move, flags) in table)
        {
            Assert.That(SyncRecord.PackMove(move.X, move.Y, out float f1, out float f2), Is.EqualTo(flags), keys);
            Assert.That((f1, f2), Is.EqualTo((0f, 0f)), keys);
            Assert.That(SyncRecord.UnpackMove(flags, 0, 0), Is.EqualTo(move), keys);
            Assert.That(flags & 3, Is.EqualTo(move.X < 0 ? 0 : move.X == 0 ? 1 : 2), keys);           // bits 0-1: right 0, none 1, left 2
            Assert.That(flags >> 2, Is.EqualTo(move.Y < 0 ? 1 : move.Y == 0 ? 2 : 3), keys);          // bits 2-3: down 1, none 2, up 3
        }
        // a direction off the nine (a stick or click move) goes as 0x80 with its floats
        Assert.That(SyncRecord.PackMove(0.6f, -0.8f, out float g1, out float g2), Is.EqualTo(0x80));
        Assert.That(SyncRecord.UnpackMove(0x80, g1, g2), Is.EqualTo(new Vector2(0.6f, -0.8f)));
    }

    [Test] public void QueueKeepsTheLast100Ms() {
        // FUN_1417db2e0: from the newest record with a time, the record taking the sum past 100 ms goes with the older ones
        var sm = new RemotePcStates(new Body());
        for (int i = 0; i < 6; i++) sm.Push(Rec(1, 0, Vector3.Zero, Vector2.Zero, 0.03f));
        Assert.That(sm.Queued, Is.EqualTo(3));          // 0.03 + 0.03 + 0.03 = 0.09 kept; the fourth makes 0.12
        sm.Push(Rec(1, 0, Vector3.Zero, Vector2.Zero, 0f));
        Assert.That(sm.Queued, Is.EqualTo(4));          // a zero-time record is skipped for the sum's start
        var z = new RemotePcStates(new Body());
        for (int i = 0; i < 10; i++) z.Push(Rec(1, 0, Vector3.Zero, Vector2.Zero, 0f));
        Assert.That(z.Queued, Is.EqualTo(10));          // no record with a time: nothing is erased
    }

    [Test] public void AFishingRecordPlaysTheFishingSequenceAndAnIdleOneEndsIt() {
        // StateFishing (0x2d): vfunc_9 (@0x140ddb010, statefishingdata.cpp:385-415) plays Fishing_Idle_A in sub 0x76; the
        // next idle record (state 1) leaves it (vfunc_22 @0x140ddb4e0, :418-425)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        sm.Push(Rec(0x2d, 0x76, Vector3.Zero, Vector2.Zero, 0.05f, anim: "32000001"));
        Run(sm, 0.05f);
        Assert.That(sm.Cur, Is.EqualTo(0x2d));
        Assert.That(b.Sequences, Is.Not.Empty);
        Assert.That(b.Sequences[^1], Is.EqualTo("Fishing_Idle_A"));
        sm.Push(Rec(1, 1, Vector3.Zero, Vector2.Zero, 0.05f));
        Run(sm, 0.05f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void TheFishingRodComesFromTheRecordOrTheFishingDataPacket() {
        // StateFishingData::vfunc_2 (statefishingdata.cpp:174-178): m_nRod from m_str70; vfunc_4 / vfunc_5 equip and unequip it.
        // OnStateFishingData (scenestategame.cpp:8510-8520) gives a remote pc the same state data with rod 32000001.
        var b = new Body();
        var sm = new RemotePcStates(b);
        var rods = new List<int>();
        int left = 0;
        sm.FishingEntered = rod => rods.Add(rod);
        sm.FishingLeft = () => left++;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        sm.Push(Rec(0x2d, 0x76, Vector3.Zero, Vector2.Zero, 0.05f, anim: "32000001"));
        Run(sm, 0.05f);
        Assert.That((sm.FishingRodId, rods.Count), Is.EqualTo((32000001, 1)));
        sm.Push(Rec(1, 1, Vector3.Zero, Vector2.Zero, 0.05f));
        Run(sm, 0.05f);
        Assert.That((sm.FishingRodId, left), Is.EqualTo((0, 1)));
        sm.EnterFishingFromPacket(RemotePcStates.StateFishing, RemotePcStates.SubFishingStart, 32000001);
        Assert.That((sm.Cur, sm.FishingRodId, rods.Count), Is.EqualTo((RemotePcStates.StateFishing, 32000001, 2)));
        sm.EnterFishingFromPacket(RemotePcStates.StateIdle, 0, 32000001);
        Assert.That((sm.Cur, sm.FishingRodId, left), Is.EqualTo((RemotePcStates.StateIdle, 0, 2)));
    }

    [Test] public void QueuePlaysEachRecordOnceOverItsTime() {
        // FUN_1417dc230: the front record counts down by the frame and plays once; a shorter one gives way to the next
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateLand));   // spawned falling (pcbase.cpp:792) and landed
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        sm.Push(Rec(2, 0x18, Vector3.Zero, new Vector2(0, 1), 0.05f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateWalk));
        Assert.That(sm.Queued, Is.EqualTo(1));          // held (the only record, counted down to 0)
        sm.Push(Rec(1, 1, Vector3.Zero, Vector2.Zero, 0.05f));
        Run(sm, 0.05f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void WalkRecordsMoveAlongTheSendersCamera() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        var start = b.Position;
        sm.Push(Rec(2, 0x18, start, new Vector2(0, 1), 0f));
        Run(sm, 1f);
        // StateWalk::vfunc_3: CalcMoveDirection(forward) along the camera's flat view (1, 1)/sqrt 2 at the run speed
        var d = b.Position - start;
        Assert.That(d.Length(), Is.EqualTo(350f).Within(350f / 60f + 0.5f));
        Assert.That(d.X, Is.EqualTo(d.Y).Within(1f));
        Assert.That(d.X, Is.GreaterThan(0));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActRun));
        // moveLeft is x = +1 (Unk_PCMove::GetMoveDirection): left of the (1, 1) view is (-1, 1)
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(1, 0), 0f));
        var p0 = b.Position; Run(sm, 0.5f);
        var l = b.Position - p0;
        Assert.That(l.X, Is.LessThan(0)); Assert.That(l.Y, Is.GreaterThan(0)); Assert.That(-l.X, Is.EqualTo(l.Y).Within(1f));
        // the walk sub (0x19) walks at 120 with the walk sequence
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        p0 = b.Position; Run(sm, 1f);
        Assert.That((b.Position - p0).Length(), Is.EqualTo(120f).Within(3f));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActWalk));
    }

    [Test] public void CameraModeFourteenUsesTheBodyFacing() {
        // PCBase::vfunc_67 with m_unk_c00 0xe: -UNIT_Y * MakeZRotation(z), forward (sin z, -cos z)
        var b = new Body { RotationZ = 90 };
        var sm = new RemotePcStates(b);
        var s = Rec(1, 1, Vector3.Zero, new Vector2(0, 1), 0f, yaw: 90);
        s.CameraMode = 0xe;
        sm.Push(s); sm.Update(1 / 60f);
        var dir = sm.MoveDirection();
        Assert.That(dir.X, Is.EqualTo(1f).Within(1e-4)); Assert.That(dir.Y, Is.EqualTo(0f).Within(1e-4));
    }

    [Test] public void ALocalCameraTurnSetsTheFacingAndTheYawToTurnTo() {
        // vfunc_21 then SetTargetYaw with the same z (localtargetcameramode.cpp:267-269): no turn left to run
        var b = new Body { RotationZ = 10 };
        var sm = new RemotePcStates(b);
        sm.SetRotationAndTargetYaw(250);
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((250f, 250f)));
        sm.Update(1 / 60f);
        Assert.That(b.RotationZ, Is.EqualTo(250f));
    }

    [Test] public void TheHomeCameraModeWithAYUpAxisFixesTheMoveAxes() {
        // PCBase::vfunc_67 (pcbase.cpp:1335-1339): camera mode 0x11 and the viewer's CameraMgr up axis UNIT_Y
        // (FUN_140af0210, camera.cpp:1449-1455) give the axes (0, 1, 0) and (-1, 0, 0), whatever the record's camera view
        var b = new Body { RotationZ = 0 };
        var sm = new RemotePcStates(b);
        var s = Rec(1, 1, Vector3.Zero, new Vector2(1, 1), 0f);
        s.CameraMode = 0x11;
        s.CameraEuler = new Vector3(0, 0, 30);
        sm.Push(s); sm.Update(1 / 60f);
        var free = sm.MoveDirection();
        bool upY = false;
        sm.CameraUpIsY = () => upY;
        Assert.That(sm.MoveDirection(), Is.EqualTo(free));
        upY = true;
        var dir = sm.MoveDirection();
        Assert.That((dir.X, dir.Y, dir.Z), Is.EqualTo((-0.70710677f, 0.70710677f, 0f)).Within(1e-4));
        sm.SetCameraMode(2);
        Assert.That(sm.MoveDirection(), Is.EqualTo(free));
    }

    [Test] public void TheCameraTargetsModeReplacesTheSyncedOneUntilTheNextRecord() {
        // CameraMgr::SetTarget's FUN_1416781a0(2) on a pc whose sender ran camera mode 0xe (camera.cpp:895-897): vfunc_67
        // leaves the body facing for the record's camera view; the next record's FUN_1416781a0(m_n54) puts 0xe back
        var b = new Body { RotationZ = 90 };
        var sm = new RemotePcStates(b);
        var s = Rec(1, 1, Vector3.Zero, new Vector2(0, 1), 0f, yaw: 90);
        s.CameraMode = 0xe;
        sm.Push(s); sm.Update(1 / 60f);
        Assert.That(sm.MoveDirection().X, Is.EqualTo(1f).Within(1e-4));
        sm.SetCameraMode(2);
        Assert.That(sm.CameraMode, Is.EqualTo(2));
        Assert.That(sm.MoveDirection().X, Is.Not.EqualTo(1f).Within(1e-3));
        var t = Rec(1, 1, Vector3.Zero, new Vector2(0, 1), 1 / 60f, yaw: 90);
        t.CameraMode = 0xe;
        sm.Push(t); sm.Update(1 / 60f);
        Assert.That(sm.CameraMode, Is.EqualTo(0xe));
    }

    [Test] public void ReplayedJumpLandsByItselfAndPlaysTheLanding() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        b.Effects.Clear();
        var states = new List<int>();
        sm.Push(Rec(6, 0x21, b.Position, Vector2.Zero, 0f));
        for (int i = 0; i < 90; i++) { sm.Update(1 / 60f); if (states.Count == 0 || states[^1] != sm.Cur) states.Add(sm.Cur); }
        // StateJump -> (StateJump::vfunc_3 / vfunc_9: the jump ended / touched down) StateLand -> held by the sequence
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateJump, RemotePcStates.StateLand }));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActJumpUp));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActJumpDown));
        Assert.That(b.Effects, Is.EqualTo(new[] { ("land", "default") }));    // StateLand::vfunc_4: one "land"
        // a StateLand record is not applied (FUN_1417db550: m_nState 4); the landing sequence's end goes to StateIdle
        sm.Push(Rec(4, 0, b.Position, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(b.Effects.Count, Is.EqualTo(1));
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        // the jump went up about 2h (StartJump(h): v0 = sqrt(2 * 2h * -g))
    }

    /// <summary>StateIdle asks InAirFor(0), which is 100 ms (pcbase.cpp:2544-2556): a step down does not start the fall.</summary>
    [Test] public void AStandingPcFallsOnlyAfterAHundredMsWithoutGround() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);          // the spawn falls and lands
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        b.Position = new Vector3(0, 0, 1000);
        Run(sm, 0.09f);
        Assert.That((sm.Cur, b.OnGround), Is.EqualTo((RemotePcStates.StateIdle, false)), "in the air for less than 100 ms");
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFall));
    }

    [Test] public void AStuntJumpRecordPlaysTheStuntJumpUpAndDown() {
        // StateJump::vfunc_9 (statejump.cpp:290-336): sub 0x27 plays STUNT_JUMP_UP (0x46) rising and STUNT_JUMP_DOWN (0x47)
        // coming down, at rate 1
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        sm.Push(Rec(6, 0x27, b.Position, Vector2.Zero, 0f));
        Run(sm, 1.5f);
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActStuntJumpUp));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActStuntJumpDown));
        Assert.That(b.Played, Does.Not.Contain(RemotePcStates.ActJumpUp));
        Assert.That(b.Played, Does.Not.Contain(RemotePcStates.ActJumpDown));
    }

    [Test] public void APcCarryingAModelInCubeModeWalksJumpsAndLandsWithTheCraftSequences() {
        // StateWalk::vfunc_9 (statewalk.cpp:344-353), StateJump::vfunc_9 (statejump.cpp:292-299), StateLand::vfunc_9 and
        // EndOfSequence (stateland.cpp:138-143, :177): IsInCubeMode and HasGuide2 swap 0x1c/0x1d, 4/2 and 3 for 0x38-0x3c
        var b = new Body { CarriesGuide2 = true };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCraftJumpLand));
        sm.SequenceEnded(RemotePcStates.ActCraftJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.3f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCraftRun));
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.3f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCraftWalk));
        sm.Push(Rec(6, 0x21, b.Position, Vector2.Zero, 0f));
        Run(sm, 1.5f);
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActCraftJumpUp));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActCraftJumpDown));
        Assert.That(b.Played, Does.Not.Contain(RemotePcStates.ActJumpUp));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateLand));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCraftJumpLand));
        sm.SequenceEnded(RemotePcStates.ActCraftJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        // StateIdle subs 8 and 9 (stateidle.cpp:380-385): the held lift's idle 0x37 and the cube mode's idle 0x36
        sm.Push(Rec(1, 8, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.1f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCraftIdle));
        sm.Push(Rec(1, 9, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.1f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActUgcCraftIdle));
        // without the model the plain sequences play again
        b.CarriesGuide2 = false;
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.3f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActRun));
    }

    [Test] public void RemoteLandingOnWaterPlaysTheWaterLand() {
        // a remote walking off a ledge onto water: StateWalk -> StateFall (vfunc_9, the fall timer past sqrt(3/|g|)) ->
        // StateLand (StateFall::vfunc_9) whose ray puts the water in the hit report and refreshes the material before
        // "land", then on water straight to StateIdle with the water idle (sub 7)
        var b = new Body { WaterFromX = 50 };
        var sm = new RemotePcStates(b);
        b.Position = new Vector3(100, 0, 300);          // above the water, the hit report still the stone it left
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));   // the (0, 1) view
        var states = new List<int>();
        sm.StateChanged = states.Add;
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateWalk, RemotePcStates.StateFall, RemotePcStates.StateLand, RemotePcStates.StateIdle }));
        Assert.That(b.Effects, Is.EqualTo(new[] { ("land", "water") }));
        Assert.That(sm.Sub, Is.EqualTo(7));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActWaterIdle));
        Assert.That(b.LandRefreshes, Is.EqualTo(1));
    }

    [Test] public void PositionCorrectionFollowsTheClient() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        // a walk record less than 100 away on the ground plane leaves the PC where it is (FUN_1417dbd00)
        sm.Push(Rec(2, 0x18, new Vector3(60, 60, 0), new Vector2(0, 1), 0f));
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.LessThan(5));
        Assert.That(sm.Snaps, Is.EqualTo(0));
        // 100 or more away: put there
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f));
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.EqualTo(300).Within(1));
        Assert.That(sm.Snaps, Is.EqualTo(1));
        Assert.That(sm.LastSnap, Is.InRange(290f, 310f));
        // a height difference over 200 snaps even when close
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 250), new Vector2(0, 1), 0f));
        sm.Update(1e-4f);
        Assert.That(b.Position.Z, Is.GreaterThan(200));
        Assert.That(sm.Snaps, Is.EqualTo(2));
        // a state outside the moving list (0x14, registered, no update of its own here) snaps at any distance
        b.Position = Vector3.Zero;
        sm.Push(Rec(0x14, 0, new Vector3(10, 0, 0), Vector2.Zero, 0f));
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.EqualTo(10).Within(0.01));
        Assert.That(sm.Cur, Is.EqualTo(0x14));
        // StateHit / StateStun records place the PC but do not change its state
        sm.Push(Rec(0xd, 0, new Vector3(20, 0, 0), Vector2.Zero, 0f));
        sm.Update(1e-4f);
        Assert.That(sm.Cur, Is.EqualTo(0x14));
        // an unregistered id is ignored by ChangeState
        sm.Push(Rec(0x13, 0, new Vector3(30, 0, 0), Vector2.Zero, 0f));
        sm.Update(1e-4f);
        Assert.That(sm.Cur, Is.EqualTo(0x14));
        Assert.That(RemotePcStates.CorrectionAllowed(0x20), Is.False);
        Assert.That(RemotePcStates.CorrectionAllowed(2), Is.True);
    }

    [Test] public void AHitTakesNoRecordUntilItEnds() {
        // FUN_1417dc4c0 (statemanager.cpp:622): StateHit::vfunc_32 is m_bC8, cleared at the end of vfunc_4 and set by
        // vfunc_5, so while the PC reacts to a hit a record still places it but leaves its state
        var b = new Body();
        var sm = new RemotePcStates(b);
        int entered = 0, left = 0, updates = 0, frames = 0;
        sm.HitEntered = () => entered++;
        sm.HitLeft = () => left++;
        sm.HitUpdate = _ => updates++;
        sm.HitFrame = () => frames++;
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(sm.TakesRecords, Is.True);
        sm.ChangeState(RemotePcStates.StateHit);
        Assert.That((sm.Cur, entered, sm.TakesRecords), Is.EqualTo((RemotePcStates.StateHit, 1, false)));
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHit), "a walk record took the PC out of its hit");
        Assert.That(b.Position.X, Is.EqualTo(300).Within(1), "the record no longer placed the PC");
        Assert.That((updates, frames), Is.EqualTo((1, 1)), "the hit's vfunc_3 and vfunc_9 did not run each frame");
        // OnStateSkill type 6 (scenestategame.cpp:3493): vfunc_33(true) lets the hit take records again
        sm.SetTakesRecords(true);
        Assert.That((sm.Cur, sm.TakesRecords), Is.EqualTo((RemotePcStates.StateHit, true)), "state skill 6 left the hit refusing records");
        sm.SetTakesRecords(false);
        // the hit's own end (vfunc_59(1)) runs vfunc_5: records are taken again
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That((left, sm.TakesRecords), Is.EqualTo((1, true)));
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f));
        sm.Update(1e-4f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateWalk));
        // StateStun::vfunc_32 is false: a stunned PC keeps its stun
        sm.ChangeState(RemotePcStates.StateStun);
        sm.Push(Rec(1, 1, b.Position, Vector2.Zero, 0f));
        sm.Update(1e-4f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun));
    }

    [Test] public void APushedPcIsNotCorrected() {
        // FUN_1417dc4c0 (statemanager.cpp:600-608): a running push (m_pos18 not zero) skips the correction, the rotation and
        // the target yaw; the record's state is still applied
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        b.Pushed = true;
        sm.Push(Rec(0x14, 0, new Vector3(300, 0, 0), Vector2.Zero, 0f, yaw: 90));
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.LessThan(5), "a pushed PC was put on the record");
        Assert.That(b.RotationZ, Is.Not.EqualTo(90f).Within(0.1f), "a pushed PC took the record's rotation");
        Assert.That(sm.Cur, Is.EqualTo(0x14));
        b.Pushed = false;
        sm.Push(Rec(0x14, 0, new Vector3(300, 0, 0), Vector2.Zero, 0f, yaw: 90));
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.EqualTo(300).Within(0.01));
    }

    [Test] public void ARecordsMarkerPutsThePcOnItEvenWhenPushed() {
        // FUN_1417dc4c0 (statemanager.cpp:610-620): a record with m_str88 sets the position to the marker's plus m_pos78
        // (vfunc_19), pushed or not, and anchors the PC's carry there (FUN_141678290); a marker the field lacks does nothing
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        b.Markers["lift_01"] = new Vector3(1000, 2000, 300);
        b.Pushed = true;
        var r = Rec(0x14, 0, new Vector3(50, 0, 0), Vector2.Zero, 0f);
        r.MarkerName = "lift_01"; r.MarkerOffset = new Vector3(10, -20, 0);
        sm.Push(r);
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.EqualTo(1010).Within(0.01), "the marker's position plus the offset");
        Assert.That(b.Position.Y, Is.EqualTo(1980).Within(0.01));
        Assert.That(b.Anchored, Is.EqualTo(("lift_01", new Vector3(1000, 2000, 300))));
        b.Pushed = false; b.Anchored = null;
        var r2 = Rec(0x14, 0, new Vector3(50, 0, 0), Vector2.Zero, 0f);
        r2.MarkerName = "gone"; r2.MarkerOffset = new Vector3(10, -20, 0);
        sm.Push(r2);
        sm.Update(1e-4f);
        Assert.That(b.Position.X, Is.EqualTo(50).Within(0.01), "no such marker: the correction stands");
        Assert.That(b.Anchored, Is.Null);
    }

    [Test] public void TheLocalTargetCameraStopsTheTurnOfAPcThatIsNotItsTarget() {
        // PCBase::vfunc_68 (pcbase.cpp:1864-1869): TurnTowardTargetYaw runs only when the camera lets it
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        b.CameraLetsTurn = false;
        sm.TargetYaw = 90f;
        Run(sm, 0.2f);
        Assert.That(b.RotationZ, Is.EqualTo(0f), "no turn while the local camera holds another target");
        b.CameraLetsTurn = true;
        Run(sm, 0.2f);
        Assert.That(b.RotationZ, Is.EqualTo(90f).Within(1e-3f));
    }

    [Test] public void TheTurnEndsOnTheWholeDegreeOfTheTargetYaw() {
        // PCBase::TurnTowardTargetYaw (pcbase.cpp:1395): NormalizeDegrees cuts m_f934 to whole degrees (commonutil.cpp:1520),
        // so the body stops on 90, not 90.7; a negative target wraps after the cut (-0.6 -> 0, -45.5 -> 315)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.TargetYaw = 90.7f;
        Run(sm, 0.5f);
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((90f, 90f)));
        sm.TargetYaw = -45.5f;
        Run(sm, 0.5f);
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((315f, 315f)));
        sm.SetRotationAndTargetYaw(123.4f);
        Run(sm, 0.2f);
        Assert.That(b.RotationZ, Is.EqualTo(123.4f).Within(1e-4f), "facing on the target: the early return keeps the fraction");
    }

    [Test] public void TheTurnGateFollowsTheCameraMode() {
        // IsLocalTargetMode (camera.cpp:1362-1365: mode 0x10), FUN_140a38d60 == this and FUN_140aed3e0 (vfunc_34)
        Assert.That(RemotePcStates.CameraLetsTurn(2, false, false), Is.True, "the follow camera: every PC turns");
        Assert.That(RemotePcStates.CameraLetsTurn(0x12, false, false), Is.True, "the boss camera: every PC turns");
        Assert.That(RemotePcStates.CameraLetsTurn(0x10, false, true), Is.False, "local: not the target");
        Assert.That(RemotePcStates.CameraLetsTurn(0x10, true, false), Is.False, "local: the target, but the setup holds it");
        Assert.That(RemotePcStates.CameraLetsTurn(0x10, true, true), Is.True, "local: the target the setup lets move");
    }

    [Test] public void JumpWithANewSubRestarts() {
        // StateJump::vfunc_28: a jump record whose sub differs from the jump's forces a new jump (FUN_1417dc4c0)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(6, 0x21, b.Position, Vector2.Zero, 0f)); Run(sm, 0.2f);
        float h1 = b.Position.Z;
        sm.Push(Rec(6, 0x21, b.Position, Vector2.Zero, 0f)); Run(sm, 1 / 60f);
        Assert.That(b.Position.Z, Is.GreaterThan(h1 - 50));      // same sub: the jump goes on
        sm.Push(Rec(6, 0x23, b.Position, Vector2.Zero, 0f)); sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.EqualTo(0x23));
        Assert.That(b.Jumping, Is.True);
    }

    [Test] public void RandomJumpSubFollowsClientTable() {
        // StateJump::StateJump (@0x1417d5160, statejump.cpp:82-85): m_aSub = {0x21, 0x23, 0x22, 0x24};
        // StateJump::vfunc_4 (@0x1417d5320, statejump.cpp:107-116): toggle = (toggle + 1) % 2; odd rand -> (m_aSub + 2)[toggle], even -> m_aSub[toggle]
        int oddSeed = 0;
        while (true) { var r = new Random(oddSeed); if (r.Next(2) == 1 && r.Next(2) == 1 && r.Next(2) == 1) break; oddSeed++; }
        var b = new Body();
        var sm = new RemotePcStates(b, oddSeed);
        var oddSubs = new int[3];
        for (int i = 0; i < 3; i++) {
            sm.ChangeState(RemotePcStates.StateIdle);
            sm.Push(Rec(6, 0x25, b.Position, Vector2.Zero, 0f));
            sm.Update(1 / 60f);
            oddSubs[i] = sm.Sub;
        }
        Assert.That(oddSubs, Is.EqualTo(oddSubs[0] == 0x22 ? new[] { 0x22, 0x24, 0x22 } : new[] { 0x24, 0x22, 0x24 }));

        int evenSeed = 0;
        while (true) { var r = new Random(evenSeed); if (r.Next(2) == 0 && r.Next(2) == 0 && r.Next(2) == 0) break; evenSeed++; }
        var sm2 = new RemotePcStates(new Body(), evenSeed);
        var evenSubs = new int[3];
        for (int i = 0; i < 3; i++) {
            sm2.ChangeState(RemotePcStates.StateIdle);
            sm2.Push(Rec(6, 0x25, Vector3.Zero, Vector2.Zero, 0f));
            sm2.Update(1 / 60f);
            evenSubs[i] = sm2.Sub;
        }
        Assert.That(evenSubs, Is.EqualTo(evenSubs[0] == 0x21 ? new[] { 0x21, 0x23, 0x21 } : new[] { 0x23, 0x21, 0x23 }));
    }

    [Test] public void WeaponKeyChangedFiresOnStateSubAndGaitChangeOnly() {
        // The weapon-hold key (state, sub state, StateWalk's run flag) is what State::vfunc_15 reads (@0x1417ff..., statewalk.cpp);
        // a remote slowing from run to slow walk changes the key without changing the state.
        var b = new Body();
        var sm = new RemotePcStates(b);
        var keys = new List<(int cur, int sub, bool run)>();
        sm.WeaponKeyChanged = () => keys.Add((sm.Cur, sm.Sub, sm.WalkRun));
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(2));
        Assert.That(sm.WalkRun, Is.True);
        Assert.That(keys[^1], Is.EqualTo((2, 0x18, true)));
        int n = keys.Count;
        sm.Update(1 / 60f); sm.Update(1 / 60f);
        Assert.That(keys.Count, Is.EqualTo(n), "no per-frame notification");

        // slow walk: sub 0x19 clears the run flag
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.WalkRun, Is.False);
        Assert.That(keys[^1], Is.EqualTo((2, 0x19, false)));
        Assert.That(keys.Count, Is.GreaterThan(n));

        // nothing changed: frames at sub 0x19 (WalkFrame clears the flag every frame) and the same record pushed again
        // (ChangeState's same-state branch) must not notify
        n = keys.Count;
        for (int i = 0; i < 5; i++) sm.Update(1 / 60f);
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(keys.Count, Is.EqualTo(n), "no notification without a key change");
    }

    [Test] public void StateWalkChangeTestUsesStatRates() {
        // StateWalk::vfunc_4 (@0x1417ff800, statewalk.cpp:103-104) stores vfunc_96/vfunc_97 (MoveSpeedRate/ScaleAnimRate);
        // StateWalk::vfunc_9 (@0x141800580, statewalk.cpp:356-371) compares those, not Speed/RunSpeed.
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.PlayLog.Clear();

        // Walk entry: vfunc_96/vfunc_97 match what vfunc_4 stored -> plays ActRun with restart = false
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(1));
        Assert.That(b.PlayLog[^1].action, Is.EqualTo(RemotePcStates.ActRun));
        Assert.That(b.PlayLog[^1].restart, Is.False);

        // 0x18 -> 0x19 sub change: switches to ActWalk with restart = false (rates unchanged)
        sm.Push(Rec(2, 0x19, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(2));
        Assert.That(b.PlayLog[^1].action, Is.EqualTo(RemotePcStates.ActWalk));
        Assert.That(b.PlayLog[^1].restart, Is.False);

        // 0x19 -> 0x18 sub change while staying in StateWalk: rates unchanged, sequence keeps running without restart
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(2));

        // MoveSpeedRate (vfunc_96) changes -> restarts once (vfunc_10 updates walkRun to 1, switching to ActRun on the next frame), then holds
        b.MoveSpeedRate = 1.5f;
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(3));
        Assert.That(b.PlayLog[^1].restart, Is.True);
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(4));
        Assert.That(b.PlayLog[^1].action, Is.EqualTo(RemotePcStates.ActRun));
        Assert.That(b.PlayLog[^1].restart, Is.False);
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(4));

        // ScaleAnimRate (vfunc_97) changes -> restarts once, then holds
        b.ScaleAnimRate = 0.75f;
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(5));
        Assert.That(b.PlayLog[^1].restart, Is.True);
        Assert.That(b.PlayLog[^1].rate, Is.EqualTo(1.5f * 0.75f).Within(1e-4));
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog.Count, Is.EqualTo(5));

        // PCBase::vfunc_97 (@0x141671720, pcbase.cpp:2504-2519)
        Assert.That(RemotePcStates.ScaleRate(1f, 1f), Is.EqualTo(1f));
        Assert.That(RemotePcStates.ScaleRate(0.4f, 1f), Is.EqualTo(1.5f));
        Assert.That(RemotePcStates.ScaleRate(0.75f, 1f), Is.EqualTo(1.25f).Within(1e-5));
        Assert.That(RemotePcStates.ScaleRate(1.5f, 1f), Is.EqualTo(0.75f).Within(1e-5));
        Assert.That(RemotePcStates.ScaleRate(2.5f, 1f), Is.EqualTo(0.5f));
    }

    [Test] public void StateFallAsksForTheSetNameFirst() {
        // StateFall::vfunc_4 (statefall.cpp:93-130) asks for the set name + JUMP_FALL (StateJump's fall loop plays the plain name)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.Position = new Vector3(0, 0, 200);
        b.PlayLog.Clear(); b.SetFirstPlayed.Clear();
        sm.ChangeState(RemotePcStates.StateFall);
        Assert.That(b.PlayLog, Is.Not.Empty);
        Assert.That(b.PlayLog.Select(p => p.action), Is.All.EqualTo(RemotePcStates.ActJumpFall));
        Assert.That(b.SetFirstPlayed.Count, Is.EqualTo(b.PlayLog.Count), "every fall play asks the set name first");
    }

    [Test] public void OnlyTheFallStatesAskForTheSetNameFirst() {
        // PC::GetSetName's only readers are vfunc_60/61/62 (pc.cpp:1743-1768), StateFall::vfunc_4 (statefall.cpp:117) and
        // StateFallDamage::vfunc_4 (statefalldamage.cpp:59): every other state (idle, walk, jump and its fall loop, skill,
        // emotion...) plays the weapon prefix + name. Each state id on the ground and in the air, then one second of updates.
        int fallSetFirst = 0, fallDamageSetFirst = 0;
        for (int state = 0; state < 0x48; state++)
            foreach (float z in new[] { 0f, 200f })
            {
                var b = new Body();
                var sm = new RemotePcStates(b);
                b.StateNow = () => sm.Cur;
                sm.Spawn(); Run(sm, 0.1f);
                sm.SequenceEnded(RemotePcStates.ActJumpLand);
                b.Position = new Vector3(0, 0, z);
                b.PlayedIn.Clear();
                sm.ChangeState(state);
                Run(sm, 1f);
                foreach (var (action, at, _) in b.PlayedIn.Where(p => p.setFirst))
                {
                    Assert.That((action, at), Is.AnyOf((RemotePcStates.ActJumpFall, RemotePcStates.StateFall),
                            (RemotePcStates.ActFallDamage, RemotePcStates.StateFallDamage)),
                        $"state 0x{state:x} at z {z}: a set-first play of action {action} in state 0x{at:x}");
                    if (at == RemotePcStates.StateFall) fallSetFirst++; else fallDamageSetFirst++;
                }
            }
        Assert.That(fallSetFirst, Is.GreaterThan(0), "the fall state was reached");
        Assert.That(fallDamageSetFirst, Is.GreaterThan(0), "the fall damage state was reached");
    }

    [Test] public void AnotherPlayersFallDamageRecordPlaysFallDamageSetNameFirst() {
        // OnStateFallDamage (scenestategame.cpp:5815-5842) acts on the own PC only, so another PC enters StateFallDamage
        // (0x1f, registered for every PC, pc.cpp:695) by its record. vfunc_4 (@0x1417c7c90, statefalldamage.cpp:51-70):
        // m_f938 = 1, FALL_DAMAGE (0x3f) with the set name + it first, once.
        var b = new Body();
        var sm = new RemotePcStates(b);
        b.StateNow = () => sm.Cur;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        b.PlayedIn.Clear(); b.PlayLog.Clear();
        b.AnimSpeed = 0.5f;
        sm.Push(Rec(RemotePcStates.StateFallDamage, 0, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFallDamage));
        Assert.That(b.PlayedIn, Is.EqualTo(new[] { (RemotePcStates.ActFallDamage, RemotePcStates.StateFallDamage, true) }),
            "FALL_DAMAGE once, the set name first");
        Assert.That(b.PlayLog[0].rate, Is.EqualTo(1f), "State::vfunc_4 resets m_f938");
        Assert.That(b.PlayLog[0].restart, Is.False);
        // a second record in the same state enters nothing again
        sm.Push(Rec(RemotePcStates.StateFallDamage, 0, Vector3.Zero, Vector2.Zero, 0.1f)); Run(sm, 0.1f);
        Assert.That(b.PlayLog, Has.Count.EqualTo(1));
    }

    [Test] public void FallDamageMovesByGravityAlone() {
        // StateFallDamage::vfunc_3 (@0x1417c7fb0, statefalldamage.cpp:82-87): vfunc_68 with a zero move each frame, which
        // drops the horizontal velocity (PCBase::vfunc_68 keeps it in walk, fall and jump only)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.Position = new Vector3(0, 0, 200);
        b.Moves.Clear(); b.MoveFlags.Clear();
        sm.ChangeState(RemotePcStates.StateFallDamage);
        Run(sm, 0.25f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFallDamage), "vfunc_9 has no landing test");
        Assert.That(b.Moves, Is.Not.Empty, "a move each frame");
        Assert.That(b.Moves.Select(m => m.move), Is.All.EqualTo(Vector3.Zero));
        Assert.That(b.MoveFlags.Select(m => m.keepDrift), Is.All.False);
        Assert.That(b.Position.Z, Is.LessThan(200f), "gravity pulls it down");
    }

    [Test] public void FallDamageEndsIntoIdleUnlessTheSetsSequencePlayed() {
        // StateFallDamage::EndOfSequence (@0x1417c8150, statefalldamage.cpp:105-110) goes to StateIdle when FUN_14166de90
        // (pcbase.cpp:3515-3534) finds the ended sequence among FALL_DAMAGE's names with the weapon prefix; the worn set's
        // own sequence is not one of them, so then the PC stays until a record moves it
        foreach (bool setSeq in new[] { false, true })
        {
            var b = new Body();
            var sm = new RemotePcStates(b);
            sm.Spawn(); Run(sm, 0.1f);
            sm.SequenceEnded(RemotePcStates.ActJumpLand);
            sm.ChangeState(RemotePcStates.StateFallDamage);
            b.PlayingSetSequence = setSeq;
            sm.SequenceEnded(RemotePcStates.ActJumpLand);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFallDamage), "another action's end");
            sm.SequenceEnded(RemotePcStates.ActFallDamage);
            Assert.That(sm.Cur, Is.EqualTo(setSeq ? RemotePcStates.StateFallDamage : RemotePcStates.StateIdle), $"set sequence {setSeq}");
        }
    }

    [Test] public void TheJumpsFallLoopPlaysThePlainName() {
        // StateJump::vfunc_9 (statejump.cpp:273-341): past the jump's time the fall sequence through PlayAnimation, the weapon
        // prefix + JUMP_FALL; the set name first is StateFall's alone
        var b = new Body();
        var sm = new RemotePcStates(b);
        b.StateNow = () => sm.Cur;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.Position = new Vector3(0, 0, 20000);
        b.PlayedIn.Clear();
        sm.ChangeState(RemotePcStates.StateJump);
        for (int i = 0; i < 600 && sm.Cur == RemotePcStates.StateJump; i++) sm.Update(1 / 60f);
        var jumpFalls = b.PlayedIn.Where(p => p.state == RemotePcStates.StateJump && p.action == RemotePcStates.ActJumpFall).ToList();
        Assert.That(jumpFalls, Is.Not.Empty, "the jump reached its fall loop");
        Assert.That(jumpFalls.Where(p => p.setFirst), Is.Empty);
    }

    [Test] public void StateFallUsesOwnerAnimSpeed() {
        // StateFall::vfunc_4 (@0x1417c6ef0, statefall.cpp:95, 128) calls State::vfunc_4 -> State::vfunc_10
        // (@0x1417b8090, state.cpp:649-652 -> FUN_141670d80(1f)) and then PlayAnimation(m_strAnim, FUN_1416713c0()).
        var b = new Body { MoveSpeedRate = 1.5f };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);

        // Walking sets AnimSpeed (m_f938) via StateWalk::vfunc_10 -> FUN_141670d80
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        sm.Update(1 / 60f);
        Assert.That(b.AnimSpeed, Is.EqualTo(1.5f).Within(1e-4));

        // Entering StateFall resets AnimSpeed to 1f (State::vfunc_4 -> State::vfunc_10) and reads FUN_1416713c0()
        b.PlayLog.Clear();
        int readsBefore = b.AnimSpeedReads;
        b.Position = new Vector3(0, 0, 200);
        sm.ChangeState(RemotePcStates.StateFall);
        Assert.That(b.AnimSpeedReads, Is.GreaterThan(readsBefore));
        Assert.That(b.AnimSpeed, Is.EqualTo(1f));
        Assert.That(b.PlayLog[^1], Is.EqualTo((RemotePcStates.ActJumpFall, 1f, false)));

        // When FUN_1416713c0() returns a non-unit rate, StateFall passes that rate to PlayAction (not hardcoded 1f)
        b.AnimSpeedReadOverride = 1.25f;
        b.PlayLog.Clear();
        sm.ChangeState(RemotePcStates.StateFall, force: true);
        Assert.That(b.PlayLog[^1], Is.EqualTo((RemotePcStates.ActJumpFall, 1.25f, false)));

        // StateSwim::vfunc_9 (@0x1417fac90, stateswim.cpp:257-258) also updates and passes AnimSpeed via vfunc_10
        b.AnimSpeedReadOverride = null;
        b.PlayLog.Clear();
        sm.ChangeState(RemotePcStates.StateSwim);
        sm.Update(1 / 60f);
        Assert.That(b.PlayLog[^1].action, Is.EqualTo(RemotePcStates.ActWaterSwim));
        Assert.That(b.PlayLog[^1].rate, Is.EqualTo(1.5f).Within(1e-4));
    }

    [Test] public void GroundMaterialRefreshesEvery200Ms() {
        // PC::vfunc_53: vfunc_93(true) on the first frame and whenever m_timer970 (200 ms) has expired
        var b = new Body();
        var sm = new RemotePcStates(b);
        for (int i = 0; i < 60; i++) sm.Update(1 / 60f);
        Assert.That(b.Refreshes, Is.EqualTo(1 + 4));   // frame 0, then at 200, 400, 600, 800 ms (12 frames each)
    }

    [Test] public void PlayEffectsGates() {
        // groundeffectdata.cpp:278-291
        Assert.That(GroundEffectGate.Allows(true, 0x6e, true, "run0", "stone", false, true, false), Is.False);
        Assert.That(GroundEffectGate.Allows(true, 0x6e, true, "walk", "stone", false, true, false), Is.True);
        Assert.That(GroundEffectGate.Allows(true, 0x6e, false, "run0", "stone", false, true, false), Is.True);
        Assert.That(GroundEffectGate.Allows(true, 0x6e, true, "land", "stone", false, true, false), Is.True);
        Assert.That(GroundEffectGate.Allows(true, 10, true, "run0", "stone", false, true, false), Is.True);
        Assert.That(GroundEffectGate.Allows(true, 10, false, "land", "", false, true, true), Is.False);
        Assert.That(GroundEffectGate.Allows(true, 10, false, "land", "water", true, true, true), Is.False);
        Assert.That(GroundEffectGate.Allows(true, 10, false, "land", "water", false, false, false), Is.False);
        Assert.That(GroundEffectGate.Allows(true, 10, false, "land", "water", false, false, true), Is.True);
        Assert.That(GroundEffectGate.Allows(true, 10, false, "land", "water", false, true, false), Is.True);
        // PCBase::TextKeyEvent: "run*" / "walk*" keys, not in state 0, not class 0x6200028
        Assert.That(GroundEffectGate.StepKey("run0", 2, 0x6200003), Is.True);
        Assert.That(GroundEffectGate.StepKey("walk", 2, 0x6200003), Is.True);
        Assert.That(GroundEffectGate.StepKey("run1", 0, 0x6200003), Is.False);
        Assert.That(GroundEffectGate.StepKey("run1", 2, 0x6200028), Is.False);
        Assert.That(GroundEffectGate.StepKey("effect_x", 2, 0x6200003), Is.False);
    }

    [Test] public void CastFlushesTheQueueAndKeepsTheSkillState() {
        // PlayCastStartEffect's vfunc_59(0x10, .., 1): ChangeState(0x10) applies every queued record first (FlushRequests),
        // then StateSkill::vfunc_4 puts the PC on the record's position and rotation
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        var states = new List<int>();
        sm.StateChanged = states.Add;
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0.05f));
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0.05f));
        sm.Cast(10200001, false, new Vector3(40, 0, 0), 90f);
        Assert.That(sm.Queued, Is.Zero);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateWalk, RemotePcStates.StateSkill }));
        Assert.That((sm.Cur, sm.SkillId, b.Position, b.RotationZ, sm.TargetYaw), Is.EqualTo((RemotePcStates.StateSkill, 10200001, new Vector3(40, 0, 0), 90f, 90f)));
        // FUN_1417db550 in StateSkill: a record without a skill id, or the same skill's, is dropped (not even placed)
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f));
        Run(sm, 0.1f);
        sm.Push(Rec(RemotePcStates.StateSkill, 0, new Vector3(300, 0, 0), Vector2.Zero, 0f, skill: 10200001));
        Run(sm, 0.1f);
        Assert.That((sm.Cur, b.Position), Is.EqualTo((RemotePcStates.StateSkill, new Vector3(40, 0, 0))));
        // another skill's record is applied
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f, skill: 10200011));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateWalk));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActRun));
    }

    [Test] public void ChargingSkillTakesTheOtherStatesRecords() {
        // m_blockA4.m_bChargingSkill: a record not in StateSkill is applied (a landing record too); a StateSkill record
        // of the same skill is not
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, true, Vector3.Zero, 0f);
        sm.Push(Rec(RemotePcStates.StateSkill, 0, Vector3.Zero, Vector2.Zero, 0f, skill: 10200001));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.Push(Rec(RemotePcStates.StateJump, 0x21, Vector3.Zero, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateJump));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActJumpUp));
    }

    [Test] public void TheSkillStateHooksFollowItsEntryItsExitAndEachAttackFired() {
        // the remote magics' cast record follows StateSkill: its entry (m_spRecord), its exit (stateskill.cpp:512-535, also on
        // a forced entry again) and FUN_1417ecce0 for each attack FireAttacksAtPoint fires
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        var log = new List<string>();
        sm.SkillEntered = () => log.Add("enter");
        sm.SkillExited = () => log.Add("exit");
        sm.AttackFired = a => log.Add("fire" + a);
        sm.Cast(10200001, false, Vector3.Zero, 0f, attackPoints: new[] { "Hit_01", "Hit_01", "Hit_02" });
        sm.CastTextKey("Hit_01", 0.1f);
        sm.CastTextKey("Hit_02", 0.2f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, attackPoints: new[] { "Hit_01" });
        sm.CastSequenceEnded();
        Assert.That(log, Is.EqualTo(new[] { "enter", "fire0", "fire1", "fire2", "exit", "enter", "exit" }));
    }

    [Test] public void TheSkillStateEndsInIdleAndTheNextStatePlaysItsSequence() {
        // a cast again in StateSkill re-enters it (forced); its last motion's end (EndOfSequence -> FUN_1417f0070) or a cancel
        // (State::vfunc_7(1)) enters StateIdle; a PC in the air then falls with the fall sequence
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        var states = new List<int>();
        sm.StateChanged = states.Add;
        sm.Cast(10200001, false, Vector3.Zero, 0f);
        sm.Cast(10200001, false, new Vector3(0, 0, 400), 0f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateSkill, RemotePcStates.StateSkill }));
        b.Played.Clear();
        sm.CastSequenceEnded();
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Run(sm, 0.3f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateSkill, RemotePcStates.StateSkill, RemotePcStates.StateIdle, RemotePcStates.StateFall }));
        Assert.That(b.Played, Does.Contain(RemotePcStates.ActJumpFall));
    }

    [Test] public void ASteeredCastsSequencePlaysAgainAtItsEndWhileTheGuideIsThere() {
        // StateSkill::EndOfSequence of the global client (@gms 0x140c7db50): a magic control cast's sequence starts over
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        bool guide = true;
        sm.CastControlled = () => guide;
        sm.Cast(10600211, false, Vector3.Zero, 0f);
        b.Seeks.Clear();
        sm.CastSequenceEnded();
        sm.CastSequenceEnded();
        Assert.That((sm.Cur, b.Seeks.Count), Is.EqualTo((RemotePcStates.StateSkill, 2)));
        Assert.That(b.Seeks, Is.All.EqualTo(0f), "from its start");
        guide = false;
        sm.CastSequenceEnded();
        Assert.That((sm.Cur, b.Seeks.Count), Is.EqualTo((RemotePcStates.StateIdle, 2)), "without the guide the cast ends");
    }

    [Test] public void AnEarlierMotionsEndWaitsInTheSkillStateForTheNextMotionOrFiveSeconds() {
        // FUN_1417ee120: EndOfSequence ends the state only on the level's last motion (CSkillRecord::FUN_141759e40,
        // m_nMotion + 1 >= GetMotionCount); after motion 0 of 2 the PC stays in StateSkill, dropping the walk records,
        // until the next motion's cast or 5 s after the sequence end (m_fStartTime + 5 < GetGameTime)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, new Vector3(40, 0, 0), 0f, motion: 0, motionCount: 2);
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f));
        Run(sm, 4.8f);
        Assert.That((sm.Cur, b.Position), Is.EqualTo((RemotePcStates.StateSkill, new Vector3(40, 0, 0))));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));

        // the next motion's cast (motion 1 of 2) re-enters the state and clears the wait; its end is the last motion's
        sm.Cast(10200001, false, Vector3.Zero, 0f, motion: 0, motionCount: 2);
        sm.CastSequenceEnded();
        Run(sm, 4f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, motion: 1, motionCount: 2);
        Run(sm, 2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    static CastMove Linear(float dist, float keyMove = 0, Vector3 dir = default, int skillMoveType = 0, bool moveKey = false, bool magic = false)
        => new(0, keyMove, dist, 0f, skillMoveType, moveKey, magic, dir);

    [Test] public void LinearMotionMovesItsDistanceBetweenTheMoveKeys() {
        // CLinearMotionController: nothing before "move0" (the record has no m_fDuration); the key gives it
        // (move1 - move0) / speed = 0.5 s and the move covers movedistance (300) along the rotation's forward (90: +x)
        var b = new Body();
        b.CastKeys["move0"] = 0.2f; b.CastKeys["move1"] = 0.7f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, new Vector3(40, 0, 0), 90f, move: Linear(300f));
        Run(sm, 0.2f);
        Assert.That(b.Position, Is.EqualTo(new Vector3(40, 0, 0)));
        sm.CastTextKey("move0", 0.2f);
        Assert.That(sm.CastDuration, Is.EqualTo(0.5f).Within(1e-6f));
        Run(sm, 1f);
        Assert.That(b.Position.X, Is.EqualTo(340f).Within(0.01f));
        Assert.That(MathF.Abs(b.Position.Y), Is.LessThan(0.01f));
        Assert.That(b.LedgeAsked[0].dist, Is.EqualTo(300f / 30f).Within(1e-3f));   // speed * 100 of a 1/60 s step
        Assert.That((b.LedgeAsked[0].height, b.LedgeAsked[0].up), Is.EqualTo((750f, 0f)));
        // the key is armed once per entry (m_bMove0): a second "move0" starts no new move
        sm.CastTextKey("move0", 0.2f);
        Run(sm, 1f);
        Assert.That(b.Position.X, Is.EqualTo(340f).Within(0.01f));
    }

    [Test] public void LinearMotionWithoutADistanceTakesKeyMoveAlongThePacketDirection() {
        // CMotionController::vfunc_5: movedistance 0 -> the record's m_kStart direction and the motion's keyMove;
        // a movingInMovekey skill's duration is 0.05 s longer
        var b = new Body();
        b.CastKeys["move2"] = 0.1f; b.CastKeys["move3"] = 0.3f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, speed: 2f, move: Linear(0f, keyMove: 120f, dir: new Vector3(0, 2, 0), moveKey: true));
        sm.CastTextKey("move2", 0.1f);
        Assert.That(sm.CastDuration, Is.EqualTo(0.15f).Within(1e-6f));
        Run(sm, 0.5f);
        Assert.That(b.Position.Y, Is.EqualTo(120f).Within(0.01f));
    }

    [Test] public void ALedgeAheadStopsTheLinearMoveAndClearsItsTime() {
        // FUN_1416725c0 != 0: the record's m_fPad7c, m_fDuration and m_fDistance are cleared, no move
        var b = new Body { Ledge = true };
        b.CastKeys["move0"] = 0.2f; b.CastKeys["move1"] = 0.7f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: Linear(300f));
        sm.CastTextKey("move0", 0.2f);
        Run(sm, 0.1f);
        Assert.That((b.Position, sm.CastDuration, sm.CastElapsed), Is.EqualTo((Vector3.Zero, 0f, 0f)));
    }

    [Test] public void ATiltedMoveAsksTheLedgeTestWithTheUnitTiltedDirection() {
        // moveangle != 0: FUN_1416725c0 takes the unit tilted direction and the step distance; its flat ray's direction
        // is normalized by CPhysXHelper::CastRay (physxhelper.cpp:207) with the same m_maxDist, as RemotePc.LedgeAhead casts it
        var b = new Body();
        b.CastKeys["move0"] = 0.2f; b.CastKeys["move1"] = 0.7f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: new CastMove(0, 0, 300f, 30f, 0, false, false, default));
        sm.CastTextKey("move0", 0.2f);
        b.LedgeAsked.Clear();
        Run(sm, 0.1f);
        Assert.That(b.LedgeAsked, Is.Not.Empty);
        var (dir, dist, height, up) = b.LedgeAsked[0];
        Assert.That(dir.Length(), Is.EqualTo(1f).Within(1e-4f));
        Assert.That(MathF.Abs(dir.Z), Is.EqualTo(0.5f).Within(1e-3f));   // sin 30
        Assert.That((height, up), Is.EqualTo((750f, 0f)));
        Assert.That(dist, Is.GreaterThan(0f));
    }

    [Test] public void MagicControlKeepsThePlaceUnlessTheCastHoldsAnActor() {
        // vfunc_4: m_n10 = 0x3c for magicControl without m_nB0, and FUN_1417edc20 returns at once; with m_nB0 it is 0x3b,
        // but vfunc_3 asks FUN_1417efbe0 first, which for a record with m_nB0 (only made with feature 0xae on) places the
        // PC on the actor's node and skips FUN_1417edc20
        var b = new Body { Hold = NpcNode() };
        b.CastKeys["move0"] = 0.2f; b.CastKeys["move1"] = 0.7f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: Linear(300f, magic: true));
        sm.CastTextKey("move0", 0.2f);
        Run(sm, 1f);
        Assert.That(b.Position, Is.EqualTo(Vector3.Zero));
        sm.Cast(10200001, false, Vector3.Zero, 90f, 4242, "n", move: Linear(300f, magic: true));
        sm.CastTextKey("move0", 0.2f);
        Run(sm, 1f);
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
    }

    [Test] public void MoveTypeTwoSkillsWalkByTheInputUnlessAMoveKeySkillRanOut() {
        // FUN_1417edc20: stateAttr moveType 2 / 3 adds CalcMoveDirectionNoYaw * vfunc_95 * dt (the sync's move input);
        // movingInMovekey without time left on the record (GetRemainingDuration 0) does not
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, move: new CastMove(2, 0, 0, 0, 2, false, false, default));
        sm.SkillSync(0f, new Vector2(0, 1), false, false);
        var dir = sm.MoveDirection();
        Assert.That(dir, Is.Not.EqualTo(Vector3.Zero));
        Run(sm, 1f);
        Assert.That(Vector3.Distance(b.Position, dir * sm.Speed), Is.LessThan(0.5f));
        b.Position = Vector3.Zero;
        sm.Cast(10200001, false, Vector3.Zero, 0f, move: new CastMove(2, 0, 0, 0, 2, true, false, default));
        sm.SkillSync(0f, new Vector2(0, 1), false, false);
        Run(sm, 1f);
        Assert.That(b.Position, Is.EqualTo(Vector3.Zero));
    }

    [Test] public void BothSkillMovesLeaveOutTheMotionsIgnoredGroups() {
        // FUN_1417edc20 (stateskill.cpp:2862-2874): the motion's m_nIgnoreCollisionGroups is vfunc_68's nFlags for the
        // controller's displacement and for the moveType 2 / 3 input step; the other states pass none (heavy gunner
        // JetBoots 10600081 has ignoreCollisionGroups 20: groups 2 and 4, the PCs and the npcs)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        Assert.That(b.Moves.TrueForAll(m => m.exclude == 0), "walk / idle moves exclude nothing");
        sm.Cast(10200001, false, Vector3.Zero, 0f, move: new CastMove(2, 0, 0, 0, 2, false, false, default, 20));
        sm.SkillSync(0f, new Vector2(0, 1), false, false);
        b.Moves.Clear();
        sm.Update(1 / 60f);
        Assert.That(b.Moves.Count, Is.EqualTo(2), "the motion step and the input step");
        Assert.That(b.Moves.ConvertAll(m => m.exclude), Is.EqualTo(new List<uint> { 20, 20 }));
        sm.Cast(10200001, false, Vector3.Zero, 0f, move: new CastMove(2, 0, 0, 0, 2, false, false, default));
        b.Moves.Clear();
        sm.Update(1 / 60f);
        Assert.That(b.Moves.TrueForAll(m => m.exclude == 0), "a motion without ignored groups excludes nothing");
    }

    [Test] public void TheInputMoveReadsItsDirectionAfterTheMotionStepTurnedThePc() {
        // FUN_1417edc20: vfunc_68 of the controller's displacement turns the PC toward the target yaw first; the input
        // move's CalcMoveDirectionNoYaw (camera mode 0xe: the body's facing) comes after it (stateskill.cpp:2866-2869)
        var b = new Body();
        var sm = new RemotePcStates(b);
        var s = Rec(1, 1, Vector3.Zero, Vector2.Zero, 0f);
        s.CameraMode = 0xe;
        sm.Push(s); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, move: new CastMove(2, 0, 0, 0, 2, false, false, default));
        sm.SkillSync(0f, new Vector2(0, 1), false, false);
        sm.TargetYaw = 90f;
        var p0 = b.Position;
        sm.Update(1 / 60f);
        // each vfunc_68 call turns by fTime (pcbase.cpp:1866-1868): 30 deg after the motion step, 60 after the input step
        Assert.That(b.RotationZ, Is.EqualTo(60f).Within(1e-3f), "two vfunc_68 calls of the 1800 deg/s turn");
        var d = Vector3.Normalize(b.Position - p0);
        var facing30 = new Vector3(MathF.Sin(MathF.PI / 6), -MathF.Cos(MathF.PI / 6), 0);
        Assert.That(Vector3.Distance(d, facing30), Is.LessThan(1e-3f), "the step follows the facing after the first turn (sin 30, -cos 30)");
    }

    [Test] public void KeepsDriftFollowsTheClientsStateTest() {
        // PCBase::vfunc_68 (pcbase.cpp:1783-1788): states 2, 5 and 6 keep the velocity's horizontal part, 0x10 only while
        // jumping, every other state drops it
        foreach (int st in new[] { RemotePcStates.StateWalk, RemotePcStates.StateFall, RemotePcStates.StateJump })
            Assert.That((RemotePcStates.KeepsDrift(st, false), RemotePcStates.KeepsDrift(st, true)), Is.EqualTo((true, true)), $"state {st}");
        Assert.That((RemotePcStates.KeepsDrift(RemotePcStates.StateSkill, false), RemotePcStates.KeepsDrift(RemotePcStates.StateSkill, true)), Is.EqualTo((false, true)));
        foreach (int st in new[] { RemotePcStates.StateIdle, RemotePcStates.StateLand, RemotePcStates.StateHit, RemotePcStates.StateSwim })
            Assert.That(RemotePcStates.KeepsDrift(st, true), Is.False, $"state {st}");
    }

    [Test] public void FadeAwayRecordsKeepTheJumpDriftThroughTheCast() {
        // the retail fade away: walk (moving, dir 1), jump (moving, dir 1), jump (anim3 9, dir 1), the cast at dir 2
        // (pcskill, anim3 9), idle. In the skill state the jump's horizontal velocity stays while the controller is in
        // the jump (pcbase.cpp:1783-1788) and the body takes the cast's rotation at once (stateskill.cpp:446-448)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        var cam = new Vector3(57, 90, 0);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(1, 0), 0f, yaw: 90, cam: cam));
        Run(sm, 0.2f);
        sm.Push(Rec(6, 0x21, b.Position, new Vector2(1, 0), 0f, yaw: 90, cam: cam));
        Run(sm, 0.1f);
        sm.Push(Rec(6, 0x21, b.Position, Vector2.Zero, 0f, yaw: 90, cam: cam));
        var a = b.Position; Run(sm, 0.1f);
        var jumpStep = b.Position - a;
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateJump));
        Assert.That(new Vector2(jumpStep.X, jumpStep.Y).Length(), Is.GreaterThan(10f), "the jump drifts");
        sm.Cast(10200001, false, b.Position, 270f);
        b.MoveFlags.Clear();
        a = b.Position; Run(sm, 0.1f);
        var castStep = b.Position - a;
        Assert.That((sm.Cur, b.Jumping, b.RotationZ), Is.EqualTo((RemotePcStates.StateSkill, true, 270f)));
        Assert.That(b.MoveFlags, Has.All.EqualTo((true, false)));
        Assert.That(castStep.X * jumpStep.X + castStep.Y * jumpStep.Y, Is.GreaterThan(0.8f * (jumpStep.X * jumpStep.X + jumpStep.Y * jumpStep.Y)),
            $"the cast keeps the jump's drift: jump {jumpStep}, cast {castStep}");
    }

    [Test] public void ArcMotionSkipsTheVelocityStep() {
        // FUN_1417edc20 (stateskill.cpp:2865): bNoVelocity = the controller's m_nType, 1 for the arc controller alone
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: new CastMove(1, 0, 200f, 0, 0, false, false, default));
        b.MoveFlags.Clear(); Run(sm, 0.1f);
        Assert.That(b.MoveFlags, Has.Some.EqualTo((false, true)));
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: Linear(300f));
        b.MoveFlags.Clear(); Run(sm, 0.1f);
        Assert.That(b.MoveFlags.Select(f => f.noVelocity), Has.None.True);
    }

    [Test] public void ArcMotionReachesItsDistanceInFourTenthsOfASecond() {
        // CArcMotionController: a bezier from the entry place to movedistance along the forward, its control point
        // halfway and 100 higher, walked by elapsed / 0.4
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, move: new CastMove(1, 0, 200f, 0, 0, false, false, default));
        Run(sm, 0.2f);
        Assert.That(b.Position.X, Is.EqualTo(100f).Within(6f));     // halfway along x at t 0.5 (its lift is spent on gravity)
        Run(sm, 0.4f);
        Assert.That(b.Position.X, Is.EqualTo(200f).Within(0.5f));
        Assert.That(MathF.Abs(b.Position.Y), Is.LessThan(0.01f));
    }

    [Test] public void TheLoopRestartArmsTheMovePhaseThatSpansTheLoop() {
        // FUN_1417f1a90 after the "loopend" restart: move0 inside the loop is armed again and, spanning the loop exactly,
        // takes its duration at once
        var b = new Body();
        foreach (var (k, t) in new[] { ("loopstart", 0.2f), ("loopend", 0.7f), ("move0", 0.2f), ("move1", 0.7f) }) b.CastKeys[k] = t;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 90f, loopCount: 1, move: Linear(100f));
        sm.CastTextKey("loopstart", 0.2f);
        sm.CastTextKey("move0", 0.2f);
        Run(sm, 0.6f);
        Assert.That(b.Position.X, Is.EqualTo(100f).Within(0.01f));
        sm.CastTextKey("loopend", 0.7f);
        Assert.That((sm.CastDuration, sm.CastElapsed), Is.EqualTo((0.5f, 0f)));
        Run(sm, 0.6f);
        Assert.That(b.Position.X, Is.EqualTo(200f).Within(0.01f));
    }

    [Test] public void TheCastsTagKeysPlayTheirEffectsOutsideAndInsideTheLoop() {
        // StateSkill::TextKeyEvent (stateskill.cpp:792-834): a tag key plays its effect; inside the loop (m_b117) only a key
        // between "loopstart" and "loopend" does, and again each round
        var b = new Body();
        foreach (var (k, t) in new[] { ("e0", 0.1f), ("loopstart", 0.2f), ("e1", 0.3f), ("loopend", 0.7f), ("e2", 0.8f) }) b.CastKeys[k] = t;
        var sm = new RemotePcStates(b);
        var played = new List<string>();
        sm.TagEffect = (k, fx) => { played.Add(k + "=" + fx); return 0; };
        sm.Spawn(); Run(sm, 0.5f);
        var tags = new Dictionary<string, string> { ["e0"] = "a.xml", ["e1"] = "b.xml", ["e2"] = "c.xml" };
        sm.Cast(10200001, false, Vector3.Zero, 90f, loopCount: 1, tagEffects: tags);
        sm.CastTextKey("e0", 0.1f);
        sm.CastTextKey("loopstart", 0.2f);
        sm.CastTextKey("e1", 0.3f);
        sm.CastTextKey("loopend", 0.7f);            // a loop left: the next round, inside the loop again
        sm.CastTextKey("e1", 0.3f);
        sm.CastTextKey("loopend", 0.7f);            // the last round: out of the loop
        sm.CastTextKey("e2", 0.8f);
        Assert.That(played, Is.EqualTo(new[] { "e0=a.xml", "e1=b.xml", "e1=b.xml", "e2=c.xml" }));
        played.Clear();
        sm.Cast(10200001, false, Vector3.Zero, 90f, loopCount: 0, tagEffects: tags);
        sm.CastTextKey("loopstart", 0.2f);
        sm.CastTextKey("e2", 0.8f);                 // inside the loop, after "loopend": none
        sm.CastTextKey("e0", 0.1f);                 // before "loopstart": none
        Assert.That(played, Is.Empty);
    }

    [Test] public void AChargingCastsTagKeyBeforeTheAttackPlaysNoMoreAfterTheLoop() {
        // m_bLoop, here set by the sync's release (FUN_1417ec630, the sequence from "charging_attack"): a key before that key
        // plays nothing after, a key after it plays (TextKeyEvent :812-818)
        var b = new Body();
        foreach (var (k, t) in new[] { ("e0", 0.1f), ("charging_attack", 0.5f), ("e1", 0.6f) }) b.CastKeys[k] = t;
        var sm = new RemotePcStates(b);
        var played = new List<string>();
        sm.TagEffect = (k, _) => { played.Add(k); return 0; };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, true, Vector3.Zero, 90f, tagEffects: new Dictionary<string, string> { ["e0"] = "a", ["e1"] = "b" });
        sm.CastTextKey("e0", 0.1f);
        sm.SkillSync(90f, Vector2.Zero, false, true);
        sm.CastTextKey("e0", 0.1f);
        sm.CastTextKey("e1", 0.6f);
        Assert.That(played, Is.EqualTo(new[] { "e0", "e1" }));
    }

    [Test] public void AReleaseWithoutAChargingAttackKeyPlaysFromTheSequencesEnd() {
        // FUN_1417ec630 (stateskill.cpp:1470-1477) reads "charging_attack" through FUN_141b6fe90, which gives the sequence's
        // length for a missing key (util.cpp:806-807): the release seeks to the end and ends the loop; the tag test
        // (TextKeyEvent :812-818) then holds back every key before that end
        var b = new Body { CastLength = 1.5f };
        b.CastKeys["e0"] = 0.4f;
        var sm = new RemotePcStates(b);
        var played = new List<string>();
        sm.TagEffect = (k, _) => { played.Add(k); return 0; };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, true, Vector3.Zero, 0f, tagEffects: new Dictionary<string, string> { ["e0"] = "a" });
        Assert.That(sm.CastRepeat, Is.EqualTo(20));
        sm.SkillSync(0f, Vector2.Zero, false, true);
        Assert.That((sm.CastRepeat, b.Seeks.Count), Is.EqualTo((0, 1)));
        Assert.That(b.Seeks[0], Is.EqualTo(1.5f));
        sm.CastTextKey("e0", 0.4f);
        Assert.That(played, Is.Empty);
        // without a sequence (no length either) the release does nothing, as the client's GetActiveSequence null return
        var b2 = new Body();
        var sm2 = new RemotePcStates(b2);
        sm2.Spawn(); Run(sm2, 0.5f);
        sm2.Cast(10200001, true, Vector3.Zero, 0f);
        sm2.SkillSync(0f, Vector2.Zero, false, true);
        Assert.That((sm2.CastRepeat, b2.Seeks.Count), Is.EqualTo((20, 0)));
    }

    [Test] public void TheCastsKeptTagEffectsEndWithItsSkillState() {
        // StateSkill::vfunc_5(n) (stateskill.cpp:515-524): released on a plain exit; stopped at once for the next state
        // StateHit (0xd), a dead owner or a notKeepEffect skill
        foreach (var (how, hard) in new[] { ("idle", false), ("hit", true), ("dead", true), ("notKeep", true) })
        {
            var b = new Body();
            b.CastKeys["e0"] = 0.1f;
            var sm = new RemotePcStates(b);
            var stopped = new List<int>(); var released = new List<int>();
            int next = 40;
            sm.TagEffect = (_, _) => ++next;
            sm.StopEffect = stopped.Add;
            sm.ReleaseEffect = released.Add;
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10200001, false, Vector3.Zero, 90f, tagEffects: new Dictionary<string, string> { ["e0"] = "a.xml" },
                notKeepEffect: how == "notKeep");
            sm.CastTextKey("e0", 0.1f);
            sm.CastTextKey("e0", 0.1f);              // played again: the key's id is replaced (41 left running)
            if (how == "dead") sm.SetDead(true);
            sm.ChangeState(how == "hit" ? RemotePcStates.StateHit : RemotePcStates.StateIdle);
            Assert.That(hard ? stopped : released, Is.EqualTo(new[] { 42 }), how);
            Assert.That(hard ? released : stopped, Is.Empty, how);
        }
    }

    [Test] public void AStunnedPcsCastEffectsStopWhateverStateItLeavesFor() {
        // StateSkill::vfunc_5(n) (stateskill.cpp:517): AdditionalCliList::IsStunned is the stun the PC's list keeps
        // (m_motion.m_nStun), not the state left for: a stunned PC's cast stops at once on a plain exit, and an exit to
        // StateStun with no stun kept releases
        foreach (var (next, stunned, hard) in new[] { (RemotePcStates.StateIdle, true, true), (RemotePcStates.StateStun, false, false) })
        {
            var b = new Body();
            b.CastKeys["e0"] = 0.1f;
            var sm = new RemotePcStates(b);
            var stopped = new List<int>(); var released = new List<int>();
            int id = 40;
            sm.TagEffect = (_, _) => ++id;
            sm.StopEffect = stopped.Add;
            sm.ReleaseEffect = released.Add;
            sm.Stunned = () => stunned;
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10200001, false, Vector3.Zero, 90f, tagEffects: new Dictionary<string, string> { ["e0"] = "a.xml" });
            sm.CastTextKey("e0", 0.1f);
            sm.ChangeState(next, force: true);
            Assert.That(hard ? stopped : released, Is.EqualTo(new[] { 41 }), $"next {next}, stunned {stunned}");
            Assert.That(hard ? released : stopped, Is.Empty, $"next {next}, stunned {stunned}");
        }
    }

    [Test] public void TheSkillStatesExitStopsForADeadOrStunnedOwnerAHitOrANotKeepEffectSkill() {
        // StateSkill::vfunc_5(n) (stateskill.cpp:517-519) for every owner (the own pc, another player, an npc)
        Assert.That(SkillTagEffects.ExitStops(false, false, RemotePcStates.StateIdle, false), Is.False);
        Assert.That(SkillTagEffects.ExitStops(false, false, RemotePcStates.StateStun, false), Is.False, "the stun is the list's, not the state's");
        Assert.That(SkillTagEffects.ExitStops(false, true, RemotePcStates.StateIdle, false), Is.True);
        Assert.That(SkillTagEffects.ExitStops(true, false, RemotePcStates.StateIdle, false), Is.True);
        Assert.That(SkillTagEffects.ExitStops(false, false, RemotePcStates.StateHit, false), Is.True);
        Assert.That(SkillTagEffects.ExitStops(false, false, RemotePcStates.StateIdle, true), Is.True);
    }

    [Test] public void ACastCancelledByAnotherCastReleasesItsEffects() {
        // a dash cancel: a new sequence skill enters StateSkill forced (vfunc_59(0x10, 0, 0, 1), mypc.cpp:1216 and
        // StateSkill::PlayCastStartEffect stateskill.cpp:1828), so CStateManager::ChangeState (statemanager.cpp:291-316)
        // skips the same-state return and runs the old record's StateSkill::vfunc_5(0x10) (stateskill.cpp:501-540) before
        // the new vfunc_4: the old motion and tag effects are released (left in the world), not stopped and not kept
        var b = new Body();
        b.CastKeys["e0"] = 0.1f;
        var sm = new RemotePcStates(b);
        var kept = new List<string>(); var stopped = new List<int>(); var released = new List<int>();
        int next = 40;
        sm.KeepEffect = fx => { kept.Add(fx); return ++next; };
        sm.TagEffect = (_, _) => ++next;
        sm.StopEffect = stopped.Add;
        sm.ReleaseEffect = released.Add;
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10001001, false, Vector3.Zero, 90f, tagEffects: new Dictionary<string, string> { ["e0"] = "t.xml" },
            effects: new SkillTagEffects.MotionEffects("flame.xml", null, null, null, null));
        sm.CastTextKey("e0", 0.1f);
        Assert.That(kept, Is.EqualTo(new[] { "flame.xml" }));
        sm.Cast(10001002, false, new Vector3(100, 0, 0), 270f, effects: new SkillTagEffects.MotionEffects("dash.xml", null, null, null, null));
        Assert.That(released, Is.EquivalentTo(new[] { 41, 42 }), "the cancelled cast's motion and tag effects are released");
        Assert.That(stopped, Is.Empty);
        Assert.That(kept, Is.EqualTo(new[] { "flame.xml", "dash.xml" }));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
    }

    /// <summary>The m_b31 of each effect request of a skill: the motion, loop keep and loop end effects ask the cast effect's
    /// flag (stateskill.cpp:759, :2369, :2385), the end effect its own (:543, @gms 0x140c36130), the tag and loop effects
    /// none (:823-832, :846-859); nor does a dash (state.cpp:1791-1795).</summary>
    [TestCase(false, false)] [TestCase(true, false)] [TestCase(false, true)] [TestCase(true, true)]
    public void EachSkillEffectSaysWhetherAHiddenPlayerShowsIt(bool cast, bool end) {
        var sm = new RemotePcStates(new Body());
        var seen = new List<(string, bool)>();
        int next = 0;
        sm.KeepEffect = fx => { seen.Add((fx, sm.EffectIgnoresHide)); return ++next; };
        sm.TagEffect = (_, fx) => { seen.Add((fx, sm.EffectIgnoresHide)); return ++next; };
        sm.InsertEffect = fx => seen.Add((fx, sm.EffectIgnoresHide));
        sm.DashEffect = "dash";
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10100281, false, Vector3.Zero, 0f, tagEffects: new Dictionary<string, string> { ["Hit_01"] = "tag" },
            effects: new SkillTagEffects.MotionEffects("motion", "loop", "end", "keep", "keepend", cast, end));
        sm.CastTextKey("Hit_01", 0.1f);
        sm.CastTextKey("loopstart", 0.2f);
        sm.CastTextKey("startLoopKeepEffect", 0.3f);
        sm.CastTextKey("endLoopKeepEffect", 0.4f);
        Assert.That(sm.EffectIgnoresHide, Is.False, "no request is open");
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(seen, Is.EqualTo(new[] { ("motion", cast), ("tag", false), ("loop", false), ("keep", cast), ("keepend", cast), ("end", end) }));
        Assert.That(sm.EffectIgnoresHide, Is.False, "no request is open");
    }

    [Test] public void ACastOnWaterGivesWayToTheSwim() {
        // StateSkill::vfunc_3: FUN_141675ed0 (the hit report's entity is water) -> vfunc_7(0x1b)
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        int stops = 0;
        sm.SkillStopSent = () => stops++;
        sm.Cast(10200001, false, new Vector3(40, 0, 0), 0f);
        Run(sm, 0.1f);
        Assert.That(stops, Is.EqualTo(0), "no send off the water");
        b.WaterFromX = 0f;
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSwim));
        // SendSkillMode4 (stateskill.cpp:613) once, before vfunc_7(0x1b)
        Assert.That(stops, Is.EqualTo(1));
    }

    [Test] public void AnAttachedCastStandsOnItsNpcsNode() {
        // StateSkill::vfunc_3 -> FUN_1417efbe0 for a record with m_nB0: the node's translation (vfunc_19) and, unique Euler
        // angles, its rotation by -57.2957764 (vfunc_21, z here); FUN_1417edc20 (the cast's move) is skipped
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10700252, false, new Vector3(40, 0, 0), 0f, 4242, "Bip01 Spine", move: new CastMove(0, 0, 300f, 30f, 0, false, false, default));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        Assert.That(b.HoldAsked, Is.EqualTo((4242, "Bip01 Spine")));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        Assert.That(b.RotationZ, Is.EqualTo(30f).Within(1e-3));
        b.Hold.NodePosition = new Vector3(150, 200, 320);
        Run(sm, 1 / 60f);
        Assert.That(b.Position, Is.EqualTo(new Vector3(150, 200, 320)), "the node moves: the PC follows it");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
    }

    [Test] public void AnAttachedCastWithoutALiveNpcNodeFallsToTheJump() {
        // FUN_1417efbe0's else: no actor, no node, a dead actor or one that is not a CNpc -> vfunc_59(6, 0, 0x22, 0)
        foreach (var t in new[] { default, NpcNode() with { HasNode = false }, NpcNode() with { Dead = true }, NpcNode() with { Kind = HoldKind.Pc },
                     NpcNode() with { Kind = HoldKind.Other } }) {
            var b = new Body { Hold = t };
            var sm = new RemotePcStates(b);
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10700252, false, Vector3.Zero, 0f, 4242, "n");
            var seen = new List<(int, int)>();
            sm.StateChanged = st => seen.Add((st, sm.Sub));
            sm.Update(1 / 60f);
            Assert.That(seen, Is.Not.Empty, $"{t.Kind} node {t.HasNode} dead {t.Dead}");
            Assert.That(seen[0], Is.EqualTo((RemotePcStates.StateJump, 0x22)), $"{t.Kind} node {t.HasNode} dead {t.Dead}");
        }
    }

    [Test] public void ACastNotAttachedNeverAsksForANode() {
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, new Vector3(40, 0, 0), 0f);
        Run(sm, 0.1f);
        Assert.That(b.HoldAsked, Is.EqualTo((0, (string) null)));
        Assert.That(b.Position, Is.EqualTo(new Vector3(40, 0, 0)));
    }

    [Test] public void RepeatedMotionLoopsBetweenItsKeysThenEnds() {
        // FUN_1417f0940: m_nRepeat = loopCount (2); "loopend" with loops left takes one off and plays the sequence again
        // from the loop start plus the overrun past the loop (ClampedElapsedAfter16ms: 0.5 s loop at speed 1, 0.6 s since
        // "loopstart" -> 100 - 16, at most 50 ms); EndOfSequence waits while loops are left, the third pass ends the state
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 30f, loopCount: 2);
        Assert.That(sm.CastRepeat, Is.EqualTo(2));
        sm.CastTextKey("loopstart", 0.25f);
        Run(sm, 0.6f);
        b.RotationZ = 0f;
        sm.CastTextKey("loopend", 0.75f);
        Assert.That(sm.CastRepeat, Is.EqualTo(1));
        Assert.That(b.Seeks, Has.Count.EqualTo(1));
        Assert.That(b.Seeks[0], Is.EqualTo(0.30f).Within(1e-5f));
        Assert.That(b.RotationZ, Is.EqualTo(30f));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        // the restarted sequence throws "loopstart" again; a loop within 16 ms of its length seeks to the loop start
        sm.CastTextKey("loopstart", 0.25f);
        Run(sm, 0.5f);
        sm.CastTextKey("loopend", 0.75f);
        Assert.That((sm.CastRepeat, b.Seeks.Count), Is.EqualTo((0, 2)));
        Assert.That(b.Seeks[1], Is.EqualTo(0.25f).Within(1e-5f));
        sm.CastTextKey("loopstart", 0.25f);
        sm.CastTextKey("loopend", 0.75f);
        Assert.That(b.Seeks, Has.Count.EqualTo(2));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void RemoteChargingSkillLoopsUntilTheSyncReleasesItToTheChargingAttack() {
        // another player's charging skill loops 20 more times (m_nRepeat += 0x14); the sync's release (A false, B true)
        // plays the sequence from "charging_attack" and ends the loop (m_nRepeat 0, m_bLoop): "loopstart" no longer marks,
        // "loopend" no longer repeats and the sequence end leaves the state
        var b = new Body();
        b.CastKeys["charging_attack"] = 1.2f;
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, true, Vector3.Zero, 0f, attackPoints: new[] { "Attack_01" });
        Assert.That(sm.CastRepeat, Is.EqualTo(20));
        sm.CastTextKey("loopstart", 0.3f);
        sm.CastTextKey("loopend", 0.9f);
        Assert.That((sm.CastRepeat, b.Seeks.Count), Is.EqualTo((19, 1)));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.SkillSync(45f, new Vector2(1, 0), false, true);
        Assert.That(sm.CastRepeat, Is.EqualTo(0));
        Assert.That(b.Seeks[^1], Is.EqualTo(1.2f));
        Assert.That(sm.MoveInput, Is.EqualTo(new Vector2(1, 0)));
        sm.CastTextKey("Attack_01", 1.3f);
        sm.CastTextKey("loopend", 0.9f);
        Assert.That(b.Seeks, Has.Count.EqualTo(2));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void TheEffectObjectsTurnWithTheCastAndSeekWithTheLoop() {
        // StateSkill::vfunc_4 turns the PC's effect objects to the cast's rotation (FUN_141663d00, stateskill.cpp:449-450);
        // a loop played again from its start seeks them to "loopstart" at the skill's speed (FUN_141663be0, :930-939), and so
        // does a charge's restart (:1425-1455)
        var b = new Body();
        var sm = new RemotePcStates(b);
        var turns = new List<float>();
        var seeks = new List<float>();
        sm.EffectObjectTurn = r => turns.Add(r);
        sm.EffectObjectSeek = s => seeks.Add(s);
        sm.Spawn(); Run(sm, 0.5f);
        Assert.That(sm.InSkillState(out _, out _), Is.False);
        sm.Cast(10200001, false, Vector3.Zero, 30f, loopCount: 2);
        Assert.That(turns, Is.EqualTo(new[] { 30f }));
        Assert.That(sm.InSkillState(out float speed, out _), Is.True);
        sm.CastTextKey("loopstart", 0.25f);
        Run(sm, 0.6f);
        Assert.That(seeks, Is.Empty);
        sm.CastTextKey("loopend", 0.75f);
        Assert.That((b.Seeks.Count, seeks.Count), Is.EqualTo((1, 1)));
        Assert.That(seeks[0], Is.EqualTo(speed));
        sm.CastTextKey("loopstart", 0.25f);
        Run(sm, 0.5f);
        sm.CastTextKey("loopend", 0.75f);
        sm.CastTextKey("loopend", 0.75f);
        Assert.That(seeks, Has.Count.EqualTo(b.Seeks.Count), "a seek of the PC's loop is a seek of its effect objects");

        var c = new Body();
        var sc = new RemotePcStates(c);
        var cs = new List<float>();
        sc.EffectObjectSeek = s => cs.Add(s);
        sc.Spawn(); Run(sc, 0.5f);
        sc.Cast(10200001, false, Vector3.Zero, 0f);
        sc.CastTextKey("loopstart", 0.4f);
        sc.SkillSync(0f, Vector2.Zero, true, false);
        sc.CastSequenceEnded();
        sc.CastTextKey("loopend", 0.8f);
        sc.CastTextKey("loopstart", 0.4f);
        sc.CastTextKey("loopend", 0.8f);
        Assert.That(cs, Has.Count.EqualTo(1));
        sc.SkillSync(60f, Vector2.Zero, true, false);
        Assert.That((c.Seeks.Count, cs.Count), Is.EqualTo((2, 2)), "the charge's restart seeks them too");
    }

    [Test] public void SyncChargeRestartsTheLoopAfterItsEndAndHoldsTheSequenceEnd() {
        // FUN_1417ec630(true, ..): m_bCharging; after a "loopend" (m_fChargeTime set) the PC turns to the record rotation
        // and the sequence plays again from the loop start; before it, the charge makes "loopend" repeat and EndOfSequence wait
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f);
        sm.CastTextKey("loopstart", 0.4f);
        sm.SkillSync(0f, Vector2.Zero, true, false);
        Assert.That(b.Seeks, Is.Empty);
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.CastTextKey("loopend", 0.8f);
        Assert.That(b.Seeks, Is.EqualTo(new[] { 0.4f }));
        // the loop's end passed without a charge: a charge now restarts the loop at its start, turned to the new rotation
        sm.CastTextKey("loopstart", 0.4f);
        sm.CastTextKey("loopend", 0.8f);
        Assert.That(b.Seeks, Has.Count.EqualTo(1));
        sm.SkillSync(60f, Vector2.Zero, true, false);
        Assert.That(b.Seeks, Is.EqualTo(new[] { 0.4f, 0.4f }));
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((60f, 60f)));
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    // an npc's node at (100, 200, 300), turned 30 degrees about MS2 Z: m[0] = (cos, -sin, 0) for R_z(30)
    static HoldTarget NpcNode(int npcId = 0x5f5e101) {
        float c = MathF.Cos(MathF.PI / 6), sn = MathF.Sin(MathF.PI / 6);
        return new HoldTarget { Kind = HoldKind.Npc, NpcId = npcId, HasNode = true, NodePosition = new Vector3(100, 200, 300), NodeRow0 = new Vector3(c, -sn, 0) };
    }

    [Test] public void CastHoldingAnActorEndsInHoldOnItsNode() {
        // FUN_1417f0070: a record with m_nB0 enters StateHold (0x20) with m_nB0 / m_strB8; StateHold::vfunc_3 puts the PC on
        // the node turned by -z degrees of ToEulerAnglesXYZ, without gravity; vfunc_9 plays HOLD_IDLE (0x3e)
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, 4242, "Bip01 Spine");
        sm.CastSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(sm.HoldTargetId, Is.EqualTo(4242)); Assert.That(sm.HoldNode, Is.EqualTo("Bip01 Spine"));
        Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(b.HoldAsked, Is.EqualTo((4242, "Bip01 Spine")));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        Assert.That(b.RotationZ, Is.EqualTo(30f).Within(1e-3));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActHoldIdle));
        // the node moves: the PC follows it
        b.Hold.NodePosition = new Vector3(150, 200, 320);
        Run(sm, 1 / 60f);
        Assert.That(b.Position, Is.EqualTo(new Vector3(150, 200, 320)));
    }

    [Test] public void HoldEnterTakesTheRidingFlagTheShadowAndTheHitReset() {
        // StateHold::vfunc_4 (stateholddata.cpp:178-202): the data's skill row (the record's, or StateHoldData's 0x1312d1f
        // level 1), FUN_1417ccd50's m_bRiding (the held PC has a ridee), vfunc_31(false), FUN_140cfaf30; vfunc_5 shadow on
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        var shadow = new List<bool>(); sm.ShadowVisible = v => shadow.Add(v);
        var asked = new List<(int, int)>(); sm.HasSkillLevel = (sk, l) => { asked.Add((sk, l)); return true; };
        int keys = 0; sm.WeaponKeyChanged = () => keys++;
        sm.Spawn(); Run(sm, 0.5f);
        // a record of a hold on an npc: the record's skill and level, not riding
        shadow.Clear(); int clears = b.Clears;
        sm.Push(Rec(RemotePcStates.StateHold, 0, Vector3.Zero, Vector2.Zero, 0f, skill: 1234, hold: 4242, holdNode: "n", level: 3));
        Run(sm, 1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(asked, Is.EqualTo(new[] { (1234, 3) }));
        Assert.That(sm.HoldRiding, Is.False);
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Assert.That(b.Clears, Is.GreaterThan(clears));
        // the held actor gone: vfunc_5 turns the shadow on again
        b.Hold = default; shadow.Clear();
        Run(sm, 1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateJump));
        Assert.That(shadow, Does.Contain(true));
        // the cast's end on a PC with a ridee: StateHoldData's own skill, riding, and the weapon key moves with it
        b.Hold = NpcNode() with { Kind = HoldKind.Pc, HasRidee = true }; asked.Clear(); shadow.Clear();
        int k0 = keys;
        sm.Hold(77, "seat");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(asked, Is.EqualTo(new[] { (0x1312d1f, 1) }));
        Assert.That(sm.HoldRiding, Is.True);
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Assert.That(keys, Is.EqualTo(k0 + 1));
        // no row: the fallback, StateJump sub 0x22 (m_nFallbackState 6, m_nFallbackSub 0x22)
        b.Hold = default; Run(sm, 1f);
        sm.HasSkillLevel = (_, _) => false; b.Hold = NpcNode();
        sm.Hold(4242, "n");
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateJump, 0x22)));
    }

    [Test] public void HoldOnAGimbalEdgeKeepsTheRotation() {
        // ToEulerAnglesXYZ returns false at |y| >= pi/2 - 1e-3: vfunc_21 is not called, the position still follows
        var b = new Body { Hold = NpcNode() };
        b.Hold.NodeRow0 = new Vector3(0, 0, -1);
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        b.RotationZ = 12f;
        sm.Cast(10200001, false, Vector3.Zero, 12f, 4242, "n");
        sm.CastSequenceEnded();
        Run(sm, 0.1f);
        Assert.That(b.RotationZ, Is.EqualTo(12f).Within(1e-4));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
    }

    // a PC landed and idle, then a StateGrabTarget record (0x2b) held by 4242 at its "RHand00" node (m_n64, m_str70)
    static RemotePcStates Grabbed(Body b, string node = "RHand00") {
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.RotationZ = 12f;
        sm.Push(Rec(RemotePcStates.StateGrabTarget, 0, b.Position, Vector2.Zero, 0.05f, yaw: 12f, skill: 4242, anim: node));
        sm.Update(1 / 60f);
        return sm;
    }

    [Test] public void GrabRecordHoldsThePcOnTheGrabbersNode() {
        // StateDataGrabTarget::vfunc_2 (@0x141024300): m_nTarget = m_n64, m_strNode = m_str70; StateGrabTarget::vfunc_3
        // (@0x141024680): the PC turned by -z degrees of the node's ToEulerAnglesXYZ, put on its translation, STUN (0x28)
        // through PlayAnimationById (no restart)
        var b = new Body { Grab = NpcNode() };
        var sm = new RemotePcStates(b);
        var shadow = new List<bool>();
        sm.ShadowVisible = shadow.Add;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.RotationZ = 12f;
        sm.Push(Rec(RemotePcStates.StateGrabTarget, 0, b.Position, Vector2.Zero, 0.05f, yaw: 12f, skill: 4242, anim: "RHand00"));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateGrabTarget));
        Assert.That((sm.GrabTargetId, sm.GrabNode), Is.EqualTo((4242, "RHand00")));
        Assert.That(b.GrabAsked, Is.EqualTo((4242, "RHand00")));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        Assert.That(b.RotationZ, Is.EqualTo(30f).Within(1e-3));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActStun));
        Assert.That(b.Played.FindAll(a => a == RemotePcStates.ActStun), Has.Count.EqualTo(1));
        Assert.That(b.PlayLog.FindAll(p => p.action == RemotePcStates.ActStun).TrueForAll(p => !p.restart), Is.True);
        Assert.That(shadow, Is.EqualTo(new[] { false }));                 // vfunc_4: vfunc_31(false)
        // the node moves: the PC follows it, no gravity
        b.Grab.NodePosition = new Vector3(150, 200, 320);
        Run(sm, 1 / 60f);
        Assert.That(b.Position, Is.EqualTo(new Vector3(150, 200, 320)));
        // FUN_14171e860: a release from another grabber is not this one's (FUN_141024a30); its own goes to StateIdle and
        // vfunc_5 turns the shadow on and the rotation back (m_kDir)
        Assert.That(sm.Release(999), Is.False);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateGrabTarget));
        Assert.That(sm.Release(4242), Is.True);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(shadow, Is.EqualTo(new[] { false, true }));
        Assert.That(b.RotationZ, Is.EqualTo(12f).Within(1e-3));
        Assert.That(sm.Release(4242), Is.False);                          // not in 0x2b any more
    }

    [Test] public void FastAtan2IsTheEnginesPolynomial() {
        // efd::FastATan2 (EEMath.cpp:20-87): within 1e-5 of atan2, (0, 0) = 0, (0, -1) = +pi even for -0
        for (int i = 0; i < 720; i++)
        {
            float a = i * MathF.PI / 360f;
            float y = MathF.Sin(a) * 3f, x = MathF.Cos(a) * 3f;
            Assert.That(RemotePcStates.FastAtan2(y, x), Is.EqualTo(MathF.Atan2(y, x)).Within(2e-5f).Or.EqualTo(MathF.Atan2(y, x) + 2 * MathF.PI).Within(2e-5f), $"angle {i}");
        }
        Assert.That(RemotePcStates.FastAtan2(0f, 0f), Is.EqualTo(0f));
        Assert.That(RemotePcStates.FastAtan2(-0f, -1f), Is.EqualTo(MathF.PI));
        Assert.That(RemotePcStates.FastAtan2(0.5f, 0.5f), Is.EqualTo(0.9998660f - 0.3302995f + 0.1801410f - 0.0851330f + 0.0208351f).Within(1e-6f), "z = 1: the polynomial's own value");
        Assert.That(RemotePcStates.EulerXYZ(new Vector3(0, 0, -1), new Vector3(0, 1, 0), new Vector3(1, 0, 0), out var edge), Is.False);
        Assert.That(edge.Z, Is.EqualTo(0f));
    }

    [TestCase("gone"), TestCase("dead"), TestCase("stunned")]
    public void GrabberGoneDeadOrStunnedDropsThePc(string why) {
        // StateGrabTarget::vfunc_3: FUN_141bd1200 finds no grabber, IsDead, or FUN_1409709b0 (m_nStun) -> vfunc_59(5)
        var b = new Body { Grab = NpcNode() };
        var sm = Grabbed(b);
        Run(sm, 0.05f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateGrabTarget));
        if (why == "gone") b.Grab = default;
        else if (why == "dead") b.Grab.Dead = true;
        else b.Grab.Stunned = true;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFall));
    }

    [Test] public void GrabHitHoldsThePcOnTheGrabbersNode() {
        // PC::FUN_1416538d0 on another PC: vfunc_59(0x2b, StateDataGrabTarget{the record's owner, the nearest node}) from a
        // hit, as the record's entry does; the grab then runs StateGrabTarget::vfunc_3 and lets go on mode 7
        var b = new Body { Grab = NpcNode() };
        var sm = new RemotePcStates(b);
        var shadow = new List<bool>();
        sm.ShadowVisible = shadow.Add;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        sm.Grab(4242, "Head01");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateGrabTarget));
        Assert.That((sm.GrabTargetId, sm.GrabNode), Is.EqualTo((4242, "Head01")));
        Run(sm, 0.1f);
        Assert.That(b.GrabAsked, Is.EqualTo((4242, "Head01")));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActStun));
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Assert.That(sm.Release(4242), Is.True);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        // a later entry without the hit's data (the state machine's own 0x2b) goes to StateIdle: the data went with the hit
        sm.ChangeState(RemotePcStates.StateGrabTarget);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void GrabWithoutTheNodeLeavesThePc() {
        // vfunc_3: FUN_1416758a0 finds no node of that name: no vfunc_21, vfunc_19 or PlayAnimationById
        var b = new Body { Grab = NpcNode() };
        b.Grab.HasNode = false;
        var sm = Grabbed(b, "Bip01 Spine");
        var at = b.Position;
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateGrabTarget));
        Assert.That(b.Position, Is.EqualTo(at));
        Assert.That(b.Current, Is.Not.EqualTo(RemotePcStates.ActStun));
    }

    [TestCase(false), TestCase(true)]
    public void GrabRecordReadsTheGrabberAndNode(bool gms2) {
        // m_n64 (bit 0) and m_str70 (bit 3) on both wire layouts (StateSync.Read / ReadGms2)
        var s = new StateSync { State = RemotePcStates.StateGrabTarget, Animation = 9, Flags = StateSync.Flag.Flag1 | StateSync.Flag.Animation,
            Flag1Value = 2100013, AnimationName = "Head01", SyncNumber = 1 };
        var w = new ByteWriter();
        if (gms2) s.WriteGms2(w); else s.Write(w);
        var r = new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray());
        var rec = SyncRecord.From(gms2 ? StateSync.ReadGms2(r) : StateSync.Read(r));
        Assert.That((rec.State, rec.SkillId, rec.GrabNode), Is.EqualTo((RemotePcStates.StateGrabTarget, 2100013, "Head01")));
    }

    static HoldTarget PcSeat(bool seat = true) => new HoldTarget {
        Kind = HoldKind.Pc, HasNode = true, NodePosition = new Vector3(1, 2, 3), NodeRow0 = new Vector3(1, 0, 0),
        HasSeat = seat, SeatPosition = new Vector3(100, 200, 300), SeatRow0 = new Vector3(0, -1, 0),
        RideeState = RemotePcStates.StateWalk, RideeSub = 0x17, RideeAnimSpeed = 1.5f,
        Seat = new RiderSequences("pc", "idle", "run", "jump", "spIdle", "spRun", "spJump"),
    };

    [Test] public void HoldOnAPcsMountSitsOnTheSeatAndPlaysItsSequence() {
        // vfunc_3: Ridee::FUN_1417083a0 puts the passenger on the seat, z = atan2(m01, m00) * -57.2957764 (row 0 (0, -1, 0):
        // -90 deg -> 90); vfunc_9: walk sub 0x17 plays the seat's SP run
        var b = new Body { Hold = PcSeat() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateHold, 0, Vector3.Zero, Vector2.Zero, 0.05f, hold: 777, holdNode: "Ride_B"));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
        Assert.That(b.RotationZ, Is.EqualTo(90f).Within(1e-3));
        Assert.That(b.Sequences[^1], Is.EqualTo("spRun"));
    }

    // efd::Matrix3's MakeXRotation / MakeYRotation / MakeZRotation (Matrix3_Win32.cpp:76-126) and their product X * (Y * Z)
    // (FromEulerAnglesXYZ, :1146-1154), as rows: written out here so the test does not lean on the code under test
    static (Vector3, Vector3, Vector3) GbRot(float x, float y, float z) {
        static float[,] Mul(float[,] a, float[,] b) {
            var m = new float[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) m[i, j] += a[i, k] * b[k, j];
            return m;
        }
        float sx = MathF.Sin(x), cx = MathF.Cos(x), sy = MathF.Sin(y), cy = MathF.Cos(y), sz = MathF.Sin(z), cz = MathF.Cos(z);
        var rx = new float[,] { { 1, 0, 0 }, { 0, cx, sx }, { 0, -sx, cx } };
        var ry = new float[,] { { cy, 0, -sy }, { 0, 1, 0 }, { sy, 0, cy } };
        var rz = new float[,] { { cz, sz, 0 }, { -sz, cz, 0 }, { 0, 0, 1 } };
        var m = Mul(rx, Mul(ry, rz));
        return (new Vector3(m[0, 0], m[0, 1], m[0, 2]), new Vector3(m[1, 0], m[1, 1], m[1, 2]), new Vector3(m[2, 0], m[2, 1], m[2, 2]));
    }

    // an npc node tilted by x 0.3, y 0.2, z -0.5 rad: vfunc_21 gets (0.3, 0.2, -0.5) * -57.2957764 degrees
    static HoldTarget TiltedNode() {
        var t = NpcNode();
        (t.NodeRow0, t.NodeRow1, t.NodeRow2) = GbRot(0.3f, 0.2f, -0.5f);
        return t;
    }
    static readonly Vector3 TiltedAngles = new Vector3(0.3f, 0.2f, -0.5f) * -57.2957764f;

    static void AssertAngles(Vector3 got, Vector3 want) {
        Assert.That(got.X, Is.EqualTo(want.X).Within(1e-2), "x");
        Assert.That(got.Y, Is.EqualTo(want.Y).Within(1e-2), "y");
        Assert.That(got.Z, Is.EqualTo(want.Z).Within(1e-2), "z");
    }

    [TestCase("grab")]
    [TestCase("hold")]
    [TestCase("cast")]
    public void ANodePlacementTurnsTheRemotePcByAllThreeAngles(string path) {
        // StateGrabTarget::vfunc_3 (statedatagrabtarget.cpp:134-139), StateHold::vfunc_3 (stateholddata.cpp:233-238) and
        // StateSkill::FUN_1417efbe0 (stateskill.cpp:3203-3209): ToEulerAnglesXYZ(x, y, z), each times -57.2957764, into
        // vfunc_21; the x and y angles reach the body too (the old port kept only z)
        var b = new Body { Grab = TiltedNode(), Hold = TiltedNode() };
        RemotePcStates sm;
        if (path == "grab") sm = Grabbed(b);
        else {
            sm = new RemotePcStates(b);
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10700252, false, new Vector3(40, 0, 0), 0f, 4242, "Bip01 Spine", move: new CastMove(0, 0, 300f, 30f, 0, false, false, default));
            if (path == "hold") sm.CastSequenceEnded();
        }
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(path switch { "grab" => RemotePcStates.StateGrabTarget, "hold" => RemotePcStates.StateHold, _ => RemotePcStates.StateSkill }));
        Assert.That(b.Angles, Is.Not.Empty, "vfunc_21 with the three angles");
        AssertAngles(b.Angles[^1], TiltedAngles);
        Assert.That(b.RotationZ, Is.EqualTo(TiltedAngles.Z).Within(1e-2));
    }

    [Test] public void APcSeatTurnsThePassengerByAllThreeAngles() {
        // Ridee::FUN_1417083a0 (ridee.cpp:1275-1290): FUN_140a0b1f0 (beameffect.cpp:223-229) of the seat rotation, all three
        // angles times -57.295776, into vfunc_21
        var hold = PcSeat();
        (hold.SeatRow0, hold.SeatRow1, hold.SeatRow2) = GbRot(-0.25f, 0.1f, 1.2f);
        var b = new Body { Hold = hold };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateHold, 0, Vector3.Zero, Vector2.Zero, 0.05f, hold: 777, holdNode: "Ride_B"));
        sm.Update(1 / 60f);
        Run(sm, 0.1f);
        Assert.That(b.Angles, Is.Not.Empty);
        AssertAngles(b.Angles[^1], new Vector3(-0.25f, 0.1f, 1.2f) * -57.295776f);
    }

    [Test] public void EulerXYZRoundTripsThroughFromEulerXYZ() {
        // ToEulerAnglesXYZ (Matrix3_Win32.cpp:938-973) inverts FromEulerAnglesXYZ (:1146-1154) inside the unique range; at
        // the edge it says false with z 0 and x from m[1][0], m[1][1]
        foreach (var a in new[] { new Vector3(0.3f, 0.2f, -0.5f), new Vector3(-1.2f, 1.1f, 2.9f), new Vector3(0, 0, 0.7f) }) {
            var rows = GbRot(a.X, a.Y, a.Z);
            Assert.That(RemotePcStates.FromEulerXYZ(a), Is.EqualTo(rows).Using<(Vector3, Vector3, Vector3)>((p, q) =>
                Vector3.Distance(p.Item1, q.Item1) < 1e-5f && Vector3.Distance(p.Item2, q.Item2) < 1e-5f && Vector3.Distance(p.Item3, q.Item3) < 1e-5f));
            Assert.That(RemotePcStates.EulerXYZ(rows.Item1, rows.Item2, rows.Item3, out var back), Is.True);
            Assert.That(Vector3.Distance(back, a), Is.LessThan(1e-4f));
        }
        var edge = GbRot(0.4f, MathF.PI / 2, 0.3f);
        Assert.That(RemotePcStates.EulerXYZ(edge.Item1, edge.Item2, edge.Item3, out var e), Is.False);
        Assert.That(e.Z, Is.EqualTo(0f));
        Assert.That(e.X, Is.EqualTo(RemotePcStates.FastAtan2(edge.Item2.X, edge.Item2.Y)).Within(1e-6), "y = -asin(m[0][2]) = +pi/2: the outer else");
        var low = GbRot(0.4f, -MathF.PI / 2, 0.3f);
        Assert.That(RemotePcStates.EulerXYZ(low.Item1, low.Item2, low.Item3, out var l), Is.False);
        Assert.That(l.X, Is.EqualTo(-RemotePcStates.FastAtan2(low.Item2.X, low.Item2.Y)).Within(1e-6), "y = -pi/2: the inner else negates");
    }

    [Test] public void HoldOnAPcWithoutASeatStaysPut() {
        // vfunc_3 / vfunc_9 return for a PC without a ridee, data or seat model: no move, no sequence, no fallback
        var b = new Body { Hold = PcSeat(seat: false) };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        b.Position = new Vector3(5, 6, 7);
        sm.Push(Rec(RemotePcStates.StateHold, 0, new Vector3(5, 6, 7), Vector2.Zero, 0.05f, hold: 777, holdNode: "Ride_B"));
        int seqs = b.Sequences.Count;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(b.Position, Is.EqualTo(new Vector3(5, 6, 7)));
        Assert.That(b.Sequences.Count, Is.EqualTo(seqs));
    }

    [Test] public void SeatOnAGimbalEdgeTurnsToZero() {
        // FUN_140a0b1f0 applies the angles whether unique or not: the non-unique branch sets z = 0
        Assert.That(RemotePcStates.EulerZ(new Vector3(0, 0, -1), out float z), Is.False);
        Assert.That(z, Is.EqualTo(0f));
        var b = new Body { Hold = PcSeat() with { SeatRow0 = new Vector3(0, 0, 1) } };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        b.RotationZ = 33f;
        sm.Push(Rec(RemotePcStates.StateHold, 0, Vector3.Zero, Vector2.Zero, 0.05f, hold: 777, holdNode: "Ride_B", yaw: 33f));
        sm.Update(1 / 60f);
        Assert.That(b.RotationZ, Is.EqualTo(0f).Within(1e-4));
    }

    [Test] public void HoldWithoutTheActorOrNodeFallsBackToTheJump() {
        // StateHold::ChangeState: no actor, no node or a dead actor -> vfunc_59(6, 0, 0x22, 0)
        foreach (var t in new[] { default, NpcNode() with { HasNode = false }, NpcNode() with { Dead = true } }) {
            var b = new Body { Hold = t };
            var sm = new RemotePcStates(b);
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10200001, false, Vector3.Zero, 0f, 4242, "n");
            sm.CastSequenceEnded();
            var seen = new List<(int, int)>();
            sm.StateChanged = st => seen.Add((st, sm.Sub));
            sm.Update(1 / 60f);
            Assert.That(seen, Has.Member((RemotePcStates.StateJump, 0x22)), $"{t.Kind} node {t.HasNode} dead {t.Dead}");
            Assert.That(sm.Cur, Is.Not.EqualTo(RemotePcStates.StateHold));
        }
    }

    [Test] public void HoldRecordEntersHoldWithItsTarget() {
        // StateSyncObject::vfunc_2's optional bit 5 (m_n90, m_str98) -> StateHoldData::vfunc_2
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateHold, 0, Vector3.Zero, Vector2.Zero, 0.05f, hold: 777, holdNode: "Dummy01"));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHold));
        Assert.That(sm.HoldTargetId, Is.EqualTo(777)); Assert.That(sm.HoldNode, Is.EqualTo("Dummy01"));
        Assert.That(b.Position, Is.EqualTo(new Vector3(100, 200, 300)));
    }

    [Test] public void HoldPlaysTheNpcsSequenceAndLeavesWithItsRotation() {
        // vfunc_9: npc 0xa7e02a "Ride_Idle_U", 0xadf341 "Idle_A"; vfunc_5 turns back to the rotation kept on entry
        foreach (var (npc, seq) in new[] { (0xa7e02a, "Ride_Idle_U"), (0xadf341, "Idle_A"), (0xadf342, "Idle_A") }) {
            var b = new Body { Hold = NpcNode(npc) };
            var sm = new RemotePcStates(b);
            sm.Spawn(); Run(sm, 0.5f);
            b.RotationZ = 45f;
            sm.Cast(10200001, false, Vector3.Zero, 45f, 4242, "n");
            sm.CastSequenceEnded();
            Run(sm, 0.2f);
            Assert.That(b.Sequences, Is.EqualTo(new[] { seq }));
            Assert.That(b.RotationZ, Is.EqualTo(30f).Within(1e-3));
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0.05f, yaw: 45f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.Not.EqualTo(RemotePcStates.StateHold));
        }
    }

    [Test] public void CancelledCastHoldingAnActorGoesToIdle() {
        // OnSkillCancel -> State::vfunc_7(1): StateIdle, not the hold
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, 4242, "n");
        sm.CancelSkill();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void HoldAllocatesNothingPerFrame() {
        var b = new Body { Hold = NpcNode() };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, false, Vector3.Zero, 0f, 4242, "n");
        sm.CastSequenceEnded();
        for (int i = 0; i < 60; i++) sm.Update(1 / 60f);
        b.Moves.Capacity = b.Moves.Count + 3500; b.MoveFlags.Capacity = b.MoveFlags.Count + 3500;   // the double's own logs: 5 windows of 600 moves
        b.Angles.Capacity = b.Angles.Count + 3500;                                                  // and its vfunc_21 log
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 600; i++) sm.Update(1 / 60f); }), Is.LessThan(256));
    }

    [Test] public void UpdateAllocatesNothingPerFrame() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(2, 0x18, Vector3.Zero, new Vector2(0, 1), 0f));
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        b.Moves.Capacity = b.Moves.Count + 3500; b.MoveFlags.Capacity = b.MoveFlags.Count + 3500;   // the double's own logs: 5 windows of 600 moves
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 600; i++) sm.Update(1 / 60f); }), Is.LessThan(256));
    }

    [Test] public void UserStateTwelveEntersTheDeathStateWithoutTheFlag() {
        // OnUserState (scenestategame.cpp:5759-5771): vfunc_59(12) first, so PC::vfunc_137 finds state 0xc and returns
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(sm.UserState(12, 0, 100), Is.False);
        Assert.That(sm.Cur, Is.EqualTo(0xc));
        Assert.That(sm.Dead, Is.False);
    }

    [Test] public void DeadUserSetsTheFlagOnlyWithNoHealthOutsideTheDeathState() {
        // PC::vfunc_137 (pc.cpp:4593-4607): GetCurStateId() != 0xc and FUN_141670a00(4) == 0
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(sm.Die(5), Is.False);
        Assert.That(sm.Dead, Is.False);
        Assert.That(sm.Die(0), Is.True);
        Assert.That(sm.Dead, Is.True);
        var inDeath = new RemotePcStates(new Body());
        inDeath.ChangeState(0xc);
        Assert.That(inDeath.Die(0), Is.False);
        Assert.That(inDeath.Dead, Is.False);
    }

    [Test] public void ADeadPcTakesOnlyTheDeathRevivalAndObserverStates() {
        // PC::vfunc_124 (pc.cpp:1198-1205): dead, or alive with no health under a max, lets only 0xc / 0x18 / 0x3f through
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.1f);
        sm.SetDead(true);
        sm.UserState(RemotePcStates.StateWalk, 50, 100);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateLand));
        sm.UserState(0x18, 50, 100);
        Assert.That(sm.Cur, Is.EqualTo(0x18));
        // OnRevival (scenestategame.cpp:7398): FUN_14166ce50(0), then states pass again
        sm.SetDead(false);
        sm.UserState(RemotePcStates.StateIdle, 50, 100);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        // alive with no health and a max: still held; no max health (FUN_141670a30(4) <= 0): let through
        sm.UserState(RemotePcStates.StateWalk, 0, 100);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        sm.UserState(RemotePcStates.StateWalk, 0, 0);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateWalk));
    }

    [Test] public void AMountedPcPassesServerStatesToItsRidee() {
        // PCBase::vfunc_59 (pcbase.cpp:1097-1111): in StateRide with m_spB10 the state goes to the ridee; OnUserState 12
        // then runs vfunc_137 on the rider, which is not in the death state, so its dead flag is set. The ridee's manager
        // registers only its own ids (ridee.cpp:365-374), so the death state 0xc leaves the mount where it was
        var rider = new RemotePcStates(new Body());
        var ridee = new RemotePcStates(new Body(), ridee: true);
        rider.Spawn(); ridee.Spawn();
        rider.RideOn(ridee, 100, 100);
        Assert.That((rider.Cur, rider.Ridee), Is.EqualTo((RemotePcStates.StateRide, ridee)));
        rider.UserState(RemotePcStates.StateWalk, 100, 100);
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateWalk)));
        Assert.That(rider.UserState(RemotePcStates.StateDead, 0, 100), Is.True);
        Assert.That((rider.Cur, ridee.Cur, rider.Dead), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateWalk, true)));
        // vfunc_121: m_spB10 cleared first, then vfunc_59(1) through vfunc_124, which a dead pc refuses
        rider.RideOff(true, 0, 100);
        Assert.That((rider.Cur, rider.Ridee), Is.EqualTo((RemotePcStates.StateRide, (RemotePcStates)null)));
    }

    [Test] public void AMountTakesOnlyTheStatesItsOwnManagerRegisters() {
        // Ridee's constructor (ridee.cpp:365-374) registers 1, 2, 4, 5, 6, 0x10, 0x1b, 0x16, 0x35 and 0x46; CStateManager::
        // ChangeState returns at its lookup for any other id (statemanager.cpp:295). Whole list: every id a server state can
        // carry (one byte) goes to the rider, which keeps StateRide, and the mount enters it only when it registered it.
        // (CStateManager's own StateNone, 0, is registered too.)
        var own = new[] { 0, 1, 2, 4, 5, 6, 0x10, 0x16, 0x1b, 0x35, 0x46 };
        Assert.That(RemotePcStates.RideeStates, Is.EquivalentTo(own));
        int taken = 0, ignored = 0;
        for (int id = 0; id < 256; id++) {
            var rider = new RemotePcStates(new Body());
            var ridee = new RemotePcStates(new Body(), ridee: true);
            rider.Spawn(); ridee.Spawn();
            rider.RideOn(ridee, 100, 100);
            int before = ridee.Cur;
            var entered = new List<int>();
            ridee.StateChanged = entered.Add;
            rider.ServerState(id, 100, 100);
            Assert.That(rider.Cur, Is.EqualTo(RemotePcStates.StateRide), $"state {id:x}: the rider keeps its own state");
            // StateTriggerFollowNpc::vfunc_4 (stateemotionidle.cpp:490-507): no npc of the id -> StateIdle right after the enter
            if (id == RemotePcStates.StateTriggerFollowNpc) { Assert.That((entered.Contains(id), ridee.Cur), Is.EqualTo((true, RemotePcStates.StateIdle))); taken++; }
            else if (Array.IndexOf(own, id) >= 0) { Assert.That(ridee.Cur, Is.EqualTo(id), $"state {id:x}"); taken++; }
            else { Assert.That(ridee.Cur, Is.EqualTo(before), $"state {id:x}: not registered"); ignored++; }
        }
        Assert.That((taken, ignored), Is.EqualTo((own.Length, 256 - own.Length)));
    }

    [Test] public void ARidingPcsSyncRecordGoesToItsRidee() {
        // CStateManager::FUN_1417dc4c0 ends with pActor->vfunc_59(record state, data, sub, force) (statemanager.cpp:637),
        // and PCBase::vfunc_59 (pcbase.cpp:1107-1110) hands it to the ridee of a PC in StateRide: a walk record queued for
        // a riding PC walks the mount and leaves the rider seated; a record of an id the ridee did not register (3,
        // ridee.cpp:365-374) changes neither
        var rider = new RemotePcStates(new Body());
        var ridee = new RemotePcStates(new Body(), ridee: true);
        rider.Spawn(); ridee.Spawn();
        rider.RideOn(ridee, 100, 100);
        ridee.ChangeState(RemotePcStates.StateIdle);
        rider.Push(Rec(2, 0x18, Vector3.Zero, new Vector2(0, 1), 0.05f));
        rider.Update(1 / 60f);
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateWalk)));
        Assert.That(ridee.Sub, Is.EqualTo(0x18));
        rider.Push(Rec(3, 0, Vector3.Zero, Vector2.Zero, 0.05f));
        rider.Push(Rec(3, 0, Vector3.Zero, Vector2.Zero, 0.05f));
        Run(rider, 0.1f);
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateWalk)));
    }

    [Test] public void AMountsWalkSentAsTheRidersStateStillWalks() {
        // a server that writes a mount's walk (2) as 0x21 before it passes the record on: the mount plays the walk as from the
        // record itself, also from an early copy, and a rider's own 0x21 record stays what it is
        (int, int, Vector3, int) Play(int state, bool early) {
            var body = new Body();
            var ridee = new RemotePcStates(body, ridee: true);
            ridee.Spawn(); ridee.ChangeState(RemotePcStates.StateIdle);
            var rec = Rec(state, 0x18, new Vector3(30, 0, 0), new Vector2(0, -1), 0.1f);
            if (early) ridee.ReceiveEarly(rec); else ridee.Receive(rec);
            for (int i = 0; i < 3; i++) ridee.Update(1 / 60f);
            return (ridee.Cur, ridee.Sub, body.Position, ridee.Snaps);
        }
        foreach (bool early in new[] { false, true }) {
            var walk = Play(RemotePcStates.StateWalk, early);
            Assert.That((walk.Item1, walk.Item2, walk.Item4), Is.EqualTo((RemotePcStates.StateWalk, 0x18, 0)));
            Assert.That(Play(RemotePcStates.StateRide, early), Is.EqualTo(walk), $"early {early}");
        }
        var rider = Rec(RemotePcStates.StateRide, 0, default, default, 0.1f);
        new RemotePcStates(new Body()).Receive(rider);
        Assert.That(rider.State, Is.EqualTo(RemotePcStates.StateRide));
    }

    [Test] public void ARideesRunXWalkMovesAtItsRideSpeedAndPlaysTheRowsRunXMotion() {
        // StateWalk::vfunc_3 sub 0x17: a ridee's FUN_141671960(Ridee::GetRideSpeed) (statewalk.cpp:178-203), not the run speed
        // of sub 0x18; StateWalk::vfunc_9 sub 0x17: key 0x1f (statewalk.cpp:355-356), Ridee::vfunc_123 the row's runXMotion
        var b = new Body();
        var sm = new RemotePcStates(b, ridee: true);
        sm.Spawn(); Run(sm, 0.1f);
        sm.ChangeState(RemotePcStates.StateIdle);
        var start = b.Position;
        sm.Push(Rec(2, 0x17, start, new Vector2(0, 1), 0f));
        Run(sm, 1f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateWalk, 0x17)));
        Assert.That((b.Position - start).Length(), Is.EqualTo(520f).Within(520f / 60f + 0.5f));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActRunX));
        Assert.That(b.Played, Does.Not.Contain(RemotePcStates.ActRun));
        // the plain run (sub 0x18) is still GetRunSpeed's and the run sequence
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f));
        var p0 = b.Position; Run(sm, 1f);
        Assert.That((b.Position - p0).Length(), Is.EqualTo(350f).Within(350f / 60f + 0.5f));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActRun));
    }

    [Test] public void ARideesLandingRecordEntersStateLand() {
        // CSceneStateGame::OnRideSync gives the record to the ridee (scenestategame.cpp:2472-2482), Ridee::vfunc_114 queues it
        // (ridee.cpp:898-903) and its branch of FUN_1417db550 applies state 4 (statemanager.cpp:433-451): only a PC's manager
        // drops it (statemanager.cpp:400)
        var b = new Body();
        var sm = new RemotePcStates(b, ridee: true);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        b.Effects.Clear();
        var pos = new Vector3(400, 300, b.Position.Z);
        sm.Push(Rec(4, 0, pos, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateLand));
        Assert.That(b.Position, Is.EqualTo(pos));
        Assert.That(b.Effects, Is.EqualTo(new[] { ("land", "default") }));
        // a PC's manager still drops it
        var pb = new Body();
        var pcs = new RemotePcStates(pb);
        pcs.Spawn(); Run(pcs, 0.1f);
        pcs.SequenceEnded(RemotePcStates.ActJumpLand);
        var before = pb.Position;
        pcs.Push(Rec(4, 0, pos, Vector2.Zero, 0f));
        pcs.Update(1 / 60f);
        Assert.That((pcs.Cur, pb.Position), Is.EqualTo((RemotePcStates.StateIdle, before)));
    }

    [Test] public void ARideeInTheSkillStateDropsAnotherSkillsAndAChargingSkillsRecords() {
        // the ridee's branch of FUN_1417db550 applies a record only when neither the ridee nor the record is in StateSkill
        // (statemanager.cpp:438): the PC branch's other-skill and charging-skill exceptions (:403-421) are not in it
        var b = new Body();
        var sm = new RemotePcStates(b, ridee: true);
        sm.Spawn(); Run(sm, 0.5f);
        sm.Cast(10200001, true, new Vector3(40, 0, 0), 0f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSkill));
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0f, skill: 10200011));
        sm.Update(1 / 60f);
        sm.Push(Rec(RemotePcStates.StateJump, 0x21, new Vector3(300, 0, 0), Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That((sm.Cur, b.Position), Is.EqualTo((RemotePcStates.StateSkill, new Vector3(40, 0, 0))));
    }

    [Test] public void ARidingPcsCastEntersTheMountsStateSkill() {
        // PlayCastStartEffect's vfunc_59(0x10) (stateskill.cpp:1825-1827) is PCBase::vfunc_59 (pcbase.cpp:1107-1110): a PC in
        // StateRide with a ridee hands it to the ridee, whose manager registers 0x10 (ridee.cpp:365-374). The mount enters
        // StateSkill with the record (Ridee::vfunc_103 is the rider's, ridee.cpp:1000-1006) and the rider stays seated; the
        // last motion's end takes the mount to StateIdle (FUN_1417ee120), the rider still in StateRide
        var riderBody = new Body();
        var mountBody = new Body();
        var rider = new RemotePcStates(riderBody);
        var ridee = new RemotePcStates(mountBody, ridee: true);
        rider.Spawn(); ridee.Spawn();
        rider.RideOn(ridee, 100, 100);
        ridee.ChangeState(RemotePcStates.StateIdle);
        Assert.That(rider.CastOwner, Is.SameAs(ridee));
        var at = new Vector3(10, 20, 30);
        rider.Cast(99910041, false, at, 90f);
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateSkill)));
        Assert.That((rider.SkillId, ridee.SkillId), Is.EqualTo((0, 99910041)));
        Assert.That(mountBody.Position, Is.EqualTo(at), "the mount takes the record's position (StateSkill::vfunc_4 :437)");
        ridee.CastSequenceEnded();
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateIdle)));
        // off the mount the PC's own manager takes the cast again
        rider.RideOff(true, 100, 100);
        Assert.That(rider.CastOwner, Is.SameAs(rider));
        rider.Cast(10200001, false, at, 0f);
        Assert.That(rider.Cur, Is.EqualTo(RemotePcStates.StateSkill));
    }

    [Test] public void ADeadPcStaysOutOfTheRideAndALivingOneGetsOff() {
        // FieldAddUser with no health and a ride: Ridee::vfunc_10's vfunc_59(0x21) is refused by PC::vfunc_124
        var rider = new RemotePcStates(new Body());
        var ridee = new RemotePcStates(new Body());
        rider.Spawn();
        rider.SetDead(true);
        rider.RideOn(ridee, 0, 100);
        Assert.That((rider.Cur, rider.Ridee), Is.EqualTo((RemotePcStates.StateFall, ridee)));
        var live = new RemotePcStates(new Body());
        live.Spawn();
        live.RideOn(ridee, 50, 100);
        live.RideOff(false, 50, 100);
        Assert.That((live.Cur, live.Ridee), Is.EqualTo((RemotePcStates.StateFall, (RemotePcStates)null)));
        live.RideOn(ridee, 50, 100);
        live.RideOff(true, 50, 100);
        Assert.That(live.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    // ---- StateStun (0x12) ----------------------------------------------------------------------------------------------

    static Emo StunBody() {
        var e = new Emo();
        foreach (var n in new[] { "Down_A", "Down_B" }) e.Seqs[n] = (0.5, false);
        foreach (var n in new[] { "Down_Idle_A", "Down_Idle_B" }) e.Seqs[n] = (1.0, true);
        foreach (var n in new[] { "Stnd_Up_A", "Stnd_Up_B", "Snare_A" }) e.Seqs[n] = (0.4, false);
        e.Seqs["Stun_A"] = (1.2, true);
        return e;
    }

    [Test] public void ServerStunLiesDownThenStandsUp() {
        // OnUserState 0x12 (no StateStunData, sub 0): StateStun::vfunc_4 (statestun.cpp:92-110) draws the A or B lie set and plays
        // its phase 0 (Down_A / Down_B), then the "Stun" face (:112); with no stun buff its frame (:143-156) stands up once
        // (Stnd_Up), whose EndOfSequence (:167-170) enters StateIdle
        var b = new Body(); var e = StunBody();
        var sm = new RemotePcStates(b) { Emotion = e };
        sm.UserState(RemotePcStates.StateStun, 100, 100);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun));
        Assert.That(e.Played.Count, Is.EqualTo(1), "the stun state played its lie-down sequence");
        string set = e.Played[0].seq[^1..];
        Assert.That(e.Played[0], Is.EqualTo(("Down_" + set, false)));
        Assert.That(e.Faces, Is.EqualTo(new[] { "Stun" }));
        sm.Update(1 / 60f);
        Assert.That(e.Played[^1], Is.EqualTo(("Stnd_Up_" + set, false)), "no buff stuns it: it stands up");
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun));
        Run(sm, 0.2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), "the stand-up's end enters StateIdle");
    }

    [Test] public void BuffStunHoldsUntilTheListLetsGo() {
        // AdditionalCliList::FUN_1409713b0 (additionalcli_2.cpp:829-831): vfunc_59(0x12, StateStunData(1), 0x40); the plain set
        // plays Stun_A; a later entry of the running state only sets the sub (State::vfunc_25); StateStun refuses records
        // (vfunc_32) and stays while the list keeps the stun (:127); once it lets go sub 0x40 enters StateIdle (:131-137)
        var b = new Body(); var e = StunBody();
        bool stunned = true;
        var sm = new RemotePcStates(b) { Emotion = e, Stunned = () => stunned };
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(sm.BuffStun(1, StunState.SubPlain, "", 100, 100), Is.True);
        Assert.That((sm.Cur, sm.Sub, sm.Stun.Kind), Is.EqualTo((RemotePcStates.StateStun, StunState.SubPlain, 1)));
        Assert.That(e.Played, Is.EqualTo(new[] { ("Stun_A", false) }));
        Assert.That(sm.BuffStun(1, StunState.SubPlain, "", 100, 100), Is.False, "the running state only takes the sub");
        Assert.That(e.Played.Count, Is.EqualTo(1));
        sm.Push(Rec(2, 0x18, new Vector3(300, 0, 0), new Vector2(0, 1), 0.05f));
        Run(sm, 1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun), "a walk record does not move a stunned pc out");
        stunned = false;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void BuffStunPausesTheBodyForStun3AndRefusesTheDead() {
        // stun 3: sub 0x41 pauses the body (FUN_14123d7a0("stun", 1), statestun.cpp:99-102) and plays nothing; leaving lets it
        // play on (:139-141, :118); PC::vfunc_124 refuses the state for a pc without health (pc.cpp:1198-1205)
        var b = new Body(); var e = StunBody();
        bool stunned = true; var pauses = new List<bool>();
        var sm = new RemotePcStates(b) { Emotion = e, Stunned = () => stunned, StunPaused = pauses.Add };
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(sm.BuffStun(3, StunState.BuffSub(3, true, false), "", 100, 100), Is.True);
        Assert.That((sm.Sub, e.Played.Count), Is.EqualTo((StunState.SubPause, 0)));
        Assert.That(pauses, Is.EqualTo(new[] { true }));
        stunned = false;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(pauses, Is.EqualTo(new[] { true, false }));
        var dead = new RemotePcStates(new Body()) { Emotion = StunBody() };
        dead.ChangeState(RemotePcStates.StateIdle);
        Assert.That(dead.BuffStun(1, StunState.SubPlain, "", 0, 100), Is.False);
        Assert.That(dead.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void BuffStunOnARidingPcChangesNeitherItNorItsMount() {
        // PCBase::vfunc_59 (pcbase.cpp:1107-1110) hands the stun buff's vfunc_59(0x12, ...) to the ridee, whose manager registers
        // no StateStun (ridee.cpp:365-374): ChangeState returns at its lookup (statemanager.cpp:295)
        var rider = new RemotePcStates(new Body()) { Emotion = StunBody(), Stunned = static () => true };
        var ridee = new RemotePcStates(new Body()) { Emotion = StunBody() };
        rider.Spawn(); ridee.Spawn();
        rider.RideOn(ridee, 100, 100);
        ridee.ChangeState(RemotePcStates.StateWalk);
        Assert.That(rider.BuffStun(1, StunState.SubPlain, "", 100, 100), Is.False);
        Assert.That((rider.Cur, ridee.Cur), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateWalk)));
    }

    [Test] public void StunnedFramesAllocateNothing() {
        // the stun buff enters each frame (FUN_1409713b0 runs from every list Update) and StateStun's frame reads the latch:
        // no allocation per frame per pc
        var b = new Body(); var e = StunBody();
        var sm = new RemotePcStates(b) { Emotion = e, Stunned = static () => true };
        sm.ChangeState(RemotePcStates.StateIdle);
        sm.BuffStun(1, StunState.SubPlain, "", 100, 100);
        for (int i = 0; i < 10; i++) { sm.Update(1 / 60f); sm.BuffStun(1, StunState.SubPlain, "", 100, 100); }
        b.Moves.Capacity = b.Moves.Count + 3000; b.MoveFlags.Capacity = b.MoveFlags.Count + 3000;
        long bytes = Alloc.Least(() => { for (int i = 0; i < 300; i++) { sm.Update(1 / 60f); sm.BuffStun(1, StunState.SubPlain, "", 100, 100); } });
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun));
        Assert.That(bytes, Is.Zero, "bytes over 300 stunned frames");
    }

    [Test] public void ALoopingStunSequenceEndsEachPass() {
        // EndOfSequence is the sequence's "end" text key (NiActorManager.cpp:1079-1093), which a LOOP kf throws once per pass
        // (NiControllerSequence.cpp:542-583). Sub 0x46 plays the buff's animation again from its start at each end
        // (statestun.cpp:188-192); 0x42 enters StateIdle at each end (:166-171) and the buff, still on, enters it again in the
        // same frame (its list updates after the state, pcbase.cpp:3730/3742)
        const float Dt = 1 / 60f;
        var e = StunBody();
        e.Seqs["Dance_A"] = (1.0, true);
        e.Seqs["Snare_A"] = (1.0, true);
        var sm = new RemotePcStates(new Body()) { Emotion = e, Stunned = static () => true };
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(sm.BuffStun(99, StunState.SubOwnAnimation, "Dance_A", 100, 100), Is.True);
        var restarts = new List<double>();
        int plays = sm.Stun.Plays;
        for (int f = 1; f <= 150; f++) {
            sm.Update(Dt);
            sm.BuffStun(99, StunState.SubOwnAnimation, "Dance_A", 100, 100);
            if (sm.Stun.Plays != plays) { restarts.Add(f * Dt); plays = sm.Stun.Plays; }
        }
        Assert.That(restarts, Has.Count.EqualTo(2), "a restart per pass in 2.5 s");
        Assert.That(restarts[0], Is.EqualTo(1.0).Within(Dt));
        Assert.That(restarts[1], Is.EqualTo(2.0).Within(2 * Dt));
        Assert.That(e.Played, Is.EqualTo(new[] { ("Dance_A", false), ("Dance_A", true), ("Dance_A", true) }));

        var snare = new RemotePcStates(new Body()) { Emotion = e, Stunned = static () => true };
        snare.ChangeState(RemotePcStates.StateIdle);
        e.Played.Clear();
        Assert.That(snare.BuffStun(4, StunState.SubSnare, "", 100, 100), Is.True);
        var ends = new List<double>();
        for (int f = 1; f <= 150; f++) {
            snare.Update(Dt);
            bool ended = snare.Cur == RemotePcStates.StateIdle;
            if (ended) ends.Add(f * Dt);
            Assert.That(snare.BuffStun(4, StunState.SubSnare, "", 100, 100), Is.EqualTo(ended), $"frame {f}: entered again only after an end");
            Assert.That(snare.Cur, Is.EqualTo(RemotePcStates.StateStun), $"frame {f}: the buff holds it at the frame's end");
        }
        Assert.That(ends, Has.Count.EqualTo(2), "an end per pass in 2.5 s");
        Assert.That(ends[0], Is.EqualTo(1.0).Within(Dt));
        Assert.That(ends[1], Is.EqualTo(2.0).Within(2 * Dt));
    }

    [Test] public void AStunPhaseTheBodyLacksTakesTheEndOfTheSequenceTheBodyPlaysOn() {
        // StateStun's PlayAnimation of a phase the body lacks starts nothing (the body plays on), and the "end" key of the
        // sequence it plays on, whichever state played it, is StateStun's EndOfSequence too (CStateManager::OnEndOfSequence,
        // statemanager.cpp:510-514): the vomit sub (0x43, phase Vomit_A) enters StateIdle at it (statestun.cpp:166-171) and
        // the buff, still on, enters it again in the same frame
        const float Dt = 1 / 60f;
        var e = StunBody();                          // no Vomit_A
        var sm = new RemotePcStates(new Body()) { Emotion = e, Stunned = static () => true };
        sm.ChangeState(RemotePcStates.StateIdle);
        sm.BodySequenceBegun(0, 0.8, 0.8, true, 2);  // an idle the body loops at rate 2: its "end" every 0.4 s
        Assert.That(sm.BuffStun(5, StunState.SubVomit, "", 100, 100), Is.True);
        Assert.That(e.Played, Is.Empty, "the body lacks the vomit phase");
        var ends = new List<double>();
        for (int f = 1; f <= 60; f++) {
            sm.Update(Dt);
            if (sm.Cur == RemotePcStates.StateIdle) ends.Add(f * Dt);
            sm.BuffStun(5, StunState.SubVomit, "", 100, 100);
        }
        Assert.That(ends, Has.Count.EqualTo(2), "an end per pass in 1 s");
        Assert.That(ends[0], Is.EqualTo(0.4).Within(Dt));
        Assert.That(ends[1], Is.EqualTo(0.8).Within(2 * Dt));

        // a sequence 0.3 s into its 0.5 s clamp (a hit that goes on): its one "end" 0.2 s from now; one without an "end" key none
        sm.BodySequenceBegun(-0.3, 0.5, 0.5, false, 1);
        ends.Clear();
        for (int f = 1; f <= 60; f++) {
            sm.Update(Dt);
            if (sm.Cur == RemotePcStates.StateIdle) ends.Add(f * Dt);
            sm.BuffStun(5, StunState.SubVomit, "", 100, 100);
        }
        Assert.That(ends, Has.Count.EqualTo(1));
        Assert.That(ends[0], Is.EqualTo(0.2).Within(Dt));
        sm.BodySequenceBegun(0, -1, 0.5, true, 1);
        for (int f = 1; f <= 60; f++) {
            sm.Update(Dt);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateStun), $"frame {f}: no end key, no end");
        }
    }

    // ---- StateEmotion (0xb) / StateEmotionIdle (0xf) ------------------------------------------------------------------

    sealed class Emo : IEmotionBody {
        public readonly Dictionary<int, EmotionRow> Rows = new();
        public readonly Dictionary<(string, int), string> Anims = new();
        public readonly Dictionary<string, (double len, bool loop)> Seqs = new();
        public readonly List<(string seq, bool force)> Played = new();
        public readonly List<string> Faces = new();
        public int Rests;
        public (float tag, float bar) Off;
        public string Current;
        public EmotionRow Row(int id) => Rows.TryGetValue(id, out var r) ? r : null;
        public string Animation(string name, int kind) => Anims.TryGetValue((name, kind), out var a) ? a : null;
        public EmotionPlay Play(string seq, bool force) {
            if (!force && seq == Current) return default;
            if (!Seqs.TryGetValue(seq, out var q)) return default;
            Current = seq; Played.Add((seq, force));
            return new EmotionPlay(true, q.len, q.loop, q.len);   // "end" at the end, as every body sequence the stun plays
        }
        public void Offsets(float tag, float bar) => Off = (tag, bar);
        public readonly List<string> FaceLog = new();
        public void Face(string anim) { Faces.Add(anim); FaceLog.Add(anim); }
        public void FaceRest() => FaceRest(true);
        public void FaceRest(bool force) { Rests++; FaceLog.Add(force ? "rest" : "rest unforced"); }
    }

    const int Hello = 90200011, Bow = 90200012, Plain = 10200001;

    static Emo Emotions() {
        var e = new Emo();
        // a GMS2-style row: offsetNameTag 15, offsetHPBar 25 (a KMS row's bar offset is its offsetNameTag)
        e.Rows[Hello] = new EmotionRow(0xe, "hello", 15, 25);
        e.Rows[Bow] = new EmotionRow(0xe, "bow", 0, 0);
        e.Rows[Plain] = new EmotionRow(0, "", 0, 0);
        e.Anims[("hello", 0)] = "Emotion_Hello_A"; e.Anims[("hello", 1)] = "Emotion_Hello_Idle_A";
        e.Anims[("hello", 2)] = "Emotion_Hello_Bore_A";
        e.Anims[("bow", 0)] = "Emotion_Bow_A";                                      // no idleAnim
        e.Seqs["Emotion_Hello_A"] = (1.0, true);                                   // looped, as 126 KMS emotions' anims
        e.Seqs["Emotion_Hello_Idle_A"] = (2.0, true);
        e.Seqs["Emotion_Hello_Bore_A"] = (0.5, false);
        e.Seqs["Emotion_Bow_A"] = (0.8, false);
        return e;
    }

    static byte[] RpsTail(int partner, int card, int mode, string action) =>
        new RpsSyncTail(partner, (sbyte) card, (sbyte) mode, action).ToBytes();

    [Test] public void AnRpsRecordKeepsItsTailAndCard() {
        // StateMicroGameRpsData::vfunc_2 (@0x1417c1620): the partner's object id, the card, the mode and the action follow
        // the base record; GetRpsResult is the played card only while the PC is in state 0x3c
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.5f);
        Assert.That(sm.RpsCard, Is.EqualTo(-1));
        var tail = RpsTail(0x2002, 2, 1, "rps_scissors");
        sm.Push(Rec(RemotePcStates.StateMicroGameRps, 0x9b, Vector3.Zero, Vector2.Zero, 0f, tail: tail));
        Run(sm, 0.1f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((0x3c, 0x9b)));
        Assert.That(sm.RpsTail, Is.EqualTo(tail));
        Assert.That(RpsSyncTail.TryRead(sm.RpsTail, out var t), Is.True);
        Assert.That(t, Is.EqualTo(new RpsSyncTail(0x2002, 2, 1, "rps_scissors")));
        Assert.That(sm.RpsCard, Is.EqualTo(2));
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.1f);
        Assert.That(sm.RpsCard, Is.EqualTo(-1), "out of the state");
    }

    [Test] public void AnRpsRecordOfAnotherSubOrCardEntersTheStateAgain() {
        // StateMicroGameRps::vfunc_28 (@0x140b87100): another sub, or data whose card, mode or action differ
        // (FUN_1417c16b0), forces the state; the same record only keeps it (the partner is not compared)
        var sm = new RemotePcStates(new Body());
        int entries = 0;
        sm.StateChanged = st => { if (st == RemotePcStates.StateMicroGameRps) entries++; };
        sm.Spawn(); Run(sm, 0.5f);
        Push(0x9a, RpsTail(7, -1, -1, ""));
        Push(0x9a, RpsTail(8, -1, -1, ""));
        Assert.That(entries, Is.EqualTo(1));
        Push(0x9b, RpsTail(8, 0, 0, "rps_rock"));
        Assert.That(entries, Is.EqualTo(2), "another sub");
        Push(0x9b, RpsTail(8, 0, 1, "rps_rock"));
        Assert.That(entries, Is.EqualTo(3), "another mode");
        Push(0x9b, RpsTail(8, 0, 1, "rps_win"));
        Assert.That(entries, Is.EqualTo(4), "another action");
        Push(0x9b, RpsTail(8, 0, 1, "rps_win"));
        Assert.That(entries, Is.EqualTo(4));

        void Push(int sub, byte[] tail) {
            sm.Push(Rec(RemotePcStates.StateMicroGameRps, sub, Vector3.Zero, Vector2.Zero, 0f, tail: tail));
            Run(sm, 0.1f);
        }
    }

    [Test] public void AnRpsPcFacesItsPartnerAndPlaysTheStandThenTheCardsEmotion() {
        // StateMicroGameRps::vfunc_3 (@0x140b86860): SetTargetYaw toward the partner (FUN_140a0b080(partner, actor, +Z): atan2
        // + 90), a zero move; vfunc_9 (@0x140b86ea0): the stand at 0x99 / 0x9a (FUN_140b87a40, then the face rests), else
        // the action's emotion animation (GetEmotionAnimation(m_str, 0)) unforced
        var b = new Body();
        var e = new Emo();
        e.Anims[("rps_paper", 0)] = "Emotion_Rps_Paper_A";
        e.Seqs["Emotion_Rps_Paper_A"] = (1.0, false);
        var sm = new RemotePcStates(b) { Emotion = e };
        var partner = new Vector3(0, 300, 0);
        sm.ActorPosition = id => id == 0x2002 ? partner : null;
        sm.Spawn(); Run(sm, 0.5f);
        b.Current = -1; b.Played.Clear();
        sm.Push(Rec(RemotePcStates.StateMicroGameRps, 0x9a, Vector3.Zero, Vector2.Zero, 0f, tail: RpsTail(0x2002, -1, -1, "")));
        int rests = e.Rests;
        Run(sm, 0.5f);
        Assert.That(b.Played, Is.EqualTo(new[] { RemotePcStates.ActIdle }));
        Assert.That(e.Rests, Is.GreaterThan(rests));
        Assert.That(sm.TargetYaw, Is.EqualTo(180f).Within(1e-3f));
        Assert.That(b.RotationZ, Is.EqualTo(180f).Within(1e-3f));
        Assert.That(RemotePcStates.RpsFacing(Vector3.Zero, new Vector3(100, 0, 0)), Is.EqualTo(90f).Within(1e-4f));

        sm.Push(Rec(RemotePcStates.StateMicroGameRps, 0x9b, Vector3.Zero, Vector2.Zero, 0f, yaw: 180, tail: RpsTail(0x2002, 1, 2, "rps_paper")));
        Run(sm, 0.3f);
        Assert.That(e.Played, Is.EqualTo(new[] { ("Emotion_Rps_Paper_A", false) }), "played once, unforced");
        partner = new Vector3(-100, 0, 0);
        Run(sm, 0.3f);
        Assert.That(sm.TargetYaw, Is.EqualTo(270f).Within(1e-3f).Or.EqualTo(-90f).Within(1e-3f));
        sm.ActorPosition = _ => null;
        float yaw = sm.TargetYaw;
        Run(sm, 0.1f);
        Assert.That(sm.TargetYaw, Is.EqualTo(yaw), "no partner, no turn");
    }

    [Test] public void RpsFramesAllocateNothing() {
        // StateMicroGameRps::vfunc_3 / vfunc_9 run every frame: the record's partner, card and action are read once when the
        // record comes, not from its tail bytes per frame
        var b = new Body();
        var e = new Emo();
        e.Anims[("rps_paper", 0)] = "Emotion_Rps_Paper_A";
        e.Seqs["Emotion_Rps_Paper_A"] = (1.0, false);
        var sm = new RemotePcStates(b) { Emotion = e, ActorPosition = static id => id == 0x2002 ? new Vector3(0, 300, 0) : null };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateMicroGameRps, 0x9b, Vector3.Zero, Vector2.Zero, 0f, tail: RpsTail(0x2002, 1, 2, "rps_paper")));
        Run(sm, 0.2f);
        b.Moves.Capacity = b.Moves.Count + 3000; b.MoveFlags.Capacity = b.MoveFlags.Count + 3000;
        int card = 0;
        long bytes = Alloc.Least(() => { card = 0; for (int i = 0; i < 300; i++) { sm.Update(1 / 60f); card += sm.RpsCard; } });
        Assert.That((sm.Cur, card), Is.EqualTo((RemotePcStates.StateMicroGameRps, 300)));
        Assert.That(sm.TargetYaw, Is.EqualTo(180f).Within(1e-3f));
        Assert.That(bytes, Is.Zero, "bytes over 300 rps frames");
    }

    [Test] public void CoupleDanceStateFacesPartnerPlaysTheNamedSequenceAndAllocatesZeroBytes() {
        // the event names sequences ("Emotion_Dance_E"), not emotions ("dance_E"): no emotion table is asked
        var b = new Body();
        var e = new Emo();
        e.Seqs["Emotion_Dance_E"] = (1.0, false);
        var sm = new RemotePcStates(b) { Emotion = e, ActorPosition = static id => id == 0x3003 ? new Vector3(0, 300, 0) : null };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateMicroGameCoupleDance, 0xad, Vector3.Zero, Vector2.Zero, 0f,
            tail: new CoupleDanceSyncTail(0x3003, true, "Emotion_Dance_E").ToBytes()));
        Run(sm, 0.2f);
        Assert.That((sm.Cur, sm.Sub, sm.CoupleDancePartner), Is.EqualTo((RemotePcStates.StateMicroGameCoupleDance, 0xad, 0x3003)));
        Assert.That(e.Played, Contains.Item(("Emotion_Dance_E", false)));
        b.Moves.Capacity = b.Moves.Count + 3000; b.MoveFlags.Capacity = b.MoveFlags.Count + 3000;
        long bytes = Alloc.Least(() => { for (int i = 0; i < 300; i++) sm.Update(1 / 60f); });
        Assert.That(sm.TargetYaw, Is.EqualTo(180f).Within(1e-3f));
        Assert.That(bytes, Is.Zero, "bytes over 300 couple dance frames");
    }

    [Test] public void ACoupleRecordKeepsItsEmotionAndTail() {
        // StateCoupleEmotionData::vfunc_2: the emotion is the record's m_n64, the StateSyncObjectCoupleEmotion fields
        // (requester i32, partner i32, animation u8, end vec3, start vec3) follow the base record
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.5f);
        Assert.That(sm.CoupleAni, Is.EqualTo(-1));
        var tail = new byte[4 + 4 + 1 + 24];
        tail[8] = 2;
        // through the wire: the record's reader keeps the tail raw and the client record carries it
        sm.Push(Rec(RemotePcStates.StateCoupleEmotion, 0x96, Vector3.Zero, Vector2.Zero, 0f, skill: 90220001, tail: tail));
        Run(sm, 0.1f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((0x3a, 0x96)));
        Assert.That((sm.CoupleEmotion, sm.CoupleAni), Is.EqualTo((90220001, 2)));
        Assert.That(sm.CoupleTail, Is.EqualTo(tail));
        sm.CoupleAniOf = () => 3;
        Assert.That(sm.CoupleAni, Is.EqualTo(3), "the body's index once it plays");
    }

    [Test] public void ACoupleRecordOfAnotherSubEntersTheStateAgain() {
        // StateCoupleEmotion::vfunc_28 (@0x140b81f70): a record whose sub differs forces the state (vfunc_5, then vfunc_4
        // with the record's data); the same sub only keeps the state. Its body runs each frame; the 0x95 to 0x96 step
        // (vfunc_3's FUN_14166cc40) is the sub alone.
        var sm = new RemotePcStates(new Body());
        var calls = new List<string>();
        sm.CoupleEntered = () => calls.Add($"enter {sm.Sub:x}");
        sm.CoupleLeft = () => calls.Add("leave");
        int frames = 0;
        sm.CoupleFrame = _ => frames++;
        sm.Spawn(); Run(sm, 0.5f);
        var tail = new byte[33];
        Rec2(0x93); Run(sm, 0.1f);
        Rec2(0x93); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { "enter 93" }), "the same sub keeps the state");
        Assert.That(frames, Is.GreaterThan(0));
        Rec2(0x95); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { "enter 93", "leave", "enter 95" }));
        Assert.That(sm.SetCoupleSub(0x96), Is.True);
        Assert.That(sm.SetCoupleSub(0x96), Is.False, "no change");
        Assert.That(sm.Sub, Is.EqualTo(0x96));
        Assert.That(calls, Has.Count.EqualTo(3), "the sub alone does not enter again");
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.1f);
        Assert.That(calls[^1], Is.EqualTo("leave"));
        Assert.That(sm.SetCoupleSub(0x95), Is.False, "out of the state");

        void Rec2(int sub)
        {
            sm.Push(Rec(RemotePcStates.StateCoupleEmotion, sub, Vector3.Zero, Vector2.Zero, 0f, skill: 90220001, tail: tail));
        }
    }

    [Test] public void TheObserverStateTellsWhomItWatches() {
        var sm = new RemotePcStates(new Body());
        sm.Spawn(); Run(sm, 0.5f);
        Assert.That(sm.ObservedCharacterId, Is.Zero);
        void Watch(string who) { sm.Push(Rec(RemotePcStates.StateObserver, 0, Vector3.Zero, Vector2.Zero, 0f, anim: who)); Run(sm, 0.1f); }
        Watch("2534274790395921");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateObserver));
        Assert.That(sm.ObservedCharacterId, Is.EqualTo(2534274790395921));
        Watch("77");
        Assert.That(sm.ObservedCharacterId, Is.EqualTo(77), "the next watched player, in the same state");
        Watch("");
        Assert.That(sm.ObservedCharacterId, Is.Zero);
        Watch("77");
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.1f);
        if (sm.Cur != RemotePcStates.StateObserver) Assert.That(sm.ObservedCharacterId, Is.Zero, "only while it watches");
    }

    [Test] public void TheBannerStateShowsAndTakesDownTheRecordsBanner() {
        // StateBannerData::vfunc_2 (@0x140b7ef00): m_nBanner = atoi of the record's animation string; StateBanner::vfunc_4
        // (@0x140b7f080) gives it to PCBase::FUN_1416700b0 (the UIBanner type), vfunc_2 (@0x140b7eff0) shows it again on sub
        // 0x97 and takes it down on 0x98, and vfunc_5 (@0x140b7f150) takes it down when the state is left.
        Assert.That(new[] { "1", "2", " 2x", "", null, "x" }.Select(RemotePcStates.ParseBannerId), Is.EqualTo(new[] { 1, 2, 2, 0, 0, 0 }));
        var sm = new RemotePcStates(new Body());
        var calls = new List<int>();
        sm.BannerChanged = calls.Add;
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateBanner, 0, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 2 }), "entering shows the record's banner");
        Assert.That(sm.BannerId, Is.EqualTo(2));
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerHide, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerHide, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 2, 0 }), "sub 0x98 takes it down once");
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerShow, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 2, 0, 2 }), "sub 0x97 shows it again");
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 2, 0, 2, 0 }), "leaving takes it down");

        // MicrogameManagerCli enters the state with sub 0x97 (microgamemanagercli.cpp:147, :410): m_n10 is then 0x97, so a
        // repeated 0x97 record shows nothing again, and a same-state record's new data is not taken (only the sub is).
        calls.Clear();
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerShow, Vector3.Zero, Vector2.Zero, 0f, anim: "1")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 1 }), "the 0x97 entry shows the record's banner once");
        Assert.That(sm.BannerId, Is.EqualTo(1));
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerShow, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 1 }), "same sub, same state: nothing");
        Assert.That(sm.BannerId, Is.EqualTo(1), "the entry's id stays");
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerHide, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        sm.Push(Rec(RemotePcStates.StateBanner, RemotePcStates.SubBannerShow, Vector3.Zero, Vector2.Zero, 0f, anim: "2")); Run(sm, 0.1f);
        Assert.That(calls, Is.EqualTo(new[] { 1, 0, 1 }), "shown again with the entry's id, not the later record's");
    }

    [Test] public void LeavingTheCoupleStateKeepsTheFacingUnlessTheStateIsEnteredAgain() {
        // StateCoupleEmotion::vfunc_5(n) (@0x140b80d10, statecoupleemotion.cpp:474-478): the angles vfunc_4 saved come back
        // (SetRotationAndTargetYaw) only when n is 0x3a, a forced record; leaving into another state keeps the facing the
        // couple path turned the PC to. A record in 0x3a corrects no rotation (FUN_1417dc4c0's IsPositionCorrectionAllowed).
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.5f);
        var tail = new byte[33];
        sm.Push(Rec(RemotePcStates.StateCoupleEmotion, 0x93, Vector3.Zero, Vector2.Zero, 0f, yaw: 30, skill: 90220001, tail: tail));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateCoupleEmotion));
        Assert.That(b.RotationZ, Is.EqualTo(30f).Within(1e-3f));
        b.RotationZ = 90;                                   // SyncWithPartner turned it to the path's angles
        float atChange = float.NaN;
        sm.StateChanged = st => { if (st == RemotePcStates.StateIdle) atChange = b.RotationZ; };
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f, yaw: 120)); Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(atChange, Is.EqualTo(90f).Within(1e-3f), "into StateIdle the facing stays");

        sm.Push(Rec(RemotePcStates.StateCoupleEmotion, 0x93, Vector3.Zero, Vector2.Zero, 0f, yaw: 45, skill: 90220001, tail: tail));
        Run(sm, 0.1f);
        b.RotationZ = 90;
        sm.Push(Rec(RemotePcStates.StateCoupleEmotion, 0x95, Vector3.Zero, Vector2.Zero, 0f, yaw: 200, skill: 90220001, tail: tail));
        Run(sm, 0.1f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateCoupleEmotion, 0x95)));
        Assert.That(b.RotationZ, Is.EqualTo(45f).Within(1e-3f), "entered again: the saved angles");
        Assert.That(sm.TargetYaw, Is.EqualTo(45f).Within(1e-3f));

        b.RotationZ = 10;
        sm.SaveCoupleAngles();                              // EndOfSequence of the last animation (:645-649)
        b.RotationZ = 90;
        sm.Push(Rec(RemotePcStates.StateCoupleEmotion, 0x96, Vector3.Zero, Vector2.Zero, 0f, skill: 90220001, tail: tail));
        Run(sm, 0.1f);
        Assert.That(b.RotationZ, Is.EqualTo(10f).Within(1e-3f), "the angles the last animation's end saved");
    }

    [Test] public void TheEmotionStatesKeepTheirStateEffectsUntilTheyAreLeft() {
        // State::FUN_1417b92a0 (state.cpp:934-939) asks StateEffectMgr::GetEffects for the state's effects: StateEmotion::vfunc_4
        // after the face and before the anim (stateemotionidle.cpp:208-241), StateEmotionIdle::vfunc_4 after its idle anim
        // (:657-688); State::vfunc_5 and vfunc_4's FUN_1417b9310 (state.cpp:601-619) stop every kept one
        var e = Emotions();
        var sm = new RemotePcStates(new Body()) { Emotion = e };
        var log = new List<string>();
        int next = 100;
        sm.StateEffects = (type, emotion, ids) => {
            log.Add($"start {type:x} {emotion} faces {e.Faces.Count} played {e.Played.Count}");
            ids.Add(next++);
        };
        sm.StopEffect = id => log.Add($"stop {id}");
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        Assert.That(log, Is.EqualTo(new[] { $"start b {Hello} faces 1 played 0" }), "after the face, before the anim");
        Assert.That(sm.StateEffectIds, Is.EqualTo(new[] { 100 }));
        Run(sm, 1.0f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateEmotionIdle));
        Assert.That(log, Is.EqualTo(new[] { $"start b {Hello} faces 1 played 0", "stop 100", $"start f {Hello} faces 2 played 2" }),
            "leaving StateEmotion stops its effect; StateEmotionIdle asks after its idle anim");
        Assert.That(sm.StateEffectIds, Is.EqualTo(new[] { 101 }));
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f)); Run(sm, 0.1f);
        Assert.That(log[^1], Is.EqualTo("stop 101"));
        Assert.That(log.Count(l => l.StartsWith("start")), Is.EqualTo(2), "State::vfunc_4 alone only stops: StateIdle asks for none");
        Assert.That(sm.StateEffectIds, Is.Empty);
    }

    [Test] public void APcFreedInAnEmotionStateStopsItsStateEffectsOnlyInTheFieldTheyWereKeptIn() {
        // ~State (state.h:104) runs FUN_1417b9310: a PC that leaves in StateEmotion stops its kept state effects with it. The
        // field's effect layer numbers its kept ids again in each field, so a teardown after a field change stops none there
        var e = Emotions();
        object layer = new object();
        var stops = new List<int>();
        RemotePcStates Kept()
        {
            var sm = new RemotePcStates(new Body()) { Emotion = e };
            int next = 100;
            sm.StateEffects = (type, emotion, ids) => ids.Add(next++);
            sm.StopEffect = stops.Add;
            sm.StateEffectScope = () => layer;
            sm.Spawn(); Run(sm, 0.5f);
            sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello)); Run(sm, 0.1f);
            Assert.That(sm.StateEffectIds, Is.EqualTo(new[] { 100 }));
            return sm;
        }
        var a = Kept();
        a.FreeStateEffects();
        Assert.That(stops, Is.EqualTo(new[] { 100 }), "the PC left in its field: the kept id stops");
        Assert.That(a.StateEffectIds, Is.Empty);
        stops.Clear();
        var b = Kept();
        layer = new object();
        b.FreeStateEffects();
        Assert.That(stops, Is.Empty, "the field changed first: id 100 names another effect in the new layer");
        Assert.That(b.StateEffectIds, Is.Empty);
    }

    [Test] public void APcFreedInACastStopsItsCastEffectsOnlyInTheFieldTheyWereKeptIn() {
        // ~StateSkill (@0x1417e5210, stateskill.cpp:354-367) runs StopRecordEffects: the motion, loop and tag effects stop at
        // once, nothing is released and no end effect plays; the loop keep effect goes with the body
        object layer = new object();
        var log = new List<string>();
        RemotePcStates InACast()
        {
            var sm = new RemotePcStates(new Body());
            int next = 100;
            sm.TagEffect = (_, _) => next++;
            sm.KeepEffect = _ => next++;
            sm.InsertEffect = fx => log.Add("insert " + fx);
            sm.StopEffect = id => log.Add("stop " + id);
            sm.ReleaseEffect = id => log.Add("release " + id);
            sm.StateEffectScope = () => layer;
            sm.Spawn(); Run(sm, 0.5f);
            sm.Cast(10100281, false, Vector3.Zero, 0f, tagEffects: new Dictionary<string, string> { ["Hit_01"] = "tag.xml" },
                effects: new SkillTagEffects.MotionEffects("motion.xml", "loop.xml", "end.xml", "keep.xml", "keepend.xml"));
            sm.CastTextKey("Hit_01", 0.1f);
            sm.CastTextKey("loopstart", 0.2f);
            sm.CastTextKey("startLoopKeepEffect", 0.3f);
            Assert.That(log, Is.Empty);
            Assert.That(next, Is.EqualTo(104), "the motion, tag, loop and loop keep effects are kept");
            return sm;
        }
        var a = InACast();
        a.FreeStateEffects();
        Assert.That(log, Is.EquivalentTo(new[] { "stop 100", "stop 101", "stop 102", "stop 103" }), "each kept id stops once");
        a.FreeStateEffects();
        Assert.That(log, Has.Count.EqualTo(4), "a second call has nothing left to stop");
        log.Clear();
        var b = InACast();
        layer = new object();
        b.FreeStateEffects();
        Assert.That(log, Is.Empty, "the field changed first: the ids name other effects in the new layer");
        var c = InACast();
        c.CastSequenceEnded();
        Assert.That(log, Is.Not.Empty, "the cast's own end ends them");
        log.Clear();
        c.FreeStateEffects();
        Assert.That(log, Is.Empty, "freed out of a cast: nothing is kept any more");
    }

    [Test] public void AnEmotionRecordPlaysTheAnimThenTheIdleAnimAndItsBoreSubs() {
        // the record's m_n64 is StateEmotionData's emotion (vfunc_2); StateEmotion::vfunc_4 plays the face, the offsets and
        // the anim forced; its EndOfSequence goes to StateEmotionIdle (no face rest between), whose vfunc_9 plays the sub's
        // kind; a bore sub from a record plays the bore kind, and its end puts the sub back to 0x6f
        var e = Emotions();
        var sm = new RemotePcStates(new Body()) { Emotion = e };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateEmotion));
        Assert.That(sm.EmotionId, Is.EqualTo(Hello));
        Assert.That(e.Played, Is.EqualTo(new[] { ("Emotion_Hello_A", true) }));
        Assert.That(e.Faces, Is.EqualTo(new[] { "hello" }));
        Assert.That(e.Off, Is.EqualTo((15f, 25f)), "the name tag's and the HP bar's offsets of the row");
        Run(sm, 1.0f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateEmotionIdle), "the looped anim's end of its pass");
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.EmotionIdleSub));
        Assert.That(sm.EmotionId, Is.EqualTo(Hello));
        Assert.That(e.Played[^1], Is.EqualTo(("Emotion_Hello_Idle_A", true)));
        Assert.That(e.Rests, Is.Zero, "StateEmotion::vfunc_5 keeps the face for StateEmotionIdle");
        Run(sm, 5f);
        Assert.That(e.Played, Has.Count.EqualTo(2), "the idle loops; vfunc_9 does not restart it");
        sm.Push(Rec(0xf, 0x70, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        Assert.That(sm.Sub, Is.EqualTo(0x70));
        Assert.That(e.Played[^1], Is.EqualTo(("Emotion_Hello_Bore_A", false)));
        Run(sm, 0.5f);
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.EmotionIdleSub));
        Assert.That(e.Played[^1], Is.EqualTo(("Emotion_Hello_Idle_A", false)));
        sm.Push(Rec(1, 0, Vector3.Zero, Vector2.Zero, 0f));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(sm.EmotionId, Is.Zero);
        Assert.That(e.Rests, Is.EqualTo(3),
            "StateEmotionIdle::vfunc_5 (:714), StateIdle::vfunc_4 (stateidle.cpp:190), the stand sequence's start (:529)");
        Assert.That(e.Off, Is.EqualTo((0f, 0f)));
    }

    [Test] public void AnotherEmotionReentersTheEmotionStateAndTheSameOneDoesNot() {
        // StateEmotion::vfunc_28: forced for another emotion than the record's m_n64; an emotion without idleAnim ends in
        // StateIdle with the face rested
        var e = Emotions();
        var sm = new RemotePcStates(new Body()) { Emotion = e };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        Assert.That(e.Played, Has.Count.EqualTo(1));
        sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Bow));
        Run(sm, 0.1f);
        Assert.That(sm.EmotionId, Is.EqualTo(Bow));
        Assert.That(e.Played[^1], Is.EqualTo(("Emotion_Bow_A", true)));
        Assert.That(e.Rests, Is.EqualTo(1), "the forced change leaves and enters the state");
        Assert.That(e.Off, Is.EqualTo((0f, 0f)));
        Run(sm, 0.8f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(e.Rests, Is.EqualTo(4), "StateEmotion::vfunc_5 (:251), StateIdle::vfunc_4 (stateidle.cpp:190), the stand sequence's start (:529)");
    }

    [Test] public void AnEmotionWithoutRowOrAnimGoesIdle() {
        // vfunc_4 keeps the state with nothing played for no row / main type not 0xe; vfunc_3 then finds no loop -> StateIdle;
        // StateEmotionIdle::vfunc_4 goes to StateIdle at once for such a row; no emotion body plays nothing
        foreach (int id in new[] { 777, Plain }) {
            var e = Emotions();
            var sm = new RemotePcStates(new Body()) { Emotion = e };
            sm.Spawn(); Run(sm, 0.5f);
            sm.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: id));
            Run(sm, 0.1f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), $"{id}");
            sm.Push(Rec(0xf, 0x6f, Vector3.Zero, Vector2.Zero, 0f, skill: id));
            Run(sm, 0.1f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), $"{id}");
            Assert.That(e.Played, Is.Empty);
        }
        var bare = new RemotePcStates(new Body());
        bare.Spawn(); Run(bare, 0.5f);
        bare.Push(Rec(0xb, 0, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(bare, 0.1f);
        Assert.That(bare.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    // ---- the face's rests and plays of the states (another PC's face emotion) ----------------------------------------

    [Test] public void EnteringIdleRestsTheFaceAndSoDoesTheStandSequenceStartingAgain() {
        // StateIdle::vfunc_4 ends with FUN_14166f8f0(0, 1) (stateidle.cpp:190); PlayStandAnimation (@0x1417ce6f0, :518-531)
        // rests the face each time it starts the stand sequence (FUN_14166de90 false), not while it plays
        var e = Emotions();
        var b = new Body();
        var sm = new RemotePcStates(b) { Emotion = e };
        sm.Spawn(); Run(sm, 0.1f);
        Assert.That(e.FaceLog, Is.Empty, "falling and landing: no rest");
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(e.FaceLog, Is.EqualTo(new[] { "rest" }), "StateIdle::vfunc_4");
        Run(sm, 0.1f);
        Assert.That(e.FaceLog, Is.EqualTo(new[] { "rest", "rest" }), "then the stand sequence's start");
        e.FaceLog.Clear();
        Run(sm, 1f);
        Assert.That(e.FaceLog, Is.Empty, "the stand sequence plays on: no rest");
        b.Current = -1;                                   // another sequence took the body
        Run(sm, 0.1f);
        Assert.That(e.FaceLog, Is.EqualTo(new[] { "rest" }));
        e.FaceLog.Clear();
        sm.Push(Rec(RemotePcStates.StateIdle, 1, Vector3.Zero, Vector2.Zero, 0f));
        Run(sm, 0.1f);
        Assert.That(e.FaceLog, Is.Empty, "a record of the same state unforced runs no vfunc_4");
    }

    [Test] public void ARideRestsTheFaceWithoutForcingItAndAStunPlaysTheStunFace() {
        // StateRide::vfunc_4 FUN_14166f8f0(0, 0) (statemanager.cpp:1097); StateStun::vfunc_4 FUN_14166ef10("Stun", 1, 0, false)
        // (statestun.cpp:112)
        var e = Emotions();
        var sm = new RemotePcStates(new Body()) { Emotion = e };
        sm.Spawn(); Run(sm, 0.5f);
        e.FaceLog.Clear();
        sm.RideOn(new RemotePcStates(new Body()), 50, 100);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateRide));
        Assert.That(e.FaceLog, Is.EqualTo(new[] { "rest unforced" }));
        var st = new RemotePcStates(new Body()) { Emotion = e };
        st.Spawn(); Run(st, 0.5f);
        e.FaceLog.Clear();
        st.ServerState(RemotePcStates.StateStun, 50, 100);
        Assert.That(st.Cur, Is.EqualTo(RemotePcStates.StateStun));
        Assert.That(e.FaceLog, Is.EqualTo(new[] { "Stun" }));
    }

    [Test] public void AnEmotionIdleRecordEntersWithTheIdleAnim() {
        // a PC seen already in StateEmotionIdle: vfunc_4 sets m_n10 0x6f whatever the record's sub, then the next record's
        // sub (unforced: State::vfunc_25) takes the bore
        var e = Emotions();
        var sm = new RemotePcStates(new Body()) { Emotion = e };
        sm.Spawn(); Run(sm, 0.5f);
        sm.Push(Rec(0xf, 0x70, Vector3.Zero, Vector2.Zero, 0f, skill: Hello));
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateEmotionIdle));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.EmotionIdleSub));
        Assert.That(e.Played, Is.EqualTo(new[] { ("Emotion_Hello_Idle_A", true) }));
        Assert.That(e.Faces, Is.EqualTo(new[] { "hello" }));
    }
    [Test] public void RemoteSwimKeepsTheClientsSwimEffects() {
        // StateIdle m_nSoundIdle (PC::GetSwimEffectName 0x30) and StateSwim m_nEffect (0x31): StateIdle::vfunc_4 on water
        // starts one (stateidle.cpp:177-183), PlayBoreWaitAnimation starting the water idle again stops it and starts one
        // (:592-596), a sub other than 7 stops it (:344-348), vfunc_5 stops it (:202); StateSwim::vfunc_4 starts the run one
        // (stateswim.cpp:93), the swim sequence started again restarts it (:259-260), vfunc_5 stops it (:137)
        var b = new Body { WaterFromX = 50 };
        var sm = new RemotePcStates(b);
        var log = new List<string>();
        int next = 0;
        sm.SwimTubes.Start = a => { log.Add($"start {a:x} #{next + 1}"); return ++next; };
        sm.SwimTubes.Stop = id => log.Add($"stop #{id}");
        b.Position = new Vector3(100, 0, 300);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateIdle, 7)));
        Assert.That(log, Is.EqualTo(new[] { "start 30 #1", "stop #1", "start 30 #2" }));
        Assert.That(sm.SwimTubes.IdleEffect, Is.EqualTo(2));
        log.Clear();
        sm.ChangeState(RemotePcStates.StateSwim);
        Run(sm, 0.2f);
        Assert.That(log, Is.EqualTo(new[] { "stop #2", "start 31 #3", "stop #3", "start 31 #4" }));
        Assert.That((sm.SwimTubes.RunEffect, sm.SwimTubes.IdleEffect), Is.EqualTo((4, 0)));
        log.Clear();
        sm.SwimGemEquipped();                                        // StateSwim::vfunc_29 (stateswim.cpp:291-300)
        Assert.That(log, Is.EqualTo(new[] { "stop #4", "start 31 #5" }));
        log.Clear();
        sm.ChangeState(RemotePcStates.StateIdle);
        Run(sm, 0.2f);
        Assert.That(log, Is.EqualTo(new[] { "stop #5", "start 30 #6", "stop #6", "start 30 #7" }));
        log.Clear();
        sm.SwimGemEquipped();                                        // StateIdle::vfunc_29 in sub 7 (stateidle.cpp:736-746)
        Run(sm, 1 / 60f);
        Assert.That(log, Is.EqualTo(new[] { "stop #7", "start 30 #8" }));
        log.Clear();
        b.WaterFromX = float.MaxValue; b.LandRefresh();              // out of the water: StateWalk on water would go on to StateSwim
        sm.ChangeState(RemotePcStates.StateWalk);
        Assert.That(log, Is.EqualTo(new[] { "stop #8" }));
        Assert.That((sm.SwimTubes.Started, sm.SwimTubes.Stopped), Is.EqualTo((8, 8)));
    }

    [Test] public void AMountsSwimAndWaterIdleStartNoSwimEffect() {
        // a riding PC's states are its Ridee's, whose StateIdle and StateSwim take their PC from FUN_1417b8370,
        // DynamicCast<PC>(m_pOwner) (state.cpp:789-792): a Ridee is PCBase only, so StartIdleSound (stateidle.cpp:684-695)
        // and FUN_1417fb440 (stateswim.cpp:323-335) start nothing on it
        var b = new Body { WaterFromX = 50 };
        var sm = new RemotePcStates(b, ridee: true);
        var log = new List<string>();
        sm.SwimTubes.Start = a => { log.Add($"start {a:x}"); return 1; };
        sm.SwimTubes.Stop = id => log.Add($"stop #{id}");
        b.Position = new Vector3(100, 0, 300);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        sm.ChangeState(RemotePcStates.StateSwim);
        Run(sm, 0.2f);
        sm.ChangeState(RemotePcStates.StateIdle);
        Run(sm, 0.2f);
        Assert.That(log, Is.Empty);
        Assert.That((sm.SwimTubes.RunEffect, sm.SwimTubes.IdleEffect, sm.SwimTubes.Started), Is.EqualTo((0, 0, 0)));
    }

    [Test] public void RemoteIdleOffTheWaterStopsTheWaterIdleEffect() {
        // StateIdle::vfunc_9 (stateidle.cpp:344-348): a sub other than 7 with the effect running stops it and ends the frame
        var b = new Body { WaterFromX = 50 };
        var sm = new RemotePcStates(b);
        var log = new List<string>();
        int next = 0;
        sm.SwimTubes.Start = a => { log.Add($"start {a:x}"); return ++next; };
        sm.SwimTubes.Stop = id => log.Add($"stop #{id}");
        b.Position = new Vector3(100, 0, 300);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        Assert.That(sm.SwimTubes.IdleEffect, Is.Not.Zero);
        log.Clear();
        sm.ChangeState(RemotePcStates.StateIdle, 1);
        Run(sm, 0.1f);
        Assert.That(log, Is.EqualTo(new[] { "stop #2" }));
        Assert.That(sm.SwimTubes.IdleEffect, Is.Zero);
    }

    [Test] public void RemoteFreedStopsItsSwimEffects() {
        // ~StateSwim (stateswim.cpp:85) and ~StateIdle (stateidle.cpp:162); an id of an old field scope is dropped unstopped
        var b = new Body { WaterFromX = -1000 };
        var sm = new RemotePcStates(b);
        var stopped = new List<int>();
        object scope = new();
        int next = 0;
        sm.SwimTubes.Start = _ => ++next;
        sm.SwimTubes.Stop = stopped.Add;
        sm.SwimTubes.Scope = () => scope;
        sm.ChangeState(RemotePcStates.StateSwim);
        sm.SwimTubes.Free();
        Assert.That(stopped, Is.EqualTo(new[] { 1 }));
        sm.SwimTubes.StartRun();
        scope = new();                                              // a new field numbers the effects again
        sm.SwimTubes.Free();
        Assert.That(stopped, Is.EqualTo(new[] { 1 }));
        Assert.That(sm.SwimTubes.RunEffect, Is.Zero);
    }

    [Test] public void StateUseFurnitureEntersWithKeyAndLeavesCleanly() {
        // StateUseFurniture (state 0x29; stateusefurnituredata.cpp:167-358) reads cube key from m_str70 (GrabNode)
        var b = new Body();
        var sm = new RemotePcStates(b);
        var entered = new List<string>();
        int left = 0;
        sm.FurnitureEntered += entered.Add;
        sm.FurnitureLeft += () => left++;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);

        var recEnter = Rec(RemotePcStates.StateUseFurniture, 0, new Vector3(300, 450, 0), Vector2.Zero, 0.1f);
        recEnter.GrabNode = "4_66050";
        sm.Push(recEnter);
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateUseFurniture));
        Assert.That(sm.FurnitureKey, Is.EqualTo("4_66050"));
        Assert.That(entered, Is.EqualTo(new[] { "4_66050" }));
        Assert.That(left, Is.EqualTo(0));

        // Transitioning back to StateIdle leaves StateUseFurniture cleanly
        sm.Push(Rec(RemotePcStates.StateIdle, 1, new Vector3(300, 450, 0), Vector2.Zero, 0.1f));
        Run(sm, 0.15f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(sm.FurnitureKey, Is.EqualTo(""));
        Assert.That(left, Is.EqualTo(1));
    }

    [Test] public void StateUseFurnitureEnterPlaysAtSpeedOne() {
        // StateUseFurniture::vfunc_4 (stateusefurnituredata.cpp:169) runs State::vfunc_4 -> State::vfunc_10: m_f938 = 1f
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        b.AnimSpeed = 0.5f;
        var rec = Rec(RemotePcStates.StateUseFurniture, 0, new Vector3(300, 450, 0), Vector2.Zero, 0.1f);
        rec.GrabNode = "4_66050";
        sm.Push(rec);
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateUseFurniture));
        Assert.That(b.AnimSpeed, Is.EqualTo(1f));
    }

    [Test] public void StateUseFurniturePosesEveryFrame() {
        // StateUseFurniture::vfunc_3 (stateusefurnituredata.cpp:207-284) puts the PC on the bone each frame
        var b = new Body();
        var sm = new RemotePcStates(b);
        int frames = 0;
        sm.FurnitureFrame = () => frames++;
        sm.Spawn(); Run(sm, 0.1f);
        sm.SequenceEnded(RemotePcStates.ActJumpLand);
        Assert.That(frames, Is.Zero);
        var rec = Rec(RemotePcStates.StateUseFurniture, 0, new Vector3(300, 450, 0), Vector2.Zero, 0.1f);
        rec.GrabNode = "4_66050";
        sm.Push(rec);
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateUseFurniture));
        Assert.That(frames, Is.GreaterThanOrEqualTo(5));
        int seated = frames;
        sm.Push(Rec(RemotePcStates.StateIdle, 1, new Vector3(300, 450, 0), Vector2.Zero, 0.2f));
        Run(sm, 0.2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Run(sm, 0.1f);
        Assert.That(frames - seated, Is.LessThanOrEqualTo(seated));
        int afterIdle = frames;
        Run(sm, 0.1f);
        Assert.That(frames, Is.EqualTo(afterIdle));
    }

    // ---- StateCrawl (3) and StateDash (0x14) ----

    [Test] public void CrawlEntersTheCrawlSubAndMovesOnlyBetweenItsKeys() {
        var b = new Body();
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        // StateCrawl::vfunc_4 (state.cpp:1640-1650): the crawl sub 0x1c whatever the record's sub, not crawling
        sm.Push(Rec(3, 0x1b, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.1f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateCrawl, 0x1c)));
        Assert.That(b.Sequences, Does.Contain("Prostrate_Crawl_A"));
        // StateCrawl::vfunc_3: 0.0001 m/s before begin_crawling
        var p0 = b.Position; Run(sm, 0.5f);
        Assert.That((b.Position - p0).Length(), Is.LessThan(0.1f));
        // begin_crawling of the CRAWL_CRAWLING sequence: vfunc_95 at 0.807 m/s along the record's direction
        sm.StateTextKey("begin_crawling");
        p0 = b.Position; Run(sm, 1f);
        Assert.That((b.Position - p0).Length(), Is.EqualTo(80.7f).Within(1.5f));
        sm.StateTextKey("end_crawling");
        p0 = b.Position; Run(sm, 0.5f);
        Assert.That((b.Position - p0).Length(), Is.LessThan(0.1f));
        // a record's still sub (0x1b) plays CRAWL_IDLE (0x20) and does not move
        sm.Push(Rec(3, 0x1b, b.Position, new Vector2(0, 1), 0f));
        sm.StateTextKey("begin_crawling");
        p0 = b.Position; Run(sm, 0.5f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCrawlIdle));
        Assert.That((b.Position - p0).Length(), Is.LessThan(0.01f));
    }

    [Test] public void CrawlPlaysTheFemaleSequenceAtItsSpeed() {
        var b = new Body { Gender = 1 };
        var sm = new RemotePcStates(b);
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(3, 0x1c, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.1f);
        Assert.That(b.Sequences[^1], Is.EqualTo("Prostrate_Crawl_B"));
        sm.StateTextKey("begin_crawling");
        var p0 = b.Position; Run(sm, 1f);
        Assert.That((b.Position - p0).Length(), Is.EqualTo(84f).Within(1.5f));
        // a crawl key outside the crawl state is no one's
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f)); Run(sm, 0.1f);
        sm.StateTextKey("begin_crawling");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void JumpToWithoutItsDataGoesToIdleAtTheFirstMoveOnTheRecordsPosition() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 0) };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
        Run(sm, 0.5f);
        var states = new List<int>();
        sm.StateChanged += states.Add;
        var to = new Vector3(300, 0, 0);
        sm.Push(Rec(RemotePcStates.StateJumpTo, 0, to, Vector2.Zero, 0.6f, yaw: 90));
        Run(sm, 0.2f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateJumpTo, RemotePcStates.StateIdle }));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(Vector3.Distance(b.Position, to), Is.LessThan(0.01f));
    }

    [Test] public void PushPlaysKnockBackAndHoldsItUntilTheNextRecord() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 0) };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
        Run(sm, 0.3f);
        sm.Push(Rec(RemotePcStates.StatePush, 0, b.Position, Vector2.Zero, 0.4f, yaw: 90));
        Run(sm, 1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StatePush));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActKnockBack));
        // the state has no end of its own: the sequence's end leaves it in place
        sm.SequenceEnded(RemotePcStates.ActKnockBack);
        Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StatePush));
    }

    [Test] public void RevivalPlaysRevivalAtRateOneAndItsEndGoesToIdle() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 0) };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
        Run(sm, 0.3f);
        b.PlayLog.Clear();
        sm.Push(Rec(RemotePcStates.StateRevival, 0, b.Position, Vector2.Zero, 0.4f, yaw: 90));
        Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateRevival));
        Assert.That(b.PlayLog, Does.Contain((RemotePcStates.ActRevival, 1f, false)));
        sm.SequenceEnded(RemotePcStates.ActIdle);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateRevival), "only REVIVAL's end leaves the state");
        sm.SequenceEnded(RemotePcStates.ActRevival);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void TalkHoldsIdleAndKeepsTheEnchantResultEffectOfALaterSub() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 0) };
        var sm = new RemotePcStates(b) { TalkSuccessEffect = "ok.xml", TalkFailEffect = "fail.xml" };
        var kept = new List<string>();
        var stops = new List<int>();
        int next = 10;
        object layer = new object();
        sm.ActorEffect = (fx, kind) => { kept.Add(fx); Assert.That(kind, Is.EqualTo(0), "the talk effect is a system object's"); return ++next; };
        sm.StopEffect = stops.Add;
        sm.StateEffectScope = () => layer;
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
        Run(sm, 0.3f);
        b.PlayLog.Clear();
        // the enter takes sub 0x49 whatever the record's: the success sub of the entering record shows nothing
        sm.Push(Rec(RemotePcStates.StateTalk, RemotePcStates.SubTalkSuccess, b.Position, Vector2.Zero, 0.4f, yaw: 90));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTalk));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubTalkNone));
        Assert.That(b.PlayLog, Does.Contain((RemotePcStates.ActIdle, 1f, false)));
        Assert.That(kept, Is.Empty);
        // a later record's sub: success kept, then fail stops it and keeps its own
        sm.Push(Rec(RemotePcStates.StateTalk, RemotePcStates.SubTalkSuccess, b.Position, Vector2.Zero, 0.8f, yaw: 90));
        Run(sm, 0.3f);
        Assert.That(kept, Is.EqualTo(new[] { "ok.xml" }));
        sm.Push(Rec(RemotePcStates.StateTalk, RemotePcStates.SubTalkFail, b.Position, Vector2.Zero, 1.2f, yaw: 90));
        Run(sm, 0.3f);
        Assert.That(kept, Is.EqualTo(new[] { "ok.xml", "fail.xml" }));
        Assert.That(stops, Is.EqualTo(new[] { 11 }));
        Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
        // leaving the state stops the kept effect
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 1.6f, yaw: 90));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(stops, Is.EqualTo(new[] { 11, 12 }));
    }

    [Test] public void SpawnHidesThePcForTheSeededDelayThenGoesIdle() {
        // statespawn.cpp:65-128: shadow off + hide reason 10, Unk_Random(object id) % 300 + 100 ms hidden, then Idle
        foreach (var (id, ms) in new[] { (12345, 254), (1000001, 191) }) {
            var b = new Body { Position = Vector3.Zero };
            var sm = new RemotePcStates(b) { ObjectId = id };
            var hides = new List<(int, bool)>();
            var shadow = new List<bool>();
            sm.HideReason = (r, on) => hides.Add((r, on));
            sm.ShadowVisible = shadow.Add;
            sm.Spawn();
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.3f);
            shadow.Clear();
            sm.Push(Rec(RemotePcStates.StateSpawn, 0, b.Position, Vector2.Zero, 0.4f));
            float t = 0, entered = -1, shown = -1;
            const float dt = 1 / 60f;
            for (int i = 0; i < 120 && (entered < 0 || sm.Cur != RemotePcStates.StateIdle); i++) {
                sm.Update(dt); t += dt;
                if (entered < 0 && sm.Cur == RemotePcStates.StateSpawn) { entered = t; Assert.That(hides, Is.EqualTo(new[] { (RemotePcStates.HideReasonSpawn, true) })); Assert.That(shadow, Is.EqualTo(new[] { false })); }
                if (shown < 0 && hides.Count > 1) shown = t;
            }
            Assert.That(entered, Is.GreaterThan(0f), "the spawn record entered");
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
            Assert.That((shown - entered) * 1000f, Is.EqualTo(ms).Within(20f), $"object {id} stays hidden for its seeded delay");
            Assert.That(hides[^1], Is.EqualTo((RemotePcStates.HideReasonSpawn, false)));
            Assert.That(shadow[^1], Is.True);
        }
    }

    [Test] public void TransformKeepsTheFittingDollEffectUntilItsSequenceEnds() {
        // statetransform.cpp:54-86: the effect on the PC, the sequence by name; the sequence end stops it and goes Idle
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        var kept = new List<(string, int)>();
        var stops = new List<int>();
        int next = 20;
        object layer = new object();
        sm.ActorEffect = (fx, kind) => { kept.Add((fx, kind)); return ++next; };
        sm.StopEffect = stops.Add;
        sm.StateEffectScope = () => layer;
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(RemotePcStates.StateTransform, 0, b.Position, Vector2.Zero, 0.4f));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTransform));
        Assert.That(kept, Is.EqualTo(new[] { (RemotePcStates.TransformEffect, 1) }));
        Assert.That(b.Sequences[^1], Is.EqualTo(RemotePcStates.TransformSequence));
        Assert.That(b.NamedRates[^1], Is.EqualTo(1f));
        Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
        sm.NamedSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(stops, Is.EqualTo(new[] { 21 }));
        // a later record leaving the state does not stop the effect (vfunc_5 has no stop of its own)
        sm.Push(Rec(RemotePcStates.StateTransform, 0, b.Position, Vector2.Zero, 0.8f));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTransform));
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 1.2f));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(stops, Is.EqualTo(new[] { 21 }));
        sm.NamedSequenceEnded();
        Assert.That(stops, Is.EqualTo(new[] { 21 }), "the end outside the state does nothing");
    }

    [Test] public void SummonPlaysTheSubsSequenceAndThePetOnEffectUnlessOnlyMyPetShows() {
        // statesummon.cpp:199-395: no record data, so m_n10 is the record's sub; 0x83 inserts Eff_PetOn unless
        // DisplayShowOnlyMyPet; vfunc_9 plays Object_React_A (0x82) / Emotion_Pet_A (0x83); zero move; the exit stops the anim
        foreach (var (sub, onlyMine, seq, fx) in new[] {
            (RemotePcStates.SubSummonPet, false, "Emotion_Pet_A", 1), (RemotePcStates.SubSummonPet, true, "Emotion_Pet_A", 0),
            (RemotePcStates.SubSummonRide, false, "Object_React_A", 0) }) {
            var b = new Body { Position = Vector3.Zero };
            var sm = new RemotePcStates(b);
            var inserted = new List<string>();
            sm.InsertEffect = inserted.Add;
            sm.ShowOnlyMyPet = () => onlyMine;
            sm.Spawn();
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.3f);
            sm.Push(Rec(RemotePcStates.StateSummon, sub, b.Position, Vector2.Zero, 0.4f));
            Run(sm, 0.5f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSummon));
            Assert.That(inserted, Is.EqualTo(Enumerable.Repeat(RemotePcStates.SummonPetEffect, fx)), $"sub {sub:x} only-my-pet {onlyMine}");
            Assert.That(b.Sequences[^1], Is.EqualTo(seq));
            Assert.That(b.NamedRates[^1], Is.EqualTo(1f));
            Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
            int stops = b.Stops;
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 1.0f));
            Run(sm, 0.3f);
            Assert.That(b.Stops, Is.EqualTo(stops + 1), "vfunc_5 stops the animation");
        }
    }

    [Test] public void RecallPlaysObjectReactOnceAndStopsItOnExit() {
        // statesummon.cpp:489-531: PlayAnimation("Object_React_A", 1) at the enter; no move or frame of its own; vfunc_5 stops it
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(RemotePcStates.StateRecall, 0, b.Position, Vector2.Zero, 0.4f));
        Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateRecall));
        Assert.That(b.Sequences[^1], Is.EqualTo("Object_React_A"));
        Assert.That(b.NamedRates, Has.Count.EqualTo(1).And.Contains(1f));
        int stops = b.Stops;
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 1.0f));
        Run(sm, 0.3f);
        Assert.That(b.Stops, Is.EqualTo(stops + 1));
    }

    [Test] public void TreeWateringPlaysTheRecordsSequence() {
        // unit_140ad5280_statetreewateringcontext.cpp:96-226: m_strAnim from the record's m_str70, played by vfunc_9 for
        // subs 0xa0 / 0xa1 at the anim speed; zero move; vfunc_5 stops the animation
        foreach (int sub in new[] { RemotePcStates.SubTreeWater, RemotePcStates.SubTreeEmotion }) {
            var b = new Body { Position = Vector3.Zero };
            var sm = new RemotePcStates(b);
            sm.Spawn();
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.3f);
            sm.Push(Rec(RemotePcStates.StateTreeWatering, sub, b.Position, Vector2.Zero, 0.4f, anim: "Watering_A"));
            Run(sm, 0.5f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTreeWatering));
            Assert.That(sm.WateringAnim, Is.EqualTo("Watering_A"));
            Assert.That(b.Sequences[^1], Is.EqualTo("Watering_A"));
            Assert.That(b.NamedRates[^1], Is.EqualTo(1f));
            Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
            int stops = b.Stops;
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 1.0f));
            Run(sm, 0.3f);
            Assert.That(b.Stops, Is.EqualTo(stops + 1));
        }
    }

    [Test] public void WaitingSelectPlaysThePosesAndGoesBackToTheIdlePose() {
        // statewaitingselect.cpp:62-208: vfunc_2(sub) then vfunc_4's vfunc_2(0x4d) on entering; each record's sub through
        // vfunc_25 -> vfunc_2; a pose plays once per change and its end goes back to 0x4d; 0x55 is the battle idle
        var b = new Body { Position = Vector3.Zero };
        var emotions = new List<int>();
        var sm = new RemotePcStates(b) { SetEmotion = emotions.Add };
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(RemotePcStates.StateWaitingSelect, RemotePcStates.SubEquipWeapon, b.Position, Vector2.Zero, 0.4f));
        Run(sm, 0.2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateWaitingSelect));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubEquipIdle));
        Assert.That(b.Sequences[^1], Is.EqualTo("Equip_Change_Idle_A"));
        Assert.That(emotions, Is.EqualTo(new[] { 1, 0 }));
        Assert.That(b.Rests, Is.EqualTo(1));
        sm.Push(Rec(RemotePcStates.StateWaitingSelect, RemotePcStates.SubEquipCap, b.Position, Vector2.Zero, 0.7f));
        Run(sm, 0.2f);
        Assert.That(b.Sequences[^1], Is.EqualTo("Equip_Change_Cap_A"));
        int played = b.NamedRates.Count;
        sm.Push(Rec(RemotePcStates.StateWaitingSelect, RemotePcStates.SubEquipCap, b.Position, Vector2.Zero, 0.9f));
        Run(sm, 0.2f);
        Assert.That(b.NamedRates, Has.Count.EqualTo(played), "the same pose does not play again");
        sm.NamedSequenceEnded();
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubEquipIdle));
        Assert.That(b.Sequences[^1], Is.EqualTo("Equip_Change_Idle_A"));
        Assert.That(b.Rests, Is.EqualTo(2));
        sm.Push(Rec(RemotePcStates.StateWaitingSelect, RemotePcStates.SubEquipWeapon, b.Position, Vector2.Zero, 1.1f));
        Run(sm, 0.2f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActBattleIdle));
        Assert.That(emotions[^1], Is.EqualTo(1));
        sm.NamedSequenceEnded();
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubEquipWeapon), "the battle idle's end keeps the sub");
        Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
    }

    [Test] public void PvpWinLosePlaysTheTeamsEntryAndItsEndGoesIdle() {
        // statepvpwinlose.cpp:37-70: vfunc_4 plays FUN_141679170(MODEPVP_WIN 0x41 / MODEPVP_DEAD 0x40, team) for sub
        // 0x73 / 0x74; zero move; EndOfSequence goes Idle only when the sequence is one of those actions'
        foreach (var (sub, action) in new[] { (RemotePcStates.SubPvpWin, 0x41), (RemotePcStates.SubPvpLose, 0x40) }) {
            var b = new Body { Position = Vector3.Zero };
            var sm = new RemotePcStates(b) { PvpTeam = () => 2 };
            sm.Spawn();
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.3f);
            sm.Push(Rec(RemotePcStates.StatePvpWinLose, sub, b.Position, Vector2.Zero, 0.4f));
            Run(sm, 0.5f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StatePvpWinLose));
            Assert.That(b.Entries, Is.EqualTo(new[] { (action, 2, 1f) }));
            Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
            sm.NamedSequenceEnded();
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        }
        // another sequence's end keeps the state
        var o = new Body { Position = Vector3.Zero };
        var so = new RemotePcStates(o) { PvpTeam = () => 0 };
        so.Spawn();
        so.Push(Rec(1, 0, o.Position, Vector2.Zero, 0f));
        Run(so, 0.3f);
        so.Push(Rec(RemotePcStates.StatePvpWinLose, RemotePcStates.SubPvpWin, o.Position, Vector2.Zero, 0.4f));
        Run(so, 0.5f);
        o.PlayNamed("Emotion_Other_A", 1f);
        so.NamedSequenceEnded();
        Assert.That(so.Cur, Is.EqualTo(RemotePcStates.StatePvpWinLose));
    }

    [Test] public void IdleBoreSubsPlayTheirBoreEntryAndTheEndStandsAgain() {
        // StateIdle::FUN_1417ce820 (stateidle.cpp:533-543): unless a BORE sequence plays, FUN_141679170(0x27, sub - 2) at
        // FUN_1416713c0, entry 0 when the body lacks it; EndOfSequence (:458-482): a BORE sequence's end is sub 1 and the stand
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(1, 4, b.Position, Vector2.Zero, 0.4f));
        Run(sm, 0.5f);
        Assert.That(b.Entries, Is.EqualTo(new[] { (RemotePcStates.ActBore, 2, 1f) }), "sub 4 plays BORE entry 2 once");
        sm.NamedSequenceEnded();
        Assert.That(sm.Sub, Is.EqualTo(1));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActIdle), "the bore's end plays the stand");
        // a sub whose entry the body lacks plays entry 0
        b.MissingEntries.Add((RemotePcStates.ActBore, 3));
        b.Entries.Clear();
        sm.Push(Rec(1, 5, b.Position, Vector2.Zero, 1f));
        Run(sm, 0.3f);
        Assert.That(b.Entries, Is.EqualTo(new[] { (RemotePcStates.ActBore, 0, 1f) }));
    }

    [Test] public void IdleEquipPoseAndStuntSubsPlayAndThePoseEndGoesToTheStand() {
        // stateidle.cpp:351-356 (0xc: vfunc_123(STUNT_IDLE) at rate 1), :432-453 (the equip poses by name at rate 1),
        // :475-481 (an equip pose's end is sub 1)
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(1, 0xc, b.Position, Vector2.Zero, 0.4f));
        Run(sm, 0.3f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActStuntIdle));
        foreach (var (sub, pose) in new[] { (0x4c, "Equip_Change_Cap_A"), (0x4e, "Equip_Change_Body_A"), (0x51, "Equip_Change_Glove_A"),
                     (0x52, "Equip_Change_Mantle_A"), (0x53, "Equip_Change_Shoes_A") }) {
            sm.Push(Rec(1, sub, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.2f);
            Assert.That(b.Sequences[^1], Is.EqualTo(pose));
            sm.NamedSequenceEnded();
            Assert.That(sm.Sub, Is.EqualTo(1), $"0x{sub:x}'s end goes to sub 1");
            Run(sm, 0.1f);
            Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActIdle));
        }
    }

    [Test] public void IdleFittingSubsRestTheEmotionInTheBattleStanceAndTheFaceOnce() {
        // stateidle.cpp:404-431: 0xa FITTING_IDLE, 0xb "FittingDoll_Idle_A", 0x16 "Emotion_MusicStart_A", each after
        // SetEmotion(0) in the battle stance, FUN_14166f8f0(0, 1) when PlayAnimation starts it (false while it plays);
        // 0x14 / 0x15 the character select bore and its idle, whose end (:466-472) is 0x15
        var emotions = new List<int>();
        var b = new Body { Position = Vector3.Zero, BattleStance = true };
        var face = new Emo();
        var sm = new RemotePcStates(b) { SetEmotion = emotions.Add, Emotion = face };
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        sm.Push(Rec(1, 0xa, b.Position, Vector2.Zero, 0.4f));
        int rests = face.Rests;
        Run(sm, 0.5f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActFittingIdle));
        Assert.That(face.Rests - rests, Is.EqualTo(1), "the face rests as the fitting idle starts, not each frame");
        Assert.That(emotions, Is.Not.Empty.And.All.EqualTo(0));
        foreach (var (sub, name) in new[] { (0xb, "FittingDoll_Idle_A"), (0x16, "Emotion_MusicStart_A") }) {
            sm.Push(Rec(1, sub, b.Position, Vector2.Zero, 0f));
            Run(sm, 0.2f);
            Assert.That(b.Sequences[^1], Is.EqualTo(name));
        }
        sm.Push(Rec(1, 0x14, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.2f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCharacterSelectBore));
        sm.SequenceEnded(RemotePcStates.ActCharacterSelectBore);
        Assert.That(sm.Sub, Is.EqualTo(0x15));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActCharacterSelectBoreIdle));
        // 0xd / 0xe play only on MyPC: nothing here, and the end of what played goes to 0x15
        b.Played.Clear();
        sm.Push(Rec(1, 0xd, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.2f);
        Assert.That(b.Played, Is.Empty);
        sm.SequenceEnded(RemotePcStates.ActCharacterSelectBoreIdle);
        Assert.That(sm.Sub, Is.EqualTo(0x15));
    }

    [Test] public void ReactPlaysTheRecordsReactorAnimationAndEachRecordEntersAgain() {
        // statereact.cpp:115-120, 135-171, 174-190, 276-280, 320-355: the record's m_n64 reactor and m_str70 animation;
        // with the reactor's data the record's animation, else the sub's pick (0x9e create, 0x9f react); an unknown reactor
        // plays nothing; vfunc_25 is false, so a record of the same state plays it again; vfunc_3 is a zero move
        var asked = new List<(int, int)>();
        string Pick(int id, int sub) { asked.Add((id, sub)); return id == 2000001 ? (sub == 0x9f ? "Object_React_B" : "") : null; }
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b) { ReactorAnimation = Pick };
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        b.Sequences.Clear();
        var first = Rec(RemotePcStates.StateReact, 0x9f, b.Position, Vector2.Zero, 0.4f, yaw: 90, skill: 2000001, anim: "Object_React_A");
        first.RotationZ = 0;   // the body faces 0, the target yaw is 90
        sm.Push(first);
        Run(sm, 0.5f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateReact));
        Assert.That(asked, Is.EqualTo(new[] { (2000001, 0) }), "the record's animation asks only for the data");
        Assert.That((sm.ReactAnim, b.Sequences.ToArray()), Is.EqualTo(("Object_React_A", new[] { "Object_React_A" })));
        Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
        Assert.That(b.RotationZ, Is.GreaterThan(1f), "the zero move turns toward the target yaw");
        // the same state again, no animation in the record: the react pick plays from the start
        b.PlayNamed("Idle_A", 1f);
        sm.Push(Rec(RemotePcStates.StateReact, 0x9f, b.Position, Vector2.Zero, 0.6f, yaw: 90, skill: 2000001));
        Run(sm, 0.7f);
        Assert.That((sm.ReactAnim, b.Sequences[^1]), Is.EqualTo(("Object_React_B", "Object_React_B")));
        // an unknown reactor plays nothing
        b.Sequences.Clear();
        sm.Push(Rec(RemotePcStates.StateReact, 0x9e, b.Position, Vector2.Zero, 0.8f, skill: 5, anim: "Object_React_A"));
        Run(sm, 0.9f);
        Assert.That((sm.Cur, sm.ReactAnim, b.Sequences.Count), Is.EqualTo((RemotePcStates.StateReact, "", 0)));
    }

    [Test] public void DashRushesForwardThenSkidsToIdle() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 150) };
        b.PlayingKeys["stop"] = 0.167f;
        var sm = new RemotePcStates(b);
        var inserted = new List<string>();
        sm.InsertEffect = inserted.Add; sm.DashEffect = "Eff_Dash";
        sm.Spawn();
        sm.Push(Rec(0x14, 0x1d, b.Position, Vector2.Zero, 0f, yaw: 90));
        sm.Update(1 / 60f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateDash, 0x1d)));
        Assert.That(inserted, Is.EqualTo(new[] { "Eff_Dash" }));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActJumpDashDown));
        // GetForwardDirection at z 90: (1, 0); 20 m/s
        var p0 = b.Position; sm.Update(1 / 60f);
        Assert.That(b.Position.X - p0.X, Is.EqualTo(2000f / 60f).Within(0.01f));
        Assert.That(b.Position.Y - p0.Y, Is.EqualTo(0f).Within(0.01f));
        // falls onto the ground: the skid (0x1f) plays JUMP_DASH_LAND with the land effects, then slows to a stop
        for (int i = 0; i < 60 && sm.Sub != 0x1f; i++) sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.EqualTo(0x1f));
        sm.Update(1 / 60f);
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActJumpDashLand));
        Assert.That(b.Effects, Has.Some.Matches<(string action, string ground)>(e => e.action == "land"));
        float before = 0f;
        for (int i = 0; i < 30; i++) { p0 = b.Position; sm.Update(1 / 60f); float step = b.Position.X - p0.X; if (i == 1) before = step; }
        p0 = b.Position; sm.Update(1 / 60f);
        Assert.That(before, Is.GreaterThan(0f));
        Assert.That(b.Position.X - p0.X, Is.EqualTo(0f).Within(1e-3f));   // the stop timer ran out: no move
        sm.SequenceEnded(RemotePcStates.ActJumpDashLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void DashHitInTheRushPlaysHitAndALongRushGoesOn() {
        var b = new Body { RotationZ = 90, Position = new Vector3(0, 0, 300) };
        var sm = new RemotePcStates(b);
        sm.Spawn();
        sm.Push(Rec(0x14, 0x1d, b.Position, Vector2.Zero, 0f, yaw: 90));
        sm.Update(1 / 60f);
        sm.Hurt();
        Assert.That(sm.Sub, Is.EqualTo(0x20));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActHit));
        // a hit outside the rush changes nothing
        sm.Hurt();
        Assert.That(b.Played.FindAll(a => a == RemotePcStates.ActHit), Has.Count.EqualTo(1));
        // a rush of 600 units in the air goes on (0x1e)
        var c = new Body { RotationZ = 90, Position = new Vector3(0, 0, 30000) };   // the record's position is a short
        var sc = new RemotePcStates(c);
        sc.Spawn();
        sc.Push(Rec(0x14, 0x1d, c.Position, Vector2.Zero, 0f, yaw: 90));
        for (int i = 0; i < 30; i++) sc.Update(1 / 60f);
        Assert.That(sc.Sub, Is.EqualTo(0x1e));
    }

    [Test] public void SwimDashMovesAtTheDashSpeedAndKeepsItsEffect() {
        // StateSwimDash (stateswimdash.cpp): the record's skill and level checked (vfunc_38), the dash effect started on enter
        // (:92-99) and again when WATER_DASH starts (:186-188); the move at the speed the owner has, then the dash speed set
        // (:111-127), so the first frame moves at the run speed StateSwim's exit left; the exit stops the effect (:102-108)
        var b = new Body { WaterFromX = -100000, Position = Vector3.Zero };   // on the water's surface (no fall)
        var sm = new RemotePcStates(b);
        var log = new List<string>();
        int next = 0;
        sm.SwimTubes.Start = a => { log.Add($"start {a:x} #{next + 1}"); return ++next; };
        sm.SwimTubes.Stop = id => log.Add($"stop #{id}");
        (int skill, int level) asked = default;
        sm.HasSkillLevel = (skill, level) => { asked = (skill, level); return true; };
        sm.ChangeState(RemotePcStates.StateSwim);
        log.Clear();
        sm.Push(Rec(0x1c, 0, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0), skill: 10200011, level: 1));
        var p0 = b.Position;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSwimDash));
        Assert.That(asked, Is.EqualTo((10200011, 1)));
        Assert.That((b.Position - p0).Length(), Is.EqualTo(350f / 60f).Within(0.01f));
        Assert.That(b.PlayLog[^1].action, Is.EqualTo(RemotePcStates.ActWaterDash));
        Assert.That(b.PlayLog[^1].rate, Is.EqualTo(640f / 350f).Within(1e-4f));
        Assert.That(log, Is.EqualTo(new[] { "stop #1", "start 32 #2", "stop #2", "start 32 #3" }));
        p0 = b.Position;
        sm.Update(1 / 60f);
        Assert.That((b.Position - p0).Length(), Is.EqualTo(640f / 60f).Within(0.01f));
        Assert.That(log.Count, Is.EqualTo(4));                       // the sequence playing: no restart
        sm.Push(Rec(0x1b, 0x84, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSwim));
        Assert.That(log[4], Is.EqualTo("stop #3"));
        Assert.That(sm.SwimTubes.DashEffect, Is.EqualTo(0));
    }

    [Test] public void SwimDashWithoutTheSkillsLevelSwimsAndKeepsTheDashEffectUntilFreed() {
        // StateMoveSkill::vfunc_4 (statemanager.cpp:670-690): no level row -> the fallback StateSwim (stateswimdash.cpp:82) at
        // once, then StateSwimDash::vfunc_4 still starts its effect, kept on the left state until the PC is freed (:86-89)
        var b = new Body { WaterFromX = -100000, Position = Vector3.Zero };   // on the water's surface (no fall)
        var sm = new RemotePcStates(b);
        int next = 0;
        var stopped = new List<int>();
        sm.SwimTubes.Start = a => ++next;
        sm.SwimTubes.Stop = stopped.Add;
        sm.HasSkillLevel = (skill, level) => false;
        sm.Push(Rec(0x1c, 0, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0), skill: 10200011, level: 1));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateSwim));
        Assert.That(sm.SwimTubes.DashEffect, Is.Not.EqualTo(0));
        Assert.That(sm.SwimTubes.RunEffect, Is.Not.EqualTo(0));
        int dash = sm.SwimTubes.DashEffect;
        sm.SwimTubes.Free();
        Assert.That(stopped, Does.Contain(dash));
    }

    // ---- StateRope (9) ----

    static (Body b, RemotePcStates sm, Ropes r, List<bool> shadow) OnRope(Vector3 rope) {
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        var r = new Ropes { At = rope };
        var shadow = new List<bool>();
        sm.Climbs = r; sm.ShadowVisible = shadow.Add;
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(9, 0x38, b.Position, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        return (b, sm, r, shadow);
    }

    [Test] public void RopeTakeMovesToTheGripAndHoldsOn() {
        // StateRope::vfunc_4 (statemanager.cpp:1222-1263): FUN_141659af0(3) asks a ladder, then a rope, 90 over the feet;
        // the take sub, the shadow off; vfunc_3 (:1278-1300) moves to 50 over the base, 20 out at the facing's angle over
        // 200 ms; vfunc_9 plays POLE_TAKE, then POLE_IDLE
        var (b, sm, r, shadow) = OnRope(new Vector3(0, -30, 0));
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateRope, RemotePcStates.SubRopeTake)));
        Assert.That(r.Asked.GetRange(0, 2), Is.EqualTo(new[] { (3, false, 90f), (3, true, 90f) }));
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActPoleTake));
        Run(sm, 0.1f);
        Assert.That(b.Position.Z, Is.InRange(15f, 40f));                   // the take's lerp, not a jump to the grip
        Run(sm, 0.2f);
        Assert.That(Vector3.Distance(b.Position, new Vector3(0, -10, 50)), Is.LessThan(0.01f));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubRopeIdle));
        Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActPoleIdle));
    }

    [Test] public void APcInCubeModeFindsNoRopeOrLadder() {
        // PC::FUN_141659b80 (pc.cpp:3168-3171) and FUN_141659af0 (:3154-3157) find nothing in cube mode (IsInCubeMode,
        // m_nCubeModeFFC, which OnSetCraftMode and OnAddUser set for any pc through PC::vfunc_135, pc.cpp:3068-3082):
        // StateRope::vfunc_4 (statemanager.cpp:1236) gets no rope and goes to StateIdle; StateLadder the same
        var b = new Body { Position = Vector3.Zero, InCubeMode = true };
        var r = new Ropes { At = new Vector3(0, -30, 0) };
        var sm = new RemotePcStates(b) { Climbs = r };
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(9, 0x38, b.Position, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), "no rope in cube mode");
        Assert.That(r.Asked, Is.Empty, "the find returns before it looks");
        var lb = new Body { Position = Vector3.Zero, InCubeMode = true };
        var lr = new Ropes { At = new Vector3(-30, 0, 0), Ladder = true, YawDeg = 90, ExtrudeBy = 20 };
        var lsm = new RemotePcStates(lb) { Climbs = lr };
        lsm.Spawn(); Run(lsm, 0.1f);
        lsm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderTakeUp, lb.Position, Vector2.Zero, 0f));
        lsm.Update(1 / 60f);
        Assert.That(lsm.Cur, Is.Not.EqualTo(RemotePcStates.StateLadder), "no ladder in cube mode");
        Assert.That(lr.Asked, Is.Empty);
    }

    [Test] public void APcWithASwimGemSwimsWithTheGemsSequences() {
        // PC::GetSwimAnimName (pc.cpp:3510-3527) for any PC (FUN_1417b8370): with a swim gem its CGemSwimData names,
        // "SwimIdle_<kf>" for 0x30, "SwimDash_<kf>" for 0x32, "SwimRun_<kf>" for any other (itemgempropertytable.cpp),
        // played by name in StateIdle's water idle (stateidle.cpp:583-594), StateSwim (stateswim.cpp:244-258) and
        // StateSwimDash (stateswimdash.cpp:171-186), instead of the action's sequence
        var b = new Body { WaterFromX = 50, SwimKf = "B" };
        var sm = new RemotePcStates(b);
        b.Position = new Vector3(100, 0, 300);
        sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
        for (int i = 0; i < 120; i++) sm.Update(1 / 60f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateIdle, 7)));
        Assert.That(b.Sequences, Does.Contain("SwimIdle_B"));
        Assert.That(b.Played, Does.Not.Contain(RemotePcStates.ActWaterIdle));

        var s = new Body { WaterFromX = -100000, Position = Vector3.Zero, SwimKf = "E" };
        var ssm = new RemotePcStates(s) { HasSkillLevel = (_, _) => true };
        int starts = 0;
        ssm.SwimTubes.Start = _ => ++starts;
        ssm.ChangeState(RemotePcStates.StateSwim);
        ssm.Update(1 / 60f);
        Assert.That(s.Sequences, Does.Contain("SwimRun_E"));
        int afterFirst = starts;
        for (int i = 0; i < 10; i++) ssm.Update(1 / 60f);
        Assert.That(starts, Is.EqualTo(afterFirst), "the gem's sequence playing is not started again, nor its run effect");
        Assert.That(s.Played, Does.Not.Contain(RemotePcStates.ActWaterSwim));
        ssm.Push(Rec(0x1c, 0, s.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0), skill: 10200011, level: 1));
        ssm.Update(1 / 60f);
        Assert.That(ssm.Cur, Is.EqualTo(RemotePcStates.StateSwimDash));
        Assert.That(s.Sequences[^1], Is.EqualTo("SwimDash_E"));
        Assert.That(s.Played, Does.Not.Contain(RemotePcStates.ActWaterDash));
    }

    [Test] public void NoRopeUnderTheFeetGoesToIdle() {
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b) { Climbs = new Ropes { None = true } };
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(9, 0x38, b.Position, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void RopeClimbStepsAfterTheBeginKeyAndACycleEndRestartsTheSequence() {
        // TextKeyEvent "begin" of POLE_UP (statemanager.cpp:1388-1396) starts the 400 ms step; FUN_1417e1e60 climbs 150 by its
        // ratio; EndOfSequence (:1399-1416) is the cycle's end with the sequence stopped, so the next cycle plays it again
        var (b, sm, _, _) = OnRope(new Vector3(0, -30, 0));
        Run(sm, 0.3f);
        sm.Push(Rec(9, 0x34, b.Position, new Vector2(0, 1), 0f));
        Run(sm, 0.05f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubRopeUp, RemotePcStates.ActPoleUp)));
        float z0 = b.Position.Z;
        Run(sm, 0.1f);
        Assert.That(b.Position.Z, Is.EqualTo(z0), "no step before the begin key");
        sm.StateTextKey("begin");
        Run(sm, 0.45f);
        Assert.That(b.Position.Z - z0, Is.EqualTo(150f).Within(0.5f));
        int plays = b.Played.FindAll(a => a == RemotePcStates.ActPoleUp).Count;
        sm.SequenceEnded(RemotePcStates.ActPoleUp);
        Assert.That((sm.Sub, b.Stops), Is.EqualTo((RemotePcStates.SubRopeCycleEnd, 1)));
        sm.Update(1 / 60f);   // the held up input starts the next cycle, POLE_UP from the start
        Assert.That(b.Played.FindAll(a => a == RemotePcStates.ActPoleUp).Count, Is.EqualTo(plays + 1));
        // the cycle's end with no input and no step running is the idle
        sm.SequenceEnded(RemotePcStates.ActPoleUp);
        sm.Push(Rec(9, 0x36, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.05f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubRopeIdle, RemotePcStates.ActPoleIdle)));
    }

    [Test] public void RopeSideInputTurnsAroundTheRope() {
        // vfunc_3: x > 0 turns the angle -2 rad/s with no up or down (POLE_TURN); MoveAlongRope (:1485-1515) puts the PC 20 out
        // at the angle facing the rope
        var (b, sm, _, _) = OnRope(new Vector3(0, -30, 0));
        Run(sm, 0.3f);
        sm.Push(Rec(9, 0x37, b.Position, new Vector2(1, 0), 0f));
        Run(sm, 0.5f);
        float a = -1f;   // 0.5 s at -2 rad/s from the facing's angle 0
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubRopeTurn, RemotePcStates.ActPoleTurn)));
        Assert.That(b.Position.X, Is.EqualTo(20f * MathF.Sin(a)).Within(0.3f));
        Assert.That(b.Position.Y, Is.EqualTo(20f * MathF.Cos(a) - 30f).Within(0.3f));
        Assert.That(b.RotationZ, Is.EqualTo(-a * 180f / MathF.PI).Within(1f));
        sm.SequenceEnded(RemotePcStates.ActPoleTurn);
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubRopeIdle));
    }

    [Test] public void ClimbingDownPastTheBaseFallsAndAnUnclimbableRopeLetsGoOverGround() {
        // FUN_1417e1e60: no rope under the feet and the step below the base -> StateFall; the exit shows the shadow again
        var (b, sm, r, shadow) = OnRope(new Vector3(0, -30, 0));
        Run(sm, 0.3f);
        r.Down = false;
        sm.Push(Rec(9, 0x35, b.Position, new Vector2(0, -1), 0f));
        sm.Update(1 / 60f);
        sm.StateTextKey("begin");
        var states = new List<int>();
        sm.StateChanged = states.Add;
        Run(sm, 0.4f);
        Assert.That(states[0], Is.EqualTo(RemotePcStates.StateFall), "the rope's next state (the fall lands on the fake's floor)");
        Assert.That(shadow, Is.EqualTo(new[] { false, true }));
        // the rope's Climbable flag off (:1438-1446): over ground, the let-go sub and StateFall
        (b, sm, r, _) = OnRope(new Vector3(0, -30, 0));
        Run(sm, 0.3f);
        r.Usable = false;
        sm.GroundDistance = _ => 40f;
        states.Clear();
        sm.StateChanged = states.Add;
        sm.Update(1 / 60f);
        Assert.That(states[0], Is.EqualTo(RemotePcStates.StateFall));
    }

    [Test] public void ARopeBehindTheFacingTurnsThePcToIt() {
        // vfunc_4: NiPlane(forward, pos).Distance(rope) < 0 -> the angle from the PC to the rope, the PC turned to face it
        // facing 0 looks down -Y (GetForwardDirection), so a rope at +Y is behind: yaw 180, the angle -pi, the grip at y 30 - 20
        var (b, sm, _, _) = OnRope(new Vector3(0, 30, 0));
        Assert.That(b.RotationZ, Is.EqualTo(180f).Within(0.01f));
        Run(sm, 0.3f);
        Assert.That(Vector3.Distance(b.Position, new Vector3(0, 10, 50)), Is.LessThan(0.01f));
        Assert.That(b.RotationZ, Is.EqualTo(180f).Within(0.01f));
    }

    // A ladder at (-30, 0, 0) turned 90 with a 20 extrude: StateLadder::vfunc_4 (stateladder.cpp:140-203) faces it
    // ((90 + 180) mod 360 = 270, the forward (-1, 0)) and takes the base 20 out from it toward the PC, (-10, 0), at the
    // rung FUN_1417d9880 (:563-577) picks for feet at 0: |90 + 56| < |90 + 131|, so 56 - 5
    static readonly Vector3 LadderBase = new(-10, 0, 51);

    static (Body b, RemotePcStates sm, Ropes r, List<bool> shadow) OnLadder(int sub) {
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b);
        var r = new Ropes { At = new Vector3(-30, 0, 0), Ladder = true, YawDeg = 90, ExtrudeBy = 20 };
        var shadow = new List<bool>();
        sm.Climbs = r; sm.ShadowVisible = shadow.Add;
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(RemotePcStates.StateLadder, sub, b.Position, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        return (b, sm, r, shadow);
    }

    [Test] public void LadderTakeFromTheAirFacesTheLadderAndMovesToTheRung() {
        // no take sub: side 3 (FUN_141659af0 asks a ladder 90 over the feet first), the air take (0x31) straight to the
        // base over 100 ms (FUN_1417d9240, :473-560), then holding on (0x2a, LADDER_IDLE); the shadow off
        var (b, sm, r, shadow) = OnLadder(0);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateLadder, RemotePcStates.SubLadderTakeAir)));
        Assert.That(r.Asked[0], Is.EqualTo((3, false, 90f)));
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((270f, 270f)));
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Run(sm, 0.03f);
        Assert.That(b.Position.Z, Is.InRange(10f, 45f));                   // the take's lerp, not a jump to the base
        Run(sm, 0.1f);
        Assert.That(Vector3.Distance(b.Position, LadderBase), Is.LessThan(0.01f));
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderIdle, RemotePcStates.ActLadderIdle)));
    }

    [Test] public void LadderTakesFromBelowAndFromTheTopPlayTheirTakes() {
        // 0x2f: side 1, LADDER_UP_TAKE, straight over 150 ms; 0x30: side 2, LADDER_DOWN_TAKE, over the base at the feet'
        // height in the first half of 200 ms, then down to it
        var (b, sm, r, _) = OnLadder(RemotePcStates.SubLadderTakeUp);
        Assert.That(r.Asked[0], Is.EqualTo((1, false, 90f)));
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderTakeUp, RemotePcStates.ActLadderUpTake)));
        Run(sm, 0.15f);
        Assert.That(Vector3.Distance(b.Position, LadderBase), Is.LessThan(0.01f));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubLadderIdle));
        (b, sm, r, _) = OnLadder(RemotePcStates.SubLadderTakeDown);
        Assert.That(r.Asked[0], Is.EqualTo((2, false, 90f)));
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderTakeDown, RemotePcStates.ActLadderDownTake)));
        Run(sm, 0.1f);
        Assert.That(b.Position.Z, Is.EqualTo(0f).Within(1f), "over the base at the feet' height first");
        Assert.That(b.Position.X, Is.EqualTo(-10f).Within(1f));
        Run(sm, 0.12f);
        Assert.That(Vector3.Distance(b.Position, LadderBase), Is.LessThan(0.01f));
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubLadderIdle));
    }

    [Test] public void LadderClimbStepsAfterTheBeginKeyAndTheHandsTakeTurns() {
        // vfunc_3 (:219-243): up from holding on; TextKeyEvent "begin" (:311-324) starts the 200 ms up timer, UpdateClimb
        // (:370-470) climbs 75 by its ratio; EndOfSequence (:327-344) with the move still up stops the sequence and the
        // other hand leads: LADDER_R_UP, then LADDER_L_UP
        var (b, sm, _, _) = OnLadder(0);
        Run(sm, 0.2f);
        sm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderUp, b.Position, new Vector2(0, 1), 0f, yaw: 270f));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderUp, RemotePcStates.ActLadderRUp)));
        float z0 = b.Position.Z;
        Run(sm, 0.1f);
        Assert.That(b.Position.Z, Is.EqualTo(z0), "no step before the begin key");
        sm.StateTextKey("begin");
        Run(sm, 0.25f);
        Assert.That(b.Position.Z - z0, Is.EqualTo(75f).Within(0.5f));
        sm.SequenceEnded(RemotePcStates.ActLadderRUp);
        Assert.That(b.Stops, Is.EqualTo(1));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderUp, RemotePcStates.ActLadderLUp)));
        // the end with no move left keeps the sequence; the step over, holding on plays LADDER_IDLE with the hands back
        sm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderIdle, b.Position, Vector2.Zero, 0f, yaw: 270f));
        sm.Update(1 / 60f);
        sm.SequenceEnded(RemotePcStates.ActLadderLUp);
        Run(sm, 0.05f);
        Assert.That(b.Stops, Is.EqualTo(1));
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderIdle, RemotePcStates.ActLadderIdle)));
    }

    [Test] public void TheLadderTopLandsOverTheTopThenStandsThere() {
        // no ladder above: FUN_1417d99e0 (:580-597) casts down from 75 ahead and 500 up; the hit 5 up, within 150 and
        // free of the capsule, is the 200 ms landing (0x2d, LADDER_UP_LAND): over the top first, then on it, StateIdle
        var (b, sm, r, shadow) = OnLadder(0);
        Run(sm, 0.2f);
        r.Up = false;
        b.Top = new Vector3(-85, 0, 120);
        sm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderUp, b.Position, new Vector2(0, 1), 0f, yaw: 270f));
        sm.Update(1 / 60f);
        Assert.That(Vector3.Distance(b.CastFrom, new Vector3(-85, 0, 551)), Is.LessThan(0.01f));
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderUpLand, RemotePcStates.ActLadderUpLand)));
        Run(sm, 0.1f);
        Assert.That((b.Position.X, b.Position.Y), Is.EqualTo((-10f, 0f)), "straight up over the top first");
        Assert.That(b.Position.Z, Is.InRange(100f, 125f));
        // the frame the landing ends (later frames correct toward the last record, which the sender's next one moves)
        for (int i = 0; i < 12 && sm.Cur == RemotePcStates.StateLadder; i++) sm.Update(1 / 60f);
        Assert.That(Vector3.Distance(b.Position, new Vector3(-85, 0, 125)), Is.LessThan(0.01f));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(shadow, Is.EqualTo(new[] { false, true }));
        // a top past 150 holds on instead
        (b, sm, r, _) = OnLadder(0);
        Run(sm, 0.2f);
        r.Up = false;
        b.Top = new Vector3(-85, 0, 400);
        sm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderUp, b.Position, new Vector2(0, 1), 0f, yaw: 270f));
        sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.Not.EqualTo(RemotePcStates.SubLadderUpLand));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateLadder));
    }

    [Test] public void LadderBottomLandsOnTheGroundAndAnUnclimbableLadderLetsGo() {
        // no ladder below: ground the step reaches is LADDER_DOWN_LAND (0x2e), whose end is StateIdle
        var (b, sm, r, _) = OnLadder(0);
        Run(sm, 0.2f);
        r.Down = false;
        sm.GroundDistance = _ => b.Position.Z - 20f;
        sm.Push(Rec(RemotePcStates.StateLadder, RemotePcStates.SubLadderDown, b.Position, new Vector2(0, -1), 0f, yaw: 270f));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderDown, RemotePcStates.ActLadderRDown)));
        sm.StateTextKey("begin");
        Run(sm, 0.25f);
        Assert.That((sm.Sub, b.Current), Is.EqualTo((RemotePcStates.SubLadderDownLand, RemotePcStates.ActLadderDownLand)));
        Assert.That(b.Position.Z, Is.InRange(19f, 40f));
        sm.SequenceEnded(RemotePcStates.ActLadderDownLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        // the Climbable flag off over ground: the let-go sub and StateFall
        (b, sm, r, _) = OnLadder(0);
        Run(sm, 0.2f);
        r.Usable = false;
        sm.GroundDistance = _ => 40f;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFall));
        // no ladder or rope at all: StateIdle
        var nb = new Body { Position = Vector3.Zero };
        var none = new RemotePcStates(nb) { Climbs = new Ropes { None = true } };
        none.Spawn(); Run(none, 0.1f);
        none.Push(Rec(RemotePcStates.StateLadder, 0, nb.Position, Vector2.Zero, 0f));
        none.Update(1 / 60f);
        Assert.That(none.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    // ---- StateClimb (0x1d) ----

    /// <summary>A PC 300 up facing yaw 90 (+X) takes a climb record; with <paramref name="hang"/> the take's end leaves it
    /// hanging (0x56) and a frame plays CLIMB_IDLE.</summary>
    static (Body b, RemotePcStates sm, List<bool> shadow) OnClimb(Body b, bool hang) {
        b.Position = new Vector3(0, 0, 300); b.RotationZ = 90;
        var sm = new RemotePcStates(b);
        var shadow = new List<bool>();
        sm.ShadowVisible = shadow.Add;
        sm.Spawn(); Run(sm, 0.1f);
        sm.Push(Rec(RemotePcStates.StateClimb, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
        sm.Update(1 / 60f);
        if (hang) {
            sm.SequenceEnded(sm.Sub == RemotePcStates.SubClimbTakeUp ? RemotePcStates.ActClimbUpTake : RemotePcStates.ActClimbDownTake);
            sm.Update(1 / 60f);
        }
        return (b, sm, shadow);
    }

    static void Steer(RemotePcStates sm, Body b, Vector2 move) => sm.Push(Rec(RemotePcStates.StateClimb, 0, b.Position, move, 0f, yaw: b.RotationZ));

    [Test] public void ClimbTakeFromBelowSnapsToTheWallAndHangs() {
        // StateClimb::vfunc_4 (state.cpp:1029-1056): PC::FUN_14165b500(1) finds a wall: the feet 28 off it facing it, the take
        // from below (0x60, CLIMB_UP_TAKE), the shadow off; the take's end hangs (EndOfSequence, :1160-1186)
        var b = new Body { WallAhead = (new Vector3(40, 10, 300), 180f), WallFront = true };
        var (_, sm, shadow) = OnClimb(b, false);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateClimb, RemotePcStates.SubClimbTakeUp)));
        Assert.That(b.Position, Is.EqualTo(new Vector3(40, 10, 300)));
        Assert.That((b.RotationZ, sm.TargetYaw), Is.EqualTo((180f, 180f)));
        Assert.That(shadow, Is.EqualTo(new[] { false }));
        Assert.That(b.Played[^1], Is.EqualTo(RemotePcStates.ActClimbUpTake));
        sm.SequenceEnded(RemotePcStates.ActClimbUpTake);
        sm.Update(1 / 60f);
        Assert.That((sm.Cur, sm.Sub, b.Played[^1]), Is.EqualTo((RemotePcStates.StateClimb, RemotePcStates.SubClimbHang, RemotePcStates.ActClimbIdle)));
        Assert.That(b.Position, Is.EqualTo(new Vector3(40, 10, 300)));
    }

    [Test] public void ClimbTakeFromTheTopSlidesDown() {
        // no wall ahead: the take from the top (0x61, CLIMB_DOWN_TAKE) moves 170 down a second by vfunc_68 with no gravity
        // (MoveByPhase, state.cpp:1433-1492); the state's exit turns the shadow back on
        var b = new Body();
        var (_, sm, shadow) = OnClimb(b, false);
        Assert.That((sm.Cur, sm.Sub, b.Played[^1]), Is.EqualTo((RemotePcStates.StateClimb, RemotePcStates.SubClimbTakeDown, RemotePcStates.ActClimbDownTake)));
        float z = b.Position.Z;
        Run(sm, 0.5f);
        Assert.That(b.Position.Z, Is.EqualTo(z - 85f).Within(0.5f));
        Assert.That(b.MoveFlags.Skip(b.MoveFlags.Count - 10).All(f => f.noVelocity), Is.True);
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(shadow, Is.EqualTo(new[] { false, true }));
    }

    [Test] public void ClimbExitPutsTheRunSpeedBack() {
        // StateClimb::vfunc_5 (state.cpp:1059-1064) runs StateMoveSkill::vfunc_5 (statemanager.cpp:678-686): FUN_141671960
        // of the row's run speed, so a speed the PC carried into the climb does not outlive it (StateIdle's enter keeps it)
        var b = new Body();
        var (_, sm, _) = OnClimb(b, false);
        typeof(RemotePcStates).GetProperty(nameof(RemotePcStates.Speed))!.SetValue(sm, 50f);
        sm.ChangeState(RemotePcStates.StateIdle);
        Assert.That(sm.Speed, Is.EqualTo(b.RunSpeed));
    }

    static (Body b, RemotePcStates sm, List<int> states, List<int> asked) OnWedding() {
        var asked = new List<int>();
        IReadOnlyList<string> Row(int code) { asked.Add(code); return code == 3 ? new[] { "Emotion_Wedding_A", "Emotion_Wedding_B" } : code == 4 ? new[] { "Emotion_Wedding_C" } : null; }
        var b = new Body { Position = Vector3.Zero };
        var states = new List<int>();
        var sm = new RemotePcStates(b) { WeddingEmotionNames = Row };
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        b.Sequences.Clear();
        sm.StateChanged = states.Add;
        return (b, sm, states, asked);
    }

    [Test] public void WeddingEmotionPlaysTheTableRowInTurnThenIdle() {
        // stateweddingemotiondata.cpp:81-98, 116-151, 192-228: with the table the row's first animation, at each end the
        // next one from its start, Idle after the last one when it does not loop; no move (State::vfunc_3)
        var (b, sm, states, asked) = OnWedding();
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.4f, tail: StateSync.WeddingEmotionTail(true, false, 0, 3, false)));
        Run(sm, 0.5f);
        Assert.That((sm.Cur, asked.ToArray(), b.Sequences.ToArray()), Is.EqualTo((RemotePcStates.StateWeddingEmotion, new[] { 3 }, new[] { "Emotion_Wedding_A" })));
        sm.NamedSequenceEnded();
        Assert.That((sm.Cur, sm.WeddingAnim, b.Sequences[^1]), Is.EqualTo((RemotePcStates.StateWeddingEmotion, "Emotion_Wedding_B", "Emotion_Wedding_B")));
        sm.NamedSequenceEnded();
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateWeddingEmotion, RemotePcStates.StateIdle }));
        Assert.That(Vector3.Distance(b.Position, Vector3.Zero), Is.LessThan(0.01f), "the state does not move");
    }

    [Test] public void WeddingEmotionLoopsTheRecordsAnimationForItsDuration() {
        // without the table the record's m_str70; a loop plays it again from its start at each end (PlayAnimation(.., 1,
        // true, false)) until the record's seconds are past, then Idle
        var (b, sm, states, _) = OnWedding();
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.4f, tail: StateSync.WeddingEmotionTail(false, true, 2, 0, false), anim: "Emotion_HandKiss_A"));
        Run(sm, 0.5f);
        Assert.That(b.Sequences.ToArray(), Is.EqualTo(new[] { "Emotion_HandKiss_A" }));
        int stops = b.Stops, plays = b.NamedRates.Count;
        Run(sm, 1f);
        sm.NamedSequenceEnded();
        Assert.That((sm.Cur, b.Sequences[^1], b.NamedRates.Count - plays, b.NamedRates[^1], b.Stops), Is.EqualTo((RemotePcStates.StateWeddingEmotion, "Emotion_HandKiss_A", 1, 1f, stops + 1)), "played again from its start at rate 1");
        Run(sm, 1.2f);
        sm.NamedSequenceEnded();
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateWeddingEmotion, RemotePcStates.StateIdle }));
    }

    [Test] public void WeddingEmotionWithoutARowOrAnimationGoesIdle() {
        // vfunc_4: an unknown code (or an empty row) and, without the table, an empty m_str70 go to Idle (vfunc_59(1))
        var (b, sm, states, asked) = OnWedding();
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.4f, tail: StateSync.WeddingEmotionTail(true, true, 5, 9, false)));
        Run(sm, 0.5f);
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.6f, tail: StateSync.WeddingEmotionTail(false, false, 0, 0, false)));
        Run(sm, 0.7f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateWeddingEmotion, RemotePcStates.StateIdle, RemotePcStates.StateWeddingEmotion, RemotePcStates.StateIdle }));
        Assert.That((asked.ToArray(), b.Sequences.Count), Is.EqualTo((new[] { 9 }, 0)));
    }

    [Test] public void WeddingEmotionEntersAgainOnlyForAnotherRowOrAnimation() {
        // vfunc_22 (stateweddingemotiondata.cpp:233-253): the same code keeps the row playing; another code, the table
        // flag or (without the table) another animation enters the state again
        var (b, sm, states, asked) = OnWedding();
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.4f, tail: StateSync.WeddingEmotionTail(true, true, 30, 3, false)));
        Run(sm, 0.5f);
        sm.NamedSequenceEnded();
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.6f, tail: StateSync.WeddingEmotionTail(true, true, 30, 3, false)));
        Run(sm, 0.7f);
        Assert.That((sm.WeddingAnim, asked.Count), Is.EqualTo(("Emotion_Wedding_B", 1)), "the same row keeps playing");
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 0.8f, tail: StateSync.WeddingEmotionTail(true, true, 30, 4, false)));
        Run(sm, 0.9f);
        Assert.That((sm.WeddingAnim, asked.ToArray()), Is.EqualTo(("Emotion_Wedding_C", new[] { 3, 4 })));
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 1.0f, tail: StateSync.WeddingEmotionTail(false, true, 30, 0, false), anim: "Emotion_HandKiss_A"));
        Run(sm, 1.1f);
        Assert.That(sm.WeddingAnim, Is.EqualTo("Emotion_HandKiss_A"));
        sm.Push(Rec(RemotePcStates.StateWeddingEmotion, 0, b.Position, Vector2.Zero, 1.2f, tail: StateSync.WeddingEmotionTail(false, true, 30, 0, false), anim: "Emotion_HandKiss_A"));
        Run(sm, 1.3f);
        Assert.That(b.Sequences.Count(n => n == "Emotion_HandKiss_A"), Is.EqualTo(1), "the same animation does not enter again");
        Assert.That(states.Count(s => s == RemotePcStates.StateIdle), Is.EqualTo(0));
    }

    static (Body b, RemotePcStates sm, List<int> states) OnIdle(RemotePcStates sm = null, Body b = null) {
        b ??= new Body { Position = Vector3.Zero };
        sm ??= new RemotePcStates(b);
        var states = new List<int>();
        sm.Spawn();
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
        Run(sm, 0.3f);
        b.Sequences.Clear();
        sm.StateChanged = states.Add;
        return (b, sm, states);
    }

    [Test] public void TriggerEmotionKeepsTheSequenceAndEndsInIdle() {
        // A remote's StateTriggerEmotionData is the default one (no vfunc_1/2 reads the record): mode 0, no list, so
        // vfunc_4 plays nothing and the playing sequence goes on; EndOfSequence @0x1417c47d0 (stateemotionidle.cpp:431-461)
        // then takes index 1 >= count 0 -> StateIdle. Whole list: both end paths (a named sequence, an action-table one).
        foreach (bool named in new[] { true, false }) {
            var (b, sm, states) = OnIdle();
            b.Position = new Vector3(5, 5, 0);
            sm.Push(Rec(RemotePcStates.StateTriggerEmotion, 0, new Vector3(80, 0, 0), new Vector2(1, 0), 0.4f));
            Run(sm, 0.4f);
            Assert.That((sm.Cur, b.Sequences.Count), Is.EqualTo((RemotePcStates.StateTriggerEmotion, 0)), "plays nothing on enter");
            var at = b.Position;
            Run(sm, 0.3f);
            Assert.That(b.Position, Is.EqualTo(at), "State::vfunc_3 moves nothing");
            if (named) sm.NamedSequenceEnded(); else sm.SequenceEnded(b.Current);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), named ? "named end" : "action end");
            Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateTriggerEmotion, RemotePcStates.StateIdle }));
        }
    }

    static (Body b, RemotePcStates sm, List<int> states, Dictionary<int, (Vector3, float, short)> npcs) OnFollow() {
        var npcs = new Dictionary<int, (Vector3, float, short)>();
        var b = new Body { Position = Vector3.Zero };
        var sm = new RemotePcStates(b) {
            FollowNpcPose = id => npcs.TryGetValue(id, out var n) ? n : null,
            FollowSequenceName = k => k == 5 ? "Npc_Seq_A" : k == 6 ? "Npc_Seq_B" : null,
        };
        var (_, _, states) = OnIdle(sm, b);
        return (b, sm, states, npcs);
    }

    [Test] public void TriggerFollowNpcCopiesTheNpcAndPlaysItsKeyOncePerChange() {
        // StateTriggerFollowNpc (stateemotionidle.cpp:467-597): vfunc_2 takes the npc id from the record's m_n64; vfunc_3
        // puts the pc on the npc (vfunc_19 + SetRotationAndTargetYaw) and plays the sequence of the npc's animation key
        // at rate 1 when it is nonzero and changed; -2 / -3 play Jump_Down_A
        var (b, sm, states, npcs) = OnFollow();
        npcs[77] = (new Vector3(300, 200, 50), 90f, 5);
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.4f, skill: 77));
        Run(sm, 0.2f);
        Assert.That((sm.Cur, sm.FollowedNpc, b.Position, b.RotationZ), Is.EqualTo((RemotePcStates.StateTriggerFollowNpc, 77, new Vector3(300, 200, 50), 90f)));
        Assert.That((b.Sequences.ToArray(), b.NamedRates.ToArray()), Is.EqualTo((new[] { "Npc_Seq_A" }, new[] { 1f })));
        npcs[77] = (new Vector3(320, 210, 50), 45f, 5);
        Run(sm, 0.2f);
        Assert.That((b.Position, b.RotationZ, b.NamedRates.Count), Is.EqualTo((new Vector3(320, 210, 50), 45f, 1)), "the same key plays once");
        npcs[77] = (new Vector3(320, 210, 50), 45f, 0);
        Run(sm, 0.1f);
        Assert.That(b.NamedRates.Count, Is.EqualTo(1), "key 0 plays nothing");
        foreach (short k in new short[] { -2, 6, -3 }) {
            npcs[77] = (new Vector3(320, 210, 50), 45f, k);
            Run(sm, 0.1f);
            Assert.That(b.Sequences[^1], Is.EqualTo(k == 6 ? "Npc_Seq_B" : "Jump_Down_A"), $"key {k}");
        }
        Assert.That(b.NamedRates.Count, Is.EqualTo(4));
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateTriggerFollowNpc }));
    }

    [Test] public void TriggerFollowNpcWithoutTheNpcIsIdle() {
        // vfunc_4 (:490-507) and vfunc_3 (:513-520): FindNpcById failing -> StateIdle, on enter and on any later frame
        var (b, sm, states, npcs) = OnFollow();
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.4f, skill: 12));
        Run(sm, 0.2f);
        Assert.That(states, Is.EqualTo(new[] { RemotePcStates.StateTriggerFollowNpc, RemotePcStates.StateIdle }), "no npc at enter");
        npcs[13] = (new Vector3(10, 0, 0), 0f, 0);
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.7f, skill: 13));
        Run(sm, 0.2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTriggerFollowNpc));
        npcs.Remove(13);
        Run(sm, 0.1f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), "the npc gone later");
    }

    [Test] public void TriggerFollowNpcEntersAgainOnlyForAnotherNpc() {
        // vfunc_25 @0x1417c4fe0 (:568-578): the same npc keeps the state (the last key stays), another npc enters it again
        var (b, sm, states, npcs) = OnFollow();
        npcs[1] = (new Vector3(10, 0, 0), 0f, 5);
        npcs[2] = (new Vector3(90, 0, 0), 0f, 5);
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.4f, skill: 1));
        Run(sm, 0.2f);
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.6f, skill: 1));
        Run(sm, 0.2f);
        Assert.That((states.Count, b.NamedRates.Count), Is.EqualTo((1, 1)), "same npc");
        sm.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, b.Position, Vector2.Zero, 0.8f, skill: 2));
        Run(sm, 0.2f);
        Assert.That((states.Count, sm.FollowedNpc, b.Position.X, b.NamedRates.Count), Is.EqualTo((2, 2, 90f, 2)), "another npc: the key plays again");
    }

    [Test] public void AMountFollowsTheNpcOfItsRidersRecord() {
        // Ridee registers 0x46 (ridee.cpp:365-374); PCBase::vfunc_59 passes the rider's record on, so the mount's
        // StateTriggerFollowNpcData reads the same m_n64
        var npcs = new Dictionary<int, (Vector3, float, short)> { [40] = (new Vector3(60, 60, 0), 180f, 0) };
        var rb = new Body { Position = Vector3.Zero };
        var rider = new RemotePcStates(new Body());
        var ridee = new RemotePcStates(rb, ridee: true) { FollowNpcPose = id => npcs.TryGetValue(id, out var n) ? n : null };
        rider.Spawn(); ridee.Spawn();
        rider.RideOn(ridee, 100, 100);
        rider.Push(Rec(RemotePcStates.StateTriggerFollowNpc, 0, Vector3.Zero, Vector2.Zero, 0.1f, skill: 40));
        Run(rider, 0.2f); Run(ridee, 0.2f);
        Assert.That((rider.Cur, ridee.Cur, ridee.FollowedNpc, rb.Position), Is.EqualTo((RemotePcStates.StateRide, RemotePcStates.StateTriggerFollowNpc, 40, new Vector3(60, 60, 0))));
    }

    // ---- StateObserver (0x3f) ----

    /// <summary>A PC in Idle whose body and shadow calls are logged ("body+"/"body-", "shadow+"/"shadow-").</summary>
    static (Body b, RemotePcStates sm, List<string> log, bool[] shown) OnObserver() {
        var (b, sm, _) = OnIdle();
        var log = new List<string>();
        var shown = new[] { true };
        sm.BodyShown = on => { shown[0] = on; log.Add(on ? "body+" : "body-"); };
        sm.BodyIsShown = () => shown[0];
        sm.ShadowEnabled = on => log.Add(on ? "shadow+" : "shadow-");
        return (b, sm, log, shown);
    }

    [Test] public void ObserverHidesTheBodyAndShadowAndDoesNotMove() {
        // StateObserver::vfunc_4 (stateobserver.cpp:268-291): vfunc_23(1) + vfunc_31(false); vfunc_3 (:304-317) moves
        // nothing (State::vfunc_3 is empty) and calls nothing while the body stays hidden
        var (b, sm, log, _) = OnObserver();
        sm.Push(Rec(RemotePcStates.StateObserver, 0, new Vector3(200, 0, 0), new Vector2(1, 0), 0.3f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateObserver));
        Assert.That(log, Is.EqualTo(new[] { "body-", "shadow-" }));
        var at = b.Position;
        Run(sm, 0.3f);
        Assert.That(log, Is.EqualTo(new[] { "body-", "shadow-" }), "no calls while hidden");
        Assert.That(b.Position, Is.EqualTo(at), "no move");
    }

    [Test] public void ObserverHidesABodyShownAgainEachFrame() {
        // vfunc_3: FUN_14123c660() == 0 (something showed the body) -> vfunc_23(1) + vfunc_31(false) again
        var (_, sm, log, shown) = OnObserver();
        sm.Push(Rec(RemotePcStates.StateObserver, 0, Vector3.Zero, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        log.Clear();
        shown[0] = true;
        sm.Update(1 / 60f);
        Assert.That(log, Is.EqualTo(new[] { "body-", "shadow-" }));
        Assert.That(shown[0], Is.False);
    }

    [Test] public void LeavingObserverShowsTheBodyAndShadow() {
        // vfunc_5 (stateobserver.cpp:293-302): another state shows the body and enables the shadow (the client's
        // PC::vfunc_31 still reads 0x3f there and keeps it off: a visible bug, fixed here); a forced re-enter of 0x3f shows
        // nothing (whole list: the re-enter and the way out)
        var (_, sm, log, shown) = OnObserver();
        sm.Push(Rec(RemotePcStates.StateObserver, 0, Vector3.Zero, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        log.Clear();
        sm.ChangeState(RemotePcStates.StateObserver, 0, true);
        Assert.That(log, Is.EqualTo(new[] { "body-", "shadow-" }), "re-enter hides only");
        log.Clear();
        sm.Push(Rec(1, 0, Vector3.Zero, Vector2.Zero, 0f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(log, Is.EqualTo(new[] { "body+", "shadow+" }));
        Assert.That(shown[0], Is.True);
    }

    // ---- StateNurturing (0x40) ----

    static string NurtureName(int sub) => sub switch { 0xa7 => "Gift", 0xa5 => "Feed", 0xa6 => "Play", _ => "React" };

    [Test] public void NurturingPlaysTheSubsSequenceAgainAtEachEndAndTendsThePet() {
        // StateNurturing::vfunc_4 (statenurturing.cpp:171-232): PlayAnimation(GetActionAnimation(), 1, ...) by the sub, the
        // nearest cube's pet from the PC's position; vfunc_3 a zero move; EndOfSequence (:301-308) the sequence again;
        // vfunc_5 (:245-265) vfunc_23(0) and the pet back to idle. Whole list: the gift, feed and play subs and another.
        foreach (int sub in new[] { 0xa7, 0xa5, 0xa6, 0x9 }) {
            var (b, sm, states) = OnIdle();
            var log = new List<string>();
            sm.NurturingAnimation = NurtureName;
            sm.NurturingEntered = (n, at) => log.Add($"pet {n:x} {at.X}");
            sm.NurturingExited = () => log.Add("pet idle");
            sm.BodyShown = on => log.Add(on ? "body+" : "body-");
            sm.Push(Rec(RemotePcStates.StateNurturing, sub, new Vector3(40, 0, 0), Vector2.Zero, 0f));
            sm.Update(1 / 60f);
            Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateNurturing, sub)));
            Assert.That(b.Sequences[^1], Is.EqualTo(NurtureName(sub)), $"sub {sub:x}");
            Assert.That(log, Is.EqualTo(new[] { $"pet {sub:x} {b.Position.X}" }));
            var at = b.Position;
            Run(sm, 0.3f);
            Assert.That(b.Position, Is.EqualTo(at), "zero move");
            int stops = b.Stops;
            sm.NamedSequenceEnded();
            Assert.That((sm.Cur, b.Stops, b.Sequences[^1]), Is.EqualTo((RemotePcStates.StateNurturing, stops + 1, NurtureName(sub))),
                "the end plays it again");
            log.Clear();
            sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
            Assert.That(log, Is.EqualTo(new[] { "body+", "pet idle" }));
            Assert.That(states[0], Is.EqualTo(RemotePcStates.StateNurturing));
        }
    }

    [Test] public void TaxiCallRunsItsPhasesWithoutAMoveThenIdle() {
        // StateTaxiCall::vfunc_4 (statetaxicalldata.cpp:167-215) starts the phases, vfunc_3 (:239-300) runs them with the
        // frame's time and no vfunc_68 (no move, even with the record's move input), the end after 0x6a goes to Idle
        // (vfunc_59(1)); vfunc_5 (:222-233) on the way out, once, also for a record of another state.
        foreach (bool byRecord in new[] { false, true }) {
            var (b, sm, states) = OnIdle();
            var log = new List<string>();
            float timer = 0;
            sm.TaxiCallEntered = () => { log.Add("enter"); timer = 0; };
            sm.TaxiCallFrame = dt => { timer += dt; if (!byRecord && timer >= 1f) sm.ChangeState(RemotePcStates.StateIdle); };
            sm.TaxiCallLeft = () => log.Add("left");
            sm.Push(Rec(RemotePcStates.StateTaxiCall, 0, b.Position, new Vector2(1, 0), 0f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTaxiCall));
            Assert.That(log, Is.EqualTo(new[] { "enter" }));
            var at = b.Position;
            Run(sm, 0.5f);
            Assert.That(b.Position, Is.EqualTo(at), "no move");
            Assert.That(timer, Is.GreaterThan(0.4f), "the frame's time reaches the phases");
            if (byRecord) {
                sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0.6f));
                sm.Update(1 / 60f);
            }
            else Run(sm, 0.7f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), byRecord ? "record" : "phase end");
            Assert.That(log, Is.EqualTo(new[] { "enter", "left" }));
            Assert.That(states[0], Is.EqualTo(RemotePcStates.StateTaxiCall));
        }
    }

    [Test] public void TaxiCallHitGoesToIdleOutsideTheLeavePhase() {
        // StateTaxiCall::vfunc_6 (statetaxicalldata.cpp:319-326): a hit sends the owner to Idle (vfunc_59(1)) and shows its
        // body (vfunc_23(0), the exit's) unless the phase is 0x69, where the call goes on
        foreach (bool leavePhase in new[] { false, true }) {
            var (b, sm, states) = OnIdle();
            var log = new List<string>();
            sm.TaxiCallEntered = () => log.Add("enter");
            sm.TaxiCallLeft = () => log.Add("left");
            sm.TaxiCallHurt = () => !leavePhase;
            sm.Push(Rec(RemotePcStates.StateTaxiCall, 0, b.Position, Vector2.Zero, 0f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTaxiCall));
            sm.Hurt();
            if (leavePhase) {
                Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateTaxiCall), "0x69 keeps the call");
                Assert.That(log, Is.EqualTo(new[] { "enter" }));
            }
            else {
                Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle), "a hit ends the call");
                Assert.That(log, Is.EqualTo(new[] { "enter", "left" }), "the exit (body shown) runs once");
                sm.Hurt();
                Assert.That(log, Is.EqualTo(new[] { "enter", "left" }));
            }
        }
    }

    [Test] public void InteractionPlaysTheRecordsAnimationOrTheRowsPickAndEntersAgainOnEachRecord() {
        // StateInteraction::vfunc_4 (@0x1417d0e70, stateinteractdata.cpp:244-319): sub 0x8a plays the data's animation (the
        // record's m_str70, StateInteractData::vfunc_2 @0x1417d0d10, :228-233), else with a row one of its ReactAnis, else
        // "Object_React_A"; 0x8b / 0x8c play the row's success / fail animation. vfunc_25 returns false (:429), so a record of the
        // same state enters again. vfunc_3 (@0x1417d1700) moves by zero: the record's move input does not move the PC.
        var (b, sm, _) = OnIdle();
        var asked = new List<(int row, int sub)>();
        sm.InteractAnimation = (row, sub) => {
            asked.Add((row, sub));
            return row != 7 ? null : sub switch { RemotePcStates.SubInteractReact => "Pick_A", RemotePcStates.SubInteractSuccess => "Win_A", _ => "Lose_A" };
        };
        var at = b.Position;
        // FUN_1417dc230 plays a record returned past a held one again the next frame: a state that enters again on its own
        // id enters twice per record, so each record gets two frames and the asks are compared without repeats
        void Send(int sub, int row, string anim) {
            sm.Push(Rec(RemotePcStates.StateInteraction, sub, b.Position, new Vector2(1, 0), 0f, skill: row, anim: anim));
            sm.Update(1 / 60f);
            sm.Update(1 / 60f);
        }
        Send(RemotePcStates.SubInteractReact, 7, "Data_Anim");
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateInteraction));
        Assert.That(b.Sequences, Is.EqualTo(new[] { "Data_Anim" }));
        Assert.That(sm.InteractAnim, Is.EqualTo("Data_Anim"));
        Assert.That(asked, Is.Empty, "the data's animation comes first");
        Send(RemotePcStates.SubInteractReact, 7, null);
        Send(RemotePcStates.SubInteractSuccess, 7, null);
        Send(RemotePcStates.SubInteractFail, 7, null);
        Send(RemotePcStates.SubInteractReact, 99, null);
        Assert.That(b.Sequences, Is.EqualTo(new[] { "Data_Anim", "Pick_A", "Win_A", "Lose_A", "Object_React_A" }));
        Assert.That(asked.Distinct(), Is.EqualTo(new[] { (7, 0x8a), (7, 0x8b), (7, 0x8c), (99, 0x8a) }));
        Run(sm, 0.3f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateInteraction));
        Assert.That(b.Position, Is.EqualTo(at), "no move");
    }

    [Test] public void InteractionNpcAndAutoInteractionPlayTheirReactWithoutAMove() {
        // StateInteractionNpc::vfunc_4 (@0x1417d2b30, stateinteractdata.cpp:576-616) has no data animation: "Object_React_A".
        // StateAutoInteraction::vfunc_4 (@0x1417d3220, :684-704) plays "Object_React_C" and drops a held item for any PC.
        // Neither vfunc_3 (@0x1417d3440 for the auto one) moves the PC.
        foreach (var (state, anim, drops) in new[] {
            (RemotePcStates.StateInteractionNpc, "Object_React_A", 0), (RemotePcStates.StateAutoInteraction, "Object_React_C", 1) }) {
            var (b, sm, states) = OnIdle();
            int dropped = 0;
            sm.HeldItemDropped = () => dropped++;
            var at = b.Position;
            int moves = b.Moves.Count;
            sm.Push(Rec(state, 0, b.Position, new Vector2(1, 0), 0f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(state));
            Assert.That(b.Sequences, Is.EqualTo(new[] { anim }));
            Assert.That(dropped, Is.EqualTo(drops));
            Run(sm, 0.3f);
            Assert.That(b.Position, Is.EqualTo(at));
            Assert.That(b.Moves.Count, Is.EqualTo(moves), "no vfunc_68");
            Assert.That(states, Is.EqualTo(new[] { state }));
        }
    }

    [Test] public void HomemadePlaysItsSubsAnimationAndEndsInIdleUnlessHarvesting() {
        // StateHomemade::vfunc_4 (@0x140ca4460, statehomemade.cpp:151-190) plays GetActionAnimation (@0x140ca4e50) and drops a held
        // item for any PC; vfunc_3 (@0x140ca49d0) moves by zero; EndOfSequence (@0x140ca4d50, :268-280) in 0x8f does nothing, in
        // another sub goes to Idle (HasCubeInReach reads MyPC's cubes: none for another PC); vfunc_5 (@0x140ca4930) shows the body.
        // vfunc_25 returns false (:284): a record of the same state enters again.
        foreach (var (sub, anim) in new[] { (0x8f, "Object_React_C"), (0x90, "Breed_End_A"), (0x91, "Breed_End_B"), (0x8e, "Breed_Idle_A") }) {
            var (b, sm, _) = OnIdle();
            int dropped = 0;
            var shown = new List<bool>();
            sm.HeldItemDropped = () => dropped++;
            sm.BodyShown = shown.Add;
            var at = b.Position;
            sm.Push(Rec(RemotePcStates.StateHomemade, sub, b.Position, new Vector2(1, 0), 0f));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomemade));
            Assert.That(b.Sequences, Is.EqualTo(new[] { anim }));
            Assert.That(dropped, Is.EqualTo(1));
            Run(sm, 0.3f);
            Assert.That(b.Position, Is.EqualTo(at), "no move");
            int before = dropped;
            sm.NamedSequenceEnded();
            if (sub == 0x8f) {
                Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomemade), "the harvest waits");
                sm.Push(Rec(RemotePcStates.StateHomemade, 0x90, b.Position, Vector2.Zero, 0.01f));
                sm.Update(1 / 60f);
                Assert.That(b.Sequences, Is.EqualTo(new[] { anim, "Breed_End_A" }), "enters again");
                Assert.That(dropped, Is.GreaterThan(before), "the entry drops again");
                sm.NamedSequenceEnded();
            }
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
            Assert.That(shown, Does.Contain(true), "the exit shows the body");
        }
    }

    [Test] public void HomemadeSubWait0x92AndInteractSubWait0x8dFollowRemotePcBadgeLoop() {
        // StateHomemade sub 0x92 (SubHomemadeWait, statehomemade.cpp:274, :296-305) on a remote PC wearing the
        // Auto-Gathering Badge: vfunc_4 plays "Breed_Idle_A" and drops any held item; vfunc_25 returns false (:284) so
        // 0x90 -> 0x92 -> 0x8f re-enters each time; EndOfSequence (:268-280) always transitions to Idle because
        // HasCubeInReach(0) checks State::FUN_1417b84b0() (null for another PC).
        var (b, sm, _) = OnIdle();
        int dropped = 0;
        sm.HeldItemDropped = () => dropped++;
        void SendHm(int sub) {
            sm.Push(Rec(RemotePcStates.StateHomemade, sub, b.Position, Vector2.Zero, 0f));
            sm.Update(1 / 60f);
            sm.Update(1 / 60f);
        }

        SendHm(RemotePcStates.SubHomemadeHarvest);
        SendHm(RemotePcStates.SubHomemadeEndA);
        int dropsBeforeWait = dropped;
        SendHm(RemotePcStates.SubHomemadeWait);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomemade));
        Assert.That(b.Sequences, Is.EqualTo(new[] { "Object_React_C", "Breed_End_A", "Breed_Idle_A" }));
        Assert.That(dropped, Is.GreaterThan(dropsBeforeWait));

        // EndOfSequence on sub 0x92 on a remote PC transitions to Idle (FUN_1417b84b0() == 0 -> HasCubeInReach(0) == 0)
        sm.NamedSequenceEnded();
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));

        // Remote PC re-enters 0x8f on next auto-harvest loop iteration
        SendHm(RemotePcStates.SubHomemadeHarvest);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomemade));
        Assert.That(b.Sequences[^1], Is.EqualTo("Object_React_C"));

        // StateInteraction sub 0x8d (SubInteractWait, stateinteractdata.cpp:257-318, :412-426) on a remote PC:
        // vfunc_4 has no animation branch for 0x8d; EndOfSequence returns early on FUN_1417b8560() == 0; next 0x8a plays react.
        var (bi, smi, _) = OnIdle();
        smi.InteractAnimation = (row, sub) => row != 7 ? null : sub switch {
            RemotePcStates.SubInteractReact => "Mining_A",
            RemotePcStates.SubInteractSuccess => "Mining_End_A",
            _ => "Mining_End_B",
        };
        void SendInt(int sub) {
            smi.Push(Rec(RemotePcStates.StateInteraction, sub, bi.Position, Vector2.Zero, 0f, skill: 7));
            smi.Update(1 / 60f);
            smi.Update(1 / 60f);
        }
        SendInt(RemotePcStates.SubInteractReact);
        SendInt(RemotePcStates.SubInteractSuccess);
        SendInt(RemotePcStates.SubInteractWait);
        Assert.That(smi.Cur, Is.EqualTo(RemotePcStates.StateInteraction));
        Assert.That(bi.Sequences, Is.EqualTo(new[] { "Mining_A", "Mining_End_A" }), "0x8d plays no sequence in vfunc_4");
        smi.NamedSequenceEnded();
        Assert.That(smi.Cur, Is.EqualTo(RemotePcStates.StateInteraction), "EndOfSequence is MyPC-only");
        SendInt(RemotePcStates.SubInteractReact);
        Assert.That(bi.Sequences, Is.EqualTo(new[] { "Mining_A", "Mining_End_A", "Mining_A" }));
    }

    [Test] public void HomeConvenientPlaysTheCallThenIdlesAndLeavesTheTickAfter() {
        // StateHomeConvenient::vfunc_4 (@0x140ddd120, statehomeconvenient.cpp:242-273): sub 0x88, the kind's animation, the end at
        // the duration + 100 ms, a held item dropped for any PC; vfunc_3 (@0x140ddd4c0, :305-322) moves by zero and at the end in
        // 0x88 runs Finish (@0x140ddd950, :187-232): the idle, then 0x89 for kinds 1-3 (the bank and the doctor); in 0x89 the end
        // goes to vfunc_7(1): the body shown and Idle. Another kind stays in 0x88 on the idle.
        foreach (int kind in new[] { 1, 3, 0 }) {
            var (b, sm, _) = OnIdle();
            int dropped = 0;
            var shown = new List<bool>();
            var askedKinds = new List<int>();
            sm.HeldItemDropped = () => dropped++;
            sm.BodyShown = shown.Add;
            sm.HomeConvenientAnimation = k => { askedKinds.Add(k); return k == 3 ? "EmergencyHelicopter_A" : "Object_React_A"; };
            sm.HomeConvenientDuration = k => 500;
            var at = b.Position;
            int idles = b.Played.Count;
            sm.Push(Rec(RemotePcStates.StateHomeConvenient, 0x88, b.Position, new Vector2(1, 0), 0f, anim: kind.ToString()));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomeConvenient));
            Assert.That(askedKinds, Is.EqualTo(new[] { kind }));
            Assert.That(b.Sequences, Is.EqualTo(new[] { kind == 3 ? "EmergencyHelicopter_A" : "Object_React_A" }));
            Assert.That(dropped, Is.EqualTo(1));
            Run(sm, 0.53f);
            Assert.That(b.Current, Is.Not.EqualTo(RemotePcStates.ActIdle), "before duration + 100 ms");
            Assert.That(b.Position, Is.EqualTo(at), "no move");
            Run(sm, 0.1f);
            if (kind == 0) {
                Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateHomeConvenient));
                Assert.That(b.Current, Is.EqualTo(RemotePcStates.ActIdle));
                Assert.That(b.Played.Skip(idles).Count(a => a == RemotePcStates.ActIdle), Is.EqualTo(1), "the idle plays once");
                continue;
            }
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
            Assert.That(shown, Does.Contain(true));
        }
    }

    [Test] public void HomeConvenientAndCashCallHitsGoToIdleWithTheBodyShown() {
        // StateHomeConvenient::vfunc_6 (@0x140ddd6b0, statehomeconvenient.cpp:342-345) and StateCashCall::vfunc_6 (@0x141023330,
        // statecashcalldata.cpp:274-278, never in phase 0x69 for another PC) go to vfunc_7(1): the body shown and Idle.
        foreach (int state in new[] { RemotePcStates.StateHomeConvenient, RemotePcStates.StateCashCall }) {
            var (b, sm, _) = OnIdle();
            var shown = new List<bool>();
            var log = new List<string>();
            sm.BodyShown = shown.Add;
            sm.CashCallEntered = k => log.Add($"enter {k}");
            sm.CashCallLeft = () => log.Add("left");
            sm.Push(Rec(state, 0x88, b.Position, Vector2.Zero, 0f, anim: "1"));
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(state));
            sm.Hurt();
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
            Assert.That(shown, Does.Contain(true));
            if (state == RemotePcStates.StateCashCall) Assert.That(log, Is.EqualTo(new[] { "enter 1", "left" }));
            else Assert.That(log, Is.Empty);
            sm.Hurt();
            Assert.That(log.Count, Is.LessThanOrEqualTo(2));
        }
    }

    [Test] public void CashCallRunsItsPhasesWithoutAMoveAndLeavesOnce() {
        // StateCashCall::vfunc_3 (@0x141023110, statecashcalldata.cpp:236-257) moves by zero, then runs the phases with the
        // frame's time; the kind is atoi of the record's m_str70 (StateCashCallData::vfunc_2 @0x141022b20); vfunc_5 (@0x141022f60)
        // on the way out, once.
        var (b, sm, states) = OnIdle();
        var log = new List<string>();
        float time = 0;
        int moves = b.Moves.Count;
        sm.CashCallEntered = k => log.Add($"enter {k}");
        sm.CashCallFrame = dt => time += dt;
        sm.CashCallLeft = () => log.Add("left");
        var at = b.Position;
        sm.Push(Rec(RemotePcStates.StateCashCall, 0, b.Position, new Vector2(1, 0), 0f, anim: "2"));
        sm.Update(1 / 60f);
        Assert.That(log, Is.EqualTo(new[] { "enter 2" }));
        Run(sm, 0.5f);
        Assert.That(b.Position, Is.EqualTo(at));
        Assert.That(b.Moves.Count, Is.GreaterThan(moves), "vfunc_68 with a zero move");
        Assert.That(time, Is.GreaterThan(0.45f));
        sm.Push(Rec(1, 0, b.Position, Vector2.Zero, 0.6f));
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(log, Is.EqualTo(new[] { "enter 2", "left" }));
        Assert.That(states[0], Is.EqualTo(RemotePcStates.StateCashCall));
    }

    [Test] public void TaxiCallCrawlDashAndWeddingEntersPlayAtRateOne() {
        // State::vfunc_4 (state.cpp:599-609) sets the rate to 1 (vfunc_10(..., 1.0f, 0)) at the top of StateTaxiCall::vfunc_4
        // (statetaxicalldata.cpp:170), StateCrawl::vfunc_4 (state.cpp:1642), StateDash::vfunc_4 (:1784) and
        // StateWeddingEmotion::vfunc_4 (stateweddingemotiondata.cpp:118): a PC walking at 1.3 enters at 1
        var cases = new (int state, int sub, string tail)[] {
            (RemotePcStates.StateTaxiCall, 0, null), (RemotePcStates.StateCrawl, 0x1c, null),
            (RemotePcStates.StateDash, 0x1d, null), (RemotePcStates.StateWeddingEmotion, 0, "wedding"),
        };
        Assert.Multiple(() => {
        foreach (var (state, sub, tail) in cases) {
            var (b, sm, _, _) = OnWedding();
            b.AnimSpeed = 1.3f;
            var rec = tail == null ? Rec(state, sub, b.Position, Vector2.Zero, 0.4f)
                : Rec(state, sub, b.Position, Vector2.Zero, 0.4f, tail: StateSync.WeddingEmotionTail(true, false, 0, 3, false));
            sm.Push(rec);
            Run(sm, 0.5f);
            Assert.That(sm.Cur, Is.EqualTo(state), $"state {state:x}");
            Assert.That(b.AnimSpeed, Is.EqualTo(1f), $"state {state:x}: the enter's rate");
            if (state == RemotePcStates.StateWeddingEmotion || state == RemotePcStates.StateCrawl)
                Assert.That(b.NamedRates[^1], Is.EqualTo(1f), $"state {state:x}: the played rate");
        }
        });
    }

    [Test] public void ClimbWithoutASkillLevelRowFallsBackToIdle() {
        // StateMoveSkill::vfunc_4: no level row of the record's skill -> the fallback, StateIdle (state.cpp:1008)
        var b = new Body { Position = new Vector3(0, 0, 300), WallAhead = (new Vector3(40, 10, 300), 180f) };
        var states = new List<int>();
        var sm = new RemotePcStates(b) { HasSkillLevel = (_, _) => false };
        sm.Spawn(); Run(sm, 0.1f);
        sm.StateChanged = states.Add;
        sm.Push(Rec(RemotePcStates.StateClimb, 0, b.Position, Vector2.Zero, 0f, skill: 20000001, level: 1));
        sm.Update(1 / 60f);
        Assert.That(states.Take(2), Is.EqualTo(new[] { RemotePcStates.StateClimb, RemotePcStates.StateIdle }));
        Assert.That(b.Position, Is.Not.EqualTo(new Vector3(40, 10, 300)));
    }

    [Test] public void ClimbUpMovesAtClimbSpeedVAndAlternatesHands() {
        // up: 300 a second while a wall is in front of the hands (MoveUp, state.cpp:1497-1503); CLIMB_R_UP, then at its
        // end with the move still up the animation stops and CLIMB_L_UP leads (EndOfSequence, vfunc_9 :1106-1145)
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f };
        var (_, sm, _) = OnClimb(b, true);
        Steer(sm, b, new Vector2(0, 1));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Played[^1]), Is.EqualTo((RemotePcStates.SubClimbUp, RemotePcStates.ActClimbRUp)));
        Run(sm, 0.5f);
        Assert.That(Vector3.Distance(b.Moves[^1].move, new Vector3(0, 0, 300f / 60f)), Is.LessThan(1e-4f));
        Assert.That((b.Position.X, b.Position.Y), Is.EqualTo((0f, 0f)));
        int stops = b.Stops;
        sm.SequenceEnded(RemotePcStates.ActClimbRUp);
        sm.Update(1 / 60f);
        Assert.That((b.Stops, b.Played[^1]), Is.EqualTo((stops + 1, RemotePcStates.ActClimbLUp)));
        // no wall in front: no move up
        b.WallFront = false;
        float z = b.Position.Z;
        Run(sm, 0.05f);
        Assert.That(b.Position.Z, Is.EqualTo(z));
    }

    [Test] public void ClimbByTheViewersClickMoveMovesOnTheInputWithoutTheWallTests() {
        // StateClimb::FUN_1417be990 (state.cpp:1541-1567): with the viewer's click-to-move moving (CMouseController::HasMove)
        // and an up/down/side sub, the input moves along -(facing x Z) at climbSpeedH and up at climbSpeedV with no wall
        // test, and the phase moves are skipped
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f, SideLeft = true, SideRight = true };
        var (_, sm, _) = OnClimb(b, true);
        bool clicking = false;
        sm.ViewerClickMoves = () => clicking;
        Steer(sm, b, new Vector2(0, 1));
        sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubClimbUp));
        Run(sm, 0.5f);
        b.WallFront = false;
        float z = b.Position.Z;
        Run(sm, 0.05f);
        Assert.That(b.Position.Z, Is.EqualTo(z), "no click move: MoveUp's wall test holds the climb");
        clicking = true;
        b.Moves.Clear();
        sm.Update(1 / 60f);
        Assert.That(b.Moves.Count, Is.EqualTo(1));
        Assert.That(Vector3.Distance(b.Moves[0].move, new Vector3(0, 0, 300f / 60f)), Is.LessThan(1e-4f));
        // hanging (0x56) is not a moving sub: no input move (the wall back, or the hang lets go after 100 ms)
        b.WallFront = true;
        Steer(sm, b, Vector2.Zero);
        sm.Update(1 / 60f);
        Assert.That((sm.Cur, sm.Sub), Is.EqualTo((RemotePcStates.StateClimb, RemotePcStates.SubClimbHang)));
        b.Moves.Clear();
        sm.Update(1 / 60f);
        Assert.That(b.Moves.TrueForAll(m => m.move == Vector3.Zero));
    }

    [Test] public void AMarkerMovingOntoTheClimberEndsTheClimbInIdle() {
        // StateClimb::FUN_1417bd6c0 (state.cpp:1303-1335) after FUN_1417bda60, vfunc_59(1) on true (:1076-1077): a marker
        // below the feet within 50 moving up, or above the hands (feet + 90) within 140 moving down
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f };
        var (_, sm, _) = OnClimb(b, true);
        b.MarkerDown = (0f, 20f); b.MarkerUp = (1f, 20f);   // a still marker below, one moving up above: the climb holds
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateClimb));
        Assert.That(b.MarkerRays[^2..], Is.EqualTo(new[] { (b.Position, false), (b.Position + new Vector3(0, 0, 90), true) }));
        b.MarkerDown = (1f, 50.5f);
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateClimb), "past 50 below");
        b.MarkerDown = (1f, 50f);
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));

        var b2 = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f };
        var (_, sm2, _) = OnClimb(b2, true);
        b2.MarkerUp = (-1f, 45f);
        sm2.Update(1 / 60f);
        Assert.That(sm2.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void AClimbFrameEndsWithTheHitReportCleared() {
        // StateClimb::vfunc_3 (state.cpp:1076-1079): after FUN_1417bd6c0 the frame clears the hit report (FUN_140cfaf30,
        // gameobjectcontrollerhitreport.cpp:88-92), so the marker test only skips a marker touched in that frame's move
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f };
        var (_, sm, _) = OnClimb(b, true);
        for (int i = 0; i < 3; i++)
        {
            int before = b.Clears, rays = b.MarkerRays.Count;
            sm.Update(1 / 60f);
            Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateClimb));
            Assert.That(b.MarkerRays.Count - rays, Is.EqualTo(2));
            Assert.That(b.ClearsAtMarkerRay, Is.EqualTo(before), "the marker rays run before the clear");
            Assert.That(b.Clears, Is.EqualTo(before + 1), "one clear a frame");
        }
    }

    [Test] public void ClimbUpOverTheTopLandsOnTheGroundAbove() {
        // FUN_1417bda60 (state.cpp:1340-1390): climbing up, a climbable wall with a clear top goes over (0x5f, CLIMB_UP_LAND),
        // 170 up and 105 forward a second; "upLanding" moves 2 forward (TextKeyEvent :1148-1157); the end puts the feet on
        // the ground 150 under a point 93 up and 52 ahead, plus the 2 margin, and idles (ClimbOverTop :1571-1593)
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f, Climbable = true, TopClear = true };
        var (_, sm, _) = OnClimb(b, true);
        Steer(sm, b, new Vector2(0, 1));
        sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubClimbOverTop));
        sm.Update(1 / 60f);
        Assert.That(b.Played[^1], Is.EqualTo(RemotePcStates.ActClimbUpLand));
        var p = b.Position;
        Run(sm, 0.2f);
        Assert.That(b.Position.X - p.X, Is.EqualTo(21f).Within(0.2f));
        Assert.That(b.Position.Z - p.Z, Is.EqualTo(34f).Within(0.2f));
        p = b.Position;
        sm.StateTextKey("upLanding");
        Assert.That(b.Position.X - p.X, Is.EqualTo(2f).Within(0.01f));
        p = b.Position;
        b.Top = new Vector3(p.X + 52, p.Y, p.Z + 50);
        sm.SequenceEnded(RemotePcStates.ActClimbUpLand);
        Assert.That(Vector3.Distance(b.CastFrom, p + new Vector3(52, 0, 93)), Is.LessThan(1e-3f));
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
        Assert.That(Vector3.Distance(b.Position, new Vector3(p.X, p.Y, p.Z + 52)), Is.LessThan(1e-3f));
    }

    [Test] public void ClimbDownLandsOnGroundWithinFive() {
        // down: 300 a second down (MoveDown); ground within 5 lands (0x62, CLIMB_DOWN_LAND), whose end is StateIdle
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 90f };
        var (_, sm, _) = OnClimb(b, true);
        float? ground = null;
        sm.GroundDistance = _ => ground;
        Steer(sm, b, new Vector2(0, -1));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Played[^1]), Is.EqualTo((RemotePcStates.SubClimbDown, RemotePcStates.ActClimbRDown)));
        Run(sm, 0.1f);
        Assert.That(Vector3.Distance(b.Moves[^1].move, new Vector3(0, 0, -300f / 60f)), Is.LessThan(1e-4f));
        ground = 3f;
        sm.Update(1 / 60f);
        Assert.That(sm.Sub, Is.EqualTo(RemotePcStates.SubClimbDownLand));
        sm.Update(1 / 60f);
        Assert.That(b.Played[^1], Is.EqualTo(RemotePcStates.ActClimbDownLand));
        sm.SequenceEnded(RemotePcStates.ActClimbDownLand);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void ClimbHangingWithNoWallLetsGoAfter100Ms() {
        // hanging: each 100 ms of m_timerHang with no wall in front of the hands goes to StateIdle (MoveByPhase)
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true };
        var (_, sm, _) = OnClimb(b, true);
        var states = new List<int>();
        sm.StateChanged = states.Add;
        Run(sm, 0.2f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateClimb));
        b.WallFront = false;
        Run(sm, 0.05f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateClimb));
        Run(sm, 0.07f);
        Assert.That(states[0], Is.EqualTo(RemotePcStates.StateIdle));
    }

    [Test] public void ClimbSidewaysOnlyAlongACubeAndFacesTheWall() {
        // facing +X (yaw 90) the input x is not reversed: left (0x5d, CLIMB_L_CENTER) moves along -(facing x Z) = +Y at
        // climbSpeedH while FUN_1417bd030 finds a cube there; FUN_1417bd310 turns the PC to face the wall at +54, none lets go
        var b = new Body { WallAhead = (new Vector3(0, 0, 300), 90f), WallFront = true, Facing = 80f, SideLeft = true };
        var (_, sm, _) = OnClimb(b, true);
        Steer(sm, b, new Vector2(1, 0));
        sm.Update(1 / 60f);
        Assert.That((sm.Sub, b.Played[^1]), Is.EqualTo((RemotePcStates.SubClimbLeft, RemotePcStates.ActClimbLCenter)));
        Assert.That(sm.TargetYaw, Is.EqualTo(80f));
        b.Facing = 90f;
        sm.Update(1 / 60f);
        var p = b.Position;
        Run(sm, 0.5f);
        Assert.That(b.Position.Z, Is.EqualTo(p.Z));
        Assert.That(Vector2.Distance(new Vector2(b.Position.X - p.X, b.Position.Y - p.Y), new Vector2(0, 50)), Is.LessThan(0.6f));
        b.SideLeft = false; p = b.Position;
        Run(sm, 0.1f);
        Assert.That(b.Position, Is.EqualTo(p));
        b.Facing = null;
        sm.Update(1 / 60f);
        Assert.That(sm.Cur, Is.EqualTo(RemotePcStates.StateFall));
    }

    // ---- the frame cost of a crowd (24 remotes: swimming, idle in water, climbing up) ----

    static void Trim(Body b) {
        b.Moves.Clear(); b.MoveFlags.Clear(); b.Effects.Clear(); b.Played.Clear(); b.PlayLog.Clear(); b.SetFirstPlayed.Clear();
        b.PlayedIn.Clear(); b.Entries.Clear(); b.Seeks.Clear(); b.LedgeAsked.Clear(); b.NamedRates.Clear(); b.MarkerRays.Clear();
        if (b.Sequences.Count > 1) b.Sequences.RemoveRange(0, b.Sequences.Count - 1);   // IsNamed reads the last
    }

    static (Body b, RemotePcStates sm)[] Crowd(Action<int, Body, RemotePcStates> newPaths) {
        var crowd = new (Body, RemotePcStates)[24];
        for (int i = 0; i < crowd.Length; i++) {
            Body b; RemotePcStates sm;
            switch (i % 3) {
                case 0:
                    b = new Body { WaterFromX = -100000, Position = new Vector3(i * 1000, 0, 0) };
                    sm = new RemotePcStates(b) { HasSkillLevel = (_, _) => true };
                    newPaths?.Invoke(i, b, sm);
                    sm.ChangeState(RemotePcStates.StateSwim);
                    break;
                case 1:
                    b = new Body { WaterFromX = 50 + i * 1000 };
                    sm = new RemotePcStates(b);
                    newPaths?.Invoke(i, b, sm);
                    b.Position = new Vector3(100 + i * 1000, 0, 300);
                    sm.Push(Rec(2, 0x18, b.Position, new Vector2(0, 1), 0f, cam: new Vector3(57, 90, 0)));
                    break;
                default:
                    b = new Body { WallAhead = (new Vector3(i * 1000, 0, 300), 90f), WallFront = true, Facing = 90f, Position = new Vector3(i * 1000, 0, 300), RotationZ = 90 };
                    sm = new RemotePcStates(b);
                    newPaths?.Invoke(i, b, sm);
                    sm.Spawn(); Run(sm, 0.1f);
                    sm.Push(Rec(RemotePcStates.StateClimb, 0, b.Position, Vector2.Zero, 0f, yaw: 90));
                    sm.Update(1 / 60f);
                    sm.SequenceEnded(sm.Sub == RemotePcStates.SubClimbTakeUp ? RemotePcStates.ActClimbUpTake : RemotePcStates.ActClimbDownTake);
                    sm.Update(1 / 60f);
                    Steer(sm, b, new Vector2(0, 1));
                    break;
            }
            crowd[i] = (b, sm);
        }
        return crowd;
    }

    /// <summary>Warm, then 600 frames of the crowd: the ns a frame (all 24) and the bytes allocated. The bytes are the least of
    /// several windows (Alloc.Least): under a parallel run the JIT compiles the loop's own method on this thread (on-stack
    /// replacement) inside one window and allocates a few KB there, once; a per-frame allocation shows in every window.</summary>
    static (double ns, long bytes) FrameCost((Body b, RemotePcStates sm)[] crowd) {
        for (int f = 0; f < 240; f++) foreach (var (b, sm) in crowd) { sm.Update(1 / 60f); Trim(b); }
        var sw = new System.Diagnostics.Stopwatch();
        double ns = double.MaxValue;
        long bytes = Alloc.Least(() => {
            sw.Restart();
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int f = 0; f < 600; f++) foreach (var (b, sm) in crowd) { sm.Update(1 / 60f); Trim(b); }
            long used = GC.GetAllocatedBytesForCurrentThread() - a0;
            sw.Stop();
            ns = Math.Min(ns, sw.Elapsed.TotalMilliseconds * 1e6 / 600);
            return used;
        });
        return (ns, bytes);
    }

    [Test] public void ACrowdOfRemotesOnTheOldPathsAllocatesNothingPerFrame() {
        var crowd = Crowd(null);
        var (ns, bytes) = FrameCost(crowd);
        TestContext.Out.WriteLine($"frame-cost old-paths: {ns:F0} ns a frame for {crowd.Length} remotes, {bytes} B over 600 frames");
        Assert.That(bytes, Is.EqualTo(0));
    }

    [Test] public void ACrowdOfRemotesOnTheGemClickAndMarkerPathsAllocatesNothingPerFrame() {
        // the swimmers and the water idles with a swim gem (GetSwimAnimName), the climbers moved by the viewer's click
        // (FUN_1417be990) with a still marker under the feet and over the hands (FUN_1417bd6c0's rays and tests)
        var crowd = Crowd((i, b, sm) => {
            b.SwimKf = "E";
            sm.ViewerClickMoves = static () => true;
            b.MarkerDown = (0f, 20f); b.MarkerUp = (0f, 20f);
        });
        var (ns, bytes) = FrameCost(crowd);
        TestContext.Out.WriteLine($"frame-cost new-paths: {ns:F0} ns a frame for {crowd.Length} remotes, {bytes} B over 600 frames");
        Assert.That(crowd.Count(c => c.sm.Cur == RemotePcStates.StateClimb), Is.EqualTo(8));
        Assert.That(crowd.Count(c => c.b.Sequences.Count > 0 && c.b.Sequences[^1].EndsWith("_E")), Is.EqualTo(16));
        Assert.That(bytes, Is.EqualTo(0));
    }
}
