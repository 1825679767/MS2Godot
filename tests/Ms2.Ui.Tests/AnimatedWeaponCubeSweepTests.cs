using System.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every map object weapon cube (MS2CubeProp with IsObjectWeapon, the first cube of its cell) and every field lift (MS2Liftable)
/// whose model animates itself: a transform controller on a bone or a rigid mesh of its nif (<see cref="SelfAnimation.MovesModel"/>,
/// the test world/FieldProps.TakesModel makes). The field draws such an entity as its own props node, not as MultiMesh rows, so
/// the pick outline (SetEntityHighlight, util.cpp:1426-1435) and the away hide (FUN_1410caf20, cubemapinformationservice_3.cpp:
/// 3135-3160) must reach that node: world/FieldInteractDraws.HighlightCube and world/FieldCubes.ShowMap (FieldProps.SetAway) do,
/// game/tests/AnimatedWeaponCubeCheck checks them on a field. A dynamic weapon cube or lift whose model has emitting particle
/// systems runs them as their own effect (FieldBuilder.ParticleEntities, world/FieldEffects.BuildParticles): the away hides
/// those too (world/FieldCubes.Particles); no lift has any. The counts pin the list those paths cover.
/// </summary>
[DataFixture]
public class AnimatedWeaponCubeSweepTests
{
    [Test]
    [GameData]
    [DataCase("MS2_DATA", 8507, 1744, 481, 14, 1459, 0,
        "lift MS2Liftable 14, weapon Interaction_fragment_A02_ 20, weapon MS2CubeProp 59, weapon MS2TriggerCube 10, weapon co_liftup_chickencage_A01_M 98, weapon co_liftup_drum_A01_M 72, weapon he_ground_grass"
        + "_A03_ 18, weapon he_liftup_Bomb_A01_ 702, weapon he_liftup_magnet_A01_ 511, weapon hv_liftup_redlapenta_A01_ 62, weapon ks_lfitup_plants_A01_ 23, weapon ks_lfitup_streetlamp_A01_ 13, weapon ks_lfitup_timebomb_A01_ 17, weapon lu_liftup_toyball_A01_M_ 86, weapon sf_liftup_incubator_A01_M_ 45, weapon sw_liftup_drum_A02_S 8")]
    [DataCase("MS2_GMS2_DATA", 8472, 1744, 481, 14, 1454, 0,
        "lift MS2Liftable 14, weapon Interaction_fragment_A02_ 20, weapon MS2CubeProp 59, weapon MS2TriggerCube 10, weapon co_liftup_chickencage_A01_M 98, weapon co_liftup_drum_A01_M 72, weapon he_ground_grass"
        + "_A03_ 18, weapon he_liftup_Bomb_A01_ 702, weapon he_liftup_magnet_A01_ 511, weapon hv_liftup_redlapenta_A01_ 62, weapon ks_lfitup_plants_A01_ 23, weapon ks_lfitup_streetlamp_A01_ 13, weapon ks_lfitup_timebomb_A01_ 17, weapon lu_liftup_toyball_A01_M_ 86, weapon sf_liftup_incubator_A01_M_ 45, weapon sw_liftup_drum_A02_S 8")]
    public void EveryWeaponCubeAndLiftWhoseModelAnimatesItselfIsCounted(string variable, int weapons, int animatedWeapons, int lifts, int animatedLifts,
        int particleWeapons, int particleLifts, string models)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS counts pin KMS maps and models");
        using var packs = new PackSet(RcGap.Data(variable));
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = Spec();
        var moves = new Dictionary<string, (bool? Moves, bool Particles)>(StringComparer.OrdinalIgnoreCase);
        int w = 0, aw = 0, l = 0, al = 0, noModel = 0, wp = 0, lp = 0;
        var particleModels = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var particleMaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byModel = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var byMap = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var liftMaps = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = x["xblock/".Length..^".xblock".Length];
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, name, out map)) { continue; }
            var cells = new CubeCellMap();
            foreach (var e in map.Entities)
            {
                bool lift = e.HasMixin(LiftableObjects.Model);
                bool weapon = false;
                if (e.HasMixin("MS2CubeProp"))
                {
                    var p = e.Position;
                    var at = new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z);
                    var t = CubeCellMap.MapTraits(e.Get);
                    // the map keeps the first cube of a cell (CubeCellMap.AddMapCube)
                    weapon = cells.AddMapCube(CubeCell.Of(at), at, t) && t.Weapon;
                }
                if (!weapon && !lift) continue;
                if (weapon) w++; else l++;
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) { noModel++; continue; }
                if (!moves.TryGetValue(llid, out var mp)) moves[llid] = mp = Moves(spec, packs, assets, llid);
                var m = mp.Moves;
                if (m == null) { noModel++; continue; }
                // a dynamic entity's particle systems run as their own effect (FieldBuilder.ParticleEntities): they hide with it
                if (mp.Particles && !(e.HasMixin("Bakeable") && e.Bool("IsStatic")))
                {
                    if (weapon) wp++; else lp++;
                    string pk = $"{(weapon ? "weapon" : "lift")} {e.ModelName}";
                    particleModels[pk] = particleModels.GetValueOrDefault(pk) + 1;
                    particleMaps[name] = particleMaps.GetValueOrDefault(name) + 1;
                }
                if (m != true) continue;
                if (weapon) aw++; else al++;
                string key = $"{(weapon ? "weapon" : "lift")} {e.ModelName}";
                byModel[key] = byModel.GetValueOrDefault(key) + 1;
                var maps = weapon ? byMap : liftMaps;
                maps[name] = maps.GetValueOrDefault(name) + 1;
            }
        }
        string list = string.Join(", ", byModel.Select(kv => $"{kv.Key} {kv.Value}"));
        TestContext.Out.WriteLine($"{variable}: weapon cubes {w} (animated {aw}, particles {wp}), lifts {l} (animated {al}, particles {lp}), no model {noModel}");
        TestContext.Out.WriteLine($"  particle models: {string.Join(", ", particleModels.Select(kv => $"{kv.Key} {kv.Value}"))}");
        TestContext.Out.WriteLine($"  models: {list}");
        TestContext.Out.WriteLine($"  weapon maps {byMap.Count}: {string.Join(", ", byMap.Select(kv => $"{kv.Key} {kv.Value}"))}");
        TestContext.Out.WriteLine($"  particle maps {particleMaps.Count}: {string.Join(", ", particleMaps.Select(kv => $"{kv.Key} {kv.Value}"))}");
        TestContext.Out.WriteLine($"  lift maps {liftMaps.Count}: {string.Join(", ", liftMaps.Select(kv => $"{kv.Key} {kv.Value}"))}");
        Assert.That((w, aw, l, al), Is.EqualTo((weapons, animatedWeapons, lifts, animatedLifts)), list);
        Assert.That((wp, lp), Is.EqualTo((particleWeapons, particleLifts)), string.Join(", ", particleModels.Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.That(list, Is.EqualTo(models));
    }

    // whether the llid's model animates itself as FieldBuilder.ReadAsset loads it (a KFM path reads the KFM's nif; null: no
    // model), and whether it has emitting particle systems (EffectScene.LoadParticlesOnly, FieldBuilder.ParticlesOf)
    static (bool?, bool) Moves(NifSpec spec, PackSet packs, AssetIndex assets, string llid)
    {
        try
        {
            var (archive, entry) = assets.Resolve(llid);
            if (entry == null || !packs.Exists(archive, entry)) return (null, false);
            var nif = GlowWeights.Load(spec, packs, archive, KfmFile.ModelEntry(packs, archive, entry));
            var md = ModelData.Load(nif);
            KfAnimation anim;
            try { anim = KfAnimation.FromControllers(nif, loopWhenAnyLoops: true); } catch (Exception) { anim = null; }
            bool particles;
            try { particles = EffectScene.LoadParticlesOnly(nif, started: false) != null; } catch (Exception) { particles = false; }
            return (SelfAnimation.MovesModel(anim, md), particles);
        }
        catch (Exception) { return (null, false); }
    }

    static NifSpec Spec()
    {
        var nx = Environment.GetEnvironmentVariable("MS2_NIFXML");
        if (string.IsNullOrEmpty(nx))
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) { nx = Path.Combine(dir.FullName, "external", "nifxml", "nif.xml"); break; }
        if (string.IsNullOrEmpty(nx) || !File.Exists(nx)) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        return new NifSpec(nx);
    }
}
