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
/// Headless check (res://tests/ceiling_bump.tscn) of the "bounce off low ceilings" option (Settings.CeilingBump). The own pc
/// jumps at 30, 60, 144 and 400 fps, standing and running, under built ceilings 145 and 200 above the floor, then under
/// Tria's overhang the movement audit timed (field -150, -2850, 2705; ceiling at 2850), with the option on and off:
/// - on, the body stays at its highest point for at most <see cref="MaxStuckOn"/> frames (off: until the curve's apex time,
///   about 0.28 s under the 145 ceiling);
/// - on, it gets no higher, stays in the air no longer and moves no farther in the air than off (no reach or timing gain);
/// - a jump with no ceiling gives the same per-frame positions on and off, and so does a jump under another character's
///   capsule (an npc standing on a ledge overhead: the jump passes through it, as the original's does, so it is no ceiling);
/// - the option adds no managed allocation per frame (both passes start from the same random jump variant: Player's rng
///   seeded).
/// Quits with 0 when all hold, else 1. Needs MS2_DATA.
/// </summary>
public partial class CeilingBumpCheck : Node3D
{
    const int MaxStuckOn = 2;
    static readonly float[] Rates = { 30, 60, 144, 400 };
    const float Lane = 1000f, X0 = 40000f;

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
        public Vector2 Input;
        public bool Ceiling;   // false: open sky or another character overhead, the trace must match
    }

    readonly List<Course> courses = new();
    readonly List<Vector3> on = new(4096), off = new(4096);
    readonly List<Player.MoveState> onStates = new(4096), offStates = new(4096);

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
        Box(new Vector3(X0 + 3 * Lane, -50, 0), new Vector3(8 * Lane, 100, 4000));   // the floor, top at 0
        int lane = 0;
        foreach (float gap in new[] { 145f, 200f })
            foreach (bool run in new[] { false, true })
            {
                float x = X0 + lane++ * Lane;
                Box(new Vector3(x, gap + 50, 0), new Vector3(400, 100, 3000));
                courses.Add(new Course { Name = $"ceiling {gap} {(run ? "running" : "standing")}", Start = new Vector3(x, 0, 0), Input = run ? new Vector2(0, 1) : Vector2.Zero, Ceiling = true });
            }
        foreach (bool run in new[] { false, true })
            courses.Add(new Course { Name = $"open sky {(run ? "running" : "standing")}", Start = new Vector3(X0 + lane++ * Lane, 0, 0), Input = run ? new Vector2(0, 1) : Vector2.Zero });
        // an npc's capsule (another controller, the npc layer) with its feet 145 over the floor, over the start
        foreach (bool run in new[] { false, true })
        {
            float x = X0 + lane++ * Lane;
            var npc = new CharacterBody3D { Position = new Vector3(x, 145, 0), CollisionLayer = MoveConfig.NpcLayer, CollisionMask = 0 };
            npc.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = MoveConfig.Radius, Height = MoveConfig.Height }, Position = new Vector3(0, MoveConfig.Height / 2, 0) });
            AddChild(npc);
            courses.Add(new Course { Name = $"npc overhead 145 {(run ? "running" : "standing")}", Start = new Vector3(x, 0, 0), Input = run ? new Vector2(0, 1) : Vector2.Zero });
        }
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
                // Tria (02000001): the one-cube overhang of the audit, field (-150, -2850, 2705) = godot (-150, 2705, 2850)
                var map = FieldMap.Load(packs, new FlatLibrary(packs), FieldData.XBlockOf(packs, 2000001));
                map.Entities.RemoveAll(e => Math.Abs(e.Position.X + 150) > 900 || Math.Abs(e.Position.Y + 2850) > 900);
                fb = new FieldBuilder(packs, AssetIndex.For(packs), builder);
                build = fb.BuildSteps(map).GetEnumerator();
                return;
            }
            RunCourse(new Course { Name = "tria overhang", Start = new Vector3(-150, 2705, 2850), Input = Vector2.Zero, Ceiling = true });
        }
        catch (Exception e) { fails.Add($"{e.InnerException ?? e}"); }
        Settings.CeilingBump = false;
        SetProcess(false);
        foreach (var l in lines) GD.Print("ceiling bump: " + l);
        GD.Print($"ceiling bump: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void RunCourse(Course c)
    {
        foreach (float rate in Rates)
        {
            float dt = 1f / rate;
            Jump(c, dt, true, on, onStates);   // warm-up: first-run JIT and the controller's per-shape caches are not per frame
            Jump(c, dt, false, off, offStates);
            long bytesOn = Jump(c, dt, true, on, onStates);
            double usOn = StepUs(on.Count);
            long bytesOff = Jump(c, dt, false, off, offStates);
            double usOff = StepUs(off.Count);
            string tag = $"{c.Name} @{rate}";
            var a = Measure(on, onStates);
            var b = Measure(off, offStates);
            string line = $"{tag}: rise {a.Rise:F1} on, {b.Rise:F1} off; frames at the top {a.Stuck} on ({a.Stuck * dt * 1000:F0} ms), {b.Stuck} off ({b.Stuck * dt * 1000:F0} ms); "
                        + $"air {a.Air * dt * 1000:F0} / {b.Air * dt * 1000:F0} ms; air travel {a.Travel:F1} / {b.Travel:F1}; managed bytes {bytesOn} on, {bytesOff} off; step {usOn:F1} / {usOff:F1} us";
            if (a.Air == 0 || b.Air == 0) fails.Add($"{tag}: the jump did not start (air {a.Air} on, {b.Air} off frames)");
            else if (c.Ceiling)
            {
                if (a.Stuck > MaxStuckOn) fails.Add($"{tag}: with the option the body stayed at the ceiling {a.Stuck} frames");
                if (a.Rise > b.Rise + 0.01f) fails.Add($"{tag}: with the option the jump rose {a.Rise:F2}, without {b.Rise:F2}");
                if (a.Air > b.Air) fails.Add($"{tag}: with the option the jump stayed {a.Air} frames in the air, without {b.Air}");
                if (a.Travel > b.Travel + 0.01f) fails.Add($"{tag}: with the option the jump moved {a.Travel:F2} in the air, without {b.Travel:F2}");
            }
            else
            {
                float gap = 0;
                for (int i = 0; i < on.Count && i < off.Count; i++) gap = Math.Max(gap, on[i].DistanceTo(off[i]));
                if (on.Count != off.Count || gap > 0) fails.Add($"{tag}: the option changed a jump under no ceiling by {gap:F3}");
                line += $"; largest per-frame gap {gap:F3}";
            }
            if (bytesOn > bytesOff) fails.Add($"{tag}: the option allocated {bytesOn - bytesOff} managed bytes more");
            lines.Add(line);
        }
    }

    /// <summary>The Stopwatch ticks the measured frames' player steps took (the per-frame movement cost).</summary>
    long stepTicks;
    double StepUs(int frames) => frames == 0 ? 0 : stepTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / frames;

    /// <summary>Settles at the start, holds the input for 0.1 s, presses jump for 50 ms and records 1.2 s. The managed bytes
    /// the recorded steps allocated.</summary>
    long Jump(Course c, float dt, bool bump, List<Vector3> trace, List<Player.MoveState> states)
    {
        Settings.CeilingBump = bump;
        trace.Clear();
        states.Clear();
        SeedJumps();
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        pc.EnterIdleOrFall(true);
        pc.GlobalPosition = c.Start + new Vector3(0, 2, 0);
        pc.ResetMotion();
        for (float t = 0; t < 0.4f; t += dt) { step(dt); pc.Anim.Advance(dt); }
        pc.Input2 = c.Input;
        int lead = (int)MathF.Round(0.1f / dt), hold = Math.Max(1, (int)MathF.Round(0.05f / dt)), frames = (int)MathF.Ceiling(1.2f / dt);
        stepTicks = 0;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int f = 0; f < frames; f++)
        {
            pc.JumpHeld = f >= lead && f < lead + hold;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            step(dt);
            stepTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            pc.Anim.Advance(dt);
            trace.Add(pc.GlobalPosition);
            states.Add(pc.State);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        pc.Input2 = Vector2.Zero;
        pc.JumpHeld = false;
        return bytes;
    }

    readonly record struct Result(float Rise, int Stuck, int Air, float Travel);

    /// <summary>From the first Jump frame to the first frame out of the air states: the rise over the take-off height, the
    /// frames within 1e-3 of the top, the frames in the air and the horizontal way moved in them.</summary>
    static Result Measure(List<Vector3> t, List<Player.MoveState> s)
    {
        int start = s.IndexOf(Player.MoveState.Jump);
        if (start < 1) return default;
        int end = start;
        while (end < s.Count && s[end] is Player.MoveState.Jump or Player.MoveState.Fall) end++;
        float y0 = t[start - 1].Y, top = y0;
        for (int f = start; f < end; f++) top = Math.Max(top, t[f].Y);
        int stuck = 0;
        for (int f = start; f < end; f++) if (t[f].Y >= top - 1e-3f) stuck++;
        var p0 = t[start - 1];
        var p1 = t[Math.Min(end, t.Count - 1)];
        return new Result(top - y0, stuck, end - start, new Vector2(p1.X - p0.X, p1.Z - p0.Z).Length());
    }

    static readonly FieldInfo RngField = typeof(Player).GetField("rng", BindingFlags.Static | BindingFlags.NonPublic);
    static readonly FieldInfo JumpToggleField = typeof(Player).GetField("jumpToggle", BindingFlags.Static | BindingFlags.NonPublic);
    const string SeedFail = "Player's jump rng cannot be seeded (both passes of a course must pick the same jump variant)";

    /// <summary>StartJump picks the jump variant by Player's rng and alternates by jumpToggle; the variants allocate
    /// differently, so every pass starts from the same seed.</summary>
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
}
