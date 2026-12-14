using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The static field entities (Bakeable with IsStatic, FieldBuilder.IsStatic) whose NIF holds a particle system with an
/// emitter (EffectScene.Load), as FieldBuilder.ParticlesOf keeps them. The client updates a static entity only when it
/// enters the world and on a property change (ms2scenegraphservice.cpp:838-845, SceneGraphService.cpp:825), and an emitter
/// emits nothing on its first update (NiPSEmitParticlesCtlr.cpp:378-386), so only one a trigger event shows (the fade's start
/// and end each change a property: WorldService::FUN_141bd8860, CEntityShower::vfunc_2) draws its particles. Split here by
/// trigger kind and load visibility (the footprints load shown and the trigger's entry state hides them); the footprint
/// model (bg/common/eff_light_footprint.nif) on 02000331 must be among the trigger objects.
/// </summary>
[DataFixture]
public class StaticParticleCensusTests
{
    static void Census(string variable)
    {
        var nx = CoupleEmotionTableTests.NifXmlPath();
        if (nx == null) Assert.Ignore("MS2_NIFXML is not set and external/nifxml is not checked out");
        var spec = new NifSpec(nx);
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = new AssetIndex(packs);
        var systems = new Dictionary<string, (string Entry, int Systems)>(StringComparer.OrdinalIgnoreCase);
        int fields = 0, statics = 0;
        // by group: trigger-drawn loaded hidden, trigger-drawn loaded shown, other shown, other hidden
        var count = new Dictionary<string, int>();
        var where = new Dictionary<string, SortedSet<string>>();
        var models = new Dictionary<string, SortedSet<string>>();
        var perMap = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            foreach (var e in map.Entities)
            {
                if (!(e.HasMixin("Bakeable") && e.Bool("IsStatic"))) continue;
                var llid = FieldCollision.NifLlid(e);
                if (llid == null) continue;
                statics++;
                if (!systems.TryGetValue(llid, out var s))
                {
                    var (archive, entry) = assets.Resolve(llid);
                    int n = 0;
                    if (archive != null && entry != null)
                        try
                        {
                            var nif = NifFile.Load(spec, packs.Read(archive, entry));
                            if (nif.Blocks.Any(b => b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem"))
                                n = EffectScene.Load(nif).Systems.Count(d => d.Emitters.Count > 0);
                        }
                        catch (Exception) { }
                    systems[llid] = s = (entry, n);
                }
                if (s.Systems == 0) continue;
                bool trigger = TriggerObjects.KindOf(e.HasMixin) is TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube;
                string g = (trigger ? "trigger " : "other ") + (e.Bool("IsVisible", true) ? "shown" : "hidden");
                count[g] = count.GetValueOrDefault(g) + 1;
                (where.TryGetValue(g, out var w) ? w : where[g] = new SortedSet<string>()).Add(name);
                (models.TryGetValue(g, out var m) ? m : models[g] = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)).Add($"{s.Entry} ({s.Systems})");
                if (trigger) { string k = $"{name} {Path.GetFileName(s.Entry)}"; perMap[k] = perMap.GetValueOrDefault(k) + 1; }
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {statics} static model entities");
        foreach (var g in count.Keys.OrderBy(k => k))
            TestContext.Progress.WriteLine($"  {g}: {count[g]} entities on {where[g].Count} maps ({string.Join(", ", where[g].Take(40))}{(where[g].Count > 40 ? ", ..." : "")}); " +
                                           $"models {string.Join(", ", models[g])}");
        TestContext.Progress.WriteLine($"  trigger objects by map: {string.Join(", ", perMap.Select(kv => $"{kv.Key} x{kv.Value}"))}");
        Assert.That(perMap.Keys.Any(k => k.StartsWith("02000331", StringComparison.Ordinal) && k.EndsWith("eff_light_footprint.nif", StringComparison.OrdinalIgnoreCase)), Is.True,
                    "the footprint trigger meshes of 02000331 are not among the trigger static particle entities");
    }

    [Test] [GameData("kms")] public void KmsStaticParticleModels() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2StaticParticleModels() => Census("MS2_GMS2_DATA");
}
