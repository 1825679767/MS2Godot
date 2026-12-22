using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/ground_feel.tscn) of the "stick to stairs and slopes" option (Settings.GroundSnap,
/// NxController.SnapDown). The own pc walks at 30, 60, 144 and 400 fps over built stairs (box steps), one-sided mesh ramps
/// and ledges, then over Tria's stairs south of the plaza, with the option on and off:
/// - down stairs and ramps up to the slope limit it stays on the ground (Grounded) on at least <see cref="MinGrounded"/> of
///   the frames with the option on (off: the controller's down pass leaves it in the air on most of them);
/// - a 50 ms jump press on any frame of the way down starts a jump, as high as one on flat ground (off: lost presses);
/// - it walks as far with the option on as off;
/// - stairs of thin treads (2 high, open risers) hold the body as box stairs do;
/// - a ledge deeper than the step offset (also with another character's capsule standing past its edge, its top a step
///   under it), a ramp steeper than the slope limit, flat ground, stairs up, a walk on a mount and a walk under a
///   knockback push give the same per-frame positions on and off;
/// - the snap never leaves the body inside a riser that leans out at its foot (a graze on its side goes on one skin off it;
///   the body must then be clear where it lands, not only one skin off);
/// - the option adds no managed allocation per frame.
/// Quits with 0 when all hold with the option on, else 1. Needs MS2_DATA.
/// </summary>
public partial class GroundFeelCheck : Node3D
{
    const float MinGrounded = 0.95f;
    static readonly float[] Rates = { 30, 60, 144, 400 };
    const float Lane = 1000f, X0 = 40000f, PlatEdge = -400f;

    readonly NxController.FaceGrids faceGrids = new();
    readonly List<string> fails = new();
    readonly List<string> lines = new();
    Player pc;
    Action<double> step;
    FieldBuilder fb;
    PackSet packs;
    ModelBuilder builder;
    IEnumerator<int> build;
    int wait = 3;
    bool synthDone;
    int rideId;

    enum Kind { StairsDown, RampDown, Ledge, Flat, StairsUp, Tria }

    sealed class Course
    {
        public string Name;
        public Kind Kind;
        public Vector3 Start;
        public Vector2 Input;
        public float Secs;
        public float WinFrom, WinTo;   // the way down, as godot z (WinFrom > WinTo; Tria: field y, rising)
        public bool MustStick, MustMatch, Jumps;
        public bool Mounted, Pushed;   // walked on a mount / with a push (knockback) running: the option must not touch it
    }

    readonly List<Course> courses = new();

    public override void _Ready()
    {
        packs = PackSet.Shared(Settings.DataDir);
        builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
        var (visual, anim, md, bodyDir) = Ms2Godot.Look.PlayerLook.Build(builder, packs);
        pc = Player.Create(visual, anim, faceGrids);
        pc.Anims = ActionAnims.Load(packs, builder, md, anim, bodyDir);
        AddChild(pc);
        pc.SetProcess(false);
        pc.SetPhysicsProcess(false);
        pc.ScriptDriven = true;
        pc.BoundsMin = new Vector3(-1e6f, -1e6f, -1e6f);
        pc.BoundsMax = new Vector3(1e6f, 1e6f, 1e6f);
        step = typeof(Player).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Action<double>>(pc);
        // the first riding row that loads, for the mounted walk
        foreach (var e in packs.List("Xml").Where(e => e.StartsWith("riding/", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            if (!int.TryParse(System.IO.Path.GetFileNameWithoutExtension(e), out int id)) continue;
            try { var m = Mount.Load(packs, builder, id); m.Visual.Free(); rideId = id; break; }
            catch (Exception) { }
        }
        if (rideId == 0) fails.Add("no riding row loads");
        BuildCourses();
    }

    // ---- the built courses: each in its own lane along godot x, walked toward -z from a platform ending at z = PlatEdge
    void BuildCourses()
    {
        int lane = 0;
        float LaneX() => X0 + lane++ * Lane;
        Box(new Vector3(X0 + 6 * Lane, -50, -1500), new Vector3(16 * Lane, 100, 6000));   // the floor, top at 0

        void Stairs(float rise, float tread, int n, bool up)
        {
            float x = LaneX(), h = rise * n;
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            for (int i = 1; i < n; i++)
            {
                float top = h - rise * i;
                Box(new Vector3(x, top / 2, PlatEdge - tread * (i - 0.5f)), new Vector3(400, top, tread));
            }
            float end = PlatEdge - tread * (n - 1);
            courses.Add(up
                ? new Course { Name = $"stairs up {rise}/{tread}", Kind = Kind.StairsUp, Start = new Vector3(x, 0, end - 250), Input = new Vector2(0, -1), Secs = (250 + tread * n + 150) / MoveConfig.RunSpeed, MustMatch = true }
                : new Course { Name = $"stairs down {rise}/{tread}", Kind = Kind.StairsDown, Start = new Vector3(x, h, PlatEdge + 100), Input = new Vector2(0, 1),
                               Secs = (100 + tread * n + 250) / MoveConfig.RunSpeed, WinFrom = PlatEdge - MoveConfig.Radius, WinTo = end, MustStick = true, Jumps = true });
        }
        void Ramp(float deg)
        {
            float x = LaneX(), h = 300, run = h / Mathf.Tan(Mathf.DegToRad(deg)), end = PlatEdge - run;
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            var n = new Vector3(0, Mathf.Cos(Mathf.DegToRad(deg)), -Mathf.Sin(Mathf.DegToRad(deg)));
            var body = new StaticBody3D();
            body.AddChild(new CollisionShape3D { Shape = OneSided(n, new Vector3(x - 200, h, PlatEdge), new Vector3(x + 200, h, PlatEdge), new Vector3(x + 200, 0, end), new Vector3(x - 200, 0, end)) });
            AddChild(body);
            bool walkable = deg < MoveConfig.SlopeLimitDeg;
            courses.Add(new Course { Name = $"ramp down {deg}", Kind = Kind.RampDown, Start = new Vector3(x, h, PlatEdge + 100), Input = new Vector2(0, 1),
                                     Secs = (100 + run + 250) / MoveConfig.RunSpeed, WinFrom = PlatEdge - 5, WinTo = end + 5, MustStick = walkable, Jumps = walkable, MustMatch = !walkable });
        }
        void Ledge(float h)
        {
            float x = LaneX();
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            courses.Add(new Course { Name = $"ledge {h}", Kind = Kind.Ledge, Start = new Vector3(x, h, PlatEdge + 100), Input = new Vector2(0, 1), Secs = 1.5f, MustMatch = true });
        }

        Stairs(15, 30, 16, false);
        // the same stairs on a mount and with a knockback push running: both walk exactly as without the option
        var sd = courses[^1];
        foreach (bool mounted in new[] { true, false })
            courses.Add(new Course { Name = sd.Name + (mounted ? " mounted" : " pushed"), Kind = sd.Kind, Start = sd.Start, Input = sd.Input, Secs = sd.Secs,
                                     WinFrom = sd.WinFrom, WinTo = sd.WinTo, MustMatch = true, Mounted = mounted, Pushed = !mounted });
        Stairs(25, 45, 10, false);
        Stairs(15, 30, 16, true);
        Ramp(20);
        Ramp(30);
        Ramp(45);
        Ramp(60);
        Ledge(35);
        Ledge(60);
        Ledge(150);
        courses.Add(new Course { Name = "flat", Kind = Kind.Flat, Start = new Vector3(LaneX(), 0, 0), Input = new Vector2(0, 1), Secs = 1.5f, MustMatch = true });

        // thin treads: 2 high slabs, nothing under them but the floor, 15/30 as the first stairs
        {
            float x = LaneX(), rise = 15, tread = 30, h = rise * 16;
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            for (int i = 1; i < 16; i++) Box(new Vector3(x, h - rise * i - 1, PlatEdge - tread * (i - 0.5f)), new Vector3(400, 2, tread));
            courses.Add(new Course { Name = "thin stairs down 15/30", Kind = Kind.StairsDown, Start = new Vector3(x, h, PlatEdge + 100), Input = new Vector2(0, 1),
                                     Secs = (100 + tread * 16 + 250) / MoveConfig.RunSpeed, WinFrom = PlatEdge - MoveConfig.Radius, WinTo = PlatEdge - tread * 15,
                                     MustStick = true, Jumps = true });
        }
        // a ledge 60 with an npc's capsule (another controller) just past its edge, its top 15 under the ledge: the snap
        // never stands on another character
        {
            float x = LaneX(), h = 60;
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            // built as a live npc's capsule (NpcPresence.CapsuleBody): its group's layer and group, marked a controller
            var npc = new StaticBody3D { Position = new Vector3(x, h - 15 - MoveConfig.Height, PlatEdge - 30) };
            Ms2Godot.World.NpcPresence.SetGroup(npc, 4);
            npc.SetMeta(MoveConfig.ControllerMeta, true);
            npc.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height }, Position = new Vector3(0, MoveConfig.Height / 2, 0) });
            AddChild(npc);
            courses.Add(new Course { Name = "ledge 60 over an npc", Kind = Kind.Ledge, Start = new Vector3(x, h, PlatEdge + 100), Input = new Vector2(0, 1), Secs = 1.5f, MustMatch = true });
        }
        // a riser 30 high leaning out at its foot (its face at x = 0.04 (30 - y) from the edge, normal 0.04 up: a side graze)
        {
            wedgeX = LaneX();
            var b = new StaticBody3D { Position = new Vector3(wedgeX, 0, 0) };
            var pts = new List<Vector3>();
            foreach (float z in new[] { -200f, 200f })
                pts.AddRange(new[] { new Vector3(-400, 0, z), new Vector3(-400, 30, z), new Vector3(0, 30, z), new Vector3(WedgeLean * 30, 0, z) });
            b.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = pts.ToArray(), Margin = 0.001f } });
            AddChild(b);
        }
    }

    const float WedgeLean = 0.04f, WedgeGap = 0.02f;
    float wedgeX;

    /// <summary>The snap at a riser that leans out at its foot: the body just past its top edge (WedgeGap off it), feet 1 under
    /// the tread (a frame's fall past the edge), snapped down by up to a step. The side graze goes on one skin out and finds
    /// the floor; the body may stand there only if it is clear where it lands.</summary>
    void WedgeSnap()
    {
        var nx = (NxController)typeof(Player).GetField("nx", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(pc);
        Settings.GroundSnap = true;
        pc.Input2 = Vector2.Zero;
        pc.EnterIdleOrFall(true);
        pc.ResetMotion();
        nx.IgnoreGroups = 0;
        var from = new Vector3(wedgeX + MoveConfig.Radius + WedgeGap, 29, 0);
        pc.GlobalPosition = from;
        bool clearBefore = !nx.Overlaps();
        bool stood = nx.SnapDown(MoveConfig.StepOffset, 0f);
        bool inside = nx.Overlaps();
        var at = pc.GlobalPosition;
        pc.GlobalPosition = from;
        lines.Add($"leaning riser snap: clear at the start {clearBefore}; stood {stood} at feet {at.Y:F2} (x {at.X - wedgeX:F2} off the edge); inside geometry {inside}");
        if (!clearBefore) fails.Add("leaning riser snap: the start overlaps (the case is built wrong)");
        if (inside) fails.Add($"leaning riser snap: the snap left the body inside the riser (feet {at.Y:F2})");
        pc.ResetMotion();
    }

    void Box(Vector3 centre, Vector3 size)
    {
        var b = new StaticBody3D { Position = centre };
        b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(b);
    }

    // a one-sided quad (as the field's meshes) facing n: a triangle (a, b, c) faces (c - a) x (b - a) (the shape holds v0, v2, v1)
    static ConcavePolygonShape3D OneSided(Vector3 n, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
    {
        var faces = new Vector3[6];
        int k = 0;
        foreach (var (a, b0, c0) in new[] { (p0, p1, p2), (p0, p2, p3) })
        {
            var (b, c) = (c0 - a).Cross(b0 - a).Dot(n) > 0 ? (b0, c0) : (c0, b0);
            faces[k++] = a; faces[k++] = b; faces[k++] = c;
        }
        return new ConcavePolygonShape3D { Data = faces, BackfaceCollision = false };
    }

    public override void _Process(double delta)
    {
        try
        {
            if (build != null)
            {
                for (int i = 0; i < 400 && build != null; i++) if (!build.MoveNext()) build = null;
                if (build != null) return;
                AddChild(fb.World);
                wait = 3;
                return;
            }
            if (--wait > 0) return;
            if (!synthDone)
            {
                foreach (var c in courses) RunCourse(c);
                WedgeSnap();
                synthDone = true;
                StartTria();
                return;
            }
            RunCourse(tria);
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        bool snap = Settings.GroundSnap;
        Settings.GroundSnap = true;
        SetProcess(false);
        foreach (var l in lines) GD.Print("ground feel: " + l);
        GD.Print($"ground feel: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    // ---- Tria (02000001): the stairs south of the plaza the audit timed (600, -1260, 3605), walking north down to 3450
    Course tria;
    void StartTria()
    {
        var map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.XBlockOf(packs, 2000001));
        map.Entities.RemoveAll(e => Math.Abs(e.Position.X - 600) > 1200 || Math.Abs(e.Position.Y + 1000) > 1200);
        fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
        build = fb.BuildSteps(map).GetEnumerator();
        tria = new Course { Name = "tria stairs", Kind = Kind.Tria, Start = new Vector3(600, 3610, 1260), Input = new Vector2(0, 1), Secs = 1.0f,
                            WinFrom = -1260 - 1, WinTo = 3455, MustStick = true, Jumps = true };
    }

    // ---- one course at every rate, the option on and off
    readonly struct Frame
    {
        public readonly Vector3 P;
        public readonly bool Grounded;
        public readonly Player.MoveState State;
        public Frame(Vector3 p, bool g, Player.MoveState s) { P = p; Grounded = g; State = s; }
    }

    readonly List<Frame> on = new(4096), off = new(4096), repeat = new(4096), flatJump = new(1024);

    void RunCourse(Course c)
    {
        foreach (float rate in Rates)
        {
            float dt = 1f / rate;
            Walk(c, dt, true, -1, on);   // warm-up: first-run JIT and the controller's per-shape caches are not per frame
            Walk(c, dt, false, -1, off);
            long bytesOn = Walk(c, dt, true, -1, on);
            double usOn = StepUs(on.Count);
            long bytesOff = Walk(c, dt, false, -1, off);
            double usOff = StepUs(off.Count);
            string tag = $"{c.Name} @{rate}";
            // a walk now and then allocates a few hundred bytes more or less than the same walk before it, the option on or
            // off: only the smallest of several walks tells the option's own bytes
            for (int again = 0; again < 4 && bytesOn > bytesOff; again++)
            {
                bytesOn = Math.Min(bytesOn, Walk(c, dt, true, -1, repeat));
                bytesOff = Math.Min(bytesOff, Walk(c, dt, false, -1, repeat));
            }
            var (gOn, nOn) = GroundedIn(c, on);
            var (gOff, nOff) = GroundedIn(c, off);
            float travelOn = Travel(on), travelOff = Travel(off);
            float maxDiff = MaxDiff(on, off);
            string line = $"{tag}: grounded on the way down {gOn}/{nOn} on, {gOff}/{nOff} off; travel {travelOn:F1} / {travelOff:F1}; largest per-frame gap {maxDiff:F2}; managed bytes {bytesOn} on, {bytesOff} off ({on.Count} frames); step {usOn:F1} / {usOff:F1} us";
            if (c.MustStick)
            {
                if (nOn == 0) fails.Add($"{tag}: no frame on the way down");
                else if (gOn < MinGrounded * nOn) fails.Add($"{tag}: grounded on {gOn} of {nOn} frames down, at least {MinGrounded:P0} must");
                // the option must not walk farther or slower: the horizontal way is the same within a frame's step on a slope's
                // shorter path (the walk speed is along the ground, the controller's side pass)
                if (Mathf.Abs(travelOn - travelOff) > MoveConfig.RunSpeed * dt + 1) fails.Add($"{tag}: walked {travelOn:F1} with the option, {travelOff:F1} without");
            }
            if (c.MustMatch && maxDiff > 0.01f) fails.Add($"{tag}: the option changed the walk by {maxDiff:F2} (it must be untouched here)");
            if (bytesOn > bytesOff) fails.Add($"{tag}: the option allocated {bytesOn - bytesOff} managed bytes more");
            if (c.Jumps) line += "; " + Jumps(c, dt, tag);
            lines.Add(line);
        }
    }

    /// <summary>The Stopwatch ticks the measured frames' player steps took (the per-frame movement cost).</summary>
    long stepTicks;
    double StepUs(int frames) => frames == 0 ? 0 : stepTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / frames;

    /// <summary>Walks the course once: settles at the start, then holds the input; a jump is held for 50 ms from frame
    /// <paramref name="jumpAt"/> (-1: none). The managed bytes the steps allocated (the settle not counted).</summary>
    long Walk(Course c, float dt, bool snap, int jumpAt, List<Frame> trace)
    {
        Settings.GroundSnap = snap;
        trace.Clear();
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = c.Start + new Vector3(0, 2, 0);
        pc.ResetMotion();
        if (c.Mounted && rideId != 0) pc.RideOn(Mount.Load(packs, builder, rideId));
        for (float t = 0; t < 0.4f; t += dt) { step(dt); pc.Anim.Advance(dt); }
        if (c.Pushed)
        {
            // a linear push sideways across the lane (field +x = godot +x), 50 over 10 s, going on over ledges (pushFall)
            pc.Push.Reset();
            pc.Push.Dir = new System.Numerics.Vector3(1, 0, 0);
            pc.Push.Speed = 0.5f;
            pc.Push.Duration = 10f;
            pc.Push.Curve = 0;
            pc.Push.Fall = 1;
        }
        pc.Input2 = c.Input;
        int frames = (int)MathF.Ceiling(c.Secs / dt), hold = Math.Max(1, (int)MathF.Round(0.05f / dt));
        stepTicks = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < frames; f++)
        {
            pc.JumpHeld = jumpAt >= 0 && f >= jumpAt && f < jumpAt + hold;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            step(dt);
            stepTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            pc.Anim.Advance(dt);
            trace.Add(new Frame(pc.GlobalPosition, pc.Grounded, pc.State));
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (c.Pushed && !pc.Push.Running) fails.Add($"{c.Name}: the push stopped before the walk's end");
        pc.Push.Reset();
        if (c.Mounted) pc.RideOff();
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        return bytes;
    }

    // the way down: synthetic courses by godot z, Tria by field y (-godot z) and height
    bool OnWayDown(Course c, Vector3 p) => c.Kind == Kind.Tria
        ? -p.Z >= c.WinFrom && p.Y >= c.WinTo
        : p.Z <= c.WinFrom && p.Z >= c.WinTo;

    (int grounded, int n) GroundedIn(Course c, List<Frame> t)
    {
        int g = 0, n = 0;
        foreach (var f in t)
            if (OnWayDown(c, f.P)) { n++; if (f.Grounded) g++; }
        return (g, n);
    }

    static float Travel(List<Frame> t) => t.Count == 0 ? 0 : new Vector2(t[^1].P.X - t[0].P.X, t[^1].P.Z - t[0].P.Z).Length();

    static float MaxDiff(List<Frame> a, List<Frame> b)
    {
        if (a.Count != b.Count) return float.MaxValue;
        float m = 0;
        for (int i = 0; i < a.Count; i++) m = Math.Max(m, a[i].P.DistanceTo(b[i].P));
        return m;
    }

    /// <summary>A 50 ms jump press on the frames of the way down (up to 40 of them, spread): every press must start a jump
    /// within the press and rise as high as one on flat ground at the same rate.</summary>
    string Jumps(Course c, float dt, string tag)
    {
        float flatRise = FlatRise(dt);
        var press = new List<int>();
        for (int f = 0; f < on.Count; f++) if (OnWayDown(c, on[f].P)) press.Add(f);
        int stride = Math.Max(1, press.Count / 40), tried = 0, lostOn = 0, lostOff = 0;
        float worstRise = float.MaxValue, worstOff = float.MaxValue;
        var trace = new List<Frame>(4096);
        for (int i = 0; i < press.Count; i += stride)
        {
            tried++;
            int at = press[i];
            foreach (bool snap in new[] { true, false })
            {
                Walk(c, dt, snap, at, trace);
                int start = JumpStart(trace, at, dt);
                if (start < 0) { if (snap) lostOn++; else lostOff++; continue; }
                float y0 = start == 0 ? trace[0].P.Y : trace[start - 1].P.Y, top = y0;
                for (int f = start; f < trace.Count && f < start + (int)(0.6f / dt); f++) top = Math.Max(top, trace[f].P.Y);
                if (snap) worstRise = Math.Min(worstRise, top - y0);
                else worstOff = Math.Min(worstOff, top - y0);
            }
        }
        if (lostOn > 0) fails.Add($"{tag}: {lostOn} of {tried} jump presses on the way down did not jump with the option");
        // the same press without the option rises as high where it jumps at all (a course's own roof or rail can cut a jump
        // short either way), and on open built courses as high as on flat ground
        float floor = Math.Min(flatRise, worstOff);
        if (worstRise != float.MaxValue && worstRise < floor - 1f) fails.Add($"{tag}: a jump on the way down rose {worstRise:F1}, without the option {worstOff:F1}, on flat ground {flatRise:F1}");
        if (c.Kind != Kind.Tria && worstRise != float.MaxValue && worstRise < flatRise - 1f) fails.Add($"{tag}: a jump on the way down rose {worstRise:F1}, one on flat ground {flatRise:F1}");
        return $"jump presses lost {lostOn}/{tried} on, {lostOff}/{tried} off; lowest rise {worstRise:F1} on, {worstOff:F1} off (flat {flatRise:F1})";
    }

    static int JumpStart(List<Frame> t, int at, float dt)
    {
        int hold = Math.Max(1, (int)MathF.Round(0.05f / dt));
        for (int f = at; f < t.Count && f <= at + hold; f++) if (t[f].State == Player.MoveState.Jump) return f;
        return -1;
    }

    float FlatRise(float dt)
    {
        var flat = courses.Find(k => k.Kind == Kind.Flat);
        Walk(flat, dt, true, (int)(0.2f / dt), flatJump);
        int s = JumpStart(flatJump, (int)(0.2f / dt), dt);
        if (s < 1) { fails.Add($"flat @{1 / dt:F0}: the flat jump did not start"); return 0; }
        float y0 = flatJump[s - 1].P.Y, top = y0;
        for (int f = s; f < flatJump.Count; f++) top = Math.Max(top, flatJump[f].P.Y);
        return top - y0;
    }
}
