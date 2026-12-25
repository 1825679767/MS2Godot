using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// <see cref="KfmFile.ModelEntry"/>: a model path that names a KFM reads the KFM's nif. An interact mesh's reactable model
/// may be a KFM (52020001_qd's MS2InteractMesh0 swaps to the 23000056_b_robothyperboosterblue.kfm robot); the field build read
/// it as a nif and the load threw an out-of-range, so the robot was not drawn. Every KFM a field entity names and every KFM
/// of the npc archive load through it.
/// </summary>
[DataFixture]
public class KfmModelEntryTests
{
    const string NpcArchive = "Resource/Model/Npc";

    static readonly string[] MissingCn =
    {
        "02020026_m_stonerak", "02020027_m_halstonerak", "02020028_m_spokrak", "02020066_l_stumpaxe", "02020067_m_stump", "02020151_m_stumpgreen",
        "02020152_m_stumpblue", "02020153_m_stumpdarkbrown", "21000236_m_bearpandaminibamboo", "21000239_m_bearbabypanda",
        "21000764_m_sewagetriosmallbluegreen", "22000024_n_bearpandabigbamboo",
    };

    [Test, GameData]
    public void TheRobotKfmReadsItsNif()
    {
        using var packs = new PackSet(DataSets.Dir());
        const string kfm = "23/23000056/23000056_b_robothyperboosterblue.kfm";
        if (!packs.Exists(NpcArchive, kfm)) Assert.Ignore("the data set has no 23000056 robot");
        string nif = KfmFile.ModelEntry(packs, NpcArchive, kfm);
        Assert.That(nif, Does.EndWith(".nif"));
        Assert.That(packs.Exists(NpcArchive, nif), nif);
        var md = ModelData.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(NpcArchive, nif)));
        Assert.That(md.Meshes, Is.Not.Empty);
        Assert.That(KfmFile.ModelEntry(packs, NpcArchive, nif), Is.EqualTo(nif), "a nif is itself");
    }

    /// <summary>Every KFM of the npc archive parses and names a nif of the archive that loads as a model.</summary>
    [Test, GameData]
    public void EveryNpcKfmLoadsWithItsNif()
    {
        using var packs = new PackSet(DataSets.Dir());
        var spec = new NifSpec(NifEnv.NifXml());
        var kfms = packs.List(NpcArchive).Where(e => e.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)).ToList();
        var bad = new List<string>();
        var noNif = new List<string>();
        foreach (var e in kfms)
        {
            try
            {
                KfmFile.Load(packs, NpcArchive, e);
                string nif = KfmFile.ModelEntry(packs, NpcArchive, e);
                if (!packs.Exists(NpcArchive, nif)) { noNif.Add($"{e} -> {nif}"); continue; }
                ModelData.Load(NifFile.Load(spec, packs.Read(NpcArchive, nif)));
            }
            catch (Exception x) { bad.Add($"{e}: {x.GetType().Name}: {x.Message}"); }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {kfms.Count} npc kfms, {bad.Count} throw, {noNif.Count} name a nif the archive lacks: " + string.Join(", ", noNif));
        Assert.That(kfms.Count, Is.GreaterThan(1000), "the npc archive holds few KFMs: the data changed");
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
        // twelve KFMs of the Chinese data name a nif the data does not hold
        if (DataSets.Name == "cms2")
            noNif.RemoveAll(n => MissingCn.Any(k => n.Contains(k, StringComparison.OrdinalIgnoreCase)));
        Assert.That(noNif, Is.Empty, "a KFM's nif is not where it names it");
    }

    /// <summary>KfmFile.Resolve: "." skipped, ".." the parent folder, a sub folder kept, lower case.</summary>
    [Test]
    public void ResolveFollowsDotsFromTheKfmFolder()
    {
        const string kfm = "11/11003583/11003583_m_conder.kfm";
        Assert.That(KfmFile.Resolve(kfm, @".\..\11003534\11003534_M_Conder.nif"), Is.EqualTo("11/11003534/11003534_m_conder.nif"));
        Assert.That(KfmFile.Resolve(kfm, @".\Attack_01_A.kf"), Is.EqualTo("11/11003583/attack_01_a.kf"));
        Assert.That(KfmFile.Resolve(kfm, "X.nif"), Is.EqualTo("11/11003583/x.nif"));
        Assert.That(KfmFile.Resolve(kfm, @"sub\X.nif"), Is.EqualTo("11/11003583/sub/x.nif"));
        Assert.That(KfmFile.Resolve("top.kfm", @"..\X.nif"), Is.EqualTo("x.nif"), "no folder above the root");
        Assert.That(KfmFile.ResolveIn("11/11003583", @".\..\11003534\Idle_A.kf"), Is.EqualTo("11/11003534/idle_a.kf"));
    }

    /// <summary>
    /// Every KFM of the model archives the npcs and mounts read: its nif and each sequence's kf resolved from the KFM's folder
    /// (<see cref="KfmFile.Resolve"/>) against the old joins (the nif's path with its leading dots and slashes cut, a kf's file
    /// name, put in the KFM's folder). Two npc KFMs name their files in a sibling folder ("..\11003534\..."): the old joins
    /// found neither their nif nor their kfs. Every file the old joins found is the same file now, and no KFM whose nif was
    /// found before gains a kf, so the npc bakes made before are unchanged (the two KFMs had no nif, so no bake).
    /// </summary>
    [Test, GameData]
    public void KfmFilesResolveFromTheKfmFolder()
    {
        using var packs = new PackSet(DataSets.Dir());
        string[] archives = { NpcArchive, "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };
        int kfmCount = 0, kfs = 0, kfFound = 0, kfFoundOld = 0, nifFound = 0, nifFoundOld = 0;
        var dotdot = new List<string>();
        var moved = new List<string>();
        var gained = new List<string>();
        var kfMissing = new List<string>();
        foreach (var a in archives)
            foreach (var e in packs.List(a).Where(n => n.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                KfmFile k;
                try { k = KfmFile.Load(packs, a, e); } catch (Exception) { continue; }
                kfmCount++;
                string folder = e[..e.LastIndexOf('/')];
                if (k.Nif.Contains("..") || k.Sequences.Any(s => s.KfPath.Contains(".."))) dotdot.Add($"{a}/{e}");
                string nifOld = $"{folder}/{k.Nif.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant()}", nifNew = KfmFile.Resolve(e, k.Nif);
                bool hadNif = packs.Exists(a, nifOld);
                if (hadNif) nifFoundOld++;
                if (packs.Exists(a, nifNew)) nifFound++;
                if (hadNif && nifOld != nifNew) moved.Add($"{a}/{e}: nif {nifOld} -> {nifNew}");
                foreach (var s in k.Sequences)
                {
                    kfs++;
                    string o = $"{folder}/{Path.GetFileName(s.KfPath.Replace('\\', '/')).ToLowerInvariant()}", n = KfmFile.Resolve(e, s.KfPath);
                    bool oe = packs.Exists(a, o), ne = packs.Exists(a, n);
                    if (oe) kfFoundOld++;
                    if (ne) kfFound++; else kfMissing.Add($"{a}/{e}: {s.KfPath}");
                    if (oe && o != n) moved.Add($"{a}/{e}: kf {o} -> {n}");
                    if (!oe && ne && hadNif) gained.Add($"{a}/{e}: kf {n}");
                }
            }
        TestContext.Out.WriteLine($"{DataSets.Var}: {kfmCount} kfms: {nifFound} nifs found (old join {nifFoundOld}); {kfs} sequences: {kfFound} kfs found "
            + $"(old join {kfFoundOld}), {kfMissing.Count} not in the archive; {dotdot.Count} name \"..\": " + string.Join(", ", dotdot));
        TestContext.Out.WriteLine("kfs not in the archive: " + string.Join(", ", kfMissing.Take(60)));
        Assert.That(kfmCount, Is.GreaterThan(1000));
        Assert.That(moved, Is.Empty, "a file the old join found is another entry now:\n" + string.Join("\n", moved.Take(30)));
        Assert.That(gained, Is.Empty, "a KFM whose nif was found before gains a kf (its bake changes):\n" + string.Join("\n", gained.Take(30)));
        Assert.That(nifFound, Is.GreaterThan(nifFoundOld), "the sibling-folder KFMs' nifs are found now");
        Assert.That(kfFound, Is.GreaterThan(kfFoundOld), "the sibling-folder KFMs' kfs are found now");
        int checkedKfms = 0;
        foreach (var e in new[] { "11/11003583/11003583_m_conder.kfm", "11/11003584/11003584_f_schatten.kfm" })
        {
            if (!packs.Exists(NpcArchive, e)) continue;
            checkedKfms++;
            var k = KfmFile.Load(packs, NpcArchive, e);
            string nif = KfmFile.ModelEntry(packs, NpcArchive, e);
            Assert.That(packs.Exists(NpcArchive, nif), $"{e}: nif {k.Nif}");
            var md = ModelData.Load(NifFile.Load(new NifSpec(NifEnv.NifXml()), packs.Read(NpcArchive, nif)));
            Assert.That(md.Meshes, Is.Not.Empty, $"{e}: {nif} has meshes");
            Assert.That(k.Sequences, Is.Not.Empty, e);
            Assert.That(k.Sequences.Where(s => !packs.Exists(NpcArchive, KfmFile.Resolve(e, s.KfPath))).Select(s => s.KfPath), Is.Empty, $"{e}: every kf");
        }
        Assert.That(checkedKfms, Is.GreaterThan(0), "neither sibling-folder KFM is in the data set");
    }

    /// <summary>Every KFM a field entity's asset property names (NifAsset, an interact mesh's reactable asset and the like)
    /// gets a nif that loads (one load per model path).</summary>
    [Test, GameData]
    public void EveryFieldKfmModelLoadsItsNif()
    {
        using var packs = new PackSet(DataSets.Dir());
        var flats = new FlatLibrary(packs);
        var assets = AssetIndex.For(packs);
        var spec = new NifSpec(NifEnv.NifXml());
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);     // model path -> null (loads) or why not
        int fields = 0, entities = 0;
        foreach (var x in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")))
        {
            FieldMap map;
            if (!SweepMap.TryLoad(packs, flats, x["xblock/".Length..^".xblock".Length], out map)) { continue; }
            fields++;
            foreach (var e in map.Entities)
            {
                bool any = false;
                foreach (var llid in e.Raw.Props.Values)
                {
                    if (!llid.StartsWith("urn:llid:", StringComparison.Ordinal)) continue;
                    var (archive, entry) = assets.Resolve(llid);
                    if (archive == null || entry == null || !entry.EndsWith(".kfm") || !packs.Exists(archive, entry)) continue;
                    any = true;
                    string key = archive + "/" + entry;
                    if (seen.ContainsKey(key)) continue;
                    try
                    {
                        string nif = KfmFile.ModelEntry(packs, archive, entry);
                        seen[key] = !packs.Exists(archive, nif) ? $"names {nif}, not in the archive"
                                  : ModelData.Load(NifFile.Load(spec, packs.Read(archive, nif))).Meshes.Count == 0 ? $"{nif} has no mesh" : null;
                    }
                    catch (Exception ex) { seen[key] = $"{ex.GetType().Name}: {ex.Message}"; }
                }
                if (any) entities++;
            }
        }
        var bad = seen.Where(kv => kv.Value != null).Select(kv => $"{kv.Key}: {kv.Value}").ToList();
        TestContext.Out.WriteLine($"{DataSets.Var}: {fields} fields, {entities} entities naming a KFM, {seen.Count} KFMs: " + string.Join(", ", seen.Keys.Order()));
        Assert.That(fields, Is.GreaterThan(500));
        Assert.That(bad, Is.Empty, string.Join("\n", bad.Take(30)));
    }
}
