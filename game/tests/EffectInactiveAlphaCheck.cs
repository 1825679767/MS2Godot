using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_inactive_alpha.tscn, game data): a nif played as an effect runs the alpha controllers
/// the file has inactive too (CNifEffect::vfunc_4 starts them all, TimeCtl.Runs): the material's alpha follows the curve. The same
/// nif attached as it is keeps the material's static alpha at setup and on every frame (NiAlphaController::Update returns on
/// DontDoUpdate, NiAlphaController.cpp:42-56), while a mesh with an active controller still fades.
/// The effects run for 3 s in 0.1 s steps (a death effect, the enchant glows, a flipbook cube) and the "alpha" parameter of
/// every drawn mesh's material is read each step. Needs MS2_DATA and MS2_NIFXML (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectInactiveAlphaCheck : Node3D
{
    const string Archive = "Resource/Model/Effect";
    static readonly string[] Effects =
    {
        "npc/common/eff_npc_dead_01.nif", "bg/common/eff_cube_change_green.nif", "item/enchant/eff_bladeenchant_level3_type1.nif",
        "item/enchant/eff_largeswordenchant_type1_level0.nif", "npc/skill/balrog/eff_balrog_attack_01_b.nif",
        "npc/skill/yetitwoheadgreen/eff_yetitwoheadgreen_attack_02_h.nif", "bg/common/eff_com_portal_b.nif",
    };

    public override void _Ready()
    {
        var fails = new List<string>();
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs) { TextureArchives = new[] { ModelBuilder.TextureArchive, Archive } };
        int held = 0, faded = 0, ran = 0, moved = 0;
        foreach (var started in new[] { false, true })
        foreach (var nif in Effects)
        {
            try
            {
                var file = NifFile.Load(spec, packs.Read(Archive, nif));
                var sc = EffectScene.Load(file, started: false);
                var played = started ? EffectScene.Load(file) : sc;
                // by mesh name: the static alpha of each inactive-controller mesh (a name that also has an active one is left out)
                var still = new Dictionary<string, float>();
                var live = new HashSet<string>();
                var curves = new Dictionary<string, List<EffectMesh>>();
                foreach (var m in sc.Meshes.Where(m => !m.Master))
                {
                    if (m.Alpha == null) continue;
                    if (m.AlphaCtl.Active) live.Add(m.Mesh.Name ?? "mesh");
                    else
                    {
                        string key = m.Mesh.Name ?? "mesh";
                        still[key] = m.Mesh.MaterialAlpha;
                        if (!curves.TryGetValue(key, out var l)) curves[key] = l = new();
                        l.Add(m);
                    }
                }
                foreach (var n in live) still.Remove(n);
                var fx = new EffectInstance(played, builder, 30, 1);
                AddChild(fx);
                fx.FileSpace = Transform3D.Identity;
                var nodes = new List<MeshInstance3D>();
                Collect(fx, nodes);
                var seen = new Dictionary<string, float>();
                float at = 0;   // the effect's own clock is a float: a double one is on the other side of a loop's end at 3.0 s
                for (int step = 0; step <= 30; step++)
                {
                    foreach (var n in nodes)
                    {
                        if (n.MaterialOverride is not ShaderMaterial sm) continue;
                        string name = n.Name.ToString();
                        float a = (float)sm.GetShaderParameter("alpha");
                        if (still.TryGetValue(name, out var want))
                        {
                            if (started)
                            {
                                // one of the meshes of that name gives this alpha at the effect's time
                                ran++;
                                if (Math.Abs(a - want) > 0.02f) moved++;
                                if (!curves[name].Exists(m => Math.Abs(a - (float)m.Opacity(at, true)) < 1e-3f)) fails.Add($"{nif}: {name} alpha {a} at {at:0.0} s is off its curve");
                                continue;
                            }
                            held++;
                            if (Math.Abs(a - want) > 1e-4f) fails.Add($"{nif}: {name} alpha {a} at step {step}, static {want}");
                        }
                        else if (live.Contains(name))
                        {
                            if (seen.TryGetValue(name, out var first) && Math.Abs(a - first) > 0.02f) faded++;
                            seen.TryAdd(name, a);
                        }
                    }
                    fx._Process(0.1);
                    at += (float)0.1;
                }
                fx.QueueFree();
            }
            catch (Exception e) { fails.Add($"{nif}: {e.GetType().Name} {e.Message}"); }
        }
        if (held == 0) fails.Add("no inactive-alpha mesh was read");
        if (moved < 50) fails.Add($"only {moved} readings of a started controller off the static alpha");
        if (faded == 0) fails.Add("no active-alpha mesh faded (the control)");
        GD.Print($"effect inactive alpha: {held} readings held at the static alpha, started {ran} on the curve and {moved} of them off the static alpha, {faded} active fades seen");
        foreach (var f in fails) GD.PrintErr("effect inactive alpha: FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect inactive alpha: ok" : $"effect inactive alpha: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static void Collect(Node n, List<MeshInstance3D> into)
    {
        if (n is MeshInstance3D m) into.Add(m);
        for (int i = 0; i < n.GetChildCount(); i++) Collect(n.GetChild(i), into);
    }
}
