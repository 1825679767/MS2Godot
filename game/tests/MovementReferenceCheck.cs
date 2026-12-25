using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Godot;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/movement_reference.tscn): the own pc on movement courses (steps, stairs, slopes, walls, gaps, low
/// ceilings, ledges, other characters) beside the positions the original's rules give for the same keys and frame times.
/// The courses are lines of text in game units on the game's axes (z up): "world" (a new empty world), "floor" (x and y range,
/// top, cube size), "box" (group, centre, half sizes, a row-major
/// rotation), "mesh" (group, triangle count, points; one-sided), "npc" (feet, radius, height), then per course "course" (name,
/// start, frames per second), "speed" (units a second, rate, jump rate, air scale), "key" (from, to, x, y, jump), "end"
/// (seconds) and "expect" (frame, x, y, z): the original's place after that frame. The original moves in the frame after the
/// one whose keys it read, this client in the same one, so its place a frame earlier is compared; "within" (units) widens a
/// course's tolerance. The places come from the controller library the original is linked with, driven by its state rules
/// (StateIdle, StateWalk, StateJump, StateFall, StateLand; PCBase::vfunc_68; GameObjectController::Move) in these courses.
/// With <see cref="States"/> (res://tests/movement_states.tscn, needs MS2_DATA and MS2_NIFXML or local.cfg) the body has its sequences
/// and the courses are those of the other states: "ladder" (place, yaw, extrude), "cube" (a grid cell), "gliderow" and "marker"
/// (a moving block: bottom centre, size, direction, speed, wait, way and wait in ms) in the world, "climbs", "slow" (the walk key), "face" and "at"
/// (seconds, then dash, glide, held, edge: the climb skill, or hit with its push) in a course; see MovementReferenceStates.cs. Such a course is walked at each of
/// its "rates" (frames per second) and held to the original at 60, by the time: "expect" counts frames of 1/60 second, and the keys
/// come that much later, so a moving block or a hit meets both bodies at the same time. "stall" (at, seconds) puts one long frame into it.
/// Env: MS2_MOVE_COURSES (another course file), MS2_MOVE_OUT (writes one line per frame: course, frame, state, x, y, z, on the ground)
/// and MS2_MOVE_COST=1 (time and allocations of a frame per state).
/// </summary>
public partial class MovementReferenceCheck : Node3D
{
    /// <summary>The courses of the ladder, the climb, the dash, the glide, the hit and the moving blocks.</summary>
    [Export] public bool States;
    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    Player pc;
    Action<double> step;
    readonly List<List<string[]>> worlds = new();
    readonly List<Node> bodies = new();
    StreamWriter output;
    int world, wait;
    string coursesFile;

    static string Env(string name) => System.Environment.GetEnvironmentVariable(name);
    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);
    static Vector3 Up(float x, float y, float z) => new(x, z, -y);   // the game's axes to Godot's

    public override void _Ready()
    {
        coursesFile = Env("MS2_MOVE_COURSES") is { Length: > 0 } other ? other : ProjectSettings.GlobalizePath(States ? "res://tests/movement_states.txt" : "res://tests/movement_reference.txt");
        if (States) pc = DataBody();
        else
        {
            var visual = new Node3D();
            var anim = new AnimationPlayer();
            visual.AddChild(anim);
            pc = Player.Create(visual, anim, faceGrids);
        }
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.CheckClimb = false;
        pc.CameraYaw = 0;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Action<double>>(pc);
        foreach (var line in File.ReadLines(coursesFile))
        {
            var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (t.Length == 0) continue;
            if (t[0] == "world" || worlds.Count == 0) worlds.Add(new());
            if (t[0] != "world") worlds[^1].Add(t);
        }
        if (Env("MS2_MOVE_OUT") is { Length: > 0 } path) output = new StreamWriter(path);
    }

    StaticBody3D Body(uint group)
    {
        var b = new StaticBody3D { CollisionLayer = 1u << (int)group, CollisionMask = 0 };
        AddChild(b);
        bodies.Add(b);
        return b;
    }

    void Box(string[] t)
    {
        var b = Body(uint.Parse(t[1]));
        b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = 2 * new Vector3(F(t[5]), F(t[7]), F(t[6])) } });
        var basis = Basis.Identity;
        if (t.Length >= 17)
        {
            Vector3 Column(int c) => new(F(t[8 + c]), F(t[11 + c]), F(t[14 + c]));
            Vector3 Turn(Vector3 v) => Up(v.X, v.Y, v.Z);
            basis = new Basis(Turn(Column(0)), Turn(Column(2)), -Turn(Column(1)));
        }
        b.Transform = new Transform3D(basis, Up(F(t[2]), F(t[3]), F(t[4])));
    }

    void Floor(string[] t)
    {
        float cube = F(t[6]);
        for (float x = F(t[1]); x < F(t[2]) - 1; x += cube)
            for (float y = F(t[3]); y < F(t[4]) - 1; y += cube)
            {
                var b = Body(0);
                b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * cube } });
                b.Position = Up(x + cube / 2, y + cube / 2, F(t[5]) - cube / 2);
            }
    }

    void Mesh(string[] t)
    {
        int n = int.Parse(t[2]);
        var faces = new Vector3[n * 3];
        for (int i = 0; i < n * 3; i++) faces[i] = Up(F(t[3 + i * 3]), F(t[4 + i * 3]), F(t[5 + i * 3]));
        for (int i = 0; i < n; i++) (faces[i * 3 + 1], faces[i * 3 + 2]) = (faces[i * 3 + 2], faces[i * 3 + 1]);   // the shape's front is the other winding
        Body(uint.Parse(t[1])).AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = faces, BackfaceCollision = false } });
    }

    void Npc(string[] t)
    {
        var b = new StaticBody3D { Position = Up(F(t[1]), F(t[2]), F(t[3])) };
        World.NpcPresence.SetGroup(b, 4);
        b.SetMeta(MoveConfig.ControllerMeta, true);
        float h = F(t[5]);
        b.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = F(t[4]), Height = h }, Position = new Vector3(0, h / 2, 0) });
        AddChild(b);
        bodies.Add(b);
    }

    // one world after another: built, two physics frames for the space to take it up, its courses, removed
    public override void _PhysicsProcess(double delta)
    {
        if (wait > 0 && --wait > 0) return;
        try
        {
            if (bodies.Count == 0 && world < worlds.Count)
            {
                ClearStates();
                foreach (var t in worlds[world])
                    if (WorldLine(t)) { }
                    else if (t[0] == "floor") Floor(t);
                    else if (t[0] == "box") Box(t);
                    else if (t[0] == "mesh") Mesh(t);
                    else if (t[0] == "npc") Npc(t);
                wait = 3;
                return;
            }
            if (world < worlds.Count)
            {
                Run(worlds[world++]);
                foreach (var b in bodies) b.Free();
                bodies.Clear();
                wait = 2;
                return;
            }
        }
        catch (Exception e) { fails.Add(e.ToString()); }
        SetPhysicsProcess(false);
        output?.Dispose();
        if (cost != null)
            foreach (var (s, c) in cost)
                GD.Print($"step cost {s}: {c.Frames} frames, {c.Ticks * 1e6 / System.Diagnostics.Stopwatch.Frequency / c.Frames:0.00} us, {(double)c.Bytes / c.Frames:0.0} bytes a frame, state changes {c.Entries} bytes");
        GD.Print($"movement reference: {courses} courses, {(fails.Count == 0 ? "ok" : $"{fails.Count} FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The courses of one world, with the options that leave the original's way off.</summary>
    void Run(List<string[]> lines)
    {
        bool snap = Settings.GroundSnap, bump = Settings.CeilingBump, crisp = Settings.CrispDiagonalRelease;
        try
        {
            Settings.GroundSnap = Env("MS2_MOVE_SNAP") == "1";
            Settings.CeilingBump = false;
            Settings.CrispDiagonalRelease = false;
            Courses(lines);
        }
        finally
        {
            Settings.GroundSnap = snap;
            Settings.CeilingBump = bump;
            Settings.CrispDiagonalRelease = crisp;
        }
    }

    /// <summary>Units a place may be off: less than a frame's walk (5.8), so a lost or an extra frame of the walk shows.</summary>
    const float Within = 3f;
    int courses;
    string failed;

    /// <summary>The same for a course of the states: the way may be this far from the original's place at a time, looked for within
    /// <see cref="Slack"/> of it.</summary>
    const float StatesWithin = 6f;
    /// <summary>At 30 frames a second one frame's move is twice as long, and so is what a turn a frame later or earlier leaves.</summary>
    static float RateWithin(float within, double fps) => within * (float)Math.Max(1, 60 / fps);
    /// <summary>The states wait for the ends of sequences, and each such end falls on a frame, the original's and ours: a frame of each
    /// is what one course may be early or late, and a frame of the original's more at a rate whose frames do not fall on its own.</summary>
    static double Slack(double fps) => 1 / 60.0 + 1 / fps + (Math.Abs(fps - 60) < 1 ? 0 : 1 / 60.0) + 1e-6;
    readonly List<(double Fps, List<(double At, Vector3 Place)> Way)> ways = new();

    /// <summary>The nearest the way comes to <paramref name="want"/> within the slack of the time <paramref name="at"/>, or up to
    /// <paramref name="late"/> after it: a sequence's end is seen in the frame after it, so a long frame there is lost, in the original too.</summary>
    static float OffAt(List<(double At, Vector3 Place)> way, double at, double slack, double late, Vector3 want)
    {
        float best = float.MaxValue;
        double from = at - slack, to = at + slack + late;
        for (int i = 1; i < way.Count; i++)
        {
            var (a, pa) = way[i - 1];
            var (b, pb) = way[i];
            if (b < from || a > to) continue;
            if (a < from) pa = pa.Lerp(pb, (float)((from - a) / (b - a)));
            if (b > to) pb = way[i - 1].Place.Lerp(pb, (float)((to - a) / (b - a)));
            best = Math.Min(best, Geometry3D.GetClosestPointToSegment(want, pa, pb).DistanceTo(want));
        }
        return best;
    }

    /// <summary>Walks the course at each of its rates and keeps the ways.</summary>
    void WalkRates(string name, Vector3 start, double seconds, List<Key> keys, double[] rates, double stallAt, double stall)
    {
        ways.Clear();
        foreach (double fps in rates)
        {
            Place(start);
            PlaceStates();
            var way = new List<(double, Vector3)> { (0, start) };
            bool stalled = stall <= 0;
            double at = 0;
            for (int i = 0; at < seconds - 1e-6; i++)
            {
                double dt = 1 / fps;
                if (!stalled && at >= stallAt - 1e-6) { dt = stall; stalled = true; }
                Walk(name + "@" + fps.ToString(CultureInfo.InvariantCulture), i, at, dt, keys);
                at += dt;
                way.Add((at, pc.GlobalPosition));
            }
            ways.Add((fps, way));
        }
    }

    /// <summary>One frame with the keys held at its start.</summary>
    void Walk(string name, int i, double at, double dt, List<Key> keys)
    {
        var input = Vector2.Zero;
        bool jump = false;
        // the original moves by a key in the frame after, and the blocks and hits do not wait: ours takes it in the frame nearest to that;
        // the glide alone moves by the last frame's key in ours too
        double read = States && pc.State != Player.MoveState.Glide ? at - 1 / 60.0 + Math.Min(dt, 1 / 30.0) / 2 : at;
        foreach (var k in keys)
            if (read >= k.From - 1e-6 && read < k.To - 1e-6)
            {
                if (k.Dir != Vector2.Zero) input = k.Dir;
                jump |= k.Jump;
            }
        pc.Input2 = input;
        pc.JumpHeld = jump;
        if (States) BeforeStep(at, dt);
        var before = pc.State;
        long bytes = GC.GetAllocatedBytesForCurrentThread(), ticks = System.Diagnostics.Stopwatch.GetTimestamp();
        step(dt);
        if (cost != null)
        {
            ticks = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            cost.TryGetValue(before, out var c);
            bool entered = pc.State != before;
            cost[before] = (c.Frames + 1, c.Ticks + ticks, c.Bytes + (entered ? 0 : bytes), c.Entries + (entered ? bytes : 0));
        }
        if (States) pc.Anim.Advance(dt);
        var p = pc.GlobalPosition;
        output?.Write(string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3:F4}\t{4:F4}\t{5:F4}\t{6}\t{7:F5}\n", name, i, pc.State, p.X, -p.Z, p.Y, pc.Grounded ? 4 : 0, at + dt));
    }

    readonly HashSet<string> failedRuns = new();
    // MS2_MOVE_COST=1: what Player.Step costs per state (a frame that changes the state counted on its own)
    readonly Dictionary<Player.MoveState, (int Frames, long Ticks, long Bytes, long Entries)> cost =
        System.Environment.GetEnvironmentVariable("MS2_MOVE_COST") == "1" ? new() : null;

    readonly record struct Key(double From, double To, Vector2 Dir, bool Jump);

    void Courses(List<string[]> lines)
    {
        string name = "";
        var start = Vector3.Zero;
        double fps = 60;
        float within = Within;
        double[] rates = null;
        double stallAt = 0, stall = 0;
        var keys = new List<Key>();
        var way = new List<Vector3>();
        foreach (var t in lines)
        {
            switch (t[0])
            {
                case "course":
                    name = t[1];
                    start = Up(F(t[2]), F(t[3]), F(t[4]));
                    fps = F(t[5]);
                    keys.Clear();
                    Rate(1, 1);
                    within = Within;
                    rates = null;
                    stall = 0;
                    courses++;
                    acts.Clear();
                    pc.CheckClimb = pc.WalkMode = false;
                    face = 0;
                    break;
                case "rates": rates = Array.ConvertAll(t[1..], v => (double)F(v)); within = StatesWithin; break;
                case "stall": stallAt = F(t[1]); stall = F(t[2]); break;
                case "climbs": pc.CheckClimb = true; break;
                case "slow": pc.WalkMode = true; break;
                case "face": face = Mathf.RadToDeg(Mathf.Atan2(F(t[1]), -F(t[2]))); break;
                case "at": acts.Add((F(t[1]), t)); break;
                case "speed": Rate(F(t[2]), F(t[3])); break;
                case "key": keys.Add(new Key(F(t[1]), F(t[2]), new Vector2(F(t[3]), F(t[4])), t[5] != "0")); break;
                case "within": within = F(t[1]); break;
                case "expect":
                    int at0 = int.Parse(t[1]);
                    var want = Up(F(t[2]), F(t[3]), F(t[4]));
                    if (rates != null)
                    {
                        foreach (var (rate, walked) in ways)
                        {
                            double time = at0 / 60.0, slack = Slack(rate);
                            if (stall > 0 && time > stallAt - slack && time < stallAt + stall + slack) continue;   // the long frame is one straight step
                            float away = OffAt(walked, time, slack, stall > 0 && time > stallAt ? stall : 0, want);
                            string run = $"{name}@{rate}";
                            if (away <= RateWithin(within, rate) || failedRuns.Contains(run)) continue;
                            failedRuns.Add(run);
                            fails.Add($"{run}: {away:0.#} off the original's place at {time:0.###} s ({t[2]}, {t[3]}, {t[4]})");
                        }
                        break;
                    }
                    // a fall without a key has no frame between the key and the move: its height is the same frame's
                    float off = Math.Min(way[Math.Max(at0 - 1, 0)].DistanceTo(want), way[Math.Max(at0 - 1, 0)].DistanceTo(want with { Y = want.Y + way[Math.Max(at0 - 1, 0)].Y - way[at0].Y }));
                    if (off > within && failed != name)
                    {
                        failed = name;
                        var got = way[Math.Max(at0 - 1, 0)];
                        fails.Add($"{name}: frame {at0} at ({got.X:0.#}, {-got.Z:0.#}, {got.Y:0.#}), the original at ({t[2]}, {t[3]}, {t[4]}), {off:0.#} apart");
                    }
                    break;
                case "end":
                    if (rates != null) { WalkRates(name, start, F(t[1]), keys, rates, stallAt, stall); break; }
                    Place(start);
                    way.Clear();
                    double dt = 1 / fps;
                    int frames = (int)(F(t[1]) * fps + 0.5);
                    for (int i = 0; i < frames; i++)
                    {
                        Walk(name, i, i * dt, dt, keys);
                        way.Add(pc.GlobalPosition);
                    }
                    break;
            }
        }
    }

    void Rate(float move, float jump)
    {
        var speed = new Ms2.Net.Replay.OwnMoveSpeed();
        void Set(string field, float value) => speed.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(speed, value);
        Set("pcRate", move);
        Set("jumpRate", jump);
        pc.MoveSpeed = speed;
    }

    void Place(Vector3 at)
    {
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = at;
        pc.ResetMotion();
    }
}
