using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_lod.tscn; the option host part needs MS2_DATA): the effect level of detail. A nif effect
/// whose model tags a part "Eff_LOD=3" draws it at effect step 3 only; a part tagged 2 at steps 2 and 3; an untagged part and
/// the parts of an effect that does not walk the tags at every step; a part under a culled one goes with it (before, every
/// part drew at every step). The walk runs when the effect is made; a running effect of duration 0 walks again when the step
/// is lowered and never brings a part back when it is raised; one with a duration does not walk again; a vis track takes the
/// node's state back each frame; a restarted effect walks afresh. The option host's SetEffectStep reaches the step (before,
/// it did nothing), clamped to 1..3, and the swoosh sampling reads it. The steps and the change of step allocate 0 B (measured on a Debug and on an optimized build).
/// A nif made as a plain model (EffectNif.Build: an item's idle effect, a select pose effect) hides its Eff_LOD tagged meshes the
/// same way (before, all of them drew at every step); the option host part and this part need MS2_DATA.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectLodCheck : Node
{
    static ModelMesh Quad(string name) => new()
    {
        Name = name, FileName = name, Positions = new float[] { -1, -1, 0, 1, -1, 0, 1, 1, 0, -1, 1, 0 },
        Normals = new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1 }, Indices = new[] { 0, 1, 2, 0, 2, 3 },
        Ambient = new float[] { 0, 0, 0 }, Diffuse = new float[] { 0, 0, 0 }, Emissive = new float[] { 1, 1, 1 },
    };

    /// <summary>The spread star's shape: a ring tagged 3, a mid ring tagged 2, a plain flash, a child under the ring, and a
    /// tagged node with a vis track that is shown.</summary>
    static EffectScene Scene(double duration)
    {
        var sc = new EffectScene { Duration = duration };
        sc.Nodes.Add(new EffectNode { Name = "ring", Lod = 3 });
        sc.Nodes.Add(new EffectNode { Name = "mid", Lod = 2 });
        sc.Nodes.Add(new EffectNode { Name = "flash" });
        sc.Nodes.Add(new EffectNode { Name = "under", Parent = 0 });
        sc.Nodes.Add(new EffectNode
        {
            Name = "vis", Lod = 3,
            Vis = new BoolTrack { Times = new[] { 0.0 }, Values = new[] { true }, KeyType = 5 }, VisCtl = new TimeCtl { Start = 0, Stop = 1, Cycle = 2 },
        });
        sc.AnyLod = true;
        foreach (var (name, node) in new[] { ("ring", 0), ("mid", 1), ("flash", 2), ("under", 3), ("vis", 4) })
            sc.Meshes.Add(new EffectMesh { Mesh = Quad(name), Node = node });
        return sc;
    }

    EffectInstance Make(EffectScene sc, int step, bool effectLod, bool partDuration0, float duration = 10)
    {
        EffectLod.Set(step);
        var fx = new EffectInstance(sc, new ModelBuilder(null, null), duration, 1, true, effectLod, partDuration0);
        AddChild(fx);
        fx.FileSpace = Transform3D.Identity;
        fx._Process(0.02);
        return fx;
    }

    static string Shown(EffectInstance fx)
    {
        var l = new List<string>();
        foreach (var c in fx.GetChild<Node3D>(0).GetChildren()) if (c is MeshInstance3D m && m.Visible) l.Add(m.Name);
        l.Sort(StringComparer.Ordinal);
        return string.Join(",", l);
    }

    void Expect(List<string> fails, string what, EffectInstance fx, string want)
    {
        var got = Shown(fx);
        if (got != want) fails.Add($"{what}: shown [{got}], want [{want}]");
    }

    public override void _Ready()
    {
        var fails = new List<string>();
        try { Steps(fails); } catch (Exception e) { fails.Add("steps: " + e); }
        try { Live(fails); } catch (Exception e) { fails.Add("live: " + e); }
        try { Host(fails); } catch (Exception e) { fails.Add("host: " + e); }
        try { ModelOnly(fails); } catch (Exception e) { fails.Add("model only: " + e); }
        EffectLod.Set(3);
        foreach (var f in fails) GD.PrintErr("effect lod: " + f);
        GD.Print(fails.Count == 0 ? "effect lod: PASS" : $"effect lod: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Steps(List<string> fails)
    {
        foreach (var (step, want) in new[] { (1, "flash,vis"), (2, "flash,mid,vis"), (3, "flash,mid,ring,under,vis") })
        {
            var fx = Make(Scene(10), step, true, false);
            Expect(fails, $"step {step}", fx, want);
            fx.QueueFree();
            // an effect that does not walk the tags (a map effect) draws every part at every step
            var plain = Make(Scene(10), step, false, false);
            Expect(fails, $"step {step} without the walk", plain, "flash,mid,ring,under,vis");
            plain.QueueFree();
        }
    }

    void Live(List<string> fails)
    {
        // duration 0 and no controller time: the walk runs again when the step changes
        var fx = Make(Scene(0), 3, true, true, 0.6f);
        Expect(fails, "made at 3", fx, "flash,mid,ring,under,vis");
        EffectLod.Set(2); fx._Process(0.02);
        Expect(fails, "lowered to 2", fx, "flash,mid,vis");
        EffectLod.Set(1); fx._Process(0.02);
        Expect(fails, "lowered to 1", fx, "flash,vis");
        EffectLod.Set(3); fx._Process(0.02);
        Expect(fails, "raised to 3: culled parts stay culled", fx, "flash,vis");
        // a restart is a new effect: it walks afresh at the step in force
        fx.Restart(0); fx._Process(0.02);
        Expect(fails, "restarted at 3", fx, "flash,mid,ring,under,vis");
        EffectLod.Set(1);
        long bytes = CheckAlloc.Least(() => { EffectLod.Set(3); fx.Restart(0); EffectLod.Set(1); for (int i = 0; i < 20; i++) fx._Process(0.02); });
        if (bytes != 0) fails.Add($"live: restart, a change of step and 20 steps allocated {bytes} B");
        fx.QueueFree();

        // a duration: no walk on a change of step
        EffectLod.Set(3);
        var timed = Make(Scene(0), 3, true, false);
        EffectLod.Set(1); timed._Process(0.02);
        Expect(fails, "timed effect, lowered", timed, "flash,mid,ring,under,vis");
        timed.QueueFree();
        // a nif with a controller time keeps that duration
        var ctl = Make(Scene(2), 3, true, true);
        EffectLod.Set(1); ctl._Process(0.02);
        Expect(fails, "controller time, lowered", ctl, "flash,mid,ring,under,vis");
        ctl.QueueFree();
    }

    /// <summary>The select screen pose's runeblader effect nif has three meshes tagged 1, 2 and 3 among six: made as a plain model
    /// (EffectNif.Build, which an item's idle effect and a pose effect go through) it shows 4 at step 1, 5 at step 2 and 6 at step
    /// 3 (before, 6 at every step).</summary>
    void ModelOnly(List<string> fails)
    {
        const string entry = "ch/skill/runeblader/eff_runeblader_bore_cast_01.nif";
        var data = System.Environment.GetEnvironmentVariable("MS2_DATA");
        EffectLod.Set(3);
        if (string.IsNullOrEmpty(data) || !System.IO.Directory.Exists(data)) { GD.Print("effect lod: MS2_DATA not set, model-only nif skipped"); return; }
        var packs = new PackSet(data);
        if (!packs.Exists(Ms2Godot.Ui.EffectNif.EffectArchive, entry)) { GD.Print("effect lod: the model-only nif is not in this data, skipped"); return; }
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var part = new EffectPart { Type = "nif", FilePath = entry, Duration = 5 };
        foreach (var (step, want) in new[] { (1, 4), (2, 5), (3, 6) })
        {
            EffectLod.Set(step);
            var fx = Ms2Godot.Ui.EffectNif.Build(builder, packs, part, part.StartDelay);
            AddChild(fx);
            int shown = ShownMeshes(fx);
            if (shown != want) fails.Add($"model only: step {step} shows {shown} meshes, want {want}");
            fx.QueueFree();
        }
        // a part of duration 0 whose nif has no controller time walks again when the step is lowered, and never brings a mesh back
        EffectLod.Set(3);
        var held = Ms2Godot.Ui.EffectNif.Build(builder, packs, new EffectPart { Type = "nif", FilePath = entry, Duration = 0 }, 0f);
        AddChild(held);
        // controller time of any kind (EffectScene.ControllerTime), not only the transform keys the model's player plays
        bool timed = EffectScene.ControllerTime(Ms2.Formats.Nif.NifFile.Load(ModelBuilder.SharedSpec(Settings.NifXml), packs.Read(Ms2Godot.Ui.EffectNif.EffectArchive, entry))) > 1e-6;
        EffectLod.Set(1);
        int lowered = ShownMeshes(held);
        EffectLod.Set(3);
        int raised = ShownMeshes(held);
        int wantLowered = timed ? 6 : 4;
        if (lowered != wantLowered || raised != lowered) fails.Add($"model only: duration 0 ({(timed ? "with" : "without")} controller time), lowered to 1 shows {lowered}, raised to 3 shows {raised}, want {wantLowered} both");
        held.QueueFree();
        EffectLod.Set(3);
    }

    static int ShownMeshes(Node root)
    {
        int n = 0;
        foreach (var c in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var m = (MeshInstance3D)c;
            if (m.Visible && !m.Name.ToString().EndsWith("_glow") && !m.Name.ToString().EndsWith("_shadow")) n++;
        }
        return n;
    }

    void Host(List<string> fails)
    {
        var data = System.Environment.GetEnvironmentVariable("MS2_DATA");
        EffectLod.Set(3);
        if (string.IsNullOrEmpty(data) || !System.IO.Directory.Exists(data)) { GD.Print("effect lod: MS2_DATA not set, option host skipped"); return; }
        var host = new Ms2Godot.Ui.GameOptionHost(this, new PackSet(data), _ => null);
        host.SetEffectStep(1);
        if (EffectLod.Step != 1 || SwooshEffect.EffectStep != 1) fails.Add($"host: SetEffectStep(1) left step {EffectLod.Step}, swoosh {SwooshEffect.EffectStep}");
        host.SetEffectStep(9);
        if (EffectLod.Step != 3) fails.Add($"host: SetEffectStep(9) left step {EffectLod.Step}, want 3");
        host.SetEffectStep(-4);
        if (EffectLod.Step != 1) fails.Add($"host: SetEffectStep(-4) left step {EffectLod.Step}, want 1");
    }
}
