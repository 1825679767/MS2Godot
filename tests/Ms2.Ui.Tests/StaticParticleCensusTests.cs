using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The static field entities (Bakeable with IsStatic, FieldBuilder.IsStatic) whose NIF holds a particle system with an
/// emitter (EffectScene.Load), as FieldBuilder.ParticlesOf keeps them. A static entity is updated only when it enters the
/// world and on a property change, and an emitter emits nothing on its first update (NiPSEmitParticlesCtlr.cpp:378-386), so
/// its own particle systems draw nothing. A UseInstancing copy in an instancing of two or more draws the instancing source's
/// systems instead (EntityInstancing::FUN_1411c58d0, entityinstancing.cpp:226-262), and the source's meshes are updated only
/// while a trigger mesh's or rope's fade of a copy makes the instancing dirty (meshinstancing.cpp:114-142;
/// entityinstancing.cpp:299-366): FieldBuilder.InstancedParticleBatches. UseInstancingUpdate updates the instancing's root
/// alone (meshinstancing.cpp:133-134) and a trigger cube sets IsVisible alone (triggeractioncli.cpp:818-822); the run list
/// counts the instancings they would add ("every frame", "cube only"). Split here by trigger kind and load visibility. The trigger
/// objects are listed by map and model with their instancing flags ("inst" UseInstancing, "instupd" UseInstancingUpdate). The
/// footprint model (bg/common/eff_light_footprint.nif) on 02000331 must be among them.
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
        var unread = new UnreadFiles();
        int fields = 0, statics = 0;
        // by group: trigger-drawn loaded hidden, trigger-drawn loaded shown, other shown, other hidden
        var count = new Dictionary<string, int>();
        var where = new Dictionary<string, SortedSet<string>>();
        var models = new Dictionary<string, SortedSet<string>>();
        var perMap = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // the instancings FieldBuilder.InstancedParticleBatches runs, by map: model, copies (trigger-switched copies), and why
        var run = new List<string>();
        int runCopies = 0, notRunInstancings = 0, notRunLone = 0, notRunEvery = 0, notRunCube = 0;
        foreach (var x in packs.List(XBlock.Archive))
        {
            if (!x.StartsWith("xblock/", StringComparison.OrdinalIgnoreCase) || !x.EndsWith(".xblock", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileNameWithoutExtension(x);
            var map = FieldMap.Load(packs, flats, name);
            fields++;
            int grid = FieldData.FindByXBlock(packs, name)?.InstancingGrid ?? 0;
            var batches = new Dictionary<(string, int, int, int, float, float, float, bool, bool), List<FieldEntity>>();
            var order = new List<List<FieldEntity>>();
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
                        n = unread.Read(entry, () =>
                        {
                            var nif = NifFile.Load(spec, packs.Read(archive, entry));
                            return nif.Blocks.Any(b => b.Type is "NiPSParticleSystem" or "NiPSMeshParticleSystem")
                                ? EffectScene.Load(nif, started: false).Systems.Count(d => d.Emitters.Count > 0) : 0;
                        });
                    systems[llid] = s = (entry, n);
                }
                if (s.Systems == 0) continue;
                if (e.Bool("IsVisible", true))
                {
                    if (!e.Bool("UseInstancing")) notRunLone++;
                    else
                    {
                        // FieldBuilder.InstancingKey: the model, the instancing cell, MaterialColor, IsCastingShadow, IsReceivingShadow
                        var p = e.Position;
                        var c = e.Numbers("MaterialColor");
                        bool rgb = c != null && c.Length >= 3;
                        var key = (llid.ToLowerInvariant(), grid != 0 ? (int)(float)p.X / grid : 0, grid != 0 ? (int)(float)p.Y / grid : 0, grid != 0 ? (int)(float)p.Z / grid : 0,
                                   rgb ? (float)c[0] : 0.70588237f, rgb ? (float)c[1] : 0.70588237f, rgb ? (float)c[2] : 0.70588237f,
                                   e.Bool("IsCastingShadow", true), e.Bool("IsReceivingShadow", true));
                        if (!batches.TryGetValue(key, out var list)) { batches[key] = list = new List<FieldEntity>(); order.Add(list); }
                        list.Add(e);
                    }
                }
                bool trigger = TriggerObjects.KindOf(e.HasMixin) is TriggerObjectKind.Mesh or TriggerObjectKind.Rope or TriggerObjectKind.Cube;
                string g = (trigger ? "trigger " : "other ") + (e.Bool("IsVisible", true) ? "shown" : "hidden");
                count[g] = count.GetValueOrDefault(g) + 1;
                (where.TryGetValue(g, out var w) ? w : where[g] = new SortedSet<string>()).Add(name);
                (models.TryGetValue(g, out var m) ? m : models[g] = new SortedSet<string>(StringComparer.OrdinalIgnoreCase)).Add($"{s.Entry} ({s.Systems})");
                if (trigger) { string k = $"{name} {Path.GetFileName(s.Entry)}{(e.Bool("UseInstancing") ? " inst" : "")}{(e.Bool("UseInstancingUpdate") ? " instupd" : "")}"; perMap[k] = perMap.GetValueOrDefault(k) + 1; }
            }
            foreach (var b in order)
            {
                int switched = b.Count(x => TriggerObjects.KindOf(x.HasMixin) is TriggerObjectKind.Mesh or TriggerObjectKind.Rope);
                int cubes = b.Count(x => TriggerObjects.KindOf(x.HasMixin) is TriggerObjectKind.Cube);
                bool every = b[0].Bool("UseInstancingUpdate");
                if (b.Count < 2) { notRunLone++; continue; }
                if (switched == 0)
                {
                    notRunInstancings++;
                    if (every) notRunEvery++;
                    if (cubes > 0) notRunCube++;
                    continue;
                }
                run.Add($"{name} {Path.GetFileName(systems[FieldCollision.NifLlid(b[0])!].Entry)} x{b.Count} ({switched} switched{(every ? ", every frame" : "")})");
                runCopies += b.Count;
            }
        }
        TestContext.Progress.WriteLine($"{variable}: {fields} fields, {statics} static model entities");
        foreach (var g in count.Keys.OrderBy(k => k))
            TestContext.Progress.WriteLine($"  {g}: {count[g]} entities on {where[g].Count} maps ({string.Join(", ", where[g].Take(40))}{(where[g].Count > 40 ? ", ..." : "")}); " +
                                           $"models {string.Join(", ", models[g])}");
        TestContext.Progress.WriteLine($"  trigger objects by map: {string.Join(", ", perMap.Select(kv => $"{kv.Key} x{kv.Value}"))}");
        TestContext.Progress.WriteLine($"  instancings run: {run.Count}, {runCopies} copies: {string.Join(", ", run)}; not run: {notRunInstancings} instancings no trigger mesh or rope switches ({notRunEvery} every frame, {notRunCube} cube only), {notRunLone} lone or batch-of-one shown entities");
        unread.Check();
        Assert.That(run.Any(r => r.StartsWith("02000331", StringComparison.OrdinalIgnoreCase) && r.Contains("eff_light_footprint.nif", StringComparison.OrdinalIgnoreCase)), Is.True,
                    "the footprints of 02000331 are not in a run instancing");
        Assert.That(perMap.Keys.Any(k => k.StartsWith("02000331", StringComparison.Ordinal) && k.Contains("eff_light_footprint.nif", StringComparison.OrdinalIgnoreCase)), Is.True,
                    "the footprint trigger meshes of 02000331 are not among the trigger static particle entities");
    }

    [Test] [GameData("kms")] public void KmsStaticParticleModels() => Census("MS2_DATA");
    [Test] [GameData("gms2")] public void Gms2StaticParticleModels() => Census("MS2_GMS2_DATA");
}
