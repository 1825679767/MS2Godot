using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_ladder_spam.tscn) of the own pc walking into a ladder and mashing the climb key (GitHub
/// issue #158: the pc stood on the spot and could not jump). Each seed plays one random key sequence (up pressed and released
/// every frame, every second frame or after 1-5 random frames, with the walk key into the ladder, side keys and jump presses
/// mixed in) against a ladder of the given kind (one or three segments, entered from the floor below, from a side and from the
/// top), then lets go of every key and asks for what the player must always get back: a jump (a key press is a jump from the
/// floor and from a held ladder alike, StateLadder::vfunc_8 jump off), the landing on the floor, and a walk that moves.
/// Quits with 0 when every sequence ends with the pc able to jump and walk, else 1.
/// </summary>
public partial class PlayerLadderSpamCheck : Node3D
{
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    MethodInfo step;
    int frames;
    const float Dt = 1f / 60;
    const int Seeds = 200;
    const int MinReached = 20;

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
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-8000, -5000, -5000);
        pc.BoundsMax = new Vector3(8000, 5000, 5000);
        pc.GlobalPosition = new Vector3(0, 5, 0);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    void Steps(int n)
    {
        for (int i = 0; i < n; i++) { step.Invoke(pc, new object[] { (double)Dt }); pc.Anim.Advance(Dt); }
    }

    public override void _Process(double delta)
    {
        if (++frames < 5) return;
        SetProcess(false);
        try { Run(); }
        catch (System.Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        GD.Print($"player ladder spam: {(fails.Count == 0 ? "ok" : "FAIL " + fails.Count + "\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // where the pc starts relative to the ladder (the ladder base at the origin on the floor, the pc faces -z on its yaw 0)
    enum Entry { Below, Side, Top }

    void Run()
    {
        int[] segmentCounts = { 1, 3 };
        int total = 0, held = 0;
        foreach (int segs in segmentCounts)
            foreach (Entry entry in System.Enum.GetValues<Entry>())
            {
                int entryHeld = 0;
                for (int seed = 0; seed < Seeds; seed++)
                {
                    total++;
                    if (One(segs, entry, seed)) { held++; entryHeld++; }
                }
                GD.Print($"segs {segs} {entry}: {entryHeld}/{Seeds} sequences reached a ladder");
                // every kind of entry has to prove something: a bucket that never reaches the ladder tests only the floor
                if (entryHeld < MinReached) fails.Add($"segs {segs} {entry}: only {entryHeld}/{Seeds} sequences reached a ladder, want {MinReached}");
            }
        GD.Print($"player ladder spam: {total} sequences, {held} reached a ladder at some point");
        foreach (int segs in segmentCounts)
            foreach (int climbed in segs == 1 ? new[] { 0 } : new[] { 0, 1, 2 })
                foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
                    foreach (float extrude in new[] { 0f, 30f })
                        JumpOffWithUpHeld(segs, climbed, yaw, extrude);
        UpReleasedOnTheFirstJumpFrame();
        SideKeyReleasedWithTheJump();
        JumpOffKeepsOtherDirections();
    }

    // a three segment ladder at the origin, the pc standing on the floor at its base, then holding on to it after one up press
    Climbables Grab()
    {
        var climbs = new Climbables();
        for (int i = 0; i < 3; i++)
            climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = new Vector3(0, i * MoveConfig.LadderSpan, 0), YawDeg = 0, Extrude = 0, Usable = true });
        pc.Climbs = climbs;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.GlobalPosition = climbs.All[0].Base + new Vector3(10, 0, 10);
        pc.ResetMotion();
        Steps(30);
        pc.Input2 = new Vector2(0, 1);
        Steps(1);
        pc.Input2 = Vector2.Zero;
        Steps(40);
        return climbs;
    }

    float Horizontal(Vector3 from) => new Vector2(pc.GlobalPosition.X - from.X, pc.GlobalPosition.Z - from.Z).Length();

    /// <summary>
    /// The jump off with only up down leaves the pc's move direction empty (m_pos98 = zero, stateladder.cpp:261), not only the
    /// jump's: the first jump frame carries no direction into the sync and an up key let go on the next frame steers nothing.
    /// </summary>
    void UpReleasedOnTheFirstJumpFrame()
    {
        Grab();
        pc.Input2 = new Vector2(0, 1);
        Steps(20);
        if (pc.State != Player.MoveState.Ladder) { fails.Add($"up released on the first jump frame: {pc.State}, never took the ladder"); return; }
        var p0 = pc.GlobalPosition;
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        if (pc.MoveVector != Vector3.Zero) fails.Add($"up released on the first jump frame: move direction {pc.MoveVector} on the jump frame, want zero");
        pc.Input2 = Vector2.Zero;
        Steps(30);
        float drift = Horizontal(p0);
        GD.Print($"up released on the first jump frame: drift {drift:0.##}");
        if (drift > 1f) fails.Add($"up released on the first jump frame: drifted {drift:0.##} sideways, want 0");
        Steps(240);
    }

    /// <summary>
    /// The jump off reads the live keys (GetMoveDirection, stateladder.cpp:252, not the 50 ms diagonal hold of the walk): up and a
    /// side key held, the side key let go with the jump press, is a jump with only up down, so it takes no ladder while rising.
    /// </summary>
    void SideKeyReleasedWithTheJump()
    {
        Grab();
        pc.Input2 = new Vector2(1, 1);
        Steps(2);
        pc.Input2 = new Vector2(0, 1);
        float y0 = pc.GlobalPosition.Y, top = y0;
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        int firstLadder = -1;
        float riseAtGrab = 0;
        for (int i = 0; i < 40; i++)
        {
            Steps(1);
            top = Mathf.Max(top, pc.GlobalPosition.Y);
            if (pc.State == Player.MoveState.Ladder && firstLadder < 0) { firstLadder = i; riseAtGrab = top - y0; }
        }
        GD.Print($"side key released with the jump: rise {top - y0:0.#}, ladder again at frame {firstLadder} (rise {riseAtGrab:0.#})");
        if (firstLadder >= 0 && riseAtGrab < 190f) fails.Add($"side key released with the jump: back on the ladder at frame {firstLadder} after a rise of {riseAtGrab:0.#}, want the jump's full 200");
        pc.Input2 = Vector2.Zero;
        Steps(240);
    }

    /// <summary>Up with a side key, a side key alone and down alone keep their direction on the jump off (only up alone clears it).</summary>
    void JumpOffKeepsOtherDirections()
    {
        foreach (var (label, key) in new[] { ("up and side", new Vector2(1, 1)), ("side", new Vector2(1, 0)), ("down", new Vector2(0, -1)) })
        {
            Grab();
            pc.Input2 = new Vector2(0, 1);
            Steps(20);
            if (pc.State != Player.MoveState.Ladder) { fails.Add($"jump off with {label}: {pc.State}, never took the ladder"); continue; }
            pc.Input2 = key;
            var p0 = pc.GlobalPosition;
            pc.JumpHeld = true;
            Steps(1);
            pc.JumpHeld = false;
            var mv = pc.MoveVector;
            pc.Input2 = Vector2.Zero;
            Steps(20);
            float dist = Horizontal(p0);
            GD.Print($"jump off with {label}: move direction {mv}, {dist:0.#} sideways in 20 frames");
            if (mv == Vector3.Zero) fails.Add($"jump off with {label}: move direction cleared, want the key's direction");
            if (dist < 20f) fails.Add($"jump off with {label}: moved {dist:0.#} sideways in 20 frames, want a directed jump");
            pc.Input2 = Vector2.Zero;
            Steps(240);
        }
    }

    /// <summary>
    /// The jump off a ladder with only the up key down (the spam: up is down more often than not): StateLadder::vfunc_8 clears the
    /// jump's move direction then (stateladder.cpp:258-262: FUN_1416749c0 with neither side key down and up down), so the jump is
    /// one without input and takes no ladder before its apex (StateJump::FUN_1417d6620: m_nOnGround, the had-input flag, 0 and the
    /// jump rising returns before the held-key ladder check). The pc has to leave the ladder and rise a good part of the jump.
    /// </summary>
    void JumpOffWithUpHeld(int segs, int climbedSteps, float yaw, float extrude)
    {
        var climbs = new Climbables();
        for (int i = 0; i < segs; i++)
            climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = new Vector3(0, i * MoveConfig.LadderSpan, 0), YawDeg = yaw, Extrude = extrude, Usable = true });
        pc.Climbs = climbs;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.GlobalPosition = climbs.All[0].Base + new Vector3(10, 0, 10);
        pc.ResetMotion();
        Steps(30);
        pc.Input2 = new Vector2(0, 1);
        Steps(1);
        pc.Input2 = Vector2.Zero;
        Steps(40);
        pc.Input2 = new Vector2(0, 1);
        Steps(climbedSteps * 20);
        string tag = $"jump off up held: segs {segs} climbed {climbedSteps * 20} frames yaw {yaw} extrude {extrude}";
        if (pc.State != Player.MoveState.Ladder) { fails.Add($"{tag}: {pc.State}, never took the ladder"); return; }
        float y0 = pc.GlobalPosition.Y, top = y0;
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        int firstLadder = -1;
        float riseAtGrab = 0;
        for (int i = 0; i < 40; i++)
        {
            Steps(1);
            top = Mathf.Max(top, pc.GlobalPosition.Y);
            if (pc.State == Player.MoveState.Ladder && firstLadder < 0) { firstLadder = i; riseAtGrab = top - y0; }
        }
        GD.Print($"{tag}: rise {top - y0:0.#}, ladder again at frame {firstLadder} (rise {riseAtGrab:0.#})");
        // the client takes the ladder again from the apex on (StateJump::FUN_1417d6620: not rising), after the jump's full rise
        if (firstLadder >= 0 && riseAtGrab < 190f) fails.Add($"{tag}: back on the ladder at frame {firstLadder} after a rise of {riseAtGrab:0.#}, want the jump's full 200");
        pc.Input2 = Vector2.Zero;
        Steps(240);
    }

    /// <summary>Plays one sequence; false when the pc never held a ladder in it (the sequence proved little).</summary>
    bool One(int segs, Entry entry, int seed)
    {
        var rng = new System.Random(seed * 31 + segs * 7 + (int)entry);
        var climbs = new Climbables();
        for (int i = 0; i < segs; i++)
            climbs.All.Add(new Climbables.Climb { Name = "ladder", Position = new Vector3(0, i * MoveConfig.LadderSpan, 0), YawDeg = 0, Extrude = 0, Usable = true });
        pc.Climbs = climbs;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        // a platform for the top entry: the ladder's top reached by the ladder itself, so the top entry starts on the floor
        // above it by falling onto the last segment from the air instead
        var start = entry switch
        {
            Entry.Below => new Vector3(0, 0, 120),
            Entry.Side => new Vector3(100, 0, 80),
            _ => new Vector3(0, segs * MoveConfig.LadderSpan + 60, 20),
        };
        pc.GlobalPosition = start;
        pc.ResetMotion();
        Steps(entry == Entry.Top ? 1 : 30);

        int mode = rng.Next(3);
        bool up = false, sawLadder = false;
        int hold = 0;
        int n = 90 + rng.Next(150);
        var side = new[] { 0, 1, -1 }[rng.Next(3)];
        bool walkIn = rng.Next(4) != 0;
        for (int f = 0; f < n; f++)
        {
            if (--hold <= 0)
            {
                up = !up;
                hold = mode == 0 ? 1 : mode == 1 ? 2 : 1 + rng.Next(5);
            }
            float x = walkIn && entry != Entry.Side ? 0 : side;
            if (entry == Entry.Side && walkIn) x = -1;
            pc.Input2 = new Vector2(x, up ? 1 : (walkIn && rng.Next(3) == 0 ? 1 : 0));
            pc.JumpHeld = rng.Next(25) == 0;
            Steps(1);
            if (pc.State == Player.MoveState.Ladder) sawLadder = true;
        }
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        Steps(90);
        string tag = $"segs {segs} {entry} seed {seed} ({pc.State} at {pc.GlobalPosition.X:0},{pc.GlobalPosition.Y:0},{pc.GlobalPosition.Z:0}, mode {mode})";

        // the jump: a press leaves the floor and a held ladder alike
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        Steps(8);
        if (pc.State != Player.MoveState.Jump && pc.State != Player.MoveState.Fall)
        {
            fails.Add($"{tag}: after the jump press {pc.State}, want Jump");
            return sawLadder;
        }
        Steps(240);
        if (pc.State is not (Player.MoveState.Idle or Player.MoveState.Walk) || pc.GlobalPosition.Y > 5f)
        {
            fails.Add($"{tag}: {pc.State} at y {pc.GlobalPosition.Y:0.#} 4 s after the jump, want standing on the floor");
            return sawLadder;
        }
        // the walk, sideways away from the ladder (a ladder entry needs the up key; side keys never take it)
        var p = pc.GlobalPosition;
        pc.Input2 = new Vector2(1, 0);
        Steps(60);
        pc.Input2 = Vector2.Zero;
        Steps(30);
        float moved = new Vector2(pc.GlobalPosition.X - p.X, pc.GlobalPosition.Z - p.Z).Length();
        if (moved < 100f) { fails.Add($"{tag}: walked {moved:0.#} in a second, want over 100"); return sawLadder; }
        // and a jump from the floor again
        float y1 = pc.GlobalPosition.Y, top = y1;
        pc.JumpHeld = true;
        Steps(1);
        pc.JumpHeld = false;
        for (int i = 0; i < 40; i++) { Steps(1); top = Mathf.Max(top, pc.GlobalPosition.Y); }
        if (top - y1 < 30f) fails.Add($"{tag}: second jump from the floor rose {top - y1:0.#}, want over 30");
        Steps(240);
        return sawLadder;
    }
}
