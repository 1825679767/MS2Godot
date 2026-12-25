using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The effect level of detail (<see cref="EffectLod"/>): the Graphics option's effect step, the "Eff_LOD=n" user property that
/// CNifEffect::FUN_14154cf20 (nifeffectparam.cpp:1231-1257) culls by, and the xml part attribute lodSkipLevel.
/// </summary>
[NonParallelizable]
[DataFixture]
public class EffectLodTests
{
    const string Archive = "Resource/Model/Effect";

    [TestCase(null, 0)]
    [TestCase("", 0)]
    [TestCase("Eff_LOD=3", 3)]
    [TestCase("Eff_LOD=2\r\nOther=5", 2)]
    [TestCase("Other=1\r\nEff_LOD=1", 1)]
    [TestCase("Eff_LOD= 2", 2)]
    [TestCase("Eff_LOD=x", 0)]
    [TestCase("eff_lod=3", 0)]
    [TestCase("Eff_LOD=-1", -1)]
    [TestCase("Eff_LOD=12", 12)]
    public void TheTagIsReadWithFindAndAtoi(string text, int lod) => Assert.That(EffectLod.Parse(text), Is.EqualTo(lod));

    [Test]
    public void AnObjectIsCulledWhenTheStepIsBelowItsTag()
    {
        // tag 3: hidden at steps 1 and 2, drawn at 3; tag 2: hidden at 1; tag 1 and no tag: always drawn
        foreach (var (lod, level, culled) in new[]
        {
            (3, 1, true), (3, 2, true), (3, 3, false),
            (2, 1, true), (2, 2, false), (2, 3, false),
            (1, 1, false), (1, 2, false), (1, 3, false),
            (0, 1, false), (0, 3, false), (-1, 1, false),
        })
            Assert.That(EffectLod.Culls(lod, level), Is.EqualTo(culled), $"tag {lod} at step {level}");
    }

    [Test]
    public void APartAboveTheStepIsNotMade()
    {
        Assert.That(EffectLod.PartSkipped(0, 1), Is.False);
        Assert.That(EffectLod.PartSkipped(2, 1), Is.True);
        Assert.That(EffectLod.PartSkipped(2, 2), Is.False);
        Assert.That(EffectLod.PartSkipped(3, 2), Is.True);
        Assert.That(EffectLod.PartSkipped(3, 3), Is.False);
    }

    [Test]
    public void TheStepIsClampedToOneThroughThree()
    {
        int was = EffectLod.Step;
        try
        {
            EffectLod.Set(0); Assert.That(EffectLod.Step, Is.EqualTo(1));
            EffectLod.Set(9); Assert.That(EffectLod.Step, Is.EqualTo(3));
            EffectLod.Set(2); Assert.That(EffectLod.Step, Is.EqualTo(2));
            int changes = EffectLod.Changes;
            EffectLod.Set(2);
            Assert.That(EffectLod.Changes, Is.EqualTo(changes), "the same step is no change");
            EffectLod.Set(1);
            Assert.That(EffectLod.Changes, Is.EqualTo(changes + 1));
        }
        finally { EffectLod.Set(was); }
    }

    [Test]
    public void ThePartAttributeIsRead()
    {
        var x = XDocument.Parse("<ms2><effect type=\"nif\" filePath=\"a.nif\" lodSkipLevel=\"2\"/><effect type=\"nif\" filePath=\"b.nif\"/></ms2>");
        var parts = EffectTable.Parse(x).ToList();
        Assert.That(parts.Select(p => p.LodSkipLevel), Is.EqualTo(new[] { 2, 0 }));
    }

