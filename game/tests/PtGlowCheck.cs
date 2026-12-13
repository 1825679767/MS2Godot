using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Check run (res://tests/pt_glow.tscn, with game data) of the path tracer's effect glow lights (Settings.PtEffectGlow). It
/// needs the engine's path tracing switch on ([rendering] pathtracing/enabled=true in an override.cfg next to project.godot)
/// and a GPU <see cref="PathTracer.Active"/> accepts; else it prints SKIP and quits with 2. It opens the HUD offline in its
/// start field (<c>--field</c>) with path tracing and the option on, then for each effect xml of <c>--pt-glow-fx=a,b,..</c>
/// (after <c>--</c>; <c>path@deg</c> turns that effect by deg, a long beam laid across the floor in view):
/// <list type="number">
/// <item>plays it in front of the player and finds the time its glowing parts give off the most (the sum of
/// <see cref="EffectGlow.IGlowing.Sample"/>'s brightest channel times surface);</item>
/// <item>plays it again and holds every part at that time, then shoots the frame (<c>--pt-glow-shots=dir</c>): traced with its
/// glow lights, with their energy times each of <c>--pt-glow-k=..</c> (the energy fit), traced without them (twice: what moves without them), raster with the
/// effect and raster without it, each after <c>--pt-glow-wait=frames</c> (120) frames (<c>--pt-glow-timeout=s</c>, 540, the whole run);</item>
/// <item>prints each glow light (place on screen, energy, reach, colour) for the shots' measure.</item>
/// </list>
/// With <c>--pt-glow-perf=rounds</c> it measures instead, on the first effect only: it plays the effect 8 times in a ring in
/// front of the player, holds every part at its peak (a frozen scene: nothing moves, only the lights change), then runs
/// <c>rounds</c> rounds of four windows, 0, 4 and 8 glow lights (<see cref="EffectInstance.GlowLightsMax"/>) and 8 lights
/// without shadows, in an order turned by one each round; each window settles 40 frames (the fades and the tracer's history)
/// and measures 80, printing "pt glow perf r&lt;round&gt; lights &lt;n&gt; shadows &lt;on|off&gt; frame &lt;ms&gt; gpu &lt;ms&gt; cpu &lt;ms&gt;
/// step &lt;ms&gt;". Before the rounds, with shots on, it shoots each of the 16 frames after the lights go from 8 to 0 and
/// back (seq-out-NN, seq-in-NN: the fade's frame sequence, saved after it so no frame of it waits on a write; each frame's
/// time printed as "pt glow seq &lt;tag&gt; dt &lt;ms&gt;").
/// FAIL when an effect xml plays no effect, when an effect with no light part of its own glows and gets no light, when one with its own light part gets one, when
/// more lights show or more pool nodes are made than <see cref="EffectGlow.Cap"/>.
/// Quits with 0 when every step passed, else 1.
/// </summary>
public partial class PtGlowCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        Settings.PathTracing = true;
        Settings.PtEffectGlow = true;
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PtGlowDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The run's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class PtGlowDriver : Node
{
    enum Step { Start, Probe, Clear, Hold, Shots, Rebuild, Seq, Perf, Done }

    string[] fx = Array.Empty<string>();
    string shots = "";
    float[] ks = { 0.25f, 0.5f, 2f, 4f };
    int wait = 120;
    // perf: rounds (0 off), the window in the round, the frames in the window, the sums and the GPU probe
    int perfRounds, perfRound, perfWin, perfFrames;
    double perfMs;
    long perfTicks;
    RenderProbe perfProbe;
    const int PerfSettle = 40, PerfMeasure = 80, SeqFrames = 16;
    static readonly (int lights, bool shadows)[] PerfModes = { (0, true), (4, true), (8, true), (8, false) };
    ulong timeoutMs = 540_000;
    double settleSec = 8;
    Step step = Step.Start;
    int index, failures, frames, shot, lightNodes;
    ulong loadedAt;
    readonly ulong startMs = Time.GetTicksMsec();
    double t, peakT, peakPower;
    Field field;
    Node3D host;
    CombatLayer combat;
    Vector3 at;
    float yaw;
    readonly List<OmniLight3D> glow = new();
    readonly List<float> energies = new();

    public override void _Ready()
    {
        foreach (var a in OS.GetCmdlineUserArgs())
        {
            if (a.StartsWith("--pt-glow-fx=", StringComparison.Ordinal)) fx = a["--pt-glow-fx=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries);
            else if (a.StartsWith("--pt-glow-shots=", StringComparison.Ordinal)) shots = a["--pt-glow-shots=".Length..];
            else if (a.StartsWith("--pt-glow-timeout=", StringComparison.Ordinal)) timeoutMs = 1000UL * ulong.Parse(a["--pt-glow-timeout=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--pt-glow-perf=", StringComparison.Ordinal)) perfRounds = int.Parse(a["--pt-glow-perf=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--pt-glow-wait=", StringComparison.Ordinal)) wait = int.Parse(a["--pt-glow-wait=".Length..], CultureInfo.InvariantCulture);
            else if (a.StartsWith("--pt-glow-k=", StringComparison.Ordinal))
                ks = Array.ConvertAll(a["--pt-glow-k=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries), s => float.Parse(s, CultureInfo.InvariantCulture));
        }
        GetTree().NodeAdded += n => { if (n is OmniLight3D o && o.Name.ToString().StartsWith("EffectGlow", StringComparison.Ordinal)) lightNodes++; };
        GD.Print($"pt glow: {fx.Length} effects, wait {wait}, k {string.Join(",", ks)}, adapter {RenderingServer.GetVideoAdapterName()}");
    }

    bool Settled()
    {
        var f = GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        if (f == null || !f.IsLoaded || !Field.LoadComplete) { loadedAt = 0; return false; }
        if (loadedAt == 0) loadedAt = Time.GetTicksMsec();
        field = f;
        return Time.GetTicksMsec() - loadedAt >= settleSec * 1000;
    }

    void Fail(string why)
    {
        failures++;
        GD.Print("pt glow: FAIL " + why);
    }

    static IEnumerable<T> Under<T>(Node n) where T : Node
    {
        foreach (var c in n.GetChildren())
        {
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }

    // the glowing parts' power now: the brightest channel times the surface, summed over the effect's instances
    double Power(out int glowing)
    {
        double p = 0;
        glowing = 0;
        foreach (var inst in Under<EffectInstance>(host))
            if (((EffectGlow.IGlowing)inst).Sample(out var s)) { p += Math.Max(s.R, Math.Max(s.G, s.B)) * s.Surface; glowing++; }
        return p;
    }

    void Play()
    {
        GD.Seed(846);
        // "path@deg" turns the effect by deg from facing away from the camera (a long beam laid across the floor in view)
        string path = fx[index];
        float turn = 0;
        int sep = path.IndexOf('@');
        if (sep > 0) { turn = Mathf.DegToRad(float.Parse(path[(sep + 1)..], CultureInfo.InvariantCulture)); path = path[..sep]; }
        if (perfRounds > 0 && step == Step.Clear)
        {
            // the perf ring: 8 copies, two rows of four across the view
            var fwd = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
            var right = new Vector3(fwd.Z, 0, -fwd.X);
            for (int k = 0; k < 8; k++)
                combat.PlayEffect(path, at + right * ((k % 4 - 1.5f) * 160) + fwd * (k / 4 * 200 - 60), yaw + turn, 0);
        }
        else combat.PlayEffect(path, at, yaw + turn, 0);
        t = 0;
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > timeoutMs) { Fail($"timed out at {step}"); Finish(); return; }
        if (step is Step.Probe or Step.Hold) { t += delta; combat.Process((float)delta); }
        switch (step)
        {
            case Step.Start:
                if (GetTree().CurrentScene is not HudScene || !Settled()) return;
                if (PathTracer.Refusal.Length == 0 && PathTracer.Active && !EffectInstance.Glowing.On) return;   // the traced shaders build
                if (PathTracer.Refusal.Length > 0 || !PathTracer.Active)
                {
                    GD.Print("pt glow: SKIP " + PathTracer.Refusal);
                    GetTree().Quit(2);
                    SetProcess(false);
                    return;
                }
                var player = Under<Player>(field).GetEnumerator();
                var pp = player.MoveNext() ? player.Current : null;
                if (pp != null) { pp.ScriptDriven = true; pp.Input2 = Vector2.Zero; }
                var cam = GetViewport().GetCamera3D();
                Vector3 fwd = cam == null ? new Vector3(0, 0, -1) : -cam.GlobalBasis.Z;
                fwd.Y = 0;
                fwd = fwd.LengthSquared() < 1e-6f ? new Vector3(0, 0, -1) : fwd.Normalized();
                at = (pp?.GlobalPosition ?? Vector3.Zero) + fwd * 220;
                yaw = Mathf.Atan2(fwd.X, fwd.Z);
                host = new Node3D { Name = "PtGlowHost" };
                field.AddChild(host);
                var packs = field.Packs;
                combat = new CombatLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), EffectTable.For(packs), host);
                GD.Print($"pt glow: field {field.Name} effects at {at}, glow on {EffectInstance.Glowing.On}");
                Begin();
                return;
            case Step.Probe:
            {
                double p = Power(out _);
                if (p > peakPower) { peakPower = p; peakT = t; }
                if (t < 0.3 || (t < 8 && HasLive())) return;
                Clear();
                GD.Print(FormattableString.Invariant($"pt glow: fx {index} {fx[index]} peak power {peakPower:G4} at {peakT:F2}s"));
                step = Step.Clear;
                frames = 0;
                return;
            }
            case Step.Clear:
                if (++frames < 30) return;
                Play();
                step = Step.Hold;
                return;
            case Step.Hold:
                if (t < peakT) return;
                foreach (var inst in Under<EffectInstance>(host)) inst.ProcessMode = ProcessModeEnum.Disabled;
                if (perfRounds > 0)
                {
                    step = Step.Seq;
                    frames = 0;
                    return;
                }
                step = Step.Shots;
                shot = 0;
                frames = 0;
                return;
            case Step.Shots:
                Shots();
                return;
            case Step.Seq:
                Seq(delta);
                return;
            case Step.Perf:
                Perf(delta);
                return;
            case Step.Rebuild:
                if (!EffectInstance.Glowing.On) frames = 0;
                if (++frames < wait) return;   // the traced shaders and history start again
                Begin();
                return;
        }
    }

    // the fade's frames: settled at 8 lights, then each frame after they go to 0, then after they come back
    readonly List<(string, Image)> seqShots = new();

    void Keep(string tag, double delta)
    {
        GD.Print(FormattableString.Invariant($"pt glow seq {tag} dt {delta * 1000:F1} ms shown {EffectInstance.Glowing.Shown}"));
        if (shots.Length > 0) seqShots.Add((tag, GetViewport().GetTexture().GetImage()));
    }

    void Seq(double delta)
    {
        frames++;
        if (frames < wait) return;
        int f = frames - wait;
        if (f == 0) { Collect(); Lights(); EffectInstance.GlowLightsMax = 0; }
        else if (f <= SeqFrames) Keep($"seq-out-{f:D2}", delta);
        else if (f == SeqFrames + 1) EffectInstance.GlowLightsMax = EffectGlow.Cap;
        else if (f <= 2 * SeqFrames + 1) Keep($"seq-in-{f - SeqFrames - 1:D2}", delta);
        else
        {
            // saved after the sequence, so no frame of it waits on a png write
            foreach (var (tag, img) in seqShots) img.SavePng($"{shots}/{index}-{tag}.png");
            seqShots.Clear();
            perfProbe = new RenderProbe(GetViewport(), true);
            perfRound = perfWin = perfFrames = 0;
            PerfMode();
            step = Step.Perf;
        }
    }

    (int lights, bool shadows) PerfNow => PerfModes[(perfWin + perfRound) % PerfModes.Length];

    void PerfMode()
    {
        var (n, shadows) = PerfNow;
        EffectInstance.GlowLightsMax = n;
        EffectInstance.GlowShadows = shadows;
        foreach (var o in Under<OmniLight3D>(field))
            if (o.Name.ToString().StartsWith("EffectGlow", StringComparison.Ordinal)) o.ShadowEnabled = shadows;
    }

    void Perf(double delta)
    {
        perfFrames++;
        if (perfFrames == PerfSettle)
        {
            perfProbe.Reset();
            perfMs = 0;
            perfTicks = EffectInstance.GlowTicks;
            EffectInstance.Glowing.Frames = 0;
            return;
        }
        if (perfFrames < PerfSettle) return;
        perfMs += delta * 1000;
        perfProbe.Sample();
        if (perfFrames < PerfSettle + PerfMeasure) return;
        var (n, shadows) = PerfNow;
        long stepped = Math.Max(1L, EffectInstance.Glowing.Frames);
        double stepMs = (EffectInstance.GlowTicks - perfTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / stepped;
        GD.Print(FormattableString.Invariant(
            $"pt glow perf r{perfRound} lights {n} shown {EffectInstance.Glowing.Shown} shadows {(shadows ? "on" : "off")} frame {perfMs / PerfMeasure:F3} gpu {perfProbe.GpuAvg:F3} cpu {perfProbe.CpuAvg:F3} step {stepMs:F4}"));
        perfFrames = 0;
        if (++perfWin == PerfModes.Length) { perfWin = 0; perfRound++; }
        if (perfRound == perfRounds)
        {
            EffectInstance.GlowLightsMax = EffectGlow.Cap;
            EffectInstance.GlowShadows = true;
            Finish();
            return;
        }
        PerfMode();
    }

    bool HasLive()
    {
        foreach (var inst in Under<EffectInstance>(host)) if (!inst.Finished) return true;
        return false;
    }

    void Clear()
    {
        foreach (var c in host.GetChildren()) c.QueueFree();
    }

    void Begin()
    {
        if (index >= fx.Length) { Finish(); return; }
        peakPower = 0; peakT = 0;
        Play();
        // an effect xml that names no effect plays nothing: a typo here would pass every rule
        if (!Under<EffectInstance>(host).GetEnumerator().MoveNext()) Fail($"fx {index} {fx[index]} played no effect");
        step = Step.Probe;
    }

    void Shoot(string tag)
    {
        if (shots.Length == 0) return;
        GetViewport().GetTexture().GetImage().SavePng($"{shots}/{index}-{tag}.png");
    }

    // shots in order: on, on times each k, off (lights hidden), off again (what moves or flickers without the lights: the fit's
    // noise mask), raster, raster without the effect
    void Shots()
    {
        frames++;
        int last = ks.Length;
        if (shot == 0 && frames == 1) Collect();
        if (frames < wait) return;
        frames = 0;
        if (shot == 0)
        {
            Shoot("on");
            Lights();
        }
        else if (shot <= last) Shoot("k" + ks[shot - 1].ToString(CultureInfo.InvariantCulture));
        else if (shot == last + 1) Shoot("off");
        else if (shot == last + 2) Shoot("off2");
        else if (shot == last + 3) Shoot("raster");
        else
        {
            Shoot("raster-none");
            Clear();
            field.PtSet(true);
            index++;
            step = Step.Rebuild;
            frames = 0;
            return;
        }
        shot++;
        // set up the next shot
        if (shot <= last) for (int i = 0; i < glow.Count; i++) glow[i].LightEnergy = energies[i] * ks[shot - 1];
        else if (shot == last + 1)
        {
            EffectInstance.Glowing.On = false;
            foreach (var o in glow) o.Visible = false;
        }
        else if (shot == last + 2) { }   // off again as it was
        else if (shot == last + 3) field.PtSet(false);
        else foreach (var inst in Under<EffectInstance>(host)) inst.Visible = false;
    }

    // the glow lights shown now and their energies
    void Collect()
    {
        glow.Clear(); energies.Clear();
        foreach (var o in Under<OmniLight3D>(field))
            if (o.Visible && o.Name.ToString().StartsWith("EffectGlow", StringComparison.Ordinal)) { glow.Add(o); energies.Add(o.LightEnergy); }
    }

    void Lights()
    {
        var cam = GetViewport().GetCamera3D();
        bool own = false;
        try { own = EffectInstance.LightPartIn(EffectTable.For(field.Packs).Get(fx[index])); } catch (Exception) { }
        Power(out int glowing);
        GD.Print(FormattableString.Invariant($"pt glow: fx {index} lights {glow.Count} glowing instances {glowing} own light part {own}"));
        foreach (var inst in Under<EffectInstance>(host))
            if (((EffectGlow.IGlowing)inst).Sample(out var src))
                GD.Print(FormattableString.Invariant(
                    $"pt glow: source fx {index} surface {src.Surface:G4} length {src.Length:F0} width {src.Width:F0} lit {EffectGlow.LitSurface(src) / src.Surface:F3}"));
        foreach (var o in glow)
        {
            var sp = cam.UnprojectPosition(o.GlobalPosition);
            bool front = !cam.IsPositionBehind(o.GlobalPosition);
            GD.Print(FormattableString.Invariant(
                $"pt glow: light fx {index} screen {sp.X:F0} {sp.Y:F0} front {front} at {o.GlobalPosition} energy {o.LightEnergy:G4} range {o.OmniRange:F0} size {o.LightSize:F0} colour {o.LightColor.R:F3} {o.LightColor.G:F3} {o.LightColor.B:F3}"));
        }
        GD.Print($"pt glow: fx {index} pool nodes made {EffectInstance.Glowing.Made}, light nodes added {lightNodes}");
        if (EffectInstance.Glowing.Made > EffectGlow.Cap) Fail($"fx {index}: {EffectInstance.Glowing.Made} pool nodes made, cap {EffectGlow.Cap}");
        if (glow.Count > EffectGlow.Cap) Fail($"fx {index}: {glow.Count} lights over the cap {EffectGlow.Cap}");
        if (own && glow.Count > 0) Fail($"fx {index}: its own light part, yet {glow.Count} glow lights");
        if (!own && peakPower > 0 && glow.Count == 0) Fail($"fx {index}: glows (power {peakPower:G4}) but no light");
    }

    void Finish()
    {
        GD.Print("pt glow: " + (failures == 0 ? "OK" : $"FAIL {failures}"));
        GetTree().Quit(failures == 0 ? 0 : 1);
        SetProcess(false);
        step = Step.Done;
    }
}
