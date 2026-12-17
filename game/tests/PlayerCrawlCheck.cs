using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_crawl.tscn) of the own player's StateCrawl (state.cpp:1640-1743) on its keys:
/// - the crawl key (period, 0x493e5) held in the idle enters it (stateidle.cpp:281-284) and the state sync record says
///   state 3; with no move key held its first step takes the entry's crawl sub (0x1c) to the still one (0x1b,
///   state.cpp:1689-1692);
/// - with a move key held as well the crawl sequence plays and the body moves, slower than the run (0.807 / 0.84 m/s
///   against 3.5 m/s);
/// - the move key let go leaves the crawl sub for the still one (0x1b, state.cpp:1689-1692) and the body stays put;
/// - the crawl key let go stands (StateIdle, state.cpp:1687-1688);
/// - held in the walk it enters from there too (statewalk.cpp:273-277).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerCrawlCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    int frames;
    const float Dt = 1f / 60;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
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
    }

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

    public override void _Process(double delta)
    {
        if (++frames != 5) return;
        try { FromIdle(); FromWalk(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Key(Godot.Key.Period, false);
        Key(Godot.Key.Up, false);
        SetProcess(false);
        bool ok = fails.Count == 0;
        GD.Print($"player crawl: {(ok ? "ok" : "FAIL")} (gender {pc.Gender}, anim {pc.CurrentAnim}){(ok ? "" : ": " + string.Join("; ", fails))}");
        GetTree().Quit(ok ? 0 : 1);
    }
}
