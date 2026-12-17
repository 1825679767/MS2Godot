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
/// Headless check (res://tests/stair_smooth.tscn) of the "smooth stair steps" option (Settings.StairSmooth, StairSmooth). The
/// own pc walks at 30, 60, 144 and 400 fps down built stairs (box steps), off two ledges and over Tria's stairs south of the
/// plaza, with the option on and off:
/// - the body's per-frame positions are the same on and off (visual only);
/// - the drawn model (the Visual's global height) and the camera target (Player.ShownPosition) are the same point;
/// - down stairs the largest one-frame drop of the drawn height over frames on the ground at both ends is at most
///   <see cref="MaxShownDropShare"/> of the body's at 60 fps and up, and smaller at every rate; the drawn model is never more
///   than a step's height off the body;
/// - a ledge's fall and a jump draw the body's own curve: no offset is fed in the air (it only decays there), and a ledge
///   shows at most the roll-off over the edge (<see cref="MaxLedgeOffset"/>);
/// - the option adds no managed allocation per frame.
/// Both passes of a course start from the same random jump variant (Player's rng seeded), so their allocations compare.
/// Quits with 0 when all hold, else 1. Needs MS2_DATA.
/// </summary>
public partial class StairSmoothCheck : Node3D
{
    const float MaxShownDropShare = 2f / 3f, MaxLedgeOffset = 1f;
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

    sealed class Course
    {
        public string Name;
        public Vector3 Start;
        public float Secs, Rise;
        public bool Ledge, Tria;
        public int JumpAtMs = -1;
    }

