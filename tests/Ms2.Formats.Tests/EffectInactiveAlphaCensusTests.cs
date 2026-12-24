using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// An NiAlphaController or NiMaterialColorController that is not active does not update (NiAlphaController::Update
/// returns on DontDoUpdate, NiAlphaController.cpp:42-56; NiMaterialColorController.cpp:71-85; NiTimeController.inl:152-168),
/// so in a nif that is attached as it is the material keeps its static alpha and colours. An effect starts every controller
/// (<see cref="TimeCtl.Runs"/>), as a clone of a master particle does (NiPSMeshParticleSystem.cpp:268). The census reads every
/// effect file both ways and pins which drawn meshes and particle systems carry such a controller.
/// </summary>
[DataFixture]
public class EffectInactiveAlphaCensusTests
{
    const string Archive = "Resource/Model/Effect";

    [Test, GameData]
    public void InactiveAlphaAndColorControllers()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int alpha = 0, moving = 0, color = 0;
        var effects = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e, StringComparer.Ordinal))
        {
            EffectScene sc, effect;
            try { var nif = NifFile.Load(spec, packs.Read(Archive, entry)); sc = EffectScene.Load(nif, started: false); effect = EffectScene.Load(nif); }
            catch (Exception) { continue; }
            static List<EffectMesh> Drawn(EffectScene s) => s.Meshes.Where(m => !m.Master).Concat(s.Systems.Where(d => d.Material?.Mesh != null).Select(d => d.Material)).ToList();
            foreach (var (em, played) in Drawn(sc).Zip(Drawn(effect)))
            {
                if (em.Alpha != null && !em.AlphaCtl.Active)
                {
                    alpha++;
                    bool differs = false;
                    for (double t = 0; t <= Math.Max(sc.Duration, 1); t += 0.1)
                    {
                        Assert.That(em.Opacity(t, false), Is.EqualTo(em.Mesh.MaterialAlpha), $"{entry} {em.Mesh.Name}: an inactive alpha controller leaves the static alpha");
                        Assert.That(played.Opacity(t, false), Is.EqualTo(em.Opacity(t, true)), $"{entry} {em.Mesh.Name}: the effect starts it");
                        differs |= Math.Abs(em.Opacity(t, true) - em.Mesh.MaterialAlpha) > 0.02;
                    }
                    if (differs) { moving++; effects.Add(entry); }
                }
                foreach (var c in em.Colors.Where(c => c.Ctl is { Active: false }))
                {
                    color++;
                    var lit = new double[3]; var dif = new double[3]; var amb = new double[3];
                    em.Shade(0.3, false, lit, dif, amb);
                    var still = (double[])lit.Clone();
                    em.Colors.Remove(c);
                    em.Shade(0.3, false, lit, dif, amb);
                    em.Colors.Add(c);
                    Assert.That(still, Is.EqualTo(lit), $"{entry} {em.Mesh.Name}: an inactive colour controller leaves the static colour");
                }
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: inactive alpha controllers {alpha}, moving {moving}, colour {color}");
        foreach (var e in effects) TestContext.Out.WriteLine($"{DataSets.Var}: {e}");
        // pinned, the same in the restore and the GMS2 data: a change that adds or drops an inactive controller changes these. 162 of the 230 move the alpha more than 0.02 from the static one; no colour controller is inactive.
        Assert.That(alpha, Is.EqualTo(230), "inactive alpha controllers on drawn meshes and systems");
        Assert.That(moving, Is.EqualTo(162), "of them, those whose curve differs from the static alpha");
        Assert.That(color, Is.EqualTo(0), "inactive colour controllers");
        Assert.That(effects, Is.EqualTo(new[]
        {
            "bg/common/eff_bella_trap_red_ready.nif",
            "bg/common/eff_cube_change_green.nif",
            "ch/skill/beginner/eff_beginner_snailthrow_ball_01_a.nif",
            "ch/skill/beginner/eff_beginner_snailthrow_destroy_01_a.nif",
            "ch/skill/beginner/eff_beginner_snailthrow_remain_01_a.nif",
            "item/enchant/eff_bladeenchant_level0_type1.nif",
            "item/enchant/eff_bladeenchant_level1_type1.nif",
            "item/enchant/eff_bladeenchant_level2_type1.nif",
            "item/enchant/eff_bladeenchant_level3_type1.nif",
            "item/enchant/eff_largeswordenchant_type1_level0.nif",
            "item/enchant/eff_largeswordenchant_type1_level1.nif",
            "item/enchant/eff_largeswordenchant_type1_level2.nif",
            "item/enchant/eff_largeswordenchant_type1_level3.nif",
            "item/enchant/unlimited/eff_blade_unlimited_level0_type1.nif",
            "item/enchant/unlimited/eff_largesword_unlimited_level0_type1.nif",
            "item/fishingrod/eff_fishingrod_keispecial_body.nif",
            "item/fishingrod/eff_fishingrod_redrose_body.nif",
            "npc/common/eff_npc_dead_01.nif",
            "npc/common/eff_npc_dead_02.nif",
            "npc/common/eff_npc_dead_03.nif",
            "npc/skill/balrog/eff_balrog_attack_01_b.nif",
            "npc/skill/balrog/eff_balrog_attack_01_b_normal.nif",
            "npc/skill/balrog/eff_balrog_attack_02_b.nif",
            "npc/skill/yetitwoheadgreen/eff_yetitwoheadgreen_attack_02_h.nif"
        }), "effects with a visibly inactive alpha controller");
    }

    /// <summary>The gate itself, on a made-up mesh: inactive and not started = the static alpha, started or active = the curve.</summary>
    [Test]
    public void InactiveControllerKeepsTheStaticAlphaUnlessStarted()
    {
        var mesh = new ModelMesh { MaterialAlpha = 0f };
        var off = new EffectMesh { Mesh = mesh, Alpha = t => 0.8, AlphaCtl = new TimeCtl { Start = 0, Stop = 1, Active = false } };
        Assert.That(off.Opacity(0.5, false), Is.EqualTo(0.0));
        Assert.That(off.Opacity(0.5, true), Is.EqualTo(0.8));
        var on = new EffectMesh { Mesh = mesh, Alpha = t => 0.8, AlphaCtl = new TimeCtl { Start = 0, Stop = 1, Active = true } };
        Assert.That(on.Opacity(0.5, false), Is.EqualTo(0.8));
    }

    /// <summary>The colour gate on a made-up mesh: no inactive colour controller is in the data, so this is its only test.
    /// Inactive and not started = the static emissive, started or active = the curve (Shade and HoColors).</summary>
    [Test]
    public void InactiveColourControllerKeepsTheStaticColourUnlessStarted()
    {
        var mesh = new ModelMesh { Emissive = new[] { 0.1f, 0.2f, 0.3f } };
        var anim = new ColorAnim { Target = 3, Curve = t => new[] { 0.9, 0.8, 0.7 }, Ctl = new TimeCtl { Start = 0, Stop = 1, Active = false } };
        var em = new EffectMesh { Mesh = mesh, Colors = { anim } };
        double[] emi = new double[3], dif = new double[3], amb = new double[3], spec = new double[3];
        em.Shade(0.5, false, emi, dif, amb);
        Assert.That(emi, Is.EqualTo(new[] { 0.1, 0.2, 0.3 }).Within(1e-6));
        em.HoColors(0.5, false, emi, spec);
        Assert.That(emi, Is.EqualTo(new[] { 0.1, 0.2, 0.3 }).Within(1e-6));
        em.Shade(0.5, true, emi, dif, amb);
        Assert.That(emi, Is.EqualTo(new[] { 0.9, 0.8, 0.7 }));
        em.HoColors(0.5, true, emi, spec);
        Assert.That(emi, Is.EqualTo(new[] { 0.9, 0.8, 0.7 }));
        anim.Ctl.Active = true;
        em.Shade(0.5, false, emi, dif, amb);
        Assert.That(emi, Is.EqualTo(new[] { 0.9, 0.8, 0.7 }));
    }
}
