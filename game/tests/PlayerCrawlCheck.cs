using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Replay;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_crawl.tscn) of the own player's StateCrawl (state.cpp:1640-1743) on its keys:
/// - the crawl key (period, 0x493e5) held in the idle enters it (stateidle.cpp:281-284) and the state sync record says
///   state 3; with no move key held its first step takes the entry's crawl sub (0x1c) to the still one (0x1b,
///   state.cpp:1689-1692);
/// - the still sub's record goes out at once, not after the one-second record: StateCrawl::vfunc_22 asks a new record for
///   another sub than the current record's (@0x1417bf7f0, state.cpp:1747-1755);
/// - with a move key held as well the crawl sequence plays and the body moves, slower than the run (0.807 / 0.84 m/s
///   against 3.5 m/s);
/// - the move key let go leaves the crawl sub for the still one (0x1b, state.cpp:1689-1692) and the body stays put;
/// - the crawl key let go stands (StateIdle, state.cpp:1687-1688);
/// - held in the walk it enters from there too (statewalk.cpp:273-277);
/// - on a mount the crawl key changes nothing: PCBase::vfunc_59 hands state 3 to the ridee (pcbase.cpp:1107-1110), which
///   has no StateCrawl (ridee.cpp:365-374); the mounted walk keeps moving at the ride speed;
/// - the crawl polls no sequence skill (StateCrawl::vfunc_8 calls State::vfunc_8 only, state.cpp:1678-1693) and a sequence
///   that does start (a bag item's cast) leaves the crawl with its exit (StateCrawl::vfunc_5, state.cpp:1650-1656);
/// - getting on a mount while crawling leaves the crawl before the ride (its exit's run speed does not replace the ride speed);
/// - the reset paths leave a crawl through its exit (the crawl sub, the run speed, StateCrawl::vfunc_5), the crawl key still
///   held: a portal warp (MyPC::FUN_141528e50 -> StateFall, mypc.cpp:2747), a same-field reset (ResetMotion -> StateIdle), a
///   death (StateDead) and the revival after it (StateRevival), and a window focus loss (g_bAppActive 0: the key reads are
///   off, so the crawl key is up and the crawl stands, state.cpp:1687-1688). A field change and a relog build a new Player.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerCrawlCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    PackSet packs;
    ModelBuilder builder;
    int rideId;
    MethodInfo step;
    int frames;
    const float Dt = 1f / 60;

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var sb = new StaticBody3D { Position = new Vector3(0, -50, 0) };
        sb.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(4000, 100, 4000) } });
        AddChild(sb);
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Gender = bodyDir == "male" ? 0 : 1;
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = false;
        pc.BoundsMin = new Vector3(-2000, -2000, -1000);
        pc.BoundsMax = new Vector3(2000, 2000, 1000);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
        // the first riding row that loads
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", System.StringComparison.OrdinalIgnoreCase)).Order(System.StringComparer.Ordinal))
        {
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try { var m = Mount.Load(packs, builder, id); m.Visual.Free(); rideId = id; break; }
            catch (System.Exception) { }
        }
    }

    float BaseSpeed => (float)typeof(Player).GetField("baseSpeed", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pc);
    float RideSpeed => (float)typeof(Player).GetMethod("RideSpeed", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(pc, null);

    void Steps(int n)
    {
        for (int i = 0; i < n; i++)
        {
            step.Invoke(pc, new object[] { (double)Dt });
            pc.Anim.Advance(Dt);
        }
    }

    void Expect(bool ok, string what) { if (!ok) fails.Add(what); }

    /// <summary>A key event, flushed at once: the steps run inside one frame, before the engine's own flush.</summary>
    static void Key(Key k, bool down)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
        Input.FlushBufferedEvents();
    }

    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    void FromIdle()
    {
        Steps(30);   // settle on the floor
        Expect(pc.State == Player.MoveState.Idle, $"settled in {pc.State}");
        Key(Godot.Key.Period, true);
        Steps(3);
        Expect(pc.State == Player.MoveState.Crawl, $"the crawl key held in the idle: {pc.State}");
        Expect(Player.StateId(pc.State) == 3 && pc.CrawlSub == Player.CrawlStillSub,
            $"the state sync record's crawl: state {Player.StateId(pc.State)} sub {pc.CrawlSub:x}");

        var start = pc.GlobalPosition;
        Key(Godot.Key.Up, true);
        Steps(120);
        float moved = Flat(pc.GlobalPosition, start);
        Expect(pc.State == Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlMoveSub, $"crawling: {pc.State} sub {pc.CrawlSub:x}");
        Expect(pc.CurrentAnim?.Contains("crawl", System.StringComparison.OrdinalIgnoreCase) == true, $"crawling plays the crawl sequence: {pc.CurrentAnim}");
        // 2 s at most 0.84 m/s is 168 units; the run would be 700
        Expect(moved > 10 && moved < 200, $"the crawl's move over 2 s: {moved} units");

        Key(Godot.Key.Up, false);
        Steps(30);
        Expect(pc.State == Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlStillSub, $"the move key up: {pc.State} sub {pc.CrawlSub:x}");
        start = pc.GlobalPosition;
        Steps(30);
        Expect(Flat(pc.GlobalPosition, start) < 0.5f, $"lying still: moved {Flat(pc.GlobalPosition, start)}");

        Key(Godot.Key.Period, false);
        Steps(3);
        Expect(pc.State == Player.MoveState.Idle, $"the crawl key up: {pc.State}");
    }

    void FromWalk()
    {
        Steps(30);
        Key(Godot.Key.Up, true);
        Steps(10);
        Expect(pc.State == Player.MoveState.Walk, $"walking: {pc.State}");
        Key(Godot.Key.Period, true);
        Steps(3);
        Expect(pc.State == Player.MoveState.Crawl, $"the crawl key held in the walk: {pc.State}");
        Key(Godot.Key.Up, false);
        Key(Godot.Key.Period, false);
        Steps(10);
        Expect(pc.State == Player.MoveState.Idle, $"both keys up: {pc.State}");
    }

    void SyncsStillSub()
    {
        var sent = new List<(byte State, byte Sub)>();
        System.Action<List<(Ms2.Net.Packets.StateSync Record, int Tick)>> grab = list => { foreach (var (r, _) in list) sent.Add((r.State, r.SubState)); };
        Steps(30);
        pc.Live = true;
        pc.StateSyncOut += grab;
        try
        {
            Key(Godot.Key.Period, true);
            Steps(20);   // a third of a second: the one-second record is not due
            Expect(pc.State == Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlStillSub, $"crawling still: {pc.State} sub {pc.CrawlSub:x}");
            Expect(sent.Contains((3, Player.CrawlStillSub)),
                $"the still crawl's record within 20 steps: sent {string.Join(",", sent.Select(r => $"{r.State}/{r.Sub:x}"))}");
            Key(Godot.Key.Period, false);
            Steps(10);
        }
        finally
        {
            pc.StateSyncOut -= grab;
            pc.Live = false;
        }
    }

    static readonly CastMove StandCast = new(0, 0, 0, 0, 0, false, false, default);

    void Casts()
    {
        Steps(30);
        Key(Godot.Key.Period, true);
        Steps(3);
        Expect(pc.State == Player.MoveState.Crawl, $"crawling before the cast: {pc.State}");
        Expect(!pc.PollsSequenceSkills && pc.PollsSkills, $"crawling: sequence skills polled {pc.PollsSequenceSkills}, skills polled {pc.PollsSkills}");
        Expect(pc.PlaySkillSequence("attack_01_a", 1f, StandCast, 0f), "crawling: attack_01_a did not play");
        Expect(pc.State != Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlMoveSub, $"an item cast while crawling: {pc.State} sub {pc.CrawlSub:x}");
        Key(Godot.Key.Period, false);
        Steps(120);
    }

    void Mounted()
    {
        if (rideId == 0) { fails.Add("no riding row loads"); return; }
        Steps(30);
        pc.RideOn(Mount.Load(packs, builder, rideId));
        Steps(30);
        Expect(pc.State == Player.MoveState.Idle, $"mounted, settled in {pc.State}");
        Key(Godot.Key.Period, true);
        Steps(10);
        Expect(pc.State == Player.MoveState.Idle, $"the crawl key held on a mount, idle: {pc.State}");
        var start = pc.GlobalPosition;
        Key(Godot.Key.Up, true);
        Steps(60);
        Expect(pc.State == Player.MoveState.Walk, $"the crawl and move keys held on a mount: {pc.State}");
        // 1 s at the ride speed; the crawl's creep would be 0.01
        Expect(Flat(pc.GlobalPosition, start) > 0.5f * RideSpeed, $"the mounted walk with the crawl key held moved {Flat(pc.GlobalPosition, start)}, ride speed {RideSpeed}");
        Key(Godot.Key.Up, false);
        Key(Godot.Key.Period, false);
        Steps(10);
        pc.RideOff();
        Steps(10);
    }

    void RideOnWhileCrawling()
    {
        if (rideId == 0) return;
        Steps(30);
        Key(Godot.Key.Period, true);
        Steps(3);
        Expect(pc.State == Player.MoveState.Crawl, $"crawling before the ride: {pc.State}");
        pc.RideOn(Mount.Load(packs, builder, rideId));
        Expect(pc.State == Player.MoveState.Idle && pc.CrawlSub == Player.CrawlMoveSub, $"got on a mount while crawling: {pc.State} sub {pc.CrawlSub:x}");
        Expect(Mathf.IsEqualApprox(BaseSpeed, RideSpeed), $"got on a mount while crawling: speed {BaseSpeed}, ride speed {RideSpeed}");
        Steps(10);
        Expect(pc.State == Player.MoveState.Idle, $"mounted with the crawl key still held: {pc.State}");
        Key(Godot.Key.Period, false);
        pc.RideOff();
        Steps(10);
    }

    /// <summary>Crawls a little and lies still, the crawl key held: the still sub and the crawl's own speed.</summary>
    void LieStill(string what)
    {
        Steps(30);
        Key(Godot.Key.Period, true);
        Key(Godot.Key.Up, true);
        Steps(30);
        Key(Godot.Key.Up, false);
        Steps(5);
        Expect(pc.State == Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlStillSub && !Mathf.IsEqualApprox(BaseSpeed, MoveConfig.RunSpeed),
            $"lying still before {what}: {pc.State} sub {pc.CrawlSub:x} speed {BaseSpeed}");
    }

    /// <summary>The crawl was left through StateCrawl::vfunc_5: not crawling, the crawl sub, the run speed.</summary>
    void Left(string what)
    {
        Expect(pc.State != Player.MoveState.Crawl && pc.CrawlSub == Player.CrawlMoveSub && Mathf.IsEqualApprox(BaseSpeed, MoveConfig.RunSpeed),
            $"{what} with the crawl key held: {pc.State} sub {pc.CrawlSub:x} speed {BaseSpeed}");
    }

    void StandUp()
    {
        Key(Godot.Key.Period, false);
        Key(Godot.Key.Up, false);
        Steps(120);
    }

    void Warp()
    {
        LieStill("a portal warp");
        pc.ServerMoveByPortal(new Vector3(100, 0, 5), 0f);   // field (x, y, z): 5 above the floor
        Steps(1);
        Left("a portal warp");
        StandUp();
    }

    void SameFieldReset()
    {
        LieStill("a same-field reset");
        pc.ResetMotion();
        Left("a same-field reset");
        Expect(pc.State == Player.MoveState.Idle, $"a same-field reset: {pc.State}");
        StandUp();
    }

    void DeathAndRevival()
    {
        LieStill("a death");
        pc.EnterDead(false, 1);
        Left("a death");
        Steps(10);
        Expect(pc.State == Player.MoveState.Dead, $"dead with the crawl key held: {pc.State}");
        pc.EnterRevival();
        Left("a revival");
        StandUp();
        Expect(pc.State == Player.MoveState.Idle, $"after the revival: {pc.State}");
    }

    void FocusLoss()
    {
        LieStill("a focus loss");
        MoveInput.WindowFocused = false;
        try
        {
            Steps(3);
            Left("a focus loss");
            Expect(pc.State == Player.MoveState.Idle, $"a focus loss: {pc.State}");
        }
        finally { MoveInput.WindowFocused = true; }
        StandUp();
    }

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { FromIdle(); FromWalk(); SyncsStillSub(); Casts(); Mounted(); RideOnWhileCrawling(); Warp(); SameFieldReset(); DeathAndRevival(); FocusLoss(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Key(Godot.Key.Period, false);
        Key(Godot.Key.Up, false);
        SetProcess(false);
        bool ok = fails.Count == 0;
        GD.Print($"player crawl: {(ok ? "ok" : "FAIL")} (gender {pc.Gender}, anim {pc.CurrentAnim}){(ok ? "" : ": " + string.Join("; ", fails))}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