    readonly List<Course> courses = new();
    Course tria;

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
        BuildCourses();
    }

    // ---- the built courses: each in its own lane along godot x, walked toward -z from a platform ending at z = PlatEdge
    void BuildCourses()
    {
        int lane = 0;
        float LaneX() => X0 + lane++ * Lane;
        Box(new Vector3(X0 + 3 * Lane, -50, -1500), new Vector3(8 * Lane, 100, 6000));   // the floor, top at 0

        void Stairs(float rise, float tread, int n, int jumpAtMs)
        {
            float x = LaneX(), h = rise * n;
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            for (int i = 1; i < n; i++)
            {
                float top = h - rise * i;
                Box(new Vector3(x, top / 2, PlatEdge - tread * (i - 0.5f)), new Vector3(400, top, tread));
            }
            courses.Add(new Course { Name = $"stairs down {rise}/{tread}" + (jumpAtMs >= 0 ? " with a jump" : ""), Start = new Vector3(x, h, PlatEdge + 100),
                                     Secs = (100 + tread * n + 250) / MoveConfig.RunSpeed, Rise = rise, JumpAtMs = jumpAtMs });
        }
        void Ledge(float h)
        {
            float x = LaneX();
            Box(new Vector3(x, h / 2, PlatEdge + 350), new Vector3(400, h, 700));
            courses.Add(new Course { Name = $"ledge {h}", Start = new Vector3(x, h, PlatEdge + 100), Secs = 1.5f, Ledge = true });
        }

        Stairs(15, 30, 16, -1);
        Stairs(25, 45, 10, -1);
        Stairs(15, 30, 16, 700);
        Ledge(35);
        Ledge(150);
    }

    void Box(Vector3 centre, Vector3 size)
    {
        var b = new StaticBody3D { Position = centre };
        b.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        AddChild(b);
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
                synthDone = true;
                // Tria (02000001): the stairs south of the plaza the movement audit timed, walked north down to 3450
                var map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.XBlockOf(packs, 2000001));
                map.Entities.RemoveAll(e => Math.Abs(e.Position.X - 600) > 1200 || Math.Abs(e.Position.Y + 1000) > 1200);
                fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                build = fb.BuildSteps(map).GetEnumerator();
                tria = new Course { Name = "tria stairs", Start = new Vector3(600, 3610, 1260), Secs = 1.0f, Rise = 30, Tria = true };
                return;
            }
            RunCourse(tria);
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Settings.StairSmooth = true;
        SetProcess(false);
        foreach (var l in lines) GD.Print("stair smooth: " + l);
        GD.Print($"stair smooth: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    readonly struct Frame
    {
        public readonly Vector3 P;
        public readonly float Shown, Drawn;
        public readonly bool Grounded;
        public Frame(Vector3 p, float shown, float drawn, bool g) { P = p; Shown = shown; Drawn = drawn; Grounded = g; }
    }

    readonly List<Frame> on = new(4096), off = new(4096);
    readonly long[] bytesAtOn = new long[4096], bytesAtOff = new long[4096];

    /// <summary>The frames whose own allocation differs on and off (the first few), for a failure message.</summary>
    string FrameBytesDiff()
    {
        var sb = new System.Text.StringBuilder();
        int n = 0;
        for (int f = 0; f < Math.Min(on.Count, off.Count) && n < 4; f++)
        {
            long a = bytesAtOn[f] - (f > 0 ? bytesAtOn[f - 1] : 0), b = bytesAtOff[f] - (f > 0 ? bytesAtOff[f - 1] : 0);
            if (a == b) continue;
            sb.Append($"frame {f}{(on[f].Grounded ? " ground" : " air")}: {a} on, {b} off; ");
            n++;
        }
        return n == 0 ? "no frame differs" : sb.ToString();
    }

    void RunCourse(Course c)
    {
        foreach (float rate in Rates)
        {
            float dt = 1f / rate;
            Walk(c, dt, true, on, bytesAtOn);   // warm-up: first-run JIT and the controller's per-shape caches are not per frame
            Walk(c, dt, false, off, bytesAtOff);
            long bytesOn = Walk(c, dt, true, on, bytesAtOn);
            double usOn = StepUs(on.Count);
            long bytesOff = Walk(c, dt, false, off, bytesAtOff);
            double usOff = StepUs(off.Count);
            string tag = $"{c.Name} @{rate}";
            float gap = 0, drawnGap = 0, dropOn = 0, dropOff = 0, offMax = 0, airGrow = 0, offOff = 0;
            for (int i = 0; i < Math.Min(on.Count, off.Count); i++)
            {
                gap = Math.Max(gap, on[i].P.DistanceTo(off[i].P));
                drawnGap = Math.Max(drawnGap, Math.Abs(on[i].Drawn - on[i].Shown));
                offMax = Math.Max(offMax, Math.Abs(on[i].Shown - on[i].P.Y));
                offOff = Math.Max(offOff, Math.Abs(off[i].Shown - off[i].P.Y));
                if (i == 0) continue;
                // a step's drop: frames on the ground at both ends (a jump's or a fall's curve is the body's own either way)
                if (on[i - 1].Grounded && on[i].Grounded) dropOn = Math.Max(dropOn, on[i - 1].Shown - on[i].Shown);
                if (off[i - 1].Grounded && off[i].Grounded) dropOff = Math.Max(dropOff, off[i - 1].Shown - off[i].Shown);
                // in the air (not on the ground at both ends of the frame) the offset may only shrink
                if (!(on[i - 1].Grounded && on[i].Grounded))
                    airGrow = Math.Max(airGrow, Math.Abs(on[i].Shown - on[i].P.Y) - Math.Abs(on[i - 1].Shown - on[i - 1].P.Y));
            }
            if (on.Count != off.Count) fails.Add($"{tag}: {on.Count} frames on, {off.Count} off");
            lines.Add($"{tag}: largest one-frame drawn drop {dropOn:F2} on, {dropOff:F2} off; largest offset {offMax:F2}; body gap on/off {gap:F3}; drawn vs camera target {drawnGap:F3}; managed bytes {bytesOn} on, {bytesOff} off ({on.Count} frames); step {usOn:F1} / {usOff:F1} us");
            if (gap > 0) fails.Add($"{tag}: the option moved the body by {gap:F3} (visual only)");
            if (drawnGap > 0.01f) fails.Add($"{tag}: the drawn model is {drawnGap:F3} off the camera target");
            if (offOff > 0) fails.Add($"{tag}: an offset of {offOff:F3} with the option off");
            if (airGrow > 1e-3f) fails.Add($"{tag}: the offset grew by {airGrow:F3} in the air");
            if (bytesOn > bytesOff) fails.Add($"{tag}: the option allocated {bytesOn - bytesOff} managed bytes more ({FrameBytesDiff()})");
            if (c.Ledge)
            {
                if (offMax > MaxLedgeOffset) fails.Add($"{tag}: a ledge's fall was drawn {offMax:F2} off the body");
                continue;
            }
            if (offMax > c.Rise + 2) fails.Add($"{tag}: the drawn model went {offMax:F2} off the body (a step is {c.Rise})");
            if (!(dropOn < dropOff)) fails.Add($"{tag}: the largest one-frame drawn drop is {dropOn:F2} with the option, {dropOff:F2} without");
            if (rate >= 60 && dropOn > MaxShownDropShare * dropOff) fails.Add($"{tag}: the largest one-frame drawn drop {dropOn:F2} is over {MaxShownDropShare:P0} of the body's {dropOff:F2}");
        }
    }

    /// <summary>The Stopwatch ticks the measured frames' player steps took (the per-frame movement cost).</summary>
    long stepTicks;
    double StepUs(int frames) => frames == 0 ? 0 : stepTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / frames;

    /// <summary>Walks the course once: settles at the start, then runs north; a 50 ms jump press at
    /// <see cref="Course.JumpAtMs"/>. The managed bytes the steps allocated (the settle not counted).</summary>
    long Walk(Course c, float dt, bool smooth, List<Frame> trace, long[] bytesAt)
    {
        Settings.StairSmooth = smooth;
        trace.Clear();
        SeedJumps();
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = c.Start + new Vector3(0, 2, 0);
        pc.ResetMotion();
        for (float t = 0; t < 0.4f; t += dt) { step(dt); pc.Anim.Advance(dt); }
        pc.Input2 = new Vector2(0, 1);
        int frames = (int)MathF.Ceiling(c.Secs / dt), hold = Math.Max(1, (int)MathF.Round(0.05f / dt));
        int jumpAt = c.JumpAtMs < 0 ? -1 : (int)(c.JumpAtMs / 1000f / dt);
        stepTicks = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < frames; f++)
        {
            pc.JumpHeld = jumpAt >= 0 && f >= jumpAt && f < jumpAt + hold;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            step(dt);
            stepTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            pc.Anim.Advance(dt);
            trace.Add(new Frame(pc.GlobalPosition, pc.ShownPosition.Y, pc.Visual.GlobalPosition.Y, pc.Grounded));
            if (f < bytesAt.Length) bytesAt[f] = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        return bytes;
    }

    static readonly FieldInfo RngField = typeof(Player).GetField("rng", BindingFlags.Static | BindingFlags.NonPublic);
    static readonly FieldInfo JumpToggleField = typeof(Player).GetField("jumpToggle", BindingFlags.Static | BindingFlags.NonPublic);

    /// <summary>StartJump picks the jump variant by Player's rng and alternates by jumpToggle; the variants allocate
    /// differently, so both passes of a course start from the same seed.</summary>
    void SeedJumps()
    {
        if (RngField == null || JumpToggleField == null || RngField.IsInitOnly)
        {
            if (!fails.Contains(SeedFail)) fails.Add(SeedFail);
            return;
        }
        RngField.SetValue(null, new Random(1));
        JumpToggleField.SetValue(null, 0);
    }
    const string SeedFail = "Player's jump rng cannot be seeded (both passes of a course must pick the same jump variant)";
}
