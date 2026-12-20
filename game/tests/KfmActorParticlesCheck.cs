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
/// - Actor end: freeing a disco ball's ActorSeqEffects puts the build's glow and surface materials back; on a fadable
///   character-material mesh with a glow twin the same holds outside a fade and under a running NodeFade (the build's glow
///   material is kept for the restore, which puts it back).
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
            CheckReleaseRestore(packs, spec, assets);
            CheckReleaseRestoreFaded(packs, spec, false);
            CheckReleaseRestoreFaded(packs, spec, true);
            CheckOffscreenCulling(packs, spec, assets);
            CheckMaterialDisposal(packs, spec, assets);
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
        var sharedBase = m1.Mesh.SurfaceGetMaterial(0) as ShaderMaterial;
        var sharedGlow = g2?.MaterialOverride;
        if (!ModelBuilder.MapUv(editableMesh)) fails.Add("disco: Editable Poly should use MAP_UV form");
        if (sharedBase == null || !sharedBase.GetShaderParameter("has_detail").AsBool() || sharedBase.GetShaderParameter("detail_tex").AsGodotObject() == null)
            fails.Add("disco: Editable Poly shared material missing MAP_UV detail map");

        var p1 = PlayerOf(d1);
        var fx1 = d1.SeqEffects;
        var fx2 = d2.SeqEffects;

        // "off" holds constant ROT=pi/2 matching Editable Poly's static DrawnTransform -> 0 copies, _Process stays off
        if (!d1.PlayAnimation(discoOff, force: true)) fails.Add("disco: initial PlayAnimation(off) failed");
        if (fx1.MaterialCopies != 0) fails.Add($"disco: static-matching off created {fx1.MaterialCopies} copies, want 0");
        if (m1.GetSurfaceOverrideMaterial(0) != null) fails.Add("disco: static-matching off created surface override");
        if (fx1.IsProcessing()) fails.Add("disco: static-matching off enabled _Process");

        // Play "on" on d1 only; d2 must remain completely shared
        if (!d1.PlayAnimation(discoOn, force: true)) fails.Add("disco: PlayAnimation(on) failed");

        if (fx1.MaterialCopies <= 0) fails.Add("disco: d1 created 0 material copies on 'on'");
        if (fx2.MaterialCopies != 0) fails.Add($"disco: d2 created {fx2.MaterialCopies} copies without animating");
        if (m2.GetSurfaceOverrideMaterial(0) != null) fails.Add("disco: d2 gained surface override when only d1 animated");
        if (g2 != null && !ReferenceEquals(g2.MaterialOverride, sharedGlow)) fails.Add("disco: d2 glow material changed when only d1 animated");

        var mat1 = m1.GetSurfaceOverrideMaterial(0) as ShaderMaterial;
        var gmat1 = g1?.MaterialOverride as ShaderMaterial;
        if (mat1 == null || !ModelBuilder.HasSeqUv(mat1.Shader)) fails.Add("disco: d1 surface override not in SEQ_UV form");
        if (mat1 != null && !mat1.Shader.Code.Contains("#define MAP_UV", StringComparison.Ordinal))
            fails.Add("disco: d1 surface override lost MAP_UV define when promoted to SEQ_UV");
        if (mat1 != null && (!mat1.GetShaderParameter("has_detail").AsBool() || mat1.GetShaderParameter("detail_tex").AsGodotObject() == null))
            fails.Add("disco: d1 surface override lost MAP_UV detail map");
        int mask1 = mat1 != null ? mat1.GetShaderParameter(ShaderParam.SeqUvMask).AsInt32() : 0;
        if (mask1 != 3) fails.Add($"disco: Editable Poly seq_uv_mask={mask1}, want 3 (base+glow animated, detail static via MAP_UV)");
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

        // Mid-playback replacement (e.g. UseInstanceParams / NodeFade / TextureOverrideEffect) followed by a 1-map update
        // must preserve both active seq_uv_mask bits (base + glow = 3) on both mesh and glow twin instead of writing a partial mask.
        using (var replacedM1 = MaterialCopy.Of((ShaderMaterial)m1.GetSurfaceOverrideMaterial(0)))
        using (var replacedG1 = g1 != null ? MaterialCopy.Of((ShaderMaterial)g1.MaterialOverride) : null)
        {
            m1.SetSurfaceOverrideMaterial(0, replacedM1);
            if (g1 != null) g1.MaterialOverride = replacedG1;
            var baseOnly = new KfAnimation { Name = "BaseOnly", Duration = 1.0 };
            baseOnly.TextureTransforms.Add(new KfTextureTransform { Node = "Editable Poly", Map = 0, Operation = 0, Curve = t => 0.35 + 0.5 * t });
            StringName baseOnlyName = "BaseOnly";
            fx1.Register(baseOnlyName, baseOnly);
            fx1.NotifyPlay(baseOnlyName, forceRestart: true);
        }
        int meshMaskAfterSwap = (m1.GetSurfaceOverrideMaterial(0) as ShaderMaterial)?.GetShaderParameter(ShaderParam.SeqUvMask).AsInt32() ?? 0;
        int glowMaskAfterSwap = (g1?.MaterialOverride as ShaderMaterial)?.GetShaderParameter(ShaderParam.SeqUvMask).AsInt32() ?? 0;
        if (meshMaskAfterSwap != 3) fails.Add($"disco: mid-playback material replacement dropped mesh seq_uv_mask to {meshMaskAfterSwap}, want 3");
        if (g1 != null && glowMaskAfterSwap != 3) fails.Add($"disco: mid-playback material replacement dropped glow seq_uv_mask to {glowMaskAfterSwap}, want 3");

        GD.Print($"kfm actor check: disco shared->copy={copiesAfterStart} (d2={fx2.MaterialCopies}, mask={mask1}, postSwapMask={meshMaskAfterSwap}/{glowMaskAfterSwap}), baseR0 {r0Start.Z:F3}->{r0Mid.Z:F3}->{r0End.Z:F3}, steady60f={bytes} B");
        // the replacements the copies were made from are disposed above: the actor's end must not put a disposed material back
        fx1.Free();
        if (m1.GetSurfaceOverrideMaterial(0) != null || (g1 != null && g1.MaterialOverride != null))
            fails.Add("disco: the actor's end put back a material its writer had disposed (or left its own copy on)");
        holder.Free();
    }

    /// <summary>ActorSeqEffects' end (its node freed, Release) puts the build's materials back on a disco ball's Editable Poly
    /// and its glow twin, not null (a twin without its override draws the mesh's own material in the glow pass).</summary>
    // the disco's glow map and the archives its load looked textures up in, for the fadable fixture below
    string discoGlow;
    string[] discoArchives;

    void CheckReleaseRestore(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        const string tag = "release";
        var holder = new Node3D { Name = "ReleaseCheck" };
        AddChild(holder);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder);
        var d = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "ReleaseDisco" } }, DiscoKfm);
        var editable = d?.Model.Meshes.FirstOrDefault(m => m.Name == "Editable Poly");
        if (d?.SeqEffects == null || editable == null) { fails.Add($"{tag}: no disco with SeqEffects and Editable Poly"); holder.Free(); return; }
        string path = ModelBuilder.MeshNodePath(d.Model, editable);
        var m = d.Root.GetNode<MeshInstance3D>("Body/Model/" + path);
        var g = d.Root.GetNodeOrNull<MeshInstance3D>("Body/Model/" + path + ModelBuilder.GlowSuffix);
        var p = PlayerOf(d);
        editable.Textures.TryGetValue("glow", out discoGlow);
        discoArchives = builder.TextureArchives;
        ReleaseCase(tag, d.Root, m, g, d.SeqEffects, () => d.PlayAnimation(discoOn, force: true), fx => Step(p, fx, Dt), false);
        holder.Free();
    }

    /// <summary>The same end under a running NodeFade, on a mesh the fade walk takes (a character-material mesh with a glow
    /// twin and a KF texture transform, the shape a fading actor has; the disco's Editable Poly is not a character material,
    /// so no fade takes it): the build's glow material is kept for the restore, the twin draws a fade copy of it meanwhile,
    /// and the restore puts it back. Outside a fade too, so both paths run on one fixture.</summary>
    void CheckReleaseRestoreFaded(PackSet packs, Ms2.Formats.Nif.NifSpec spec, bool faded)
    {
        if (discoGlow == null) { fails.Add("release: the disco's Editable Poly has no glow map for the fadable fixture"); return; }
        string tag = faded ? "release under a fade" : "release (fadable mesh)";
        var mesh = new ModelMesh
        {
            Name = "SeqQuad", FileName = "SeqQuad", Material = "MS2CharacterMaterial", HasSeqUv = true,
            Positions = new[] { -1f, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0 }, Normals = new[] { 0f, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 },
            Indices = new[] { 0, 1, 2, 0, 2, 3 }, Ambient = new float[] { 0, 0, 0 }, Diffuse = new float[] { 0, 0, 0 }, Emissive = new float[] { 1, 1, 1 },
        };
        mesh.Textures["glow"] = discoGlow;
        var md = new ModelData { RootLocal = Xform.Identity };
        md.Meshes.Add(mesh);
        var mb = new ModelBuilder(spec, packs) { TextureArchives = discoArchives };
        var root = mb.Build(md, "seqrelease");
        AddChild(root);
        ModelBuilder.WarmInstanceForms();
        var skel = root.GetNode("Model/" + ModelBuilder.SkeletonName);
        var m = skel.GetNode<MeshInstance3D>("SeqQuad");
        var g = skel.GetNodeOrNull<MeshInstance3D>("SeqQuad" + ModelBuilder.GlowSuffix);
        if (!m.HasMeta(NodeFade.Meta) || g == null || NodeFade.TwinOf(m) != g)
        {
            fails.Add($"{tag}: the fixture mesh is not fadable or has no linked glow twin (marked {m.HasMeta(NodeFade.Meta)}, twin {g != null}, linked {g != null && NodeFade.TwinOf(m) == g})");
            RemoveChild(root); root.Free(); return;
        }
        var fx = new ActorSeqEffects();
        root.AddChild(fx);
        fx.Init(root, root, md, null, null, mb, 0);
        var kf = new KfAnimation { Name = "SeqOn", Duration = 2.0 };
        kf.TextureTransforms.Add(new KfTextureTransform { Node = "SeqQuad", Map = 0, Operation = 0, Curve = t => 0.35 + 0.5 * t });
        kf.TextureTransforms.Add(new KfTextureTransform { Node = "SeqQuad", Map = 4, Operation = 0, Curve = t => 0.35 + 0.5 * t });
        StringName seqOn = "SeqOn";
        fx.Register(seqOn, kf);
        ReleaseCase(tag, root, m, g, fx, () => { fx.NotifyPlay(seqOn, forceRestart: true); return true; },
            a => { if (a.IsProcessing()) a._Process(Dt); }, faded);
        RemoveChild(root);
        root.Free();
    }

    /// <summary>Plays a SEQ_UV sequence on <paramref name="m"/> and its twin <paramref name="g"/>, optionally fades the actor to
    /// half, frees the ActorSeqEffects and checks that the twin and the mesh are back on the build's materials.</summary>
    void ReleaseCase(string tag, Node root, MeshInstance3D m, MeshInstance3D g, ActorSeqEffects fx, Func<bool> play, Action<ActorSeqEffects> step, bool faded)
    {
        var own = g?.MaterialOverride as ShaderMaterial;
        if (g == null || own == null) { fails.Add($"{tag}: the glow twin has no build material"); return; }
        var meshOwn = m.GetSurfaceOverrideMaterial(0);
        if (!play()) fails.Add($"{tag}: the sequence did not play");
        for (int i = 0; i < 5; i++) step(fx);
        var seqGlow = NodeFade.GlowBase(g);
        if (seqGlow == null || seqGlow == own || !ModelBuilder.HasSeqUv(seqGlow.Shader)) fails.Add($"{tag}: the sequence did not put a SEQ_UV glow copy on the twin");
        if (faded)
        {
            NodeFade.Set(root, 0.5f, false);
            if (NodeFade.GlowFadeCopy(g) is not { } fc || g.MaterialOverride != fc || NodeFade.GlowBase(g) != seqGlow)
                fails.Add($"{tag}: the twin does not draw the fade's copy of its SEQ_UV copy before the end");
        }
        fx.Free();
        if (faded)
        {
            var fc = NodeFade.GlowFadeCopy(g);
            if (NodeFade.GlowBase(g) != own || fc == null || g.MaterialOverride != fc || ModelBuilder.HasSeqUv(fc.Shader))
                fails.Add($"{tag}: mid-fade the twin's kept material is not the build's ({NodeFade.GlowBase(g)?.Shader?.ResourcePath ?? "null"}) or it does not draw a fade copy of it");
            NodeFade.Set(root, 1f, true);
        }
        if (g.MaterialOverride != own)
            fails.Add($"{tag}: the glow twin's material after the actor's end is {(g.MaterialOverride == null ? "null" : (g.MaterialOverride as ShaderMaterial)?.Shader?.ResourcePath)}, not the build's");
        if (m.GetSurfaceOverrideMaterial(0) != meshOwn || m.MaterialOverride != null)
            fails.Add($"{tag}: the mesh's surface material after the actor's end is not the build's");
        GD.Print($"kfm actor check: {tag}: twin back on the build's glow material {g.MaterialOverride == own}");
    }

    void CheckOffscreenCulling(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        var holder = new Node3D { Name = "OffscreenCheck" };
        AddChild(holder);
        var cam = new Camera3D { Name = "TestCam", Near = 1f, Far = 20000f };
        holder.AddChild(cam);
        cam.MakeCurrent();
        cam.LookAtFromPosition(new Vector3(0, 100, 600), Vector3.Zero, Vector3.Up);
        ActorSeqEffects.InvalidateViewCache();

        var gate = new OffscreenAnimation();
        holder.AddChild(gate);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder) { Gate = gate };

        var spk = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "CullSpeaker" } }, SpeakerKfm);
        var dsc = fnpcs.PlaceSpawned(holder, new FieldEntity { Raw = new XEntity { Name = "CullDisco" } }, DiscoKfm);
        if (spk == null || dsc == null) { fails.Add("offscreen: PlaceSpawned returned null"); holder.Free(); return; }
        var pSpk = PlayerOf(spk);
        var pDsc = PlayerOf(dsc);
        var fxSpk = spk.SeqEffects;
        var fxDsc = dsc.SeqEffects;

        // ActorSeqEffects must not hook AnimationStarted permanently so OffscreenAnimation registers both actors
        if (!gate.Has(pSpk)) fails.Add("offscreen: OffscreenAnimation rejected speaker AnimationPlayer");
        if (!gate.Has(pDsc)) fails.Add("offscreen: OffscreenAnimation rejected disco AnimationPlayer");

        spk.PlayAnimation(speakerOn, force: true);
        dsc.PlayAnimation(discoOn, force: true);

        // On-screen: both active and speaker emits
        for (int i = 0; i < 60; i++) { Step(pSpk, fxSpk, Dt); Step(pDsc, fxDsc, Dt); }
        int emittedOnScreen = fxSpk.Particles?.ParticlesEmitted ?? 0;
        if (fxSpk.WasOffscreen || fxDsc.WasOffscreen) fails.Add("offscreen: actors marked off-screen while camera looks at them");
        if (emittedOnScreen <= 0) fails.Add("offscreen: speaker emitted 0 particles while on-screen");

        // Turn camera far away: OffscreenAnimation pauses both players and ActorSeqEffects culls both
        cam.LookAtFromPosition(new Vector3(0, 100, 5000), new Vector3(0, 100, 6000), Vector3.Up);
        ActorSeqEffects.InvalidateViewCache();
        gate._Process(Dt);
        if (!gate.IsPaused(pSpk)) fails.Add("offscreen: OffscreenAnimation did not pause speaker off-screen");
        if (!gate.IsPaused(pDsc)) fails.Add("offscreen: OffscreenAnimation did not pause disco off-screen");

        // Even if players advance directly (e.g. Gate disabled), ActorSeqEffects must still cull off-screen
        long offBytes = CheckAlloc.Least(() =>
        {
            for (int i = 0; i < 60; i++)
            {
                Step(pSpk, fxSpk, Dt);
                Step(pDsc, fxDsc, Dt);
            }
        });
        int emittedAfterOff = fxSpk.Particles?.ParticlesEmitted ?? 0;
        if (!fxSpk.WasOffscreen || !fxDsc.WasOffscreen) fails.Add("offscreen: actors were not culled while camera looked away");
        if (emittedAfterOff != emittedOnScreen) fails.Add($"offscreen: speaker emitted {emittedAfterOff - emittedOnScreen} particles while off-screen");
        if (offBytes != 0) fails.Add($"offscreen: 60 culled frames allocated {offBytes} B");

        // Pan camera back in: must sync clock without dumping a backlog burst on re-entry, then resume normally
        cam.LookAtFromPosition(new Vector3(0, 100, 600), Vector3.Zero, Vector3.Up);
        ActorSeqEffects.InvalidateViewCache();
        gate._Process(Dt);
        Step(pSpk, fxSpk, Dt);
        Step(pDsc, fxDsc, Dt);
        int burstOnReentry = (fxSpk.Particles?.ParticlesEmitted ?? 0) - emittedAfterOff;
        if (fxSpk.WasOffscreen || fxDsc.WasOffscreen) fails.Add("offscreen: actors stayed culled after camera panned back");
        if (burstOnReentry > 4) fails.Add($"offscreen: re-entry dumped backlog burst of {burstOnReentry} particles in 1 frame");

        for (int i = 0; i < 60; i++) Step(pSpk, fxSpk, Dt);
        int emittedAfterReturn = fxSpk.Particles?.ParticlesEmitted ?? 0;
        if (emittedAfterReturn <= emittedAfterOff) fails.Add("offscreen: speaker failed to resume emitting after returning on-screen");

        GD.Print($"kfm actor check: offscreen gate=(spk:{gate.Has(pSpk)},dsc:{gate.Has(pDsc)}), offEmitted={emittedAfterOff - emittedOnScreen}, reentry1f={burstOnReentry}, resumed={emittedAfterReturn - emittedAfterOff}, offAlloc={offBytes} B");
        holder.Free();
        ActorSeqEffects.InvalidateViewCache();
    }

    void CheckMaterialDisposal(PackSet packs, Ms2.Formats.Nif.NifSpec spec, AssetIndex assets)
    {
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive } };
        var fnpcs = new FieldNpcs(packs, assets, builder);

        void RunCycle(bool animate)
        {
            var h = new Node3D { Name = "Cycle" };
            AddChild(h);
            var spk = fnpcs.PlaceSpawned(h, new FieldEntity { Raw = new XEntity { Name = "Spk" } }, SpeakerKfm);
            var dsc = fnpcs.PlaceSpawned(h, new FieldEntity { Raw = new XEntity { Name = "Dsc" } }, DiscoKfm);
            if (animate)
            {
                spk.PlayAnimation(speakerOn, force: true);
                dsc.PlayAnimation(discoOn, force: true);
                var pSpk = PlayerOf(spk);
                var pDsc = PlayerOf(dsc);
                for (int f = 0; f < 20; f++) { Step(pSpk, spk.SeqEffects, Dt); Step(pDsc, dsc.SeqEffects, Dt); }
            }
            h.Free();
        }

        static void DrainGc()
        {
            // Multi-pass GC drains two-stage GodotSharp finalizers (e.g. Variant metadata -> RefCounted)
            for (int g = 0; g < 3; g++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            GC.Collect();
        }

        // Warm up model/clip/shader/texture caches before sampling ObjectCount
        for (int i = 0; i < 2; i++) RunCycle(true);
        DrainGc();

        const int Cycles = 20;
        // Baseline: 20 idle place/remove cycles (0 ActorSeqEffects material copies)
        long idleStart = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        for (int i = 0; i < Cycles; i++) RunCycle(false);
        long idlePreGc = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - idleStart;
        DrainGc();
        long idlePostGc = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - idleStart;

        // Animated: 20 place/on/step/remove cycles (60 ShaderMaterial copies + 20 EffectInstances)
        long onStart = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
        long onNodesStart = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        for (int i = 0; i < Cycles; i++) RunCycle(true);
        long onPreGc = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - onStart;
        long onNodesDelta = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount) - onNodesStart;
        DrainGc();
        long onPostGc = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount) - onStart;

        // Anonymous ShaderMaterial copies are counted in ObjectCount; synchronous Predelete disposal keeps onPreGc <= idlePreGc
        long extraPreGc = onPreGc - idlePreGc;
        if (onNodesDelta > 0) fails.Add($"disposal: {Cycles} cycles leaked {onNodesDelta} Nodes");
        if (extraPreGc > 4) fails.Add($"disposal: {Cycles} animated cycles left +{extraPreGc} extra undisposed Godot objects before GC (idlePre={idlePreGc}, onPre={onPreGc})");
        if (onPostGc > 0) fails.Add($"disposal: {Cycles} place/on/remove cycles leaked {onPostGc} Godot objects after GC (idlePost={idlePostGc})");
        GD.Print($"kfm actor check: disposal ({Cycles} cycles) ObjectCount preGC=(idle:{idlePreGc},on:{onPreGc},extra:{extraPreGc}), postGC=(idle:{idlePostGc},on:{onPostGc}), nodes={onNodesDelta}");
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
        var cam = new Camera3D { Name = "StressCam", Near = 1f, Far = 20000f };
        holder.AddChild(cam);
        cam.MakeCurrent();
        cam.LookAtFromPosition(new Vector3(0, 100, 600), Vector3.Zero, Vector3.Up);
        ActorSeqEffects.InvalidateViewCache();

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
        int runs = 0;
        ActorSeqEffects.CountTicks = ActorSeqEffects.CountBytes = ActorSeqEffects.CountInstances = 0;
        EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0;
        ActorSeqEffects.Count = EffectInstance.Count = true;
        long bytes = CheckAlloc.Least(() =>
        {
            runs++;
            for (int f = 0; f < Window; f++)
                for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);
        });
        ActorSeqEffects.Count = EffectInstance.Count = false;

        double totalFrames = Math.Max(1.0, (double)runs * Window);
        double actorMs = ActorSeqEffects.CountTicks * 1000.0 / Stopwatch.Frequency / totalFrames;
        double fxMs = EffectInstance.CountTicks * 1000.0 / Stopwatch.Frequency / totalFrames;
        int liveParticles = 0, totalMatCopies = 0;
        for (int i = 0; i < actors.Count; i++)
        {
            liveParticles += actors[i].Fx?.Particles?.LiveParticleCount ?? 0;
            totalMatCopies += actors[i].Fx?.MaterialCopies ?? 0;
        }
        if (bytes != 0) fails.Add($"housing stress ({Speakers} spk + {Discos} disco): {Window} frames allocated {bytes} B");
        if (liveParticles <= 0) fails.Add("housing stress: 0 live particles across 25 speakers");

        // Same 50 actors with camera turned away (off-screen culled)
        cam.LookAtFromPosition(new Vector3(0, 100, 5000), new Vector3(0, 100, 6000), Vector3.Up);
        ActorSeqEffects.InvalidateViewCache();
        int offRuns = 0;
        long offTicks = 0;
        ActorSeqEffects.CountTicks = ActorSeqEffects.CountBytes = ActorSeqEffects.CountInstances = 0;
        ActorSeqEffects.Count = true;
        long offBytes = CheckAlloc.Least(() =>
        {
            offRuns++;
            long t0 = Stopwatch.GetTimestamp();
            for (int f = 0; f < Window; f++)
                for (int i = 0; i < actors.Count; i++)
                    if (actors[i].Fx != null && actors[i].Fx.IsProcessing()) actors[i].Fx._Process(Dt);
            offTicks += Stopwatch.GetTimestamp() - t0;
        });
        ActorSeqEffects.Count = false;
        double offWallMs = offTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1.0, (double)offRuns * Window);
        if (offBytes != 0) fails.Add($"housing stress off-screen: {Window} frames allocated {offBytes} B");
        if (ActorSeqEffects.CountInstances != 0) fails.Add($"housing stress off-screen: {ActorSeqEffects.CountInstances} actor ticks were not culled");

        GD.Print($"kfm actor perf (housing {Speakers} spk + {Discos} disco): on-screen actorSeq {actorMs:0.000} ms/f (fx {fxMs:0.000} ms/f), off-screen culled {offWallMs:0.000} ms/f, alloc {bytes} B/{Window}f (off {offBytes} B), nodes={nodes}, meshes={meshes}, mms={mms}, liveParticles={liveParticles}, matCopies={totalMatCopies}");
        holder.Free();
        ActorSeqEffects.InvalidateViewCache();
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
        int runs = 0;
        ActorSeqEffects.CountTicks = ActorSeqEffects.CountBytes = ActorSeqEffects.CountInstances = 0;
        EffectInstance.CountTicks = EffectInstance.CountBytes = EffectInstance.CountInstances = 0;
        ActorSeqEffects.Count = EffectInstance.Count = true;
        long bytes = CheckAlloc.Least(() =>
        {
            runs++;
            for (int f = 0; f < Window; f++)
                for (int i = 0; i < actors.Count; i++) Step(actors[i].Player, actors[i].Fx, Dt);
        });
        ActorSeqEffects.Count = EffectInstance.Count = false;

        double actorMs = ActorSeqEffects.CountTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1.0, (double)runs * Window);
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
