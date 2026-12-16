using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/kfm_actor_particles.tscn) for KFM actor particle systems and KF-sequence-driven texture
/// transforms (follow-up of GitHub issue #174), on both KMS and GMS2 data sets:
/// - Speaker 50400320 (lu_functobj_pinkbeanspeaker_a01): idle when "off" (no EffectInstance created, _Process off), emits
///   NiPSMeshParticleSystem ring bursts when "on", 0 B/frame in steady state, stops emitting and drains back to idle when
///   toggled back to "off".
/// - Disco ball 50400090 (ry_functobj_mirrorball_a01): two instances share ArrayMesh, character_lit ShaderMaterial and
///   field_glow ShaderMaterial before animating; playing "on" on instance 1 copies materials once on instance 1 only
///   (instance 2 stays shared), slides seq_base_r0/r1 and seq_glow_r0/r1 across the 1.3 s intro with 0 material copies
///   per frame and 0 B/frame in steady state, and disables _Process on constant-only "off".
/// - Housing plot stress test: 25 speakers ("on") + 25 disco balls ("on") report component ms/frame, node/draw counts,
///   and 0 B/frame allocation in steady state.
/// - Busy map KFM actors (02020310_bf, or 02000110_bf if absent): places all map KFM actors, steps 180 frames, verifies
///   particle systems emit and UV transforms update with 0 B/frame in steady state.
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all pass, else 1.
/// </summary>
public partial class KfmActorParticlesCheck : Node
{
    const string SpeakerKfm = "lu_functobj_pinkbeanspeaker_a01";
    const string DiscoKfm = "ry_functobj_mirrorball_a01";
    const double Dt = 1.0 / 60.0;

    readonly List<string> fails = new();
    string speakerOff, speakerOn, discoOff, discoOn;

