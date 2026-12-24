using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Bench (res://tests/hit_effect_crowd_perf.tscn, run with --fixed-fps 60): what a crowd's hit effects on one target cost with
/// the hit effect throttle (<see cref="HitEffectThrottle"/>, the Korean client) and without it (the global client,
/// <see cref="DamageHitEffects.WithoutThrottle"/>). Ten players, one of them the own one, hit the same target; each plays
/// the effectHit of a skill of its job from the game data. Phases of 600 frames (10 s) after 180 to settle: no hits, then 4 and
/// 10 hits per second and player, throttled and not. Each prints the plays per second, the live effects, the median, p95 and
/// p99 frame ms, the effects' own _Process ms and the main thread's bytes per frame. Quits with 0, or 1 without effects.
/// </summary>
public partial class HitEffectCrowdPerfCheck : Node3D
{
    const int Players = 10, Settle = 180, Window = 600;
    static readonly (string Name, float PerSecond, bool Throttled)[] Phases =
    {
        ("no hits", 0, true), ("4 hits/s each, throttled", 4, true), ("4 hits/s each, all", 4, false),
        ("10 hits/s each, throttled", 10, true), ("10 hits/s each, all", 10, false),
    };

    readonly List<string> effects = new();
    readonly float[] due = new float[Players];
    readonly List<double> frameMs = new(Window);
    readonly Stopwatch sw = new();
    readonly HitEffectThrottle throttle = new();
    RegionSkills skills;
    int phase, frame, plays;
    long bytes0, live;
    uint now = 1000;

    public override void _Ready()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, "en");
        // one effectHit per job (skill ids 10100001 to 11199999), then a second one for the last two players
        var perJob = new SortedDictionary<uint, List<string>>();
        for (uint id = 10100001; id < 11200000; id++)
        {
            if (tables.Skills.GetSkillData(id) is not { } skill) continue;
            var level = skill.GetLevelData(1);
            if (level == null) continue;
            var list = perJob.TryGetValue(id / 100000, out var l) ? l : perJob[id / 100000] = new List<string>();
            foreach (var motion in level.Motions)
                foreach (var attack in motion.Attacks)
                    if (!string.IsNullOrEmpty(attack.EffectHit) && !list.Contains(attack.EffectHit)) list.Add(attack.EffectHit);
        }
        for (int k = 0; effects.Count < Players && k < 8; k++)
            foreach (var l in perJob.Values) if (k < l.Count && effects.Count < Players) effects.Add(l[k]);
        if (effects.Count < Players) { GD.PrintErr("hit effect crowd perf: FAIL no effects"); GetTree().Quit(1); return; }
        skills = new RegionSkills(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs));
        AddChild(skills);
        var cam = new Camera3D { Far = 100000, Fov = 50 };
        AddChild(cam);
        cam.LookAtFromPosition(new Vector3(0, 900, 1100), new Vector3(0, 100, 0));
        cam.Current = true;
        AddChild(new HitEffectCrowdPerfProbe { Bench = this, ProcessPriority = 2000 });
        for (int i = 0; i < Players; i++) GD.Print($"hit effect crowd perf: player {i} {effects[i]}");
    }

    public override void _Process(double delta)
    {
        if (skills == null) return;
        now += 1000 / 60;
        var p = Phases[phase];
        if (p.PerSecond == 0) return;
        for (int i = 0; i < Players; i++)
        {
            due[i] += p.PerSecond / 60f;
            if (due[i] < 1) continue;
            due[i] -= 1;
            if (p.Throttled && !throttle.TryPlay(1, effects[i], now, i == 0)) continue;
            skills.Insert(effects[i], new Xform(new Vec3(0, 0, 100), Xform.Identity.R, 1), true, i, i == 0 ? 1 : 3);
            plays++;
        }
    }

    static int Live(Node node)
    {
        int n = node is EffectInstance ? 1 : 0;
        for (int i = 0; i < node.GetChildCount(); i++) n += Live(node.GetChild(i));
        return n;
    }

    double At(double q) => frameMs[Math.Min(frameMs.Count - 1, (int)(frameMs.Count * q))];

    public void Frame()
    {
        frame++;
        if (frame == Settle)
        {
            GC.Collect(); GC.WaitForPendingFinalizers();
            plays = 0; live = 0; frameMs.Clear();
            EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0; EffectInstance.Count = true;
            bytes0 = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            return;
        }
        if (frame < Settle) return;
        frameMs.Add(sw.Elapsed.TotalMilliseconds);
        if (frameMs.Count == Window / 2) live = Live(this);
        sw.Restart();
        if (frameMs.Count < Window) return;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - bytes0;
        EffectInstance.Count = false;
        frameMs.Sort();
        GD.Print($"hit effect crowd perf: {Phases[phase].Name}: {plays * 60f / Window:0.0} plays/s, {live} live effects, frame median {At(0.5):0.000} "
            + $"p95 {At(0.95):0.000} p99 {At(0.99):0.000} ms (mean {frameMs.Average():0.000}), effects _Process "
            + $"{EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / Window:0.000} ms/frame, main thread {bytes / Window} B/frame");
        frame = 0;
        if (++phase < Phases.Length) return;
        phase = 0;
        GetTree().Quit(0);
    }
}

/// <summary>Times the bench's frames after every effect's step (priority 2000).</summary>
public partial class HitEffectCrowdPerfProbe : Node
{
    public HitEffectCrowdPerfCheck Bench;
    public override void _Process(double delta) => Bench.Frame();
}
