using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Replay;
using Ms2.Ui.Skills;
using Ms2Godot.Movement;
using ZoneMotion = Ms2.Formats.World.SkillMotion;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/force_states.tscn) of what a force zone does to the own pc in every state: the push is inside
/// PCBase::vfunc_68 (pcbase.cpp:1763-1823), so a state is pushed when it calls that move and as often as it calls it.
/// Each case runs twice from the same start, with a zone and without: the difference is the zone's part.
/// - The wall climb (StateClimb, state.cpp:1433-1567): up, down and sideways one push a frame, a diagonal two (two moves),
///   over the top and the take from the top one, hanging and the take-up none (no move). A push into the wall leaves nothing, a push
///   off it ends the climb in a fall (no wall within 50, FUN_1417bda60), a falling and a rising zone act up and down. A pushed
///   frame forces a sync record (MyPC::vfunc_110).
/// - The ladder, the rope, being held, reviving and a cut scene's emotion place the body themselves: no push.
/// - Standing, walking, falling, jumping, dashing, gliding, swimming, being hit, an emotion and a mount: one push a frame; dead: none.
/// - A cast: one push a frame, two with a moving key's second move, none while its hit pause holds it (FUN_1417edc20,
///   stateskill.cpp:2844-2878, returns before the move, so gravity does not act either) or with magicControl.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class ForceStatesCheck : Node3D
{
    const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
    const float Dt = 1f / 60, Speed = 300;
    const int Frames = 30;
    const float Pushed = Speed * Dt * Frames;
    const int ShieldRush = 10100091;
    // the wall's face at y 225 (field axes), 20 cubes high; the pc climbs it looking along +y
    static readonly Vector3 AtWall = new(0, 190, 300), OnFloor = new(0, -1500, 1), InWater = new(9000, 0, 1);

    readonly List<string> fails = new();
    readonly List<Ms2.Net.Packets.StateSync> sent = new();
    Player pc;
    PackSet packs;
    ModelBuilder builder;
    Action<double> step;
    Action<Player.MoveState> enter;
    int frames;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        MoveConfig.LoadConstants(packs);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        Box(new Vector3(0, 0, -50), new Vector3(8000, 8000, 100));
        Box(new Vector3(9000, 0, -50), new Vector3(4000, 4000, 100), water: true);
        Box(new Vector3(0, 300 + 75, 1500), new Vector3(3150, 300, 3000));
        var (visual, anim, md, bodyDir) = Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, new NxController.FaceGrids());
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        pc.Cubes = new CubeGrid();
        for (int i = -10; i <= 10; i++)
            for (int j = 2; j <= 3; j++)
                for (int k = 0; k < 20; k++)
                    pc.Cubes.Cells.AddMapCube((i, j, k), new System.Numerics.Vector3(i, j, k) * MoveConfig.CubeSize);
        // one more on the top's edge, whose corner the climb from the top needs (PC::FUN_14165c090: a wall along the facing)
        pc.Cubes.Cells.AddMapCube((10, 1, 20), new System.Numerics.Vector3(10, 1, 20) * MoveConfig.CubeSize);
        Box(new Vector3(1500, 150, 3075), Vector3.One * 150);
        pc.Climbs = new Climbables();
        for (int i = 0; i < 6; i++)
        {
            pc.Climbs.All.Add(new Climbables.Climb { Name = "ladder" + i, Position = Godot(new Vector3(-2000, -1000, 150 * i)), Extrude = 30, Usable = true });
            pc.Climbs.All.Add(new Climbables.Climb { Name = "rope" + i, Position = Godot(new Vector3(-2500, -1000, 150 * i)), IsRope = true, Usable = true });
        }
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = pc.Live = pc.CheckClimb = true;
        pc.BoundsMin = Vector3.One * -20000;
        pc.BoundsMax = Vector3.One * 20000;
        pc.StateSyncOut += list => { foreach (var (r, _) in list) sent.Add(r); };
        step = typeof(Player).GetMethod("Step", Own).CreateDelegate<Action<double>>(pc);
        enter = typeof(Player).GetMethod("Enter", Own, new[] { typeof(Player.MoveState) }).CreateDelegate<Action<Player.MoveState>>(pc);
    }

    static Vector3 Godot(Vector3 field) => new(field.X, field.Z, -field.Y);
    Vector3 Feet => new(pc.GlobalPosition.X, -pc.GlobalPosition.Z, pc.GlobalPosition.Y);

    void Box(Vector3 centre, Vector3 size, bool water = false)
    {
        var body = new StaticBody3D { Position = Godot(centre) };
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(size.X, size.Z, size.Y) } };
        FieldBuilder.TagGround(shape, water ? "water" : "stone");
        if (water) shape.SetMeta(FieldBuilder.KindMeta, MoveConfig.WaterGroup);
        body.AddChild(shape);
        AddChild(body);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step(Dt); pc.Anim.Advance(Dt); }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _PhysicsProcess(double delta)
    {
        if (++frames != 5) return;
        SetPhysicsProcess(false);
        foreach (var part in new Action[] { WallClimb, OverAndDown, OffTheWall, PlacedStates, MovedStates, Casts })
        {
            try { part(); }
            catch (Exception e) { fails.Add($"{part.Method.Name}: {(e.InnerException ?? e)}"); }
        }
        GD.Print($"force states: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>A zone that pushes along <paramref name="way"/> (field axes) from far off, wherever the pc is.</summary>
    RegionSkillObjects Zone(Vector3 way, float up = 0)
    {
        var at = Feet - way * 3000 + new Vector3(0, 0, -3000);
        var zone = new PushCylinder(way == Vector3.Zero ? 0 : Speed, up, 100000, 0, 10000);
        var regions = new RegionSkillObjects();
        regions.Add(new RegionSkillObject { Id = 1, Points = new[] { new Vec3(at.X, at.Y, at.Z) }, Attr = new ZoneMotion { PushCylinder = zone } });
        return regions;
    }

    void Stand(Vector3 at, float yaw = 180, int settle = 10)
    {
        pc.ForceRegions = null;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.DeadFlag = false;
        pc.CancelSkillSequence();
        enter(Player.MoveState.Idle);
        pc.GlobalPosition = Godot(at);
        pc.ResetMotion();
        pc.SetRotZ(yaw);
        Steps(settle);
    }

    record struct Run(Vector3 Moved, Player.MoveState End, int Records, int Moves);

    /// <summary>One run: <paramref name="start"/> puts the pc into the state, then the zone acts for the frames.</summary>
    Run Go(Action start, Vector3? way, float up, Vector2 input, int n, Func<bool> while_ = null)
    {
        start();
        pc.Input2 = input;
        sent.Clear();
        if (way is { } w) pc.ForceRegions = Zone(w, up);
        var from = Feet;
        int moves = 0;
        for (int i = 0; i < n && (while_ == null || while_()); i++, moves++) Steps(1);
        pc.ForceRegions = null;
        var run = new Run(Feet - from, pc.State, sent.Count, moves);
        pc.Input2 = Vector2.Zero;
        return run;
    }

    /// <summary>The zone's part of a state's move over the frames against <paramref name="want"/>, and the state it ends in.</summary>
    (Run None, Run With) Part(string name, Action start, Vector3 way, Vector3 want, Player.MoveState? state, Vector2 input = default, float up = 0, float room = 1.5f, int n = Frames)
    {
        var none = Go(start, null, 0, input, n);
        var with = Go(start, way, up, input, n);
        var part = with.Moved - none.Moved;
        GD.Print($"force states: {name}: moved {none.Moved:0.#}, the zone's part {part:0.#}, {none.End} / {with.End}, records {none.Records} / {with.Records}");
        Expect((part - want).Length() <= room, $"{name}: the zone moved the pc {part:0.#}, not {want:0.#}");
        if (state is { } s) Expect(none.End == s && with.End == s, $"{name}: ended in {none.End} without the zone and {with.End} with it, not {s}");
        return (none, with);
    }

    static readonly Vector3 X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);

    /// <summary>On the wall, hanging, 1500 up.</summary>
    void Hang()
    {
        Stand(AtWall + new Vector3(0, 0, 1200), settle: 0);
        typeof(Player).GetField("wallHit", Own).SetValue(pc, true);
        if (!(bool)typeof(Player).GetMethod("TryClimb", Own).Invoke(pc, null)) throw new Exception("no wall to climb");
        for (int i = 0; i < 120 && pc.MoveSubStateId != 0x56; i++) Steps(1);
        if (pc.State != Player.MoveState.Climb || pc.MoveSubStateId != 0x56) throw new Exception($"the climb does not hang: {pc.State} {pc.MoveSubStateId:x}");
        Steps(10);
    }

    void WallClimb()
    {
        const Player.MoveState Climb = Player.MoveState.Climb;
        var along = Pushed * X;
        Part("climb, hanging", Hang, X, Vector3.Zero, Climb);
        var (still, moved) = Part("climb up", Hang, X, along, Climb, new Vector2(0, 1));
        Expect(moved.Records >= Frames - 2 && moved.Records > still.Records, $"climb up: {moved.Records} sync records in {Frames} pushed frames ({still.Records} without the zone): each pushed frame forces one");
        Part("climb down", Hang, -X, -along, Climb, new Vector2(0, -1));
        Part("climb left", Hang, X, along, Climb, new Vector2(-1, 0));
        Part("climb right", Hang, X, along, Climb, new Vector2(1, 0));
        // two moves a frame, so two pushes
        Part("climb up and left", Hang, X, 2 * along, Climb, new Vector2(-1, 1));
        Part("climb up and right", Hang, X, 2 * along, Climb, new Vector2(1, 1));
        Part("climb down and left", Hang, X, 2 * along, Climb, new Vector2(-1, -1));
        Part("climb down and right", Hang, X, 2 * along, Climb, new Vector2(1, -1));
        Part("climb up, pushed into the wall", Hang, Y, Vector3.Zero, Climb, new Vector2(0, 1), room: 5);
        Part("climb up in a rising zone", Hang, Vector3.Zero, 200 * Dt * Frames * Z, Climb, new Vector2(0, 1), 200);
        Part("climb up in a falling zone", Hang, Vector3.Zero, -280 * Dt * Frames * Z, Climb, new Vector2(0, 1), -280);
        Part("climb, hanging in a falling zone", Hang, Vector3.Zero, Vector3.Zero, Climb, default, -280);
    }

    void OffTheWall()
    {
        var none = Go(Hang, null, 0, new Vector2(0, 1), Frames);
        var with = Go(Hang, -Y, 0, new Vector2(0, 1), Frames, () => pc.State == Player.MoveState.Climb);
        GD.Print($"force states: climb up, pushed off the wall: {none.End} / {with.End} after {with.Moves} frames, {with.Moved.Y:0.#} off");
        Expect(none.End == Player.MoveState.Climb && with.End == Player.MoveState.Fall, $"climb up, pushed off the wall: {none.End} without the zone, {with.End} with it, not Climb and Fall");
        // from 28 off the wall to past the 50 of the check's ray
        Expect(with.Moves is >= 4 and <= 6, $"pushed off the wall the climb ended after {with.Moves} frames, not 5");
        var hang = Go(Hang, -Y, 0, default, Frames);
        Expect(hang.End == Player.MoveState.Climb && hang.Moved.Length() < 0.1f, $"hanging, pushed away: {hang.End}, moved {hang.Moved:0.#}");
    }

    /// <summary>Over the top's sequence and the take from the top.</summary>
    void OverAndDown()
    {
        void Top()
        {
            Hang();
            pc.GlobalPosition = Godot(new Vector3(0, Feet.Y, 2850));
            pc.Input2 = new Vector2(0, 1);
            for (int i = 0; i < 120 && pc.MoveSubStateId != 0x5f; i++) Steps(1);
        }
        bool Over() => pc.State == Player.MoveState.Climb && pc.MoveSubStateId == 0x5f;
        var none = Go(Top, null, 0, default, 10, Over);
        var with = Go(Top, X, 0, default, 10, Over);
        GD.Print($"force states: over the top: {none.Moved:0.#} / {with.Moved:0.#} in {none.Moves} / {with.Moves} frames");
        Expect(none.Moves == 10 && with.Moves == 10 && Mathf.Abs((with.Moved - none.Moved).X - 10 * Speed * Dt) < 1, $"over the top: the zone moved the pc {(with.Moved - none.Moved).X:0.#} in {with.Moves} frames, not {10 * Speed * Dt:0.#} in 10");

        void Edge()
        {
            Stand(new Vector3(1380, 245, 3001), yaw: 90);
            if (!pc.StartClimbSkill()) throw new Exception("no edge to climb down");
            if (pc.MoveSubStateId != 0x61) throw new Exception($"the climb from the top starts in {pc.MoveSubStateId:x}");
        }
        none = Go(Edge, null, 0, default, 10);
        with = Go(Edge, -X, 0, default, 10);
        GD.Print($"force states: the take from the top: {none.Moved:0.#} / {with.Moved:0.#}");
        Expect(Mathf.Abs((with.Moved - none.Moved).X + 10 * Speed * Dt) < 1, $"the take from the top: the zone moved the pc {(with.Moved - none.Moved).X:0.#}, not -{10 * Speed * Dt:0.#}");
    }

    /// <summary>The states that place the body themselves (no vfunc_68).</summary>
    void PlacedStates()
    {
        bool Take(string how, int side) => (bool)typeof(Player).GetMethod(how, Own).Invoke(pc, new object[] { side });
        void OnLadder()
        {
            Stand(new Vector3(-2000, -1040, 1));
            if (!Take("TryLadder", 1)) throw new Exception("no ladder");
            Steps(30);
        }
        void OnRope()
        {
            Stand(new Vector3(-2500, -1040, 1));
            if (!Take("TryRope", 1)) throw new Exception("no rope");
            Steps(30);
        }
        Part("ladder, still", OnLadder, X, Vector3.Zero, Player.MoveState.Ladder);
        Part("ladder, going up", OnLadder, X, Vector3.Zero, Player.MoveState.Ladder, new Vector2(0, 1));
        Part("ladder, in a falling zone", OnLadder, Vector3.Zero, Vector3.Zero, Player.MoveState.Ladder, new Vector2(0, 1), -280);
        Part("rope, still", OnRope, X, Vector3.Zero, Player.MoveState.Rope);
        Part("rope, going up", OnRope, X, Vector3.Zero, Player.MoveState.Rope, new Vector2(0, 1));
        Part("reviving", () => { Stand(OnFloor); pc.EnterRevival(); }, X, Vector3.Zero, Player.MoveState.Revival, n: 15);
        Part("held by an actor", () =>
        {
            Stand(OnFloor);
            var seat = new HoldTarget
            {
                Kind = HoldKind.Pc, HasNode = true, HasRidee = true, RideeZ = 40, HasSeat = true, SeatPosition = new System.Numerics.Vector3(100, 200, 70),
                RideeState = RemotePcStates.StateIdle, RideeAnimSpeed = 1,
            };
            PlayerGrabCheck.Rows(PlayerGrabCheck.YawOnly, out seat.SeatRow0, out seat.SeatRow1, out seat.SeatRow2);
            pc.HoldLookup = (_, _) => seat;
            pc.HoldOn(77, "seat");
            Steps(5);
        }, X, Vector3.Zero, Player.MoveState.Hold);
        Part("a cut scene's emotion", () =>
        {
            Stand(OnFloor);
            pc.EnterTriggerEmotion(new Ms2.Ui.Guide.TriggerEmotionData(Array.Empty<string>(), 0, 0, 0, false));
        }, X, Vector3.Zero, Player.MoveState.TriggerEmotion);
        Part("dead", () => { Stand(OnFloor); pc.DeadFlag = true; }, X, Vector3.Zero, null);
        pc.DeadFlag = false;
    }

    /// <summary>The states that hand their move to vfunc_68.</summary>
    void MovedStates()
    {
        var along = Pushed * X;
        Part("standing", () => Stand(OnFloor), X, along, Player.MoveState.Idle);
        Part("walking", () => Stand(OnFloor), X, along, Player.MoveState.Walk, new Vector2(0, -1), room: 7);
        Part("falling", () => { Stand(OnFloor + 2000 * Z, settle: 0); Steps(15); }, X, along, Player.MoveState.Fall);
        Part("jumping", () => { Stand(OnFloor); pc.JumpHeld = true; Steps(1); pc.JumpHeld = false; Steps(2); }, X, along, null);
        Part("dashing", () => { Stand(OnFloor, yaw: 0); pc.StartDash(); Steps(2); }, X, 10 * Speed * Dt * X, Player.MoveState.Dash, room: 7, n: 10);
        Part("gliding", () =>
        {
            Stand(OnFloor + 3000 * Z, settle: 0);
            pc.StartGlide(1, 1, new GlideData { HorizontalVelocity = 4, VerticalVelocity = -.5f, OnGroundDisable = true });
            Steps(2);
        }, X, along, Player.MoveState.Glide);
        Part("in the water", () => { Stand(InWater, settle: 30); if (!pc.OnWater) throw new Exception("no water"); }, X, along, Player.MoveState.Swim, new Vector2(0, -1), room: 7);
        Part("hit", () =>
        {
            Stand(OnFloor);
            pc.EnterHit(new StateHitData { SpeedRate = 1, PauseTime = 1 }, true);
        }, X, along, Player.MoveState.Hit);
        int ride = packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Select(e => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id) ? id : 0).Where(id => id != 0).Min();
        Part($"on mount {ride}", () =>
        {
            if (pc.Mount != null) pc.RideOff();
            Stand(OnFloor);
            pc.RideOn(Mount.Load(packs, builder, ride));
            pc.Input2 = new Vector2(0, -1);   // off the place it got on at, onto the floor
            Steps(20);
            pc.Input2 = Vector2.Zero;
            Steps(20);
        }, X, along, null);
        if (pc.Mount != null) pc.RideOff();
    }

    void Casts()
    {
        void Cast(int moveType, bool magicControl, Vector3 at)
        {
            Stand(at, settle: at.Z > 10 ? 0 : 10);
            var m = SkillTable.For(packs).Motion(ShieldRush, 1, 0);
            // the sequence of a skill that stands: no key moves it
            var move = new CastMove(0, 0, 0, 0, moveType, false, magicControl, new System.Numerics.Vector3(0, -1, 0), 0);
            if (!pc.PlaySkillSequence(m.SequenceName, 1, move, 0)) throw new Exception($"{m.SequenceName} did not play");
            pc.SkillPauseHoldsMotion = false;
        }
        void Paused(Vector3 at) { Cast(0, false, at); Steps(2); pc.SetSkillPaused(true); pc.SkillPauseHoldsMotion = true; }
        void Released() { pc.SetSkillPaused(false); pc.SkillPauseHoldsMotion = false; }
        const int N = 15;
        var once = N * Speed * Dt * X;
        Part("casting", () => Cast(0, false, OnFloor), X, once, null, n: N);
        Part("casting and walking", () => Cast(2, false, OnFloor), X, 2 * once, null, new Vector2(0, -1), n: N);
        Part("casting with magicControl", () => Cast(0, true, OnFloor), X, Vector3.Zero, null, n: N);
        Part("casting, held by its hit pause", () => Paused(OnFloor), X, Vector3.Zero, null, n: N);
        Released();
        var high = Go(() => Paused(OnFloor + 2000 * Z), X, 0, default, N);
        GD.Print($"force states: a cast in the air held by its hit pause moved {high.Moved:0.##}");
        Expect(high.Moved.Length() < 0.1f, $"a cast in the air held by its hit pause moved {high.Moved:0.##}: the state makes no move at all");
        // the fall timer is a clock: once the pause is over the body falls as after the whole time
        Released();
        float before = Feet.Z;
        Steps(1);
        float fell = before - Feet.Z, clock = -pc.Gravity * ((N + 2) * Dt + Dt / 2) * Dt;
        GD.Print($"force states: the first frame after the pause fell {fell:0.##} (the clock's {clock:0.##})");
        Expect(Mathf.Abs(fell - clock) < clock / 10, $"after the pause the body fell {fell:0.##} in a frame, not {clock:0.##}: the fall timer runs on through the pause");
        pc.CancelSkillSequence();
    }
}
