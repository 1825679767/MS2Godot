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
/// (item 15200152, Item/Passive/Eff_Item_BalrogStaff_Keep_01: six NiPSParticleSystems fed by two NiPSMeshEmitter meshes)
/// puts its smoke around the staff head. With the staff worn on a body:
/// <list type="bullet">
/// <item>the idle effect's root holds the particle runtime (<see cref="Ui.EffectNif.ParticlesNode"/>);</item>
/// <item>after a second it has emitted particles;</item>
/// <item>its emitter mesh node is where the built model draws that mesh (the runtime is in the root's frame).</item>
/// </list>
/// Needs MS2_DATA and MS2_NIFXML (or local.cfg); both data sets hold the item. Quits with 0 when it holds, else 1.
/// </summary>
public partial class ItemIdleParticlesCheck : Node
{
    const int Staff = 15200152;
    const string Emitter = "PolyMesh";

    public override async void _Ready()
    {
        var fails = new List<string>();
        try { await Run(fails); }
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
    }
}
