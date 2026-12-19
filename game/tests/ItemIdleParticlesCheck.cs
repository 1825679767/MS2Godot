using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Check (res://tests/item_idle_particles_check.tscn) that an item's idle effect runs its nif's particle systems. CNifEffect
/// attaches the whole loaded nif under the effect root whatever made the effect (nifeffectparam.cpp:779-780), so the Eternal Staff of Potency's idle effect
/// (item 15200152, Item/Passive/Eff_Item_BalrogStaff_Keep_01.xml: six NiPSParticleSystems fed by two NiPSMeshEmitter meshes)
/// puts its smoke around the staff head. With the staff worn on a body:
/// <list type="bullet">
/// <item>the idle effect's root holds the particle runtime (<see cref="Ui.EffectNif.ParticlesNode"/>);</item>
/// <item>after a second it has emitted particles;</item>
/// <item>its emitter mesh node is where the built model draws that mesh (the runtime is in the root's frame).</item>
/// <item>a part above the effect quality's part skip level is not made (lodSkipLevel, nifeffectparam.cpp:768-771), one at it is;
/// on a worn item's node (attachType Mesh) the skipped part leaves no node either;</item>
/// <item>the part built for the select pose (after its start delay) runs its particles at once (Delay 0), the worn one waits
/// the part's start delay;</item>
/// <item>60 wearers out of view (20 behind the camera, 20 past its side planes, 20 hidden): their particle systems emit nothing
/// and cost almost nothing per frame (under 0.25 ms for the 60, where simulating them costs about 1.2 ms); one walked into view
/// and one hidden shown again emit again; walked back out of view, it draws no particle.</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg); both data sets hold the item. Quits with 0 when it holds, else 1.
/// </summary>
public partial class ItemIdleParticlesCheck : Node
{
    const int Staff = 15200152;
    const string Emitter = "PolyMesh";
    const string StaffIdle = "Item/Passive/Eff_Item_BalrogStaff_Keep_01.xml";
    const int Crowd = 60;
    const double CrowdMs = 0.25;

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); await Parts(fails); await OutOfView(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"item idle particles: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var applier = new EquipApplier(packs, mb);
        var v = mb.Build(md, "Male"); AddChild(v);
        var cam = new Camera3D { Position = new Vector3(0, 100, 400), Near = 1, Far = 5000, Current = true, Compositor = Ms2Bloom.GammaOut() };
        AddChild(cam);
        cam.LookAt(new Vector3(0, 80, 0));
        int parts0 = Ui.EffectNif.ParticleParts;
        applier.Apply(v, md, 0, new[] { new EquipItem { Id = Staff, Uid = Staff, Slot = EquipSlot.RH } });
        for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        var roots = v.FindChildren($"itemfx_{Staff}_i_*", "", true, false).OfType<Node3D>().Where(n => n.FindChild(Emitter + "*", true, false) != null).ToList();
        if (roots.Count == 0) { fails.Add($"item {Staff}: no idle effect root with the {Emitter} emitter mesh"); return; }
        var root = roots[0];
        var fx = root.FindChild(Ui.EffectNif.ParticlesNode, true, false) as EffectInstance;
        GD.Print($"item idle particles: root {root.Name}, particle parts made {Ui.EffectNif.ParticleParts - parts0}, runtime {(fx == null ? "none" : fx.Name)}");
        if (fx == null) { fails.Add($"item {Staff}: the idle effect {root.Name} runs no particle system (its nif has six)"); return; }

        for (int i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        // the per-frame cost of the worn item's effects (every EffectInstance's _Process), steady state
        EffectInstance.CountBytes = EffectInstance.CountTicks = EffectInstance.CountInstances = 0;
        EffectInstance.Count = true;
        const int Frames = 40;
        for (int i = 0; i < Frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        EffectInstance.Count = false;
        double ms = EffectInstance.CountTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Frames;
        GD.Print($"item idle particles: emitted {fx.ParticlesEmitted}; effects {EffectInstance.CountInstances / (double)Frames:F1}/frame, " +
            $"{ms:F3} ms/frame, {EffectInstance.CountBytes / (double)Frames:F0} B/frame");
        if (EffectInstance.CountBytes > 0) fails.Add($"item {Staff}: the worn effects allocate {EffectInstance.CountBytes} B over {Frames} frames");
        if (fx.ParticlesEmitted <= 0) fails.Add($"item {Staff}: the idle effect's particle systems emitted nothing in 60 frames");

        // the emitter mesh: the runtime's node and the built model's mesh at one place
        int node = fx.NodeNamed(Emitter);
        var drawn = root.FindChildren(Emitter + "*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToList();
        if (node < 0 || drawn.Count == 0) { fails.Add($"item {Staff}: emitter node {node}, built {Emitter} meshes {drawn.Count}"); return; }
        var at = fx.NodePoint(node);
        float best = drawn.Min(mi => mi.GlobalTransform * mi.GetAabb().GetCenter() is var c ? c.DistanceTo(at) : 0f);
        GD.Print($"item idle particles: emitter node at {at}, nearest built {Emitter} centre {best:F2} away");
        if (best > 1f) fails.Add($"item {Staff}: the particle runtime's {Emitter} is {best:F2} from the built mesh (frame mismatch)");
        v.Free();
    }

    /// <summary>The part skip and the particles' start delay, on the staff's own idle part.</summary>
    async System.Threading.Tasks.Task Parts(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var part = new Ms2.Formats.World.EffectTable(packs).Get(StaffIdle)?.FirstOrDefault(p => p.Type == "nif" && !string.IsNullOrEmpty(p.FilePath));
        if (part == null) { fails.Add($"{StaffIdle}: no nif part"); return; }
        var applier = new EquipApplier(packs, mb);
        var host = new Node3D { Name = "parts" }; AddChild(host);
        int step = Ms2.Formats.World.EffectLod.Step;
        part.LodSkipLevel = step + 1;
        var skipped = applier.HangPart(host, part, "skip_", "check");
        part.LodSkipLevel = step;
        var kept = applier.HangPart(host, part, "keep_", "check");
        GD.Print($"item idle particles: part skip level {step + 1} at step {step} made {(skipped == null ? "none" : skipped.Name)}, level {step} made {(kept == null ? "none" : kept.Name)}");
        if (skipped != null) fails.Add($"{StaffIdle}: a part with lodSkipLevel {step + 1} above the step {step} was made");
        if (kept == null) fails.Add($"{StaffIdle}: a part with lodSkipLevel {step} at the step {step} was not made");
        // a skipped part on a worn item's node (attachType Mesh) leaves no node behind either
        var meshParent = new Node3D { Name = "mesh_parent" }; host.AddChild(meshParent);
        var meshNode = new Node3D { Name = "mesh_node" }; meshParent.AddChild(meshNode);
        part.LodSkipLevel = step + 1;
        var onMesh = applier.HangOnMesh(meshNode, "mesh_node", part, "skipmesh_", "check");
        int left = meshParent.GetChildCount() - 1;
        GD.Print($"item idle particles: skipped part on a mesh node made {(onMesh == null ? "none" : onMesh.Name)}, nodes left {left}");
        if (onMesh != null || left != 0) fails.Add($"{StaffIdle}: a skipped part on a mesh node made {onMesh?.Name} and left {left} nodes");

        part.LodSkipLevel = 0; part.StartDelay = 0.5f;
        var worn = applier.HangPart(host, part, "worn_", "check")?.FindChild(Ui.EffectNif.ParticlesNode, true, false) as EffectInstance;
        var pose = Ui.SelectPosePlayer.PoseEffect(mb, packs, part); host.AddChild(pose);
        var posed = pose.FindChild(Ui.EffectNif.ParticlesNode, true, false) as EffectInstance;
        GD.Print($"item idle particles: start delay 0.5: worn particles wait {worn?.Delay}, select pose particles wait {posed?.Delay}");
        if (worn == null || Mathf.Abs(worn.Delay - 0.5f) > 1e-4f) fails.Add($"{StaffIdle}: the worn part's particles wait {worn?.Delay} s, not its start delay 0.5 s");
        if (posed == null || posed.Delay != 0f) fails.Add($"{StaffIdle}: the select pose part's particles wait {posed?.Delay} s after Spawn waited the start delay (twice)");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        host.Free();
    }

    /// <summary>The staff on 60 bodies behind the camera: no emission and next to no cost per frame; then one in view.</summary>
    async System.Threading.Tasks.Task OutOfView(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var md = mb.LoadModel("male/m_body.nif");
        var applier = new EquipApplier(packs, mb);
        var bodies = new List<Node3D>();
        for (int i = 0; i < Crowd; i++)
        {
            // the camera at z 400 looks down -Z: a third stand behind it, a third far out past its side planes, a third in
            // front of it hidden (OutOfView's IsVisibleInTree)
            var b = mb.Build(md, "Male"); AddChild(b);
            int g = i * 3 / Crowd, k = i % 10;
            b.Position = g == 0 ? new Vector3((k - 4.5f) * 150f, 0, 1500f + i / 10 * 150f)
                : g == 1 ? new Vector3((i % 2 == 0 ? -1 : 1) * (4000f + k * 150f), 0, -k * 100f)
                : new Vector3((k - 4.5f) * 60f, 0, -(i / 10) * 100f);
            if (g == 2) b.Visible = false;
            applier.Apply(b, md, 0, new[] { new EquipItem { Id = Staff, Uid = Staff + 1 + i, Slot = EquipSlot.RH } });
            bodies.Add(b);
        }
        for (int i = 0; i < 2; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var fxs = bodies.Select(b => b.FindChild(Ui.EffectNif.ParticlesNode, true, false) as EffectInstance).ToList();
        if (fxs.Any(f => f == null)) { fails.Add($"crowd: {fxs.Count(f => f == null)} of {Crowd} wearers run no particle system"); return; }
        for (int i = 0; i < 20; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var emitted0 = fxs.Select(f => f.ParticlesEmitted).ToArray();
        EffectInstance.CountBytes = EffectInstance.CountTicks = EffectInstance.CountInstances = 0;
        EffectInstance.Count = true;
        const int Frames = 60;
        for (int i = 0; i < Frames; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        EffectInstance.Count = false;
        double ms = EffectInstance.CountTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Frames;
        int emitting = fxs.Where((f, i) => f.ParticlesEmitted != emitted0[i]).Count();
        string groups = string.Join(", ", new[] { "behind", "side", "hidden" }.Select((n, g) =>
            $"{n} {fxs.Where((f, i) => i * 3 / Crowd == g && f.ParticlesEmitted != emitted0[i]).Count()}"));
        GD.Print($"item idle particles: {Crowd} wearers out of view: effects {EffectInstance.CountInstances / (double)Frames:F1}/frame, {ms:F3} ms/frame, " +
            $"{EffectInstance.CountBytes / (double)Frames:F0} B/frame, {emitting} emitting ({groups})");
        if (emitting > 0) fails.Add($"crowd: {emitting} of {Crowd} wearers out of view still simulate their particles");
        if (ms > CrowdMs) fails.Add($"crowd: {Crowd} wearers out of view cost {ms:F3} ms/frame (over {CrowdMs})");
        if (EffectInstance.CountBytes > 0) fails.Add($"crowd: the out-of-view effects allocate {EffectInstance.CountBytes} B over {Frames} frames");

        // one walks into view (in front of the camera): its systems start again
        bodies[0].Position = new Vector3(150f, 0, 0);
        int before = fxs[0].ParticlesEmitted;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"item idle particles: walked into view, emitted {fxs[0].ParticlesEmitted - before} in 30 frames");
        if (fxs[0].ParticlesEmitted <= before) fails.Add("crowd: a wearer walked into view emits nothing");
        // a hidden one shown again: its systems start again too
        var shownAgain = fxs[Crowd * 2 / 3];
        bodies[Crowd * 2 / 3].Visible = true;
        before = shownAgain.ParticlesEmitted;
        for (int i = 0; i < 30; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GD.Print($"item idle particles: hidden one shown, emitted {shownAgain.ParticlesEmitted - before} in 30 frames");
        if (shownAgain.ParticlesEmitted <= before) fails.Add("crowd: a hidden wearer shown again emits nothing");

        // the one in view walks back out: none of its particles stays drawn (frozen where it left them)
        int drawnIn = Drawn(fxs[0]);
        bodies[0].Position = new Vector3(0, 0, 1500f);
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        int drawnOut = Drawn(fxs[0]);
        GD.Print($"item idle particles: walked out of view, particles drawn {drawnIn} -> {drawnOut}");
        if (drawnIn == 0) fails.Add("crowd: the wearer in view draws no particles");
        if (drawnOut != 0) fails.Add($"crowd: a wearer walked out of view still draws {drawnOut} particles");
        foreach (var b in bodies) b.Free();
    }

    /// <summary>The particle quads an effect draws now: the visible instances of its MultiMeshes visible in the tree.</summary>
    static int Drawn(EffectInstance fx)
    {
        int n = 0;
        foreach (var m in fx.FindChildren("*", nameof(MultiMeshInstance3D), true, false).OfType<MultiMeshInstance3D>())
            if (m.IsVisibleInTree() && m.Multimesh != null)
                n += m.Multimesh.VisibleInstanceCount < 0 ? m.Multimesh.InstanceCount : m.Multimesh.VisibleInstanceCount;
        return n;
    }
}
