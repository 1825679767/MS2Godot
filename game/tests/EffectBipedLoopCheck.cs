using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_biped_loop.tscn, game data) of every bipedLoop nif part of the effect xmls
/// (EffectPart.LoopPeriod; CNifEffect::vfunc_9 @0x14154a7e0, nifeffectparam.cpp:831-843). Played as a kept effect
/// (RegionSkills) for five rounds of its duration, its meshes stand in each round where they stood in the first at the same
/// phase, those of a clamped controller that ended in the first round too, and systems that emitted in the first emit again.
/// Built as an item's hung model (EffectNif.Build) its controllers' player and its particles' clock wrap together. A looping
/// part without bipedLoop runs on. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectBipedLoopCheck : Node3D
{
    const int Steps = 24, Rounds = 5;
    int fails;
    void Want(bool ok, string what) { if (ok) return; fails++; if (fails < 40) GD.PrintErr("effect biped loop: FAIL " + what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (Exception e) { fails++; GD.PrintErr($"effect biped loop: FAIL {e}"); }
        GD.Print(fails == 0 ? "effect biped loop: PASS" : $"effect biped loop: FAIL ({fails})");
        GetTree().Quit(fails == 0 ? 0 : 1);
    }

    static void Collect<T>(Node n, List<T> into) where T : Node
    {
        if (n is T t) into.Add(t);
        for (int i = 0; i < n.GetChildCount(); i++) Collect(n.GetChild(i), into);
    }

    /// <summary>The places of the effect's own meshes; a hidden one's stands far away.</summary>
    static Transform3D[] Pose(List<MeshInstance3D> meshes)
    {
        var p = new Transform3D[meshes.Count];
        for (int i = 0; i < p.Length; i++) p[i] = meshes[i].Visible ? meshes[i].GlobalTransform : new Transform3D(Basis.Identity, new Vector3(1e6f, 0, 0));
        return p;
    }

    /// <summary>How far apart: units of the origin and hundredths of the axes' own length (some meshes stand at scale 200).</summary>
    static float Apart(in Transform3D a, in Transform3D b) =>
        a.Origin.DistanceTo(b.Origin) + 100 * (a.Basis.X.DistanceTo(b.Basis.X) + a.Basis.Y.DistanceTo(b.Basis.Y) + a.Basis.Z.DistanceTo(b.Basis.Z))
            / Math.Max(1e-3f, a.Basis.X.Length() + a.Basis.Y.Length() + a.Basis.Z.Length());

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = EffectTable.For(packs);
        var skills = new RegionSkills(packs, builder) { ProcessMode = ProcessModeEnum.Disabled };
        AddChild(skills);
        var rows = packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            .Select(e => e["effect/".Length..]).Select(x => (Xml: x, Parts: table.Get(x)))
            .Where(x => x.Parts != null && x.Parts.Any(p => p.LoopPeriod > 0)).ToList();
        int played = 0, moving = 0, emitting = 0, models = 0, wraps = 0;
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        foreach (var (xml, parts) in rows)
        {
            int h = skills.Spawn(xml, Xform.Identity, true, 0);
            var fxs = new List<EffectInstance>();
            Collect(skills, fxs);
            fxs.RemoveAll(f => f.IsQueuedForDeletion());
            foreach (var fx in fxs.Where(f => f.LoopPeriod > 0))
            {
                played++;
                if (fx.Delay > 0) fx._Process(fx.Delay + 1e-4);
                var meshes = new List<MeshInstance3D>();
                Collect(fx, meshes);
                var first = new Transform3D[Steps][];
                bool moves = false; int emitted = 0;
                double dt = fx.LoopPeriod / (double)Steps;
                fx._Process(dt / 2);
                for (int s = 0; s < Steps * Rounds; s++)
                {
                    int k = s % Steps, before = fx.ParticlesEmitted;
                    var pose = Pose(meshes);
                    if (s < Steps)
                    {
                        first[s] = pose;
                        for (int i = 0; s > 0 && i < pose.Length; i++) moves |= Apart(pose[i], first[0][i]) > 1f;
                    }
                    else
                    {
                        float worst = 0;
                        for (int i = 0; i < pose.Length; i++) worst = Math.Max(worst, Apart(pose[i], first[k][i]));
                        float phase = (k + 0.5f) * (float)dt;
                        if (worst > 1f || Math.Abs(fx.Clock - phase) > 0.01f)
                        {
                            Want(false, $"{xml}: round {s / Steps + 1} phase {phase:0.###}: a mesh {worst:0.#} off its place in the first round, clock {fx.Clock:0.###}");
                            break;
                        }
                    }
                    fx._Process(dt);
                    if (s < Steps) emitted += fx.ParticlesEmitted - before;
                }
                if (moves) moving++;
                if (emitted > 0) { emitting++; Want(fx.ParticlesEmitted > emitted, $"{xml}: {emitted} particles in the first round and none after"); }
                // the births of a step over the period's end: up to the last key and from the first one on (EmitterDef.Births). Only
                // for a part whose emitters are all keyed, never full and which refuse no birth (no mesh, a lifespan below 0)
                string nif = parts.FirstOrDefault(p => p.LoopPeriod == fx.LoopPeriod && parts.Count(q => q.LoopPeriod > 0) == 1)?.FilePath?.Replace('\\', '/').ToLowerInvariant();
                if (nif != null && packs.Exists("Resource/Model/Effect", nif))
                {
                    var systems = EffectScene.Load(NifFile.Load(spec, packs.Read("Resource/Model/Effect", nif))).Systems.Where(s => s.Emitters.Count > 0).ToList();
                    int Born(int s, double last, double cur) => systems[s].Emitters.Sum(e => e.Births(e.OnCtl.Local(last), e.OnCtl.Local(cur)));
                    bool keyed = systems.Count > 0 && systems.All(s => s.Emitters.All(e => e.OnKeys != null && !e.ManagerControlled && e.MeshNullShare == 0 && e.Lifespan >= e.LifespanVar / 2));
                    if (keyed)
                        foreach (double step in new[] { dt * 3, fx.LoopPeriod * 0.4, fx.LoopPeriod * 1.3 })
                        {
                            fx.Restart(0);
                            var made = new int[systems.Count];   // every birth since the start: below the system's size it was never full
                            float last; int count, born = 0;
                            for (int i = 0; ; i++)
                            {
                                bool over = fx.Clock + step >= fx.LoopPeriod || i == 40;
                                last = fx.Clock; count = fx.ParticlesEmitted;
                                fx._Process(step);
                                for (int s = 0; s < made.Length; s++) { int n = Born(s, last, fx.Clock); made[s] += n; if (over) born += n; }
                                if (over) break;
                            }
                            if (made.Where((n, s) => n >= systems[s].MaxParticles).Any()) continue;
                            if (born > 0) wraps++;
                            Want(fx.ParticlesEmitted - count == born, $"{xml}: a step over the end from {last:0.###} to {fx.Clock:0.###} of {fx.LoopPeriod} s {fx.ParticlesEmitted - count} particles, want {born}");
                        }
                }
            }
            skills.FadeOut(h, 0);
            foreach (var fx in fxs) if (IsInstanceValid(fx)) fx.Free();

            foreach (var part in parts.Where(p => p.LoopPeriod > 0 && !string.IsNullOrEmpty(p.FilePath)))
            {
                Node3D root;
                try { root = EffectNif.Build(builder, packs, part, 0); } catch (Exception e) { Want(false, $"{xml}: {e.Message}"); continue; }
                AddChild(root);
                var ps = root.GetNodeOrNull<EffectInstance>(EffectNif.ParticlesNode);
                Want(ps == null || ps.LoopPeriod == part.LoopPeriod, $"{xml}: the model's particles have the period {ps?.LoopPeriod}");
                if (root.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is { } player && player.HasAnimation("fx"))
                {
                    models++;
                    var clip = player.GetAnimation("fx");
                    Want(Math.Abs(clip.Length - part.LoopPeriod) < 1e-3 && clip.LoopMode == Animation.LoopModeEnum.Linear, $"{xml}: the model's clip runs {clip.Length} s, mode {clip.LoopMode}, want {part.LoopPeriod} s looping");
                    if (ps != null)
                    {
                        for (int i = 0; i < 90; i++) { player.Advance(part.LoopPeriod / 20.0); ps._Process(part.LoopPeriod / 20.0); }
                        double gap = Math.Abs(player.CurrentAnimationPosition - ps.Clock);
                        Want(Math.Min(gap, part.LoopPeriod - gap) < 0.01, $"{xml}: the model stands at {player.CurrentAnimationPosition:0.###}, its particles at {ps.Clock:0.###}");
                    }
                }
                root.Free();
            }
        }
        GD.Print($"effect biped loop: {rows.Count} xmls, {played} parts played, {moving} with meshes that move, {emitting} that emit, {wraps} steps over the end with births; {models} hung models with a clip");
        Want(played > 50 && moving > 20 && emitting > 10 && models > 30 && wraps > 5, "too few parts to tell");

        // a looping part without it runs on
        int ran = 0;
        foreach (var xml in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)).Select(e => e["effect/".Length..])
            .Where(x => table.Get(x) is { } l && l.Any(p => p.Type == "nif" && p.Loop && p.Duration is > 0 and < 5) && l.All(p => !p.BipedLoop && p.StartDelay == 0)).Take(12))
        {
            int o = skills.Spawn(xml, Xform.Identity, true, 0);
            var runs = new List<EffectInstance>();
            Collect(skills, runs);
            foreach (var fx in runs.Where(f => !f.IsQueuedForDeletion() && f.LoopPart))
            {
                for (int i = 0; i < 100; i++) fx._Process(0.1);
                if (fx.Clock > 9.9f) ran++;
            }
            skills.FadeOut(o, 0);
            foreach (var fx in runs) if (IsInstanceValid(fx)) fx.Free();
        }
        Want(ran > 5, $"{ran} looping parts without bipedLoop run on");
    }
}
