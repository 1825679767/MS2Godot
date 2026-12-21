using System;
using System.Collections.Generic;
using Godot;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/far_update.tscn) of the far gate in world/OffscreenAnimation: a seen player whose model is at
/// least SkipDistance from the focus has its pose updated once per SkipInterval (the client's CMeshUpdateGate). No data: each
/// player moves a node 100 units a second, and a twin that is not registered runs every step beside it. The steps are
/// driven by hand (1/60 s: the players that run advance, then the gate passes), as the frame does (the gate runs last).
/// The first player registered with a gate has phase 0 (its updates fall on every 12th step from the one it turns far); the
/// others' first update comes sooner, by their phase, and the rest every 12 steps (<see cref="Cadence"/>).
/// <list type="bullet">
/// <item>Who and how often: players at 1000 and 1999 from the focus, and a live one at 3000 that may not stop, run every
/// step; players at 2000 and 3000 stop and are updated every 12th step (0.2 s), when they show their twin's pose (the
/// time they owe is paid); between updates they are behind it by the steps since.</item>
/// <item>Spread: 12 far players registered together are updated every 12 steps each, at most 2 of them on one step.</item>
/// <item>The seam: a player walked from 2600 to 1400 and back moves forward every step, by no more than one interval of
/// motion; on the near side it shows its twin's pose each step, and on the step it crosses in it catches up at once.</item>
/// <item>Off: with the gate off (a field with isNoSkipFrame), during a cut scene, and without a focus, far players run
/// every step; a cut scene that starts while one is behind brings it to its twin's pose on that step.</item>
/// <item>Unseen: with a camera, a hidden far player stays stopped (no interval updates); on the step it is shown it
/// takes its twin's pose and goes on at the interval.</item>
/// </list>
/// Quits with 0 when it holds, else 1.
/// </summary>
public partial class FarUpdateCheck : Node3D
{
    const double Dt = 1.0 / 60;
    const float Speed = 100f;
    const int Every = 12;   // 0.2 s at 1/60 s a step
    readonly List<string> fails = new();
    readonly List<AnimationPlayer> players = new();
    AnimationPlayer control;
    OffscreenAnimation gate;

