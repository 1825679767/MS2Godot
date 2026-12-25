using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_ladder.tscn) of the own pc's StateLadder when a rope / ladder trigger event clears the
/// ladder's Climbable flag (0x4df0c0de) mid-climb. StateLadder::UpdateClimb (@0x1417d8c00, stateladder.cpp:370-386) reads the
/// flag on every update: with it off and a ground hit below the feet it sets sub 0x32, which FUN_1417d9240 (:480-484) turns
/// into the fall state; with no hit below, the climb moves nothing.
/// - a ladder over the floor, flag cleared in the middle of a climb: the pc falls;
/// - the same, cleared while the pc is still taking hold: the pc falls (the client reads it whatever the sub state);
/// - a ladder with nothing below, flag cleared while the up key is held: the pc stays on it and does not move; set again,
///   the climb goes on.
/// StateRope (StateRope::FUN_1417e1e60, statemanager.cpp:1438-1446) reads the rope's flag the same way, sub 0x39 on a hit:
/// - a rope over the floor, flag cleared in the middle of a climb: the pc falls;
/// - a rope with nothing below, flag cleared while the up key is held: the pc stays on it and does not move; set again,
///   the down key moves it.
/// The top of the last segment, up key held (StateLadder::UpdateClimb, stateladder.cpp:389-423): FUN_1417d99e0 casts down from
/// 75 ahead of the feet and 500 above them, unlimited (physxhelper.cpp:200-201). The step is applied only while a segment is
/// found (FUN_1417d8b20) or into the landing, so per class of top, on a 3 segment ladder:
/// - no hit (nothing above or below the top): returns 0 (:398-399), the pc stays at the top in sub 0x2b;
/// - the floor far below, a cube far above, the capsule overlapping at the hit: sub 0x2a (:404-405, :419), the pc stays at the
///   top idle;
/// - a cube whose top is at the ladder's top: the landing (0x2d, :414-416), the pc ends standing on it.
/// A fall touching down with a ladder in reach takes it, with no key (StateFall::vfunc_9, statefall.cpp:196-216); a rope does
/// not.
/// "At the top": the up probe (feet + 90) has left the last segment, and the feet are at most one climb step past that point.
/// A cast on a ladder or a rope: both states poll the cast keys through State::vfunc_8 only (stateladder.cpp:246-248,
/// statemanager.cpp:1342-1344), which asks MyPC::vfunc_104(false, ...), and FUN_141769b70 (skillslot.cpp:3011-3012) refuses a skill
/// with a sequence name for the request's m_b38 false: the pc stays held, nothing is sent (GitHub issue #36):
/// - the ladder and the rope do not poll the sequence skills (<see cref="Player.PollsSequenceSkills"/>), and the pc holds on;
/// - a bag item's skill is not refused there (inventory.cpp:1393): its sequence still lets go of the ladder (stateladder.cpp:206-216);
/// - on the floor after that, the sequence skills are polled, a cast plays, and the pc stays on the floor.
/// A cube wall (StateClimb, state 0x1d), on its own floor past the others:
/// - standing before it facing it, PC::FUN_14165b500(1) finds the wall the climb skill's gate asks for (MyPC::FUN_141527650,
///   mypc.cpp:1936); facing away, it finds none;
/// - high on the wall: the climb's moves run the fall timer (GameObjectController::Move, gameobjectcontrollerphysxhelpers.cpp:
///   287-288; StateClimb::MoveByPhase, state.cpp:1433-1491), so PCBase::vfunc_99(0) (pcbase.cpp:2544-2556) holds and a sequence
///   skill is refused there (FUN_141769b70, skillslot.cpp:3031-3033);
/// - a sequence cast on the wall is refused (state.cpp:1084-1086, :634-639): the pc stays on it.
/// A cube edge to climb down (PC::FUN_14165b500(2), pc.cpp:3884-3955), a cube with nothing under it, the climb skill's gate
/// (mypc.cpp:1936) asked on it:
/// - near its -Y edge, facing +X at an inner corner (a cube one up and one over at x+1, y-1): the edge passes, with no wall
///   ahead for FUN_14165b500(1);
/// - the same spot facing out over the edge: FUN_14165c090 finds no wall at +54 ahead of the target, so it fails;
/// - in the middle of the cube: the rays outside the faces start inside it and hit nothing;
/// - the same corner with a cube in the next cell down the edge (y-1): no edge there;
/// - near its -X edge, facing +Y at an inner corner (a cube one up and one over at x-1, y+1): the -X face passes;
/// - at an outer corner facing -X, a post ahead of the -X face's target only: the -Y face is tried first and its
///   FUN_14165c090 fails, which ends the test (pc.cpp:3946-3947), so it fails; with a cube in the next cell down the -Y
///   edge the -Y face is skipped and the -X face passes.
/// The climb skill cast once its gate passed (StateSkill::UseStateSkill, stateskill.cpp:2055-2059, then StateClimb::vfunc_4,
/// state.cpp:1029-1056):
/// - before the wall, turned 20 off it: PC::FUN_14165b500(1) puts the feet 28 off the face, facing it (pc.cpp:3874-3877), and
///   the climb starts in TakeUp, whose end hangs on the wall;
/// - on each edge spot above that passes: PC::FUN_14165b500(2) puts the feet at the face hit (91 below the feet) plus 28
///   out and 105 up, facing the face (pc.cpp:3946-3952), and the climb starts in TakeDown; each spot that is refused
///   leaves the pc where it was, turned as it was, in the state it was;
/// - on a two cube column on a floor: TakeDown moves down until ClimbDownTake ends, then Hang (state.cpp:1176-1177); the down
///   key climbs down until the ground is within 5 (DownLand, state.cpp:1350), whose end stands the pc on the floor
///   (state.cpp:1180-1181); with no key the hang timer started at the entry (state.cpp:1037) has run out, so the first
///   Hang frame tests the wall 90 up, above the column's top, and the climb ends there (state.cpp:1480-1482).
/// A jump into the ladder, then off it onto the floor: the landing sends the drop from the ladder (the jump's exit cleared the
/// fall start, statejump.cpp:153-154).
/// The portal move with a push running: the push ends and the pc falls from the new point.
/// In cube mode neither a ladder nor a rope is taken; a climb frame clears the hit report.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerLadderCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step, take, takeRope;
    int frames;
    const float Dt = 1f / 60;
    // the floor spans x -2000..2000 with its top at 0; the first ladder stands 200 above it, the second past it
    static readonly Vector3 OverFloor = new(0, 200, 0), OverNothing = new(3000, 0, 0);
    // the top cases: each ladder stands clear of the floor and of the others (the pc faces -z on a yaw 0 ladder)
    const int TopSegments = 3;
    static readonly Vector3 TopFarAbove = new(4000, 0, 0), TopLand = new(5000, 0, 0), TopOverlap = new(6000, 0, 0);
    static float TopOf(Vector3 at) => at.Y + TopSegments * MoveConfig.LadderSpan;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        // a cube far above the open top: 150 above the ladder's top, ahead of it
        Box(new Vector3(TopFarAbove.X, TopOf(TopFarAbove) + 300, TopFarAbove.Z - 75), new Vector3(150, 150, 150));
        // a cube to step onto: its top at the ladder's top, ahead of it
        Box(new Vector3(TopLand.X, TopOf(TopLand), TopLand.Z - 75), new Vector3(150, 150, 150));
        // the same, with a post on it that the capsule at the landing point touches and the ray down misses
        Box(new Vector3(TopOverlap.X, TopOf(TopOverlap), TopOverlap.Z - 75), new Vector3(150, 150, 150));
        Box(new Vector3(TopOverlap.X, TopOf(TopOverlap) + 100, TopOverlap.Z - 100), new Vector3(150, 100, 40));
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-8000, -5000, -5000);
        pc.BoundsMax = new Vector3(8000, 5000, 5000);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        take = typeof(Player).GetMethod("TryLadder", BindingFlags.Instance | BindingFlags.NonPublic);
        takeRope = typeof(Player).GetMethod("TryRope", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    /// <summary>A static box on group 0 with its top face's centre at <paramref name="top"/>.</summary>
    void Box(Vector3 top, Vector3 size)
    {
        var b = new StaticBody3D { Position = top - new Vector3(0, size.Y / 2, 0) };
        b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(b);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Process(double delta)
    {
        if (++frames < 5) return;
        if (frames == 5)
        {
            try { Run(); Rope(); Tops(); Casts(); ClimbWall(false); ClimbWall(true); ClimbCastWall(); ClimbEdge(); ClimbCastDown(); ClimbCastDownHang(); FallStart(); FallTouchDown(); Portal(); CubeMode(); DeadNoTake(); SwingJumpAsk(); }
            catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
            return;
        }
        try { SwingJumpTake(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        SetProcess(false);
        GD.Print($"player ladder: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>
    /// The fall start across a jump into the ladder: StateJump::vfunc_5 clears it unless the next state is the fall, the land
    /// or the skill state (statejump.cpp:153-154), so the ladder's fall sets it again at the ladder (statefall.cpp:106) and
    /// the landing sends that drop (PCBase::SendFallDamage, pcbase.cpp:4350-4373); a start kept from the floor sends none.
    /// </summary>
    void FallStart()
    {
        pc.Climbs = new Climbables();
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps(30);
        typeof(Player).GetProperty(nameof(Player.LastFallHeight)).SetValue(pc, 0f);
        typeof(Player).GetMethod("StartJump", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(pc, new object[] { Vector3.Zero, false, 0, Vector3.Zero });
        Steps(3);
        Expect(pc.State == Player.MoveState.Jump, $"fall start: {pc.State} after the jump, want Jump");
        Take(OverFloor);
        Expect(pc.State == Player.MoveState.Ladder, $"fall start: {pc.State} after the take, want Ladder");
        Steps(15);
        float off = pc.GlobalPosition.Y;   // the held height the fall starts at (a kept floor start would send about 0)
        SetUsable(false);
        Steps(120);
        float h = pc.LastFallHeight;
        Expect(pc.GlobalPosition.Y < 5f && Mathf.Abs(h - off) < 30f,
            $"fall start: off the ladder at y {off:0.#} onto the floor (y {pc.GlobalPosition.Y:0.#}) sent {h:0.#}, want about {off:0.#}");
    }

    /// <summary>StateFall::vfunc_9 (statefall.cpp:196-216): a fall touching down with a ladder in reach takes it with no key
    /// (TryUseChairOrBed(3, 0xbadf0a13), StateLadder sub 0x2a); with a rope there alone (FUN_141659af0 finds it, the ladder
    /// type does not take it) the fall lands.</summary>
    void FallTouchDown()
    {
        var portal = typeof(Player).GetMethod("UserMoveByPortal", BindingFlags.Instance | BindingFlags.NonPublic);
        var onFloor = new Vector3(0, 0, 0);                  // a ladder standing on the floor
        var over = new Vector3(20, 0, 40);                   // MS2 z-up: 20 off its base, 40 up
        foreach (bool rope in new[] { false, true })
        {
            pc.Climbs = new Climbables();
            pc.Climbs.All.Add(new Climbables.Climb { Name = rope ? "rope" : "ladder", IsRope = rope, Position = onFloor, YawDeg = 0, Extrude = 0, Usable = true });
            pc.Input2 = Vector2.Zero;
            pc.ResetMotion();
            portal.Invoke(pc, new object[] { over, 0f });
            Expect(pc.State == Player.MoveState.Fall, $"fall touchdown ({(rope ? "rope" : "ladder")}): {pc.State} after the move, want Fall");
            var seen = new HashSet<Player.MoveState>();
            for (int i = 0; i < 60 && pc.State is not (Player.MoveState.Ladder or Player.MoveState.Idle); i++) { Steps(1); seen.Add(pc.State); }
            if (!rope)
                Expect(pc.State == Player.MoveState.Ladder && !seen.Contains(Player.MoveState.Land),
                    $"fall touchdown beside a ladder: {pc.State} (went through {string.Join(",", seen)}), want Ladder with no landing");
            else
                Expect(pc.State is not (Player.MoveState.Ladder or Player.MoveState.Rope) && seen.Contains(Player.MoveState.Land),
                    $"fall touchdown beside a rope: {pc.State} (went through {string.Join(",", seen)}), want the landing");
            SetUsable(false);
            Steps(120);
        }
        // the back key held at the touchdown: side 2 (statefall.cpp:201-203), the take from the top, finds a ladder going down
        // from the floor (Godot space, its base 100 below) that side 3 (90 up) does not reach, and takes it in TakeDown
        // (StateLadder sub 0x30)
        pc.Climbs = new Climbables();
        pc.Climbs.All.Add(new Climbables.Climb { Name = "ladder", IsRope = false, Position = new Vector3(0, -100, 0), YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = new Vector2(0, -1);
        pc.ResetMotion();
        portal.Invoke(pc, new object[] { new Vector3(0, 0, 40), 0f });
        var down = new HashSet<Player.MoveState>();
        for (int i = 0; i < 60 && pc.State is not (Player.MoveState.Ladder or Player.MoveState.Idle); i++)
        {
            Steps(1);
            down.Add(pc.State);
        }
        string downSub = pc.State == Player.MoveState.Ladder ? SubField.GetValue(pc).ToString() : "";
        Expect(pc.State == Player.MoveState.Ladder && downSub == "TakeDown" && !down.Contains(Player.MoveState.Land),
            $"fall touchdown with the back key over a ladder going down: {pc.State} {downSub} (went through {string.Join(",", down)}), want Ladder TakeDown with no landing");
        pc.Input2 = Vector2.Zero;
        SetUsable(false);
        Steps(120);
        pc.Climbs = new Climbables();
        Steps(10);
    }

    /// <summary>The portal move (MyPC::FUN_141528e50, mypc.cpp:2738-2791) with a push running: m_pushControl.Reset() (:2758)
    /// ends it, and the pc goes to the fall at the new point.</summary>
    void Portal()
    {
        pc.Climbs = new Climbables();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps(10);
        pc.Push.Dir = new System.Numerics.Vector3(1, 0, 0);
        pc.Push.Speed = 3f;
        pc.Push.Duration = 1f;
        typeof(Player).GetMethod("UserMoveByPortal", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(pc, new object[] { new Vector3(0, 0, 300), 0f });
        Expect(!pc.Push.Running, "portal move: the push still runs after it");
        Expect(pc.State == Player.MoveState.Fall && Mathf.Abs(pc.GlobalPosition.Y - 300f) < 1f,
            $"portal move: {pc.State} at y {pc.GlobalPosition.Y:0.#}, want Fall at 300");
        Steps(120);
    }

    /// <summary>In cube mode PC::FUN_141659b80 (pc.cpp:3170-3171) finds no ladder or rope: neither is taken.</summary>
    /// <summary>
    /// A body added dead, held in StateFall with the dead flag, beside a ladder, a rope and a cube wall: the touchdown's
    /// TryUseChairOrBed -> vfunc_59(StateLadder) (statefall.cpp:216) and the climb (statefall.cpp:188) are refused while dead
    /// (PC::vfunc_124 in PC::vfunc_59, pc.cpp:1189-1205), so the body keeps its place, yaw and fall anim and holds no ladder.
    /// </summary>
    void DeadNoTake()
    {
        const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
        var ladderField = typeof(Player).GetField("ladder", F);
        var yawField = typeof(Player).GetField("yawDeg", F);
        var climb = typeof(Player).GetMethod("TryClimb", F);
        var wallHitField = typeof(Player).GetField("wallHit", F);
        string fallAnim = pc.Anims.Name(ActionAnims.Act.JumpFall);
        void Dead(Vector3 at, float rotZ)
        {
            pc.DeadFlag = false;
            pc.Input2 = Vector2.Zero;
            pc.ResetMotion();
            pc.GlobalPosition = at;
            pc.SetRotZ(rotZ);
            pc.DeadFlag = true;
            pc.EnterLoadFall();
        }
        void Held(string what, Vector3 at, float yaw)
        {
            var now = pc.GlobalPosition;
            Expect(pc.State == Player.MoveState.Fall && ladderField.GetValue(pc) == null && (float)yawField.GetValue(pc) == yaw
                    && now.DistanceTo(at) < 0.01f && (fallAnim == null || pc.CurrentAnim == fallAnim),
                $"dead, {what}: {pc.State} at {now} (was {at}), yaw {yawField.GetValue(pc)} (was {yaw}), ladder held {ladderField.GetValue(pc) != null}, anim {pc.CurrentAnim} (fall {fallAnim})");
        }
        foreach (bool rope in new[] { false, true })
        {
            string kind = rope ? "rope" : "ladder";
            pc.Climbs = new Climbables();
            pc.Climbs.All.Add(new Climbables.Climb { Name = kind, IsRope = rope, Position = Vector3.Zero, YawDeg = 0, Extrude = 0, Usable = true });
            Dead(new Vector3(20, 40, 0), 90);
            Steps(60);   // the drop onto the floor, then the touchdown frames beside it
            var at = pc.GlobalPosition;
            float yaw = (float)yawField.GetValue(pc);
            Expect(at.Y < 5f, $"dead beside a {kind}: at {at} after 1 s, want on the floor");
            Held($"touchdown beside a {kind}", at, yaw);
            bool took = (bool)take.Invoke(pc, new object[] { 3 }) | (bool)takeRope.Invoke(pc, new object[] { 1 });
            Expect(!took, $"dead beside a {kind}: a take returned true");
            Held($"take beside a {kind}", at, yaw);
        }
        // the cube wall of ClimbWall, hit in the air facing it
        pc.Climbs = new Climbables();
        pc.Cubes = new CubeGrid();
        for (int i = 0; i < WallCubes; i++)
        {
            var ms2 = CubeGrid.Ms2(new Vector3(WallAt.X, WallAt.Y + i * MoveConfig.CubeSize, WallAt.Z - 150));
            pc.Cubes.Cells.AddMapCube(CubeGrid.Key(ms2), new System.Numerics.Vector3(ms2.X, ms2.Y, ms2.Z));
        }
        Dead(WallAt + new Vector3(0, 300, -40), 180);
        Expect(pc.ClimbTargetAhead, "dead before the wall: no wall found ahead");
        var air = pc.GlobalPosition;
        float airYaw = (float)yawField.GetValue(pc);
        wallHitField.SetValue(pc, true);
        bool climbed = (bool)climb.Invoke(pc, null);
        Expect(!climbed, "dead before the wall: the climb returned true");
        Held("wall hit in the air", air, airYaw);
        // the ride-off auto climb (ResponseRide mode 1, mypc.cpp:3522-3528) and the climb skill's entry refuse too
        // (FUN_1416788d0 -> vfunc_102 refuses while IsDead, pcbase.cpp:4095-4114): nothing of the climb state is touched
        var kVelField = typeof(Player).GetField("kVel", F);
        var skillField = typeof(Player).GetField("climbSkill", F);
        var epField = typeof(Player).GetField("climbEp", F);
        var inputTField = typeof(Player).GetField("climbInputT", F);
        var hangTField = typeof(Player).GetField("climbHangT", F);
        foreach (var (what, call) in new (string, System.Func<bool>)[]
            { ("ride-off auto climb", pc.TryAutoClimbAfterRideOff), ("climb skill entry", () => pc.StartClimbSkill(Player.ClimbSkillId, 7)) })
        {
            var vel = new Vector3(0, -3, 0);
            var kv = new Vector3(1, 0, 2);
            pc.Velocity = vel;
            kVelField.SetValue(pc, kv);
            skillField.SetValue(pc, -1);
            epField.SetValue(pc, -1L);
            inputTField.SetValue(pc, 0.25f);
            hangTField.SetValue(pc, 0.5f);
            string sub0 = Csub;
            bool went = call();
            Expect(!went, $"dead before the wall, {what}: returned true");
            Held($"{what} before the wall", air, airYaw);
            Expect(pc.Velocity == vel && (Vector3)kVelField.GetValue(pc) == kv && (int)skillField.GetValue(pc) == -1
                    && (long)epField.GetValue(pc) == -1L && (float)inputTField.GetValue(pc) == 0.25f
                    && (float)hangTField.GetValue(pc) == 0.5f && Csub == sub0,
                $"dead before the wall, {what}: velocity {pc.Velocity} kVel {kVelField.GetValue(pc)} skill {skillField.GetValue(pc)} ep {epField.GetValue(pc)} "
                + $"inputT {inputTField.GetValue(pc)} hangT {hangTField.GetValue(pc)} sub {Csub} (was {sub0}), want unchanged");
            pc.Velocity = Vector3.Zero;
            kVelField.SetValue(pc, Vector3.Zero);
            skillField.SetValue(pc, Player.ClimbSkillId);
            epField.SetValue(pc, 0L);
        }
        Steps(60);
        Expect(pc.State == Player.MoveState.Fall && new Vector2(pc.GlobalPosition.X - air.X, pc.GlobalPosition.Z - air.Z).Length() < 0.01f,
            $"dead before the wall: {pc.State} at {pc.GlobalPosition} after 1 s, want the fall straight down from {air}");
        pc.DeadFlag = false;
        for (int i = 0; i < 300 && pc.State != Player.MoveState.Idle; i++) Steps(1);
        Expect(pc.State == Player.MoveState.Idle, $"dead flag cleared before the wall: {pc.State}, want Idle");
        pc.Climbs = new Climbables();
        pc.ResetMotion();
    }

    void CubeMode()
    {
        pc.Craft.InCubeMode = true;
        try
        {
            pc.Climbs = new Climbables();
            pc.Climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = OverFloor, YawDeg = 0, Extrude = 0, Usable = true });
            pc.Climbs.All.Add(new Climbables.Climb { Name = "rope", IsRope = true, Position = OverFloor + new Vector3(0, 0, 400), YawDeg = 0, Extrude = 0, Usable = true });
            pc.GlobalPosition = OverFloor;
            bool ladder = (bool)take.Invoke(pc, new object[] { 1 });
            pc.GlobalPosition = OverFloor + new Vector3(0, 0, 400);
            bool rope = (bool)takeRope.Invoke(pc, new object[] { 1 });
            Expect(!ladder && !rope && pc.State is not (Player.MoveState.Ladder or Player.MoveState.Rope),
                $"cube mode: ladder taken {ladder}, rope taken {rope}, state {pc.State}, want neither");
        }
        finally { pc.Craft.InCubeMode = false; }
        pc.Climbs = new Climbables();
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps(30);
    }

    int savedTicks;

    /// <summary>The swing cancel's jump (StateSkill::FUN_1417ed7f0, stateskill.cpp:1551-1555) is asked in this frame; the
    /// movement frame after it takes it. Physics then ticks several times before the next frame (a long frame), which must
    /// not drop it: the movement runs once per drawn frame.</summary>
    void SwingJumpAsk()
    {
        pc.Climbs = new Climbables();
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.ResetMotion();
        Steps(30);
        Expect(pc.State == Player.MoveState.Idle, $"swing jump: {pc.State} before the cancel, want Idle");
        pc.LeaveSkill(true, Vector2.Zero);
        savedTicks = Engine.PhysicsTicksPerSecond;
        Engine.PhysicsTicksPerSecond = 10000;
        OS.DelayMsec(5);
    }

    void SwingJumpTake()
    {
        Engine.PhysicsTicksPerSecond = savedTicks;
        Steps(1);
        Expect(pc.State == Player.MoveState.Jump, $"swing jump: {pc.State} in the next frame after a long one, want Jump");
    }

    /// <summary>A ladder with its base at <paramref name="at"/>, takes hold of it from beside (side 1).</summary>
    Climbables.Climb Take(Vector3 at, int segments = 1)
    {
        var l = new Climbables.Climb { Name = "ladder", Position = at, YawDeg = 0, Extrude = 0, Usable = true };
        pc.Climbs = new Climbables();
        pc.Climbs.All.Add(l);
        for (int i = 1; i < segments; i++)
            pc.Climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = at + new Vector3(0, i * MoveConfig.LadderSpan, 0), YawDeg = 0, Extrude = 0, Usable = true });
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = at;
        if (!(bool)take.Invoke(pc, new object[] { 1 })) fails.Add($"no hold of the ladder at {at}");
        return l;
    }

    /// <summary>The Climbable flag of every segment of the ladder taken last.</summary>
    void SetUsable(bool on) { foreach (var c in pc.Climbs.All) c.Usable = on; }

    /// <summary>A rope with its base at <paramref name="at"/>, takes hold of it from beside (side 1).</summary>
    Climbables.Climb TakeRope(Vector3 at)
    {
        var l = new Climbables.Climb { Name = "rope", IsRope = true, Position = at, YawDeg = 0, Extrude = 0, Usable = true };
        pc.Climbs = new Climbables();
        pc.Climbs.All.Add(l);
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = at;
        if (!(bool)takeRope.Invoke(pc, new object[] { 1 })) fails.Add($"no hold of the rope at {at}");
        return l;
    }

    void Rope()
    {
        Steps(30);
        var l = TakeRope(OverFloor);
        Steps(30);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        Expect(pc.State == Player.MoveState.Rope, $"rope climb: {pc.State}");
        float y0 = pc.GlobalPosition.Y;
        l.Usable = false;
        Steps(1);
        Expect(pc.State == Player.MoveState.Fall, $"rope flag cleared mid-climb over the floor: {pc.State}, want Fall");
        pc.Input2 = Vector2.Zero;
        Steps(60);
        GD.Print($"player ladder: rope over the floor, cleared at y {y0:0.#}, after it {pc.State} at y {pc.GlobalPosition.Y:0.#}");

        l = TakeRope(OverNothing);
        Steps(30);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        l.Usable = false;
        float y1 = pc.GlobalPosition.Y;
        Steps(30);
        float y2 = pc.GlobalPosition.Y;
        Expect(pc.State == Player.MoveState.Rope, $"rope flag cleared with nothing below: {pc.State}, want Rope");
        Expect(Mathf.Abs(y2 - y1) < 0.01f, $"rope flag cleared with nothing below: moved {y2 - y1:0.##}, want 0");
        // a lone segment is held at its top (base + RopeGrip), so set again the pc climbs down it
        l.Usable = true;
        pc.Input2 = new Vector2(0, -1);
        Steps(10);
        float y3 = pc.GlobalPosition.Y;
        Expect(y3 < y2 - 1f, $"rope flag set again, down held: {pc.State}, moved {y3 - y2:0.##}");
        GD.Print($"player ladder: rope with nothing below, off {y2 - y1:0.##} moved, on again {y3 - y2:0.##} moved");
    }

    static readonly CastMove StandCast = new(0, 0, 0, 0, 0, false, false, default);

    /// <summary>The cast keys while held on <paramref name="what"/>: the state polls only the non-sequence skills (State::vfunc_8
    /// asks with m_b38 false, stateladder.cpp:246-248, statemanager.cpp:1342-1344, state.cpp:1084-1086), so a skill with a sequence
    /// is refused (FUN_141769b70, skillslot.cpp:3011-3012) and the pc stays where it is, held (GitHub issue #36). The refused
    /// request never reaches PlaySkillSequence, so the pc holds through the frames after it.</summary>
    void CastRefused(string what, Player.MoveState held)
    {
        Expect(pc.State == held, $"{what}: holding it before the cast: {pc.State}, want {held}");
        Expect(!pc.PollsSequenceSkills, $"{what}: polls the sequence skills");
        var at = pc.GlobalPosition;
        Steps(120);
        Expect(pc.State == held && (pc.GlobalPosition - at).Length() < 1f, $"{what}: after the refused cast {pc.State} at y {pc.GlobalPosition.Y:0.#}, want still held at y {at.Y:0.#}");
        GD.Print($"player ladder: cast refused on the {what} at y {at.Y:0.#}, still {pc.State}");
    }

    /// <summary>A sequence that does start while held on <paramref name="what"/> (a bag item's skill asks with m_b38 from its
    /// row, inventory.cpp:1393, so it is not refused): vfunc_59(0x10) (mypc.cpp:1213-1216) runs the old state's vfunc_5
    /// (stateladder.cpp:206-216), and the pc lets go and lands on the floor under the skill.</summary>
    void ItemCastLetsGo(string what, Player.MoveState held)
    {
        Expect(pc.State == held, $"{what}: holding it before the item cast: {pc.State}, want {held}");
        float y0 = pc.GlobalPosition.Y;
        Expect(pc.PlaySkillSequence("attack_01_a", 1f, StandCast, 0f), $"{what}: attack_01_a did not play");
        Expect(pc.State != held, $"{what}: still {pc.State} after the item cast");
        Steps(120);
        Expect(pc.State != held && pc.GlobalPosition.Y < 5f, $"{what}: after the item cast {pc.State} at y {pc.GlobalPosition.Y:0.#}, want on the floor");
        GD.Print($"player ladder: item cast on the {what} at y {y0:0.#}, after it {pc.State} at y {pc.GlobalPosition.Y:0.#}");
    }

    void Casts()
    {
        Steps(60);
        Take(OverFloor);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        pc.Input2 = Vector2.Zero;
        CastRefused("ladder", Player.MoveState.Ladder);
        var rope = TakeRope(OverFloor);
        Steps(30);
        CastRefused("rope", Player.MoveState.Rope);
        // off the rope (its flag cleared), the pc falls to the floor: there the sequence skills are polled and a cast plays
        rope.Usable = false;
        Steps(120);
        var before = pc.State;
        Expect(pc.PollsSequenceSkills, $"on the floor ({before}): the sequence skills are not polled");
        Expect(pc.PlaySkillSequence("attack_01_a", 1f, StandCast, 0f), "on the floor: attack_01_a did not play");
        Steps(5);
        Expect(pc.SkillSequence != null && pc.GlobalPosition.Y < 5f && pc.State is not (Player.MoveState.Ladder or Player.MoveState.Rope),
            $"on the floor: cast from {before}, then {pc.State} at y {pc.GlobalPosition.Y:0.#} sequence {pc.SkillSequence}");
        // the ladder taken again once that cast ended: a bag item's sequence still lets go of it
        Steps(120);
        Take(OverFloor);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        pc.Input2 = Vector2.Zero;
        ItemCastLetsGo("ladder", Player.MoveState.Ladder);
    }

    // the wall: a column of cubes whose face is at z -75 (MS2 +Y of the pc, where FUN_14165b500(1) casts first), on a floor
    static readonly Vector3 WallAt = new(7000, 0, 0);
    const int WallCubes = 8;

    /// <param name="globalWall">the player runs the global data's rules.</param>
    void ClimbWall(bool globalWall)
    {
        if (!globalWall)
        {
            Box(WallAt, new Vector3(1000, 100, 1000));
            pc.Cubes = new CubeGrid();
        }
        for (int i = 0; i < WallCubes && !globalWall; i++)
        {
            var bottom = new Vector3(WallAt.X, WallAt.Y + i * MoveConfig.CubeSize, WallAt.Z - 150);
            Box(bottom + new Vector3(0, MoveConfig.CubeSize, 0), new Vector3(MoveConfig.CubeSize, MoveConfig.CubeSize, MoveConfig.CubeSize));
            var ms2 = CubeGrid.Ms2(bottom);
            pc.Cubes.Cells.AddMapCube(CubeGrid.Key(ms2), new System.Numerics.Vector3(ms2.X, ms2.Y, ms2.Z));
        }
        pc.Climbs = new Climbables();
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = WallAt + new Vector3(0, 5, -40);
        pc.SetRotZ(180);
        Steps(30);
        Expect(pc.ClimbTargetAhead, $"climb wall: none found facing the wall from {pc.GlobalPosition}");
        pc.SetRotZ(0);
        Expect(!pc.ClimbTargetAhead, "climb wall: one found facing away from the wall");
        pc.SetRotZ(180);
        // in the air before the wall, as a jump into it: the wall hit, then the snap and the climb
        var wallHitField = typeof(Player).GetField("wallHit", BindingFlags.Instance | BindingFlags.NonPublic);
        var tryClimb = typeof(Player).GetMethod("TryClimb", BindingFlags.Instance | BindingFlags.NonPublic);
        bool Take()
        {
            pc.GlobalPosition = WallAt + new Vector3(0, 300, -40);
            wallHitField.SetValue(pc, true);
            return (bool)tryClimb.Invoke(pc, null);
        }
        pc.Gms2Data = globalWall;
        // a jump that hit the wall with the up key pressed: the global client climbs in its first frame, the Korean one after
        // 50 ms (StateJump::vfunc_8, IsJumpTimeElapsed)
        var startJump = typeof(Player).GetMethod("StartJump", BindingFlags.Instance | BindingFlags.NonPublic);
        // at any frame length: 30, 60 and 240 frames a second, and one long frame
        foreach (double dt in new[] { Dt, 1 / 30.0, 1 / 240.0, 0.25 })
        {
            pc.Input2 = Vector2.Zero;
            pc.EnterIdleOrFall(true);
            Steps(1);   // the up key is let go: its next press is a new one
            pc.GlobalPosition = WallAt + new Vector3(0, 300, -40);
            startJump.Invoke(pc, new object[] { Vector3.Zero, false, 0, Vector3.Zero });
            pc.Input2 = new Vector2(0, 1);
            int climbedAt = 0;
            for (int i = 1; i * dt <= 0.6 && climbedAt == 0; i++)
            {
                if (pc.State == Player.MoveState.Jump) wallHitField.SetValue(pc, true);
                step.Invoke(pc, new object[] { dt });
                if (pc.State == Player.MoveState.Climb) climbedAt = i;
            }
            int wait = Mathf.Max(1, Mathf.RoundToInt(0.05 / dt));   // 3 frames of 60 are the 50 ms, and the sum of their floats is a hair past it
            Expect(globalWall ? climbedAt == 1 : climbedAt >= wait, $"climb wall: a jump at it climbs in frame {climbedAt} of {dt * 1000:0.#} ms (global {globalWall}), want {(globalWall ? "1" : $"{wait} or later")}");
        }
        pc.Input2 = Vector2.Zero;
        // the jump's rise follows the jump height stat as it stands at the start (PCBase::FUN_14166da60), in both clients
        var v0 = typeof(Player).GetField("jumpV0", BindingFlags.Instance | BindingFlags.NonPublic);
        const int Unset = int.MinValue;
        float V0(int stat)
        {
            if (stat != Unset) { var s = new long[0x40]; for (int i = 0; i < s.Length; i++) s[i] = 100; s[0x16] = stat; pc.MoveSpeed.Apply(s); }
            startJump.Invoke(pc, new object[] { Vector3.Zero, false, 0, Vector3.Zero });
            return (float)v0.GetValue(pc);
        }
        pc.MoveSpeed.Reset();
        float plain = V0(Unset);
        Expect(Mathf.IsEqualApprox(V0(100), plain), "jump height stat 100 is not the plain jump");
        Expect(Mathf.IsEqualApprox(V0(50), plain * Mathf.Sqrt(0.5f)), $"jump height stat 50: v0 {(float)v0.GetValue(pc):0.#}, want half the height of {plain:0.#}");
        Expect(Mathf.IsEqualApprox(V0(400), plain * 2f), $"jump height stat 400: v0 {(float)v0.GetValue(pc):0.#}, want twice {plain:0.#}");
        Expect(Mathf.IsEqualApprox(V0(10000), plain * 10f), $"jump height stat 10000: v0 {(float)v0.GetValue(pc):0.#}, want ten times {plain:0.#}");
        // a stat that changes in the air leaves the jump under way as it is
        float high = V0(400);
        var row = new long[0x40];
        System.Array.Fill(row, 100L);
        pc.MoveSpeed.Apply(row);
        Steps(1);
        Expect(pc.State == Player.MoveState.Jump && (float)v0.GetValue(pc) == high, $"jump height changed in the air: {pc.State}, v0 {(float)v0.GetValue(pc):0.#}, want {high:0.#}");
        // no height: the jump starts, does not rise and ends as any other
        pc.GlobalPosition = WallAt + new Vector3(0, 300, 200);
        Expect(V0(0) == 0f && V0(-50) == 0f, $"jump height stat 0 or less: v0 {(float)v0.GetValue(pc):0.#}, want 0");
        float top = pc.GlobalPosition.Y;
        for (int i = 0; i < 240 && pc.State != Player.MoveState.Idle; i++)
        {
            Steps(1);
            top = Mathf.Max(top, pc.GlobalPosition.Y);
        }
        Expect(top <= 300.01f && pc.State == Player.MoveState.Idle, $"jump height stat 0: rose to {top:0.##} from 300, state {pc.State} after four seconds");
        pc.MoveSpeed.Reset();
        bool took = Take();
        Expect(took && pc.State == Player.MoveState.Climb, $"climb wall: no climb ({took}, {pc.State})");
        if (!took) return;
        var csub = typeof(Player).GetField("csub", BindingFlags.Instance | BindingFlags.NonPublic);
        // the take-up sequence first (its end puts the climb in Hang), then the up key
        for (int i = 0; i < 300 && csub.GetValue(pc).ToString() != "Hang"; i++) Steps(1);
        pc.Input2 = new Vector2(0, 1);
        Steps(60);
        pc.Input2 = Vector2.Zero;
        Steps(10);
        float y0 = pc.GlobalPosition.Y;
        Expect(pc.State == Player.MoveState.Climb && y0 > 300, $"climb wall: after the climb up {pc.State} at y {y0:0.#}");
        Expect(pc.SwingFalling, $"climb wall: at y {y0:0.#} the fall test reads false");
        // StateClimb::vfunc_3 ends each frame clearing the hit report (state.cpp:1078-1079)
        var hitGroup = typeof(Player).GetField("hitGroup", BindingFlags.Instance | BindingFlags.NonPublic);
        hitGroup.SetValue(pc, 5);
        Steps(1);
        Expect((int)hitGroup.GetValue(pc) == -1 && pc.State == Player.MoveState.Climb,
            $"climb wall: the hit report's group {hitGroup.GetValue(pc)} after a climb frame ({pc.State}), want -1 (cleared)");
        // the left key, facing +Y: StateClimb::UpdatePhaseFromInput's 0x5d (MoveLeft, ClimbLCenter), not the right phase
        pc.Input2 = new Vector2(-1, 0);
        Steps(2);
        Expect(Csub == "Left", $"climb wall: the left key gives the phase {Csub}, want Left");
        pc.Input2 = Vector2.Zero;
        Steps(5);
        CastRefused("climb wall", Player.MoveState.Climb);
        // the jump off the wall with the up key held goes straight up (StateClimb, state.cpp:1097-1099, as the ladder's
        // StateLadder::vfunc_8, stateladder.cpp:254-260) and rises along the stacked cubes: the feet hang 28 off the face, the
        // capsule clear of it, so the stall on a ladder's low rung (GitHub issue #158) has no cube wall form
        float wallY = pc.GlobalPosition.Y, wallPeak = wallY;
        pc.Input2 = new Vector2(0, 1);
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        Expect(pc.State == Player.MoveState.Jump, $"climb wall: no jump off with the up key held ({pc.State})");
        for (int i = 0; i < 400 && pc.State == Player.MoveState.Jump; i++)
        {
            Steps(1);
            wallPeak = Mathf.Max(wallPeak, pc.GlobalPosition.Y);
        }
        pc.Input2 = Vector2.Zero;
        Expect(wallPeak - wallY >= MoveConfig.JumpParam, $"climb wall: the jump off it with the up key held rose {wallPeak - wallY:0.##}, want at least {MoveConfig.JumpParam}");
        GD.Print($"player ladder: the jump off the climb wall with up held rose {wallPeak - wallY:0.#}");
        pc.Gms2Data = false;
    }

    // the edge cases (MS2 cells of 150): a cube with nothing under it, its top 450 up, and a cube one up at x+1, y-1
    static readonly Vector3 EdgeAt = new(9000, 0, 300), EdgeStepAt = new(9600, 0, 300);
    // the -X face cases: an inner corner (a cube one up at x-1, y+1); an outer corner with a post 140-150 out along -X, the
    // same with a cube at y-1
    static readonly Vector3 EdgeXAt = new(10200, 0, 300), EdgeOuterAt = new(10800, 0, 300), EdgeOuterStepAt = new(11400, 0, 300);

    // a post (not a cube) at MS2 x -150..-140, y -70..-40, z 200..240 from a cube's bottom: ahead of the -X face's target
    // (x -103, the climb ray at z 218) when facing -X, out of reach of the -Y face's (x -55, y -103)
    void EdgePost(Vector3 ms2Bottom) =>
        Box(new Vector3(ms2Bottom.X - 145, ms2Bottom.Z + 240, -(ms2Bottom.Y - 55)), new Vector3(10, 40, 30));

    void EdgeCube(Vector3 ms2Bottom)
    {
        var g = new Vector3(ms2Bottom.X, ms2Bottom.Z, -ms2Bottom.Y);
        Box(g + new Vector3(0, MoveConfig.CubeSize, 0), new Vector3(MoveConfig.CubeSize, MoveConfig.CubeSize, MoveConfig.CubeSize));
        pc.Cubes.Cells.AddMapCube(CubeGrid.Key(ms2Bottom), new System.Numerics.Vector3(ms2Bottom.X, ms2Bottom.Y, ms2Bottom.Z));
    }

    void EdgeCorner(Vector3 at)
    {
        EdgeCube(at);
        EdgeCube(at + new Vector3(MoveConfig.CubeSize, -MoveConfig.CubeSize, MoveConfig.CubeSize));
    }

    bool EdgeGate(Vector3 ms2Feet, float rotZ)
    {
        pc.GlobalPosition = new Vector3(ms2Feet.X, ms2Feet.Z, -ms2Feet.Y);
        pc.SetRotZ(rotZ);
        var g = new Ms2.Ui.Skills.StateSkillGate { CurState = 1, FieldCheckClimb = true, ClimbTarget = () => pc.ClimbSkillTarget };
        return Ms2.Ui.Skills.SkillCast.StateSkillAllowed(0x1d, g);
    }

    static readonly MethodInfo enter = typeof(Player).GetMethod("Enter", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly PropertyInfo forward = typeof(Player).GetProperty("Forward", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo csubField = typeof(Player).GetField("csub", BindingFlags.Instance | BindingFlags.NonPublic);
    string Csub => csubField.GetValue(pc).ToString();
    Vector3 FacingMs2 => CubeGrid.Ms2((Vector3)forward.GetValue(pc));

    /// <summary>The climb skill's state entry as the cast runs it once the gate passed (stateskill.cpp:2059).</summary>
    bool CastClimb() => pc.StartClimbSkill();

    /// <summary>The gate at <paramref name="ms2Feet"/>, turned <paramref name="rotZ"/>, from Idle; then the cast's entry.
    /// A pass (<paramref name="ms2Target"/> set) must snap the feet there facing <paramref name="ms2Facing"/> and start the
    /// climb in <paramref name="sub"/>; a refusal must change nothing.</summary>
    void EdgeCast(string what, Vector3 ms2Feet, float rotZ, Vector3? ms2Target, Vector3 ms2Facing = default, string sub = "TakeDown")
    {
        enter.Invoke(pc, new object[] { Player.MoveState.Idle });
        bool pass = EdgeGate(ms2Feet, rotZ);
        Expect(pass == (ms2Target != null), $"{what}: the gate {(pass ? "passes" : "refuses")}");
        var pos0 = pc.GlobalPosition;
        var face0 = FacingMs2;
        if (!pass)
        {
            // the cast path calls the entry only on a pass; the entry itself must not move the pc on a spot that fails
            Expect(!CastClimb() && pc.GlobalPosition == pos0 && FacingMs2.IsEqualApprox(face0) && pc.State == Player.MoveState.Idle,
                $"{what}: refused, then at {CubeGrid.Ms2(pc.GlobalPosition)} facing {FacingMs2} in {pc.State}, want unchanged");
            return;
        }
        bool started = CastClimb();
        var at = CubeGrid.Ms2(pc.GlobalPosition);
        var t = ms2Target.Value;
        Expect(started && at.DistanceTo(t) < 0.5f, $"{what}: the snap: at {at}, want {t}");
        Expect(FacingMs2.DistanceTo(ms2Facing) < 1e-3f, $"{what}: the snap: facing {FacingMs2}, want {ms2Facing}");
        Expect(pc.State == Player.MoveState.Climb && (pc.State != Player.MoveState.Climb || Csub == sub),
            $"{what}: after the cast {pc.State} {(pc.State == Player.MoveState.Climb ? Csub : "")}, want Climb {sub}");
    }

    void ClimbEdge()
    {
        pc.Cubes = new CubeGrid();
        pc.Climbs = new Climbables();
        pc.Input2 = Vector2.Zero;
        EdgeCorner(EdgeAt);
        EdgeCorner(EdgeStepAt);
        EdgeCube(EdgeStepAt + new Vector3(0, -MoveConfig.CubeSize, 0));
        // 30 toward x+1 from the cube's middle, 20 inside its -Y face; rotZ 90 faces +X, 0 faces -Y
        var nearEdge = new Vector3(30, -55, MoveConfig.CubeSize);
        Expect(EdgeGate(EdgeAt + nearEdge, 90), "climb edge: the inner corner facing +X is refused");
        Expect(!pc.ClimbTargetAhead, "climb edge: a wall ahead found at the inner corner");
        Expect(!EdgeGate(EdgeAt + nearEdge, 0), "climb edge: facing out over the edge passes");
        Expect(!EdgeGate(EdgeAt + new Vector3(0, 0, MoveConfig.CubeSize), 90), "climb edge: the middle of the cube passes");
        Expect(!EdgeGate(EdgeStepAt + nearEdge, 90), "climb edge: a cube in the next cell down the edge passes");
        // the -X face: 20 inside it, 30 toward y+1; rotZ 180 faces +Y, 270 faces -X
        EdgeCube(EdgeXAt);
        EdgeCube(EdgeXAt + new Vector3(-MoveConfig.CubeSize, MoveConfig.CubeSize, MoveConfig.CubeSize));
        Expect(EdgeGate(EdgeXAt + new Vector3(-55, 30, MoveConfig.CubeSize), 180), "climb edge: the -X face inner corner facing +Y is refused");
        Expect(!pc.ClimbTargetAhead, "climb edge: a wall ahead found at the -X face inner corner");
        // the outer corner, 20 inside both faces
        var corner = new Vector3(-55, -55, MoveConfig.CubeSize);
        EdgeCube(EdgeOuterAt);
        EdgePost(EdgeOuterAt);
        Expect(!EdgeGate(EdgeOuterAt + corner, 270), "climb edge: the outer corner passes on the -X face after the -Y face failed its target test");
        EdgeCube(EdgeOuterStepAt);
        EdgeCube(EdgeOuterStepAt + new Vector3(0, -MoveConfig.CubeSize, 0));
        EdgePost(EdgeOuterStepAt);
        Expect(EdgeGate(EdgeOuterStepAt + corner, 270), "climb edge: the -X face with the -Y edge closed is refused");
        Expect(!pc.ClimbTargetAhead, "climb edge: a wall ahead found at the -X face with the -Y edge closed");

        // the cast on each spot: the -Y face hit is at y -75 of the cube, the -X face's at x -75; 91 below the feet (450)
        const float hitZ = 450 - 91, up = 105, gap = 28;
        Vector3 plusY = new(0, 1, 0), plusX = new(1, 0, 0);
        EdgeCast("climb cast: the -Y face inner corner facing +X", EdgeAt + nearEdge, 90,
            new Vector3(EdgeAt.X + 30, EdgeAt.Y - 75 - gap, hitZ + up), plusY);
        EdgeCast("climb cast: facing out over the -Y edge", EdgeAt + nearEdge, 0, null);
        EdgeCast("climb cast: the middle of the cube", EdgeAt + new Vector3(0, 0, MoveConfig.CubeSize), 90, null);
        EdgeCast("climb cast: a cube in the next cell down the edge", EdgeStepAt + nearEdge, 90, null);
        EdgeCast("climb cast: the -X face inner corner facing +Y", EdgeXAt + new Vector3(-55, 30, MoveConfig.CubeSize), 180,
            new Vector3(EdgeXAt.X - 75 - gap, EdgeXAt.Y + 30, hitZ + up), plusX);
        EdgeCast("climb cast: the outer corner, the -Y face target test failing", EdgeOuterAt + corner, 270, null);
        EdgeCast("climb cast: the outer corner with the -Y edge closed, facing -X", EdgeOuterStepAt + corner, 270,
            new Vector3(EdgeOuterStepAt.X - 75 - gap, EdgeOuterStepAt.Y - 55, hitZ + up), plusX);
    }

    /// <summary>The climb skill cast before the wall: the snap onto it, TakeUp, then Hang.</summary>
    void ClimbCastWall()
    {
        pc.Input2 = Vector2.Zero;
        pc.GlobalPosition = WallAt + new Vector3(0, 5, -40);
        Steps(60);
        enter.Invoke(pc, new object[] { Player.MoveState.Idle });
        // 20 off facing the wall (MS2 +Y): FUN_14165c090's ray along the facing still finds it
        pc.SetRotZ(200);
        float feetY = pc.GlobalPosition.Y;
        var g = new Ms2.Ui.Skills.StateSkillGate { CurState = 1, FieldCheckClimb = true, ClimbTarget = () => pc.ClimbSkillTarget };
        Expect(Ms2.Ui.Skills.SkillCast.StateSkillAllowed(0x1d, g), "climb cast wall: the gate refuses");
        var climbRecords = new List<Ms2.Net.Packets.StateSync>();
        System.Action<List<(Ms2.Net.Packets.StateSync Record, int Tick)>> grab = list => { foreach (var (r, _) in list) if (r.State == 0x1d) climbRecords.Add(r); };
        pc.StateSyncOut += grab;
        pc.Live = true;   // the records go out only live
        bool started = CastClimb();
        // the face is at godot z -75: the feet 28 off it, at the same height
        var want = new Vector3(WallAt.X, feetY, WallAt.Z - 75 + 28);
        Expect(started && pc.GlobalPosition.DistanceTo(want) < 0.5f, $"climb cast wall: the snap: at {pc.GlobalPosition}, want {want}");
        Expect(FacingMs2.DistanceTo(new Vector3(0, 1, 0)) < 1e-3f, $"climb cast wall: the snap: facing {FacingMs2}, want +Y");
        Expect(pc.State == Player.MoveState.Climb && Csub == "TakeUp", $"climb cast wall: after the cast {pc.State} {Csub}, want Climb TakeUp");
        if (pc.State != Player.MoveState.Climb) return;
        int i = 0;
        for (; i < 300 && pc.State == Player.MoveState.Climb && Csub == "TakeUp"; i++) Steps(1);
        Expect(pc.State == Player.MoveState.Climb && Csub == "Hang", $"climb cast wall: after TakeUp ({i} frames) {pc.State} {Csub}, want Climb Hang");
        pc.Input2 = new Vector2(0, -1);
        for (i = 0; i < 600 && pc.State == Player.MoveState.Climb; i++) Steps(1);
        pc.Input2 = Vector2.Zero;
        Steps(5);
        pc.Live = false;
        pc.StateSyncOut -= grab;
        // StateSkillData::vfunc_1 (state.cpp:2058-2063): every climb record carries the climb skill and its level
        Expect(climbRecords.Count > 0 && climbRecords.TrueForAll(r => r.Flags == (Ms2.Net.Packets.StateSync.Flag.Flag1 | Ms2.Net.Packets.StateSync.Flag.Flag3)
                && r.Flag1Value == Player.ClimbSkillId && r.Flag3Value == 1),
            $"climb cast wall: records [{string.Join(", ", climbRecords.ConvertAll(r => $"{r.Flags} {r.Flag1Value} {r.Flag3Value}"))}], want skill {Player.ClimbSkillId} level 1");
        Expect(pc.State == Player.MoveState.Idle && pc.GlobalPosition.Y < 5f, $"climb cast wall: climbed down: {pc.State} at y {pc.GlobalPosition.Y:0.#}");
    }

    // a two cube column on its own floor (MS2 z 0..300) with a cube one up at x+1, y-1 for the facing test, to climb down to
    // the floor
    static readonly Vector3 EdgeDownAt = new(12600, 0, 0);

    /// <summary>The climb skill cast on the column's -Y edge: the snap, TakeDown, Hang, the down key, DownLand, Idle.</summary>
    void ClimbCastDown()
    {
        Box(new Vector3(EdgeDownAt.X, 0, -EdgeDownAt.Y), new Vector3(1000, 100, 1000));
        EdgeCube(EdgeDownAt);
        EdgeCorner(EdgeDownAt + new Vector3(0, 0, MoveConfig.CubeSize));
        pc.Input2 = Vector2.Zero;
        var feet = EdgeDownAt + new Vector3(30, -55, 2 * MoveConfig.CubeSize);
        var target = new Vector3(feet.X, EdgeDownAt.Y - 75 - 28, feet.Z - 91 + 105);
        EdgeCast("climb cast down", feet, 90, target, new Vector3(0, 1, 0));
        if (pc.State != Player.MoveState.Climb) return;
        var seen = new List<string> { Csub };
        bool downTakeAnim = false;
        float y0 = pc.GlobalPosition.Y;
        int i = 0;
        for (; i < 300 && pc.State == Player.MoveState.Climb && Csub == "TakeDown"; i++)
        {
            Steps(1);
            downTakeAnim |= pc.CurrentAnim == pc.Anims.Name(ActionAnims.Act.ClimbDownTake);
        }
        float yHang = pc.GlobalPosition.Y;
        Expect(downTakeAnim, "climb cast down: ClimbDownTake never played");
        Expect(pc.State == Player.MoveState.Climb && Csub == "Hang" && yHang < y0 - 50,
            $"climb cast down: after TakeDown ({i} frames) {pc.State} {(pc.State == Player.MoveState.Climb ? Csub : "")} at y {yHang:0.#} from {y0:0.#}, want Climb Hang lower");
        pc.Input2 = new Vector2(0, -1);
        for (i = 0; i < 600 && pc.State == Player.MoveState.Climb; i++)
        {
            Steps(1);
            if (pc.State == Player.MoveState.Climb && seen[^1] != Csub) seen.Add(Csub);
        }
        pc.Input2 = Vector2.Zero;
        Steps(5);
        Expect(seen.Contains("DownLand") && pc.State == Player.MoveState.Idle && pc.GlobalPosition.Y < 5f,
            $"climb cast down: {string.Join(" > ", seen)}, then {pc.State} at y {pc.GlobalPosition.Y:0.#}, want DownLand then Idle on the floor");
        GD.Print($"player ladder: climb cast down: {string.Join(" > ", seen)} > {pc.State}, snap at y {y0:0.#}, hang at y {yHang:0.#}, end at y {pc.GlobalPosition.Y:0.#}");
    }

    /// <summary>The same cast with no key after TakeDown: the hang timer started at the state's entry (state.cpp:1037) has
    /// run out by then, so the first Hang frame tests the wall (:1480-1482); 90 over the hang feet is just above the column's top,
    /// the ray misses and the climb ends in Idle on that frame.</summary>
    void ClimbCastDownHang()
    {
        pc.Input2 = Vector2.Zero;
        var feet = EdgeDownAt + new Vector3(30, -55, 2 * MoveConfig.CubeSize + 1);
        var target = new Vector3(feet.X, EdgeDownAt.Y - 75 - 28, feet.Z - 91 + 105);
        EdgeCast("climb cast down, no key", feet, 90, target, new Vector3(0, 1, 0));
        if (pc.State != Player.MoveState.Climb) return;
        int i = 0;
        for (; i < 300 && pc.State == Player.MoveState.Climb && Csub == "TakeDown"; i++) Steps(1);
        if (!(pc.State == Player.MoveState.Climb && Csub == "Hang"))
        {
            Expect(false, $"climb cast down, no key: after TakeDown ({i} frames) {pc.State}, want Climb Hang");
            return;
        }
        // vfunc_3 clears the hit report on every frame, also the one that leaves the state (state.cpp:1078-1079)
        var hitGroup = typeof(Player).GetField("hitGroup", BindingFlags.Instance | BindingFlags.NonPublic);
        hitGroup.SetValue(pc, 5);
        int hang = 0;
        for (; hang < 30 && pc.State == Player.MoveState.Climb; hang++) Steps(1);
        Expect(hang == 1 && pc.State != Player.MoveState.Climb,
            $"climb cast down, no key: the climb ended after {hang} Hang frames in {pc.State}, want 1 (the first Hang frame's wall test)");
        Expect((int)hitGroup.GetValue(pc) == -1,
            $"climb cast down, no key: the hit report's group {hitGroup.GetValue(pc)} after the frame that left the climb ({pc.State}), want -1 (cleared)");
        Steps(120);
    }

    void Run()
    {
        Steps(30);
        // over the floor, in the middle of a climb
        var l = Take(OverFloor);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        Expect(pc.State == Player.MoveState.Ladder, $"climb: {pc.State}");
        float y0 = pc.GlobalPosition.Y;
        l.Usable = false;
        Steps(1);
        Expect(pc.State == Player.MoveState.Fall, $"flag cleared mid-climb over the floor: {pc.State}, want Fall");
        pc.Input2 = Vector2.Zero;
        Steps(60);
        GD.Print($"player ladder: over the floor, cleared at y {y0:0.#}, after it {pc.State} at y {pc.GlobalPosition.Y:0.#}");

        // over the floor, still taking hold
        l = Take(OverFloor);
        Steps(1);
        l.Usable = false;
        Steps(1);
        Expect(pc.State == Player.MoveState.Fall, $"flag cleared while taking hold: {pc.State}, want Fall");
        Steps(60);

        // nothing below: the climb stops while the flag is off (a ladder tall enough that the climb, set again, has room)
        l = Take(OverNothing, TopSegments);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        Steps(10);
        SetUsable(false);
        float y1 = pc.GlobalPosition.Y;
        Steps(30);
        float y2 = pc.GlobalPosition.Y;
        Expect(pc.State == Player.MoveState.Ladder, $"flag cleared with nothing below: {pc.State}, want Ladder");
        Expect(Mathf.Abs(y2 - y1) < 0.01f, $"flag cleared with nothing below: moved {y2 - y1:0.##}, want 0");
        SetUsable(true);
        Steps(30);
        float y3 = pc.GlobalPosition.Y;
        Expect(pc.State == Player.MoveState.Ladder && y3 > y2 + 1f, $"flag set again: {pc.State}, moved {y3 - y2:0.##}");
        GD.Print($"player ladder: nothing below, off {y2 - y1:0.##} moved, on again {y3 - y2:0.##} moved");
    }

    static readonly FieldInfo SubField = typeof(Player).GetField("lsub", BindingFlags.Instance | BindingFlags.NonPublic);
    static readonly FieldInfo YawField = typeof(Player).GetField("yawDeg", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Climbs a 3 segment ladder at <paramref name="at"/> with the up key held, and checks where and how it ends.</summary>
    void Top(string what, Vector3 at, string wantSub, bool land)
    {
        Steps(30);
        Take(at, TopSegments);
        Steps(15);
        float yaw = (float)YawField.GetValue(pc);
        var fwd = new Vector3(Mathf.Sin(Mathf.DegToRad(yaw)), 0, Mathf.Cos(Mathf.DegToRad(yaw)));
        Expect(fwd.Z < -0.99f && Mathf.Abs(pc.GlobalPosition.Z - at.Z) < 1f, $"top {what}: the pc at {pc.GlobalPosition} faces {fwd}, the cases put the top 75 ahead at -z");
        pc.Input2 = new Vector2(0, 1);
        // off the ladder the up key would walk the pc on: let go once it has left the ladder
        for (int i = 0; i < 600 && pc.State == Player.MoveState.Ladder; i++) Steps(1);
        if (pc.State != Player.MoveState.Ladder) { pc.Input2 = Vector2.Zero; Steps(120); }
        // still held for the held cases
        float y1 = pc.GlobalPosition.Y;
        Steps(60);
        var p = pc.GlobalPosition;
        pc.Input2 = Vector2.Zero;
        string sub = SubField.GetValue(pc).ToString();
        float last = at.Y + (TopSegments - 1) * MoveConfig.LadderSpan;
        float stopAt = last + MoveConfig.LadderSpan - MoveConfig.LadderProbeUp;   // the highest feet with a segment found
        GD.Print($"player ladder: top {what}: {pc.State} sub {sub} at y {p.Y:0.##} (last base {last}, segment found up to {stopAt}), moved {p.Y - y1:0.##} in the last 60 frames");
        if (land)
        {
            // the landing ends 5 above the hit (:401), then the pc stands on the cube
            float top = TopOf(at);
            Expect(pc.State == Player.MoveState.Idle && p.Y >= top - 0.5f && p.Y <= top + 5.5f && Mathf.Abs(p.Z - (at.Z - MoveConfig.LadderTopProbe)) < 1f,
                $"top {what}: {pc.State} at {p}, want Idle on the cube at y {top}, z {at.Z - MoveConfig.LadderTopProbe}");
            Steps(30);
            return;
        }
        Expect(pc.State == Player.MoveState.Ladder, $"top {what}: {pc.State}, want Ladder");
        Expect(sub == wantSub, $"top {what}: sub {sub}, want {wantSub}");
        Expect(Mathf.Abs(p.Y - y1) < 0.01f, $"top {what}: still moving, {p.Y - y1:0.##} in 60 frames");
        Expect(p.Y > stopAt && p.Y <= stopAt + MoveConfig.LadderStep, $"top {what}: held at y {p.Y:0.##}, want in ({stopAt}, {stopAt + MoveConfig.LadderStep}]");
        // let go of the hold for the next case
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.EnterIdleOrFall(true);
        Steps(60);
    }

    void Tops()
    {
        Top("no hit", OverNothing, "Up", false);
        Top("floor far below", OverFloor, "Idle", false);
        Top("cube far above", TopFarAbove, "Idle", false);
        Top("overlap at the landing", TopOverlap, "Idle", false);
        Top("cube at the top", TopLand, "", true);
        FlagOffBelowTop();
        HandsStartOver();
    }

    static readonly FieldInfo UpFlipField = typeof(Player).GetField("upFlip", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// The hands: each up cycle's EndOfSequence flips m_bUpFlip (stateladder.cpp:327-335); with the key held the next cycle
    /// starts in the same update, so the hands alternate. Once the idle plays (vfunc_9 at 0x2a, :271-274) both flips reset, and
    /// the next press starts with the right hand (0xe, :279-283) wherever the pc stopped.
    /// </summary>
    void HandsStartOver()
    {
        Steps(30);
        Take(OverNothing, TopSegments);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        bool sawLeft = false;
        for (int i = 0; i < 90; i++) { Steps(1); sawLeft |= (bool)UpFlipField.GetValue(pc); }
        pc.Input2 = Vector2.Zero;
        for (int i = 0; i < 120 && SubField.GetValue(pc).ToString() != "Idle"; i++) Steps(1);
        Steps(5);
        bool flipAfter = (bool)UpFlipField.GetValue(pc);
        string sub = SubField.GetValue(pc).ToString();
        GD.Print($"player ladder: hands: left hand seen while held {sawLeft}, after the idle {pc.State} sub {sub} up flip {flipAfter}");
        Expect(sawLeft, "hands: the up key held never reached the left hand cycle");
        Expect(pc.State == Player.MoveState.Ladder && sub == "Idle" && !flipAfter, $"hands: after the idle {pc.State} sub {sub} up flip {flipAfter}, want Ladder Idle with the flip reset");
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.EnterIdleOrFall(true);
        Steps(60);
    }

    /// <summary>
    /// The Climbable flag off under a top that would hold the pc idle: UpdateClimb skips the up branch (stateladder.cpp:376-386),
    /// so the 0x2b vfunc_3 sets from the up key (:236-237) stands and nothing moves. The cube far above is hit once the ray's start
    /// (feet + 500) is over its top.
    /// </summary>
    void FlagOffBelowTop()
    {
        Steps(30);
        Take(TopFarAbove, TopSegments);
        Steps(15);
        pc.Input2 = new Vector2(0, 1);
        float over = TopOf(TopFarAbove) + 300 - 500 + 20;   // feet with the ray's start 20 over the cube's top
        for (int i = 0; i < 600 && pc.GlobalPosition.Y < over; i++) Steps(1);
        pc.Input2 = Vector2.Zero;
        Steps(60);
        SetUsable(false);
        float y1 = pc.GlobalPosition.Y;
        pc.Input2 = new Vector2(0, 1);
        Steps(30);
        string sub = SubField.GetValue(pc).ToString();
        float y2 = pc.GlobalPosition.Y;
        pc.Input2 = Vector2.Zero;
        GD.Print($"player ladder: flag off below a held top: {pc.State} sub {sub} at y {y2:0.##} (from {y1:0.##}, ray start over the cube from {over})");
        Expect(y1 >= over, $"flag off below a held top: the climb stopped at y {y1:0.##}, under {over}");
        Expect(pc.State == Player.MoveState.Ladder && sub == "Up", $"flag off below a held top: {pc.State} sub {sub}, want Ladder sub Up");
        Expect(Mathf.Abs(y2 - y1) < 0.01f, $"flag off below a held top: moved {y2 - y1:0.##}, want 0");
        SetUsable(true);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        pc.EnterIdleOrFall(true);
        Steps(60);
    }
}