    /// <summary>Per step: the nodes the walk culls (tag above the step, or an ancestor's), and the meshes and particle systems
    /// under them.</summary>
    static (int nodes, int meshes, int systems) Hidden(EffectScene sc, int step)
    {
        bool Out(int i)
        {
            for (; i >= 0 && i < sc.Nodes.Count; i = sc.Nodes[i].Parent)
                if (EffectLod.Culls(sc.Nodes[i].Lod, step)) return true;
            return false;
        }
        int n = 0, m = 0, s = 0;
        for (int i = 0; i < sc.Nodes.Count; i++) if (Out(i)) n++;
        foreach (var e in sc.Meshes) if (Out(e.Node)) m++;
        foreach (var p in sc.Systems) if (Out(p.Node)) s++;
        return (n, m, s);
    }

    [Test, GameData]
    public void EveryEffectNifBySheetTag()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        int loaded = 0, failed = 0, tagged = 0;
        var values = new SortedDictionary<int, int>();
        var hidden = new (int nodes, int meshes, int systems)[4];
        var affected = new int[4];
        var samples = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in packs.List(Archive).Where(e => e.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)))
        {
            EffectScene sc;
            try { sc = EffectScene.Load(NifFile.Load(spec, packs.Read(Archive, entry))); } catch (Exception) { failed++; continue; }
            loaded++;
            if (!sc.AnyLod) continue;
            tagged++;
            foreach (var nd in sc.Nodes) if (nd.Lod != 0) values[nd.Lod] = values.GetValueOrDefault(nd.Lod) + 1;
            for (int step = 1; step <= 3; step++)
            {
                var h = Hidden(sc, step);
                if (h.nodes > 0) affected[step]++;
                hidden[step] = (hidden[step].nodes + h.nodes, hidden[step].meshes + h.meshes, hidden[step].systems + h.systems);
            }
            if (entry.Contains("spread", StringComparison.OrdinalIgnoreCase))
                samples[entry] = string.Join(",", sc.Nodes.Where(nd => nd.Lod != 0).Select(nd => $"{nd.Name}={nd.Lod}"));
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {loaded} effect nifs loaded ({failed} not), {tagged} carry Eff_LOD");
        TestContext.Out.WriteLine($"{DataSets.Var}:   tag values (nodes): {string.Join(", ", values.Select(v => $"{v.Key}x{v.Value}"))}");
        for (int step = 1; step <= 3; step++)
            TestContext.Out.WriteLine($"{DataSets.Var}:   step {step}: {affected[step]} nifs lose a part; nodes {hidden[step].nodes}, meshes {hidden[step].meshes}, particle systems {hidden[step].systems}");
        foreach (var kv in samples) TestContext.Out.WriteLine($"{DataSets.Var}:   {kv.Key}: {kv.Value}");
        Assert.That(affected[3], Is.EqualTo(0), "step 3 hides nothing: no tag is above 3");
        // restore (the client data with our patch package), the raw KMS client and the GMS2 sets (2021 and the later Steam build) differ by tens to hundreds of files, so
        // each is pinned, picked by the number of nifs in the data read (a gate may point either variable at any of them); the
        // tags under mesh-particle masters are not counted (AMasterParticleTagIsNeverMet)
        var wants = new Dictionary<int, string>
        {
            [10480] = "10480 loaded, 2012 tagged; 1x4530 2x3466 3x4154; step 1: 1754 nifs 15822 nodes 6894 meshes 1563 systems; step 2: 1470 nifs 9079 nodes 3304 meshes 1306 systems",
            [10448] = "10448 loaded, 2008 tagged; 1x4508 2x3452 3x4140; step 1: 1751 nifs 15774 nodes 6871 meshes 1562 systems; step 2: 1467 nifs 9059 nodes 3294 meshes 1305 systems",
            [10183] = "10183 loaded, 2001 tagged; 1x4495 2x3444 3x4136; step 1: 1744 nifs 15740 nodes 6865 meshes 1555 systems; step 2: 1464 nifs 9045 nodes 3291 meshes 1301 systems",
            [10472] = "10472 loaded, 2012 tagged; 1x4530 2x3466 3x4154; step 1: 1754 nifs 15822 nodes 6894 meshes 1563 systems; step 2: 1470 nifs 9079 nodes 3304 meshes 1306 systems",   // the Chinese data
            [10486] = "10486 loaded, 2012 tagged; 1x4530 2x3466 3x4154; step 1: 1754 nifs 15822 nodes 6894 meshes 1563 systems; step 2: 1470 nifs 9079 nodes 3304 meshes 1306 systems",   // the later GMS2 build (Steam depot)
        };
        Assert.That(wants.TryGetValue(loaded + failed, out var want), Is.True, $"{DataSets.Var}: no pin for a data set with {loaded + failed} effect nifs");
        string got = $"{loaded} loaded, {tagged} tagged; {string.Join(" ", values.Select(v => $"{v.Key}x{v.Value}"))}; "
            + $"step 1: {affected[1]} nifs {hidden[1].nodes} nodes {hidden[1].meshes} meshes {hidden[1].systems} systems; "
            + $"step 2: {affected[2]} nifs {hidden[2].nodes} nodes {hidden[2].meshes} meshes {hidden[2].systems} systems";
        Assert.That(got, Is.EqualTo(want), $"{DataSets.Var}: the Eff_LOD census");
    }

    [Test, GameData]
    public void TheSpreadStarRingIsHiddenBelowStepThree()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var sc = EffectScene.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(Archive, "ch/skill/assassin/eff_assassin_spreadstar_cast_01_a.nif")));
        var ring = sc.Nodes.Where(n => n.Name is "Plane102" or "Plane12").ToList();
        Assert.That(ring, Is.Not.Empty);
        Assert.That(ring.Select(n => n.Lod), Is.All.EqualTo(3));
        Assert.That(Hidden(sc, 1).meshes, Is.GreaterThan(0), "step 1");
        Assert.That(Hidden(sc, 2).meshes, Is.GreaterThan(0), "step 2");
        Assert.That(Hidden(sc, 3), Is.EqualTo((0, 0, 0)), "step 3 draws every part");
    }

    /// <summary>The walk goes down the scene graph from the root (Unk_NodeQueue); a mesh-particle system's master particles hang
    /// under no node, so their tags are never met and every clone draws at every step. Ground divide tags 7 nodes under its
    /// masters.</summary>
    [Test, GameData]
    public void AMasterParticleTagIsNeverMet()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var nif = NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(Archive, "ch/skill/runeblader/eff_runeblader_grounddivide_cast_01_a.nif"));
        var sc = EffectScene.Load(nif);
        var masters = sc.Systems.SelectMany(s => s.MasterNodes).SelectMany(g => g).Distinct().ToList();
        Assert.That(masters.Count(nd => ModelData.EffLod(nif, sc.Nodes[nd].Block) > 1), Is.EqualTo(7), "tags under the masters in the file");
        Assert.That(masters.Select(nd => sc.Nodes[nd].Lod), Is.All.EqualTo(0), "no master node is culled");
        for (int step = 1; step <= 3; step++)
            foreach (var nd in masters)
                for (int i = nd; i >= 0; i = sc.Nodes[i].Parent)
                    Assert.That(EffectLod.Culls(sc.Nodes[i].Lod, step), Is.False, $"step {step}: master node {sc.Nodes[nd].Name}");
    }

    [Test, GameData]
    public void EveryEffectXmlPartLodSkipLevel()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        int xmls = 0, parts = 0, nifParts = 0;
        var levels = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("effect/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch (Exception) { continue; }
            xmls++;
            foreach (var p in EffectTable.Parse(x))
            {
                parts++;
                bool nif = !string.IsNullOrEmpty(p.FilePath) && p.FilePath.EndsWith(".nif", StringComparison.OrdinalIgnoreCase);
                if (nif) nifParts++;
                if (p.LodSkipLevel == 0) continue;
                string key = $"{(nif ? "nif" : p.Type)} level {p.LodSkipLevel}";
                levels[key] = levels.GetValueOrDefault(key) + 1;
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {xmls} effect xmls, {parts} parts ({nifParts} nif); lodSkipLevel: {(levels.Count == 0 ? "none" : string.Join(", ", levels.Select(v => $"{v.Key} x{v.Value}")))}");
        // pinned per data set, picked by the number of effect xmls read (restore and the raw KMS client agree; GMS2 differs)
        var wants = new Dictionary<int, string>
        {
            [14780] = "14780 xmls, 35461 parts, 20495 nif; nif level 1 x6, nif level 2 x6, nif level 3 x6",
            [14713] = "14713 xmls, 34596 parts, 20099 nif; nif level 1 x6",
            [14826] = "14826 xmls, 35584 parts, 20574 nif; nif level 1 x6, nif level 2 x13, nif level 3 x11, swoosh level 2 x4",   // the Chinese data
            [15205] = "15205 xmls, 35761 parts, 20726 nif; nif level 1 x6, nif level 2 x13, nif level 3 x11, swoosh level 2 x4",   // the later GMS2 build
        };
        Assert.That(wants.TryGetValue(xmls, out var want), Is.True, $"{DataSets.Var}: no pin for a data set with {xmls} effect xmls");
        Assert.That($"{xmls} xmls, {parts} parts, {nifParts} nif; {string.Join(", ", levels.Select(v => $"{v.Key} x{v.Value}"))}", Is.EqualTo(want), $"{DataSets.Var}: lodSkipLevel census");
    }

    /// <summary>The effect xml names the model-only nif path (EffectNif.Build) is asked for, with where each came from: an item's
    /// characterIdle effect (item rows: itemdata/ on KMS, item/ per file on GMS2; "idle") and the select screen pose's "effect_"
    /// keys (anikeyinfo/male.xml and female.xml; "pose"). Read with a plain scan of every row, so a row no character wears is
    /// counted too.</summary>
    internal static SortedDictionary<string, string> ModelOnlyEffectXmls(PackSet packs, out int idleItems, out int poseKeys)
    {
        var names = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        idleItems = poseKeys = 0;
        void Add(string name, string from) => names[name] = names.TryGetValue(name, out var was) && was != from ? "idle+pose" : from;
        foreach (var entry in packs.List("Xml").Where(e => (e.StartsWith("itemdata/", StringComparison.Ordinal) || e.StartsWith("item/", StringComparison.Ordinal)) && e.EndsWith(".xml", StringComparison.Ordinal)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch (Exception) { continue; }
            if (x?.Root == null) continue;
            foreach (var e in x.Root.Descendants("effect"))
                if ((string)e.Attribute("characterIdle") is { Length: > 0 } fx) { idleItems++; Add(fx, "idle"); }
        }
        foreach (var entry in new[] { "anikeyinfo/male.xml", "anikeyinfo/female.xml" })
        {
            if (!packs.Exists("Xml", entry)) continue;
            foreach (var k in PackXml.Parse(packs.Read("Xml", entry)).Root.Descendants("key"))
                if (((string)k.Attribute("name") ?? "").StartsWith("effect_", StringComparison.Ordinal)) { poseKeys++; Add(((string)k.Attribute("name"))["effect_".Length..], "pose"); }
        }
        return names;
    }

    /// <summary>EffectNif.Build (an item's idle effect, the select screen's pose effect) makes a CNifEffect part's nif as a plain
    /// model. The census of what that path loads: how many nifs carry Eff_LOD tags on a mesh it draws, and how many parts a
    /// lodSkipLevel above 1 (which the callers test themselves). Pinned, so a new tagged nif shows here.</summary>
    [Test, GameData]
    public void TheModelOnlyEffectNifsWithAnEffLodTag()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        var spec = new NifSpec(NifEnv.NifXml());
        var table = new EffectTable(packs);
        var names = ModelOnlyEffectXmls(packs, out int idleItems, out int poseKeys);
        int missing = 0, nifParts = 0, skipped = 0, loaded = 0, failed = 0;
        var nifs = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (n, from) in names)
        {
            var parts = table.Get(n);
            if (parts == null) { missing++; continue; }
            foreach (var p in parts)
            {
                if (p.Type != "nif" || string.IsNullOrEmpty(p.FilePath)) continue;
                nifParts++;
                if (p.LodSkipLevel > 1) skipped++;
                string nifName = p.FilePath.Replace('\\', '/').ToLowerInvariant();
                nifs[nifName] = nifs.TryGetValue(nifName, out var was) && was != from ? "idle+pose" : from;
            }
        }
        var tagged = new List<string>();
        var timeDiffers = new List<string>();
        int timedWithoutTransform = 0;
        foreach (var (entry, from) in nifs)
        {
            ModelData md; int[] lod; NifFile nif;
            try { nif = NifFile.Load(spec, packs.Read(Archive, entry)); md = ModelData.Load(nif); lod = ModelData.MeshEffLod(nif, md); } catch (Exception) { failed++; continue; }
            loaded++;
            // the recheck of a duration-0 part reads the same controller time as an EffectInstance (scene.Duration), every
            // controller kind; the transform keys alone (KfAnimation.FromControllers) miss alpha, uv, flip and particle controllers
            double time = EffectScene.ControllerTime(nif);
            if (time != EffectScene.Load(nif).Duration) timeDiffers.Add(entry);
            if (time > 1e-6 && KfAnimation.FromControllers(nif) == null) timedWithoutTransform++;
            if (lod.Any(t => t > 0)) tagged.Add($"{entry} ({from}): {lod.Count(t => t > 0)} of {md.Meshes.Count} meshes, tags {string.Join(",", lod.Where(t => t > 0).OrderBy(t => t))}");
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {idleItems} item rows with characterIdle, {poseKeys} select pose effect keys -> {names.Count} effect xmls ({missing} not found), {nifParts} nif parts, {nifs.Count} nifs ({loaded} loaded, {failed} not); parts with lodSkipLevel above 1: {skipped}; nifs with a tagged mesh: {tagged.Count}");
        foreach (var t in tagged) TestContext.Out.WriteLine($"{DataSets.Var}:   {t}");
        TestContext.Out.WriteLine($"{DataSets.Var}: nifs with controller time but no transform keys: {timedWithoutTransform}");
        Assert.That(timeDiffers, Is.Empty, $"{DataSets.Var}: EffectScene.ControllerTime against EffectScene.Duration");
        Assert.That(skipped, Is.EqualTo(0), $"{DataSets.Var}: a nif part above lodSkipLevel 1 on the model-only path");
        // pinned per data set, picked by what the data has (a gate may point either variable at either): the KMS clients (restore
        // and raw) have the select pose keys and the one tagged pose nif; GMS2 has no pose key and no tagged idle nif
        var wants = new Dictionary<(int, int), string[]>
        {
            [(192, 110)] = new[] { "ch/skill/runeblader/eff_runeblader_bore_cast_01.nif (pose): 3 of 6 meshes, tags 1,2,3" },
            [(210, 110)] = new[] { "ch/skill/runeblader/eff_runeblader_bore_cast_01.nif (pose): 3 of 6 meshes, tags 1,2,3" },     // the Chinese data
            [(166, 0)] = Array.Empty<string>(),
            [(245, 0)] = Array.Empty<string>(),   // the later GMS2 build: more idle rows, still no pose key and no tagged idle nif
        };
        Assert.That(wants.TryGetValue((idleItems, poseKeys), out var want), Is.True, $"{DataSets.Var}: no pin for a data set with {idleItems} idle rows and {poseKeys} pose keys");
        Assert.That(tagged, Is.EqualTo(want), $"{DataSets.Var}: the tagged nifs on the model-only path");
    }
}