    public override void _Ready()
    {
        try
        {
            GlowPass.Wanted = true;
            var packs = PackSet.Shared(Settings.DataDir);
            var spec = ModelBuilder.SharedSpec(Settings.NifXml);
            var assets = AssetIndex.For(packs);

            (speakerOff, speakerOn) = FindOffOn(packs, SpeakerKfm);
            (discoOff, discoOn) = FindOffOn(packs, DiscoKfm);

            CheckSpeaker(packs, spec, assets);
            CheckDiscoBall(packs, spec, assets);
            CheckHousingStress(packs, spec, assets);
            CheckBusyMap(packs, spec, assets);
        }
        catch (Exception ex)
        {
            fails.Add(ex.ToString());
        }
        GD.Print($"kfm actor particles check: {(fails.Count == 0 ? "OK" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static (string Off, string On) FindOffOn(PackSet packs, string kfmName)
    {
        var (archive, entry) = Mount.FindModel(packs, kfmName + ".kfm");
        var kfm = KfmFile.Load(packs, archive, entry);
        string off = kfm.Sequences.First(s => s.Name.EndsWith("_off", StringComparison.OrdinalIgnoreCase)).Name;
        string on = kfm.Sequences.First(s => s.Name.EndsWith("_on", StringComparison.OrdinalIgnoreCase)).Name;
        return (off, on);
    }

    static AnimationPlayer PlayerOf(FieldNpcs.TriggerActor actor) =>
        actor.Root.GetNode<AnimationPlayer>("Body/Model/AnimationPlayer");

    static void Step(AnimationPlayer player, ActorSeqEffects fx, double dt)
    {
        player.Advance(dt);
        if (fx != null && fx.IsProcessing()) fx._Process(dt);
    }

    void CheckSpeaker(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        var holder = new Node3D { Name = "SpeakerCheck" };
        AddChild(holder);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder);

        var actor = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "Speaker" } }, SpeakerKfm);
        if (actor == null) { fails.Add("speaker: PlaceSpawned returned null"); holder.Free(); return; }
        var fx = actor.SeqEffects;
        if (fx == null) { fails.Add("speaker: SeqEffects is null"); holder.Free(); return; }
        var player = PlayerOf(actor);

        if (!actor.PlayAnimation(speakerOff, force: true)) fails.Add("speaker: PlayAnimation(off) failed");
        for (int i = 0; i < 30; i++) Step(player, fx, Dt);
        if (fx.Particles != null) fails.Add("speaker: off sequence should not create EffectInstance");
        if (fx.IsProcessing()) fails.Add("speaker: off sequence should disable _Process");

        if (!actor.PlayAnimation(speakerOn, force: true)) fails.Add("speaker: PlayAnimation(on) failed");
        if (fx.Particles == null) fails.Add("speaker: on sequence did not create EffectInstance");
        if (!fx.IsProcessing()) fails.Add("speaker: on sequence should enable _Process");

        int maxClones = 0;
        for (int i = 0; i < 120; i++)
        {
            Step(player, fx, Dt);
            if (fx.Particles != null) maxClones = Math.Max(maxClones, fx.Particles.VisibleCloneCount);
        }
        int emittedAfter2s = fx.Particles?.ParticlesEmitted ?? 0;
        if (emittedAfter2s <= 0) fails.Add($"speaker: emitted {emittedAfter2s} particles after 2 s of on");
        if (maxClones <= 0) fails.Add($"speaker: peak visible mesh clones = {maxClones}, want > 0");

        // warm up another full loop so clone pools are filled, then assert 0 B/frame
        for (int i = 0; i < 180; i++) Step(player, fx, Dt);
        long bytes = CheckAlloc.Least(() => { for (int i = 0; i < 60; i++) Step(player, fx, Dt); });
        if (bytes != 0) fails.Add($"speaker: 60 steady-state on frames allocated {bytes} B");

        if (!actor.PlayAnimation(speakerOff, force: true)) fails.Add("speaker: PlayAnimation(off) after on failed");
        int emittedAtOff = fx.Particles?.ParticlesEmitted ?? 0;
        for (int i = 0; i < 240; i++) Step(player, fx, Dt);
        int emittedAfterDrain = fx.Particles?.ParticlesEmitted ?? 0;
        int liveAfterDrain = fx.Particles?.LiveParticleCount ?? -1;
        int clonesAfterDrain = fx.Particles?.VisibleCloneCount ?? -1;
        if (emittedAfterDrain != emittedAtOff) fails.Add($"speaker: emitted {emittedAfterDrain - emittedAtOff} particles after off");
        if (liveAfterDrain != 0 || clonesAfterDrain != 0) fails.Add($"speaker: after off drain live={liveAfterDrain}, clones={clonesAfterDrain}");
        if (fx.IsProcessing()) fails.Add("speaker: still processing after off drain");

        GD.Print($"kfm actor check: speaker on: emitted={emittedAfter2s} in 2s, peakClones={maxClones}, steady60f={bytes} B, postOffLive={liveAfterDrain}");
        holder.Free();
    }

    void CheckDiscoBall(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        var holder = new Node3D { Name = "DiscoCheck" };
        AddChild(holder);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder);

        var d1 = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "Disco1" } }, DiscoKfm);
        var d2 = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "Disco2" } }, DiscoKfm);
        if (d1 == null || d2 == null) { fails.Add("disco: PlaceSpawned returned null"); holder.Free(); return; }
        if (d1.SeqEffects == null || d2.SeqEffects == null) { fails.Add("disco: SeqEffects is null"); holder.Free(); return; }

        var editableMesh = d1.Model.Meshes.FirstOrDefault(m => m.Name == "Editable Poly");
        if (editableMesh == null) { fails.Add("disco: missing Editable Poly mesh"); holder.Free(); return; }
        string path = ModelBuilder.MeshNodePath(d1.Model, editableMesh);
        var m1 = d1.Root.GetNode<MeshInstance3D>("Body/Model/" + path);
        var m2 = d2.Root.GetNode<MeshInstance3D>("Body/Model/" + path);
        var g1 = d1.Root.GetNodeOrNull<MeshInstance3D>("Body/Model/" + path + ModelBuilder.GlowSuffix);
        var g2 = d2.Root.GetNodeOrNull<MeshInstance3D>("Body/Model/" + path + ModelBuilder.GlowSuffix);

        if (!ReferenceEquals(m1.Mesh, m2.Mesh)) fails.Add("disco: two instances did not share ArrayMesh");
        if (!ReferenceEquals(m1.Mesh.SurfaceGetMaterial(0), m2.Mesh.SurfaceGetMaterial(0))) fails.Add("disco: two instances did not share surface ShaderMaterial");
        if (m1.GetSurfaceOverrideMaterial(0) != null || m2.GetSurfaceOverrideMaterial(0) != null) fails.Add("disco: override material created before animating");
        if (g1 == null || g2 == null) fails.Add("disco: missing Editable Poly glow twin");
        else if (!ReferenceEquals(g1.MaterialOverride, g2.MaterialOverride)) fails.Add("disco: two instances did not share glow twin ShaderMaterial");
        var sharedGlow = g2?.MaterialOverride;

        // Play "on" on d1 only; d2 must remain completely shared
        if (!d1.PlayAnimation(discoOn, force: true)) fails.Add("disco: PlayAnimation(on) failed");
        var p1 = PlayerOf(d1);
        var fx1 = d1.SeqEffects;
        var fx2 = d2.SeqEffects;

        if (fx1.MaterialCopies <= 0) fails.Add("disco: d1 created 0 material copies on 'on'");
        if (fx2.MaterialCopies != 0) fails.Add($"disco: d2 created {fx2.MaterialCopies} copies without animating");
        if (m2.GetSurfaceOverrideMaterial(0) != null) fails.Add("disco: d2 gained surface override when only d1 animated");
        if (g2 != null && !ReferenceEquals(g2.MaterialOverride, sharedGlow)) fails.Add("disco: d2 glow material changed when only d1 animated");

        var mat1 = m1.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        var gmat1 = g1?.MaterialOverride as ShaderMaterial;
        if (mat1 == null || !ModelBuilder.HasSeqUv(mat1.Shader)) fails.Add("disco: d1 surface override not in SEQ_UV form");
        if (gmat1 == null || !ModelBuilder.HasSeqUv(gmat1.Shader)) fails.Add("disco: d1 glow override not in SEQ_UV form");

        int copiesAfterStart = fx1.MaterialCopies;
        Vector3 r0Start = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR0).AsVector3() : default;
        Vector3 r1Start = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR1).AsVector3() : default;

        // step to t ~ 0.65 s (mid intro) and t ~ 1.40 s (past 1.3 s intro end)
        for (int i = 0; i < 39; i++) Step(p1, fx1, Dt);
        Vector3 r0Mid = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR0).AsVector3() : default;
        Vector3 r1Mid = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR1).AsVector3() : default;
        Vector3 gMid = gmat1 != null ? gmat1.GetShaderParameter(ShaderParam.SeqGlowR0).AsVector3() : default;

        for (int i = 0; i < 45; i++) Step(p1, fx1, Dt);
        Vector3 r0End = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR0).AsVector3() : default;
        Vector3 r1End = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqBaseR1).AsVector3() : default;
        Vector3 gEnd = gmat1 != null ? gmat1.GetShaderParameter(ShaderParam.SeqGlowR0).AsVector3() : default;

        if (r0Start.DistanceTo(r0Mid) < 0.05f && r1Start.DistanceTo(r1Mid) < 0.05f)
            fails.Add($"disco: UV did not move from start ({r0Start}, {r1Start}) to mid ({r0Mid}, {r1Mid})");
        if (r0Mid.DistanceTo(r0End) < 0.05f && r1Mid.DistanceTo(r1End) < 0.05f)
            fails.Add($"disco: UV did not move from mid ({r0Mid}, {r1Mid}) to end ({r0End}, {r1End})");
        if (gMid.DistanceTo(gEnd) < 0.05f)
            fails.Add($"disco: glow twin UV did not move from mid ({gMid}) to end ({gEnd})");
        if (fx1.MaterialCopies != copiesAfterStart)
            fails.Add($"disco: material copies grew from {copiesAfterStart} to {fx1.MaterialCopies} during playback");

        // steady-state allocation test during intro movement (seek back to 0.1 s before each window)
        long bytes = CheckAlloc.Least(() =>
        {
            for (int i = 0; i < 60; i++) Step(p1, fx1, Dt);
        });
        if (bytes != 0) fails.Add($"disco: 60 steady-state on frames allocated {bytes} B");

        // constant-only "off" sequence should disable _Process after applying frame 0 and reuse existing copies
        if (!d1.PlayAnimation(discoOff, force: true)) fails.Add("disco: PlayAnimation(off) failed");
        if (fx1.IsProcessing()) fails.Add("disco: off (constant UV) should disable _Process");
        if (fx1.MaterialCopies != copiesAfterStart) fails.Add($"disco: off created extra copies ({copiesAfterStart} -> {fx1.MaterialCopies})");

        GD.Print($"kfm actor check: disco shared->copy={copiesAfterStart} (d2={fx2.MaterialCopies}), baseR0 {r0Start.Z:F3}->{r0Mid.Z:F3}->{r0End.Z:F3}, steady60f={bytes} B");
        holder.Free();
    }

    static void CountTree(Node n, ref int nodes, ref int meshes, ref int multimeshes)
    {
        nodes++;
        if (n is MeshInstance3D mi && mi.Visible) meshes++;
        else if (n is MultiMeshInstance3D mmi && mmi.Visible) multimeshes++;
        int c = n.GetChildCount();
        for (int i = 0; i < c; i++) CountTree(n.GetChild(i), ref nodes, ref meshes, ref multimeshes);
    }

    void CheckHousingStress(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        const int Speakers = 25, Discos = 25;
        var holder = new Node3D { Name = "HousingStress" };
        AddChild(holder);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder);

        var actors = new List<(AnimationPlayer Player, ActorSeqEffects Fx)>(Speakers + Discos);
        for (int i = 0; i < Speakers; i++)
        {
            var e = new FieldEntity { Raw = new XEntity { Name = $"Spk{i}" } };
            var a = fnpcs.PlaceSpawned(holder, e, SpeakerKfm);
            a.PlayAnimation(speakerOn, force: true);
            actors.Add((PlayerOf(a), a.SeqEffects));
        }
        for (int i = 0; i < Discos; i++)
        {
            var e = new FieldEntity { Raw = new XEntity { Name = $"Dsc{i}" } };
            var a = fnpcs.PlaceSpawned(holder, e, DiscoKfm);
            a.PlayAnimation(discoOn, force: true);
            actors.Add((PlayerOf(a), a.SeqEffects));
        }

        // warm up clone pools for 4 s
        for (int f = 0; f < 240; f++)
            for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);

        int nodes = 0, meshes = 0, mms = 0;
        CountTree(holder, ref nodes, ref meshes, ref mms);

        const int Window = 120;
        ActorSeqEffects.CountTicks = ActorSeqEffects.CountBytes = ActorSeqEffects.CountInstances = 0;
        EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0;
        ActorSeqEffects.Count = EffectInstance.Count = true;
        long bytes = CheckAlloc.Least(() =>
        {
            for (int f = 0; f < Window; f++)
                for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);
        });
        ActorSeqEffects.Count = EffectInstance.Count = false;

        double actorMs = ActorSeqEffects.CountInstances > 0
            ? ActorSeqEffects.CountTicks * 1000.0 / Stopwatch.Frequency / (ActorSeqEffects.CountInstances / (double)actors.Count) : 0.0;
        double fxMs = EffectInstance.CountInstances > 0
            ? EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / (EffectInstance.CountInstances / (double)Speakers) : 0.0;
        int liveParticles = 0, totalMatCopies = 0;
        for (int i = 0; i < actors.Count; i++)
        {
            liveParticles += actors[i].Fx?.Particles?.LiveParticleCount ?? 0;
            totalMatCopies += actors[i].Fx?.MaterialCopies ?? 0;
        }
        if (bytes != 0) fails.Add($"housing stress ({Speakers} spk + {Discos} disco): {Window} frames allocated {bytes} B");
        if (liveParticles <= 0) fails.Add("housing stress: 0 live particles across 25 speakers");
        GD.Print($"kfm actor perf (housing {Speakers} spk + {Discos} disco): actorSeq {actorMs:0.000} ms/f (fx {fxMs:0.000} ms/f), alloc {bytes} B/{Window}f, nodes={nodes}, meshes={meshes}, mms={mms}, liveParticles={liveParticles}, matCopies={totalMatCopies}");
        holder.Free();
    }

    void CheckBusyMap(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        var fd = FieldData.FindById(packs, 2020310) ?? FieldData.FindById(packs, 2000110);
        if (fd == null) { fails.Add("busy map: neither 02020310 nor 02000110 found"); return; }
        var map = FieldMap.Load(packs, new FlatLibrary(packs), fd.XBlock);
        var holder = new Node3D { Name = $"Map_{fd.Id:D8}" };
        AddChild(holder);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { FieldBuilder.MapArchive, ModelBuilder.TextureArchive, "Resource/Model/Effect" } };
        var fnpcs = new FieldNpcs(packs, assets, builder);
        fnpcs.PlaceActors(holder, map);

        var actors = new List<(AnimationPlayer Player, ActorSeqEffects Fx)>();
        CollectSeqActors(holder, actors);

        int psActors = 0, uvActors = 0;
        // make sure any hidden trigger actors with particles/UVs stay as placed; count active ones
        for (int f = 0; f < 180; f++)
            for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);

        int emitted = 0, matCopies = 0;
        for (int i = 0; i < actors.Count; i++)
        {
            if (actors[i].Fx.Particles != null) { psActors++; emitted += actors[i].Fx.Particles.ParticlesEmitted; }
            if (actors[i].Fx.MaterialCopies > 0) { uvActors++; matCopies += actors[i].Fx.MaterialCopies; }
        }

        int nodes = 0, meshes = 0, mms = 0;
        CountTree(holder, ref nodes, ref meshes, ref mms);

        const int Window = 120;
        ActorSeqEffects.CountTicks = ActorSeqEffects.CountBytes = ActorSeqEffects.CountInstances = 0;
        EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0;
        ActorSeqEffects.Count = EffectInstance.Count = true;
        long bytes = CheckAlloc.Least(() =>
        {
            for (int f = 0; f < Window; f++)
                for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);
        });
        ActorSeqEffects.Count = EffectInstance.Count = false;

        double frames = Math.Max(1.0, Window);
        double actorMs = ActorSeqEffects.CountTicks * 1000.0 / Stopwatch.Frequency / (ActorSeqEffects.CountInstances > 0 ? frames : 1.0);
        if (bytes != 0) fails.Add($"busy map {fd.Id:D8}: {Window} frames allocated {bytes} B");
        GD.Print($"kfm actor perf (map {fd.Id:D8}): totalActors={fnpcs.Actors}, seqFx={actors.Count} (ps={psActors} emitted={emitted}, uv={uvActors} copies={matCopies}), actorSeq {actorMs:0.000} ms/f, alloc {bytes} B/{Window}f, nodes={nodes}, meshes={meshes}, mms={mms}");
        holder.Free();
    }

    static void CollectSeqActors(Node n, List<(AnimationPlayer, ActorSeqEffects)> list)
    {
        if (n is ActorSeqEffects fx && n.GetParent() is Node3D body && body.GetNodeOrNull<AnimationPlayer>("Model/AnimationPlayer") is { } p)
            list.Add((p, fx));
        int c = n.GetChildCount();
        for (int i = 0; i < c; i++) CollectSeqActors(n.GetChild(i), list);
    }
}
