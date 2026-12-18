using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every tomb gem row of the data set (table/itemgemproperty_tomb.xml, <see cref="TombGems"/>) against what the tomb build reads
/// of it: for the normal and the dark attributes, the kfm the urn names (PC::FUN_14165cac0, pc.cpp:4070-4075: the file name
/// without extension, found by name as the mounts' kfms), the nif next to it, the sequences the gem tomb plays (Idle_A,
/// Regen_A, Damg_A: CBreakableObject::FUN_140adf370, breakableobject.cpp:485-490) with their kf files, and the four effect
/// xmls (FUN_140ae0a90, breakableobject.cpp:797-809) with the nif files of their parts. The sound parts are counted; their
/// events are EffectSoundSweepTests'. Misses are counted by cause. The port's own (a kfm not found by name, a kf its kfm
/// names not next to it) fail; the data's gaps (effect xmls missing or empty, effect nifs missing, a kfm naming a nif not
/// next to it, a dark kfm without Damg_A) are pinned per data set: the client plays nothing for them (an empty effect, a
/// sequence the kfm lacks), and the tomb build takes the plain tomb for a gem model it can't load.
/// </summary>
[DataFixture]
public class TombGemSweepTests
{
    /// <summary>The archives the game's kfm search walks (Mount.ModelArchives).</summary>
    static readonly string[] ModelArchives = { "Resource/Model/Npc", "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Effect" };
    const string EffectArchive = "Resource/Model/Effect";
    static readonly string[] GemSequences = { "Idle_A", "Regen_A", "Damg_A" };
    static readonly HashSet<string> PortCauses = new() { "kfm not found", "kf missing" };

    [Test]
    [GameData]
    [DataCase("MS2_DATA", 26, 79)]
    [DataCase("MS2_GMS2_DATA", 26, 86)]
    public void EveryTombGemRowResolvesItsModelSequencesAndEffects(string variable, int expectedRows, int expectedDataGaps)
    {
        if (variable == "MS2_DATA") DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the KMS data gap count (the GMS2 case holds its own)");
        var packs = TestData.Packs(DataSets.Dir());
        var gems = TombGems.Load(packs);
        var effects = EffectTable.For(packs);
        var causes = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        void Miss(string cause, string what)
        {
            if (!causes.TryGetValue(cause, out var l)) causes[cause] = l = new List<string>();
            l.Add(what);
        }
        int kfms = 0, effectFiles = 0, nifParts = 0, soundParts = 0, extensionTypos = 0;
        foreach (var gem in gems.All.OrderBy(g => g.Id))
        {
            foreach (var (side, attr) in new[] { ("normal", gem.Normal), ("dark", gem.Dark) })
            {
                string tag = $"{gem.Id} {side}";
                if (!attr.Kfm.EndsWith(".kfm", StringComparison.OrdinalIgnoreCase)) extensionTypos++;
                string name = TombGems.KfmName(attr.Kfm).ToLowerInvariant() + ".kfm";
                var (archive, entry) = Find(packs, name);
                if (archive == null) Miss("kfm not found", $"{tag} {attr.Kfm}");
                else
                {
                    kfms++;
                    var kfm = KfmFile.Load(packs.Read(archive, entry));
                    string folder = entry[..entry.LastIndexOf('/')];
                    string nif = $"{folder}/{Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant()}";
                    if (!packs.Exists(archive, nif)) Miss("nif missing", $"{tag} {nif}");
                    foreach (var s in GemSequences)
                    {
                        var seq = kfm.ByName(s);
                        if (seq == null) { Miss("sequence missing", $"{tag} {s}"); continue; }
                        string kf = $"{folder}/{Path.GetFileName(seq.KfPath.Replace('\\', '/')).ToLowerInvariant()}";
                        if (!packs.Exists(archive, kf)) Miss("kf missing", $"{tag} {kf}");
                    }
                }
                foreach (var fx in attr.Effects)
                {
                    if (string.IsNullOrEmpty(fx)) { Miss("effect empty", tag); continue; }
                    var parts = effects.Get(fx);
                    if (parts == null) { Miss("effect xml missing", $"{tag} {fx}"); continue; }
                    if (parts.Count == 0) { Miss("effect xml without parts", $"{tag} {fx}"); continue; }
                    effectFiles++;
                    foreach (var p in parts)
                    {
                        if (string.Equals(p.Type, "nif", StringComparison.OrdinalIgnoreCase))
                        {
                            nifParts++;
                            string e = (p.FilePath ?? "").Replace('\\', '/').ToLowerInvariant();
                            if (!packs.Exists(EffectArchive, e)) Miss("effect nif missing", $"{tag} {fx} {e}");
                        }
                        else if (p.Type != null && p.Type.StartsWith("sound", StringComparison.OrdinalIgnoreCase)) soundParts++;
                    }
                }
            }
        }
        TestContext.Out.WriteLine($"{variable}: {gems.Count} tomb gem rows, {kfms} kfms found, {effectFiles} effect xmls, {nifParts} nif parts, " +
            $"{soundParts} sound parts, {extensionTypos} kfm names not ending .kfm");
        foreach (var (cause, list) in causes)
            TestContext.Out.WriteLine($"  {cause}: {list.Count}: {string.Join("; ", list.Take(12))}");
        Assert.That(gems.Count, Is.EqualTo(expectedRows));
        Assert.That(causes.Keys.Where(PortCauses.Contains), Is.Empty, "tomb gem files the port does not find");
        Assert.That(causes.Where(c => !PortCauses.Contains(c.Key)).Sum(c => c.Value.Count), Is.EqualTo(expectedDataGaps), "data gaps");
    }

    static (string Archive, string Entry) Find(PackSet packs, string fileName)
    {
        foreach (var a in ModelArchives)
            if (packs.FindByFileName(a, fileName) is { } e) return (a, e);
        return (null, null);
    }
}