    public override void _Ready()
    {
        try { Who(); Spread(); Seam(); Off(); Unseen(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"far update check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Who()
    {
        Begin();
        var near = Pose(1000, true); var edge = Pose(1999, true); var line = Pose(2000, true); var far = Pose(3000, true);
        var held = Pose(3000, false);
        gate.AddLive(held, (Node3D)held.GetParent(), 10, () => false);
        var cadence = new Dictionary<AnimationPlayer, (int lag, int updates, int last)>();
        for (int s = 1; s <= 61; s++)
        {
            Step();
            foreach (var (p, what) in new[] { (near, "near 1000"), (edge, "near 1999"), (held, "live held 3000") })
                Same(p, 0, $"{what} step {s}");
            Cadence(cadence, line, s, "far 2000");
            Cadence(cadence, far, s, "far 3000");
            if (!gate.IsFar(line) || !gate.IsFar(far) || gate.IsFar(near) || gate.IsFar(edge) || gate.IsFar(held) || gate.FarCount != 2)
                fails.Add($"step {s}: far flags line {gate.IsFar(line)} far {gate.IsFar(far)} near {gate.IsFar(near)} edge {gate.IsFar(edge)} held {gate.IsFar(held)} count {gate.FarCount}");
        }
        foreach (var (p, what) in new[] { (line, "far 2000"), (far, "far 3000") })
            if (cadence[p].updates < 5) fails.Add($"{what}: {cadence[p].updates} updates in 60 steps");
        End();
        // phase 0: the first player of a gate is updated on every 12th step from the one it turns far
        Begin();
        var first = Pose(3000, true);
        for (int s = 1; s <= 30; s++)
        {
            Step();
            Same(first, (s - 1) % Every, $"phase 0 far step {s}");
        }
        End();
    }

    void Spread()
    {
        Begin();
        var all = new List<AnimationPlayer>();
        for (int i = 0; i < Every; i++) all.Add(Pose(3000 + 10 * i, true));
        var cadence = new Dictionary<AnimationPlayer, (int lag, int updates, int last)>();
        int most = 0;
        for (int s = 1; s <= 61; s++)
        {
            Step();
            int now = 0;
            for (int i = 0; i < all.Count; i++)
                if (Cadence(cadence, all[i], s, $"spread {i}")) now++;
            most = Math.Max(most, now);
        }
        if (most > 2) fails.Add($"spread: {most} of {Every} far players updated on one step");
        foreach (var p in all)
            if (cadence[p].updates < 5) fails.Add($"spread: {cadence[p].updates} updates in 60 steps");
        End();
    }

    void Seam()
    {
        Begin();
        var p = Pose(2600, true);
        var model = (Node3D)p.GetParent();
        float last = Bone(p);
        bool wasNear = false;
        for (int s = 1; s <= 120; s++)
        {
            var x = s <= 60 ? 2600 - 20 * s : 1400 + 20 * (s - 60);
            model.Position = new Vector3(x, 0, 0);
            Step();
            float now = Bone(p), moved = now - last, lag = Bone(control) - now;
            bool isNear = x < 2000;
            if (moved < -1e-3f || moved > (0.2 + Dt) * Speed + 1e-3f) fails.Add($"seam step {s} at {x}: moved {moved}");
            if (isNear && Math.Abs(lag) > 1e-3f) fails.Add($"seam step {s} at {x}: near but {lag} behind");
            if (isNear && wasNear && Math.Abs(moved - Dt * Speed) > 1e-3f) fails.Add($"seam step {s} at {x}: near steps of {moved}");
            if (!isNear && (lag < -1e-3f || lag > 0.2f * Speed + 1e-3f)) fails.Add($"seam step {s} at {x}: far and {lag} behind");
            if (isNear == gate.IsFar(p)) fails.Add($"seam step {s} at {x}: far flag {gate.IsFar(p)}");
            last = now;
            wasNear = isNear;
        }
        End();
    }

    void Off()
    {
        foreach (var how in new[] { "isNoSkipFrame", "cut scene", "no focus" })
        {
            Begin();
            if (how == "isNoSkipFrame") gate.SkipFar = false;
            else if (how == "cut scene") gate.InCutScene = () => true;
            else gate.Focus = () => null;
            var p = Pose(3000, true);
            for (int s = 1; s <= 30; s++)
            {
                Step();
                Same(p, 0, $"{how} step {s}");
                if (gate.IsFar(p) || gate.FarCount != 0) fails.Add($"{how} step {s}: far");
            }
            End();
        }
        Begin();
        bool cut = false;
        gate.InCutScene = () => cut;
        var q = Pose(3000, true);
        for (int s = 1; s <= 20; s++)
        {
            cut = s >= 6;
            Step();
            Same(q, s < 6 ? s - 1 : 0, $"cut scene from step 6, step {s}");
        }
        End();
    }

    void Unseen()
    {
        Begin();
        var cam = new Camera3D { Far = 10000 };   // at the origin, looking down -Z
        AddChild(cam);
        cam.MakeCurrent();
        var seen = Pose(0, true, -3000);
        var hidden = Pose(0, true, -3000);
        var model = (Node3D)hidden.GetParent();
        model.Visible = false;
        var cadence = new Dictionary<AnimationPlayer, (int lag, int updates, int last)>();
        for (int s = 1; s <= 60; s++)
        {
            if (s == 31) model.Visible = true;
            Step();
            Same(seen, (s - 1) % Every, $"seen far step {s}");
            if (s <= 30)
            {
                Same(hidden, s - 1, $"hidden far step {s}");
                if (gate.IsFar(hidden) || !gate.IsPaused(hidden)) fails.Add($"hidden step {s}: far {gate.IsFar(hidden)} paused {gate.IsPaused(hidden)}");
            }
            else
            {
                if (s == 31) Same(hidden, 0, "shown on step 31");
                Cadence(cadence, hidden, s, "shown on step 31");
                if (!gate.IsFar(hidden)) fails.Add($"shown step {s}: not far");
            }
        }
        if (cadence[hidden].updates < 2) fails.Add($"shown: {cadence[hidden].updates} updates in 29 steps");
        RemoveChild(cam);
        cam.Free();
        End();
    }

    /// <summary>A fresh gate (not processed by the tree: <see cref="Step"/> runs it) with its focus at the origin, and the
    /// twin every player of the part is held against.</summary>
    void Begin()
    {
        gate = new OffscreenAnimation { ProcessMode = ProcessModeEnum.Disabled, Focus = () => Vector3.Zero };
        AddChild(gate);
        control = Make(new Vector3(0, -50000, 0));
    }

    void End()
    {
        foreach (var p in players) p.GetParent().Free();
        players.Clear();
        control.GetParent().Free();
        gate.Free();
    }

    /// <summary>One frame: the players that run (and the twin) advance, then the gate passes.</summary>
    void Step()
    {
        foreach (var p in players)
            if (p.ProcessMode != ProcessModeEnum.Disabled) p.Advance(Dt);
        control.Advance(Dt);
        gate._Process(Dt);
    }

    AnimationPlayer Pose(float x, bool add, float z = 0)
    {
        var p = Make(new Vector3(x, 0, z));
        players.Add(p);
        if (add) gate.Add(p, (Node3D)p.GetParent(), 10);
        return p;
    }

    AnimationPlayer Make(Vector3 at)
    {
        var model = new Node3D { Position = at };
        model.AddChild(new Node3D { Name = "Bone" });
        var p = new AnimationPlayer { Name = "AnimationPlayer", CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual };
        model.AddChild(p);
        AddChild(model);
        var anim = new Animation { Length = 100 };
        int t = anim.AddTrack(Animation.TrackType.Position3D);
        anim.TrackSetPath(t, "Bone");
        anim.PositionTrackInsertKey(t, 0, Vector3.Zero);
        anim.PositionTrackInsertKey(t, 100, new Vector3(100 * Speed, 0, 0));
        var lib = new AnimationLibrary();
        lib.AddAnimation("move", anim);
        p.AddAnimationLibrary("", lib);
        p.Play("move");
        p.Advance(0);
        return p;
    }

    /// <summary>A far player's lag on step <paramref name="s"/>: whole steps of motion behind its twin, below 12, one more than
    /// on the step before or 0 (an update; the first step it is tracked must be 0); after its first update, updates are
    /// exactly 12 steps apart. True on an update.</summary>
    bool Cadence(Dictionary<AnimationPlayer, (int lag, int updates, int last)> seen, AnimationPlayer p, int s, string what)
    {
        float steps = (Bone(control) - Bone(p)) / (float)(Dt * Speed);
        int lag = (int)Math.Round(steps);
        bool known = seen.TryGetValue(p, out var was);
        if (Math.Abs(steps - lag) > 1e-3f || lag < 0 || lag >= Every || (known ? lag != 0 && lag != was.lag + 1 : lag != 0))
            fails.Add($"{what} step {s}: {steps} steps behind (before {(known ? was.lag : -1)})");
        bool update = known && lag == 0;
        if (update && was.updates > 0 && s - was.last != Every) fails.Add($"{what} step {s}: updated {s - was.last} steps after the last");
        seen[p] = (lag, update ? was.updates + 1 : known ? was.updates : 0, update || !known ? s : was.last);
        return update;
    }

    static float Bone(AnimationPlayer p) => p.GetParent().GetNode<Node3D>("Bone").Position.X;

    /// <summary><paramref name="p"/> is <paramref name="steps"/> steps of motion behind the twin.</summary>
    void Same(AnimationPlayer p, int steps, string what)
    {
        float behind = Bone(control) - Bone(p), want = (float)(steps * Dt * Speed);
        if (Math.Abs(behind - want) > 1e-3f) fails.Add($"{what}: {behind} behind, want {want}");
    }
}
