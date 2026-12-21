using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every npc file's environment pick and the tags read off it. CNpcData::Load (npcdata.cpp:776) folds the file's
/// &lt;environment locale feature&gt; rows with FUN_14028f8d0 (the client's locale and enabled features only; the row of the
/// client's own locale wins over one without), not the first row: a file whose first environment is another locale's (the CN
/// restore data's 32000102 and 32002802-32002804, GMS2's 11001002 ...) was read as that locale's. The oracle is the raw npc xmls (npcdata/*.xml, or GMS2's
/// npc/&lt;aa&gt;/&lt;bb&gt;/&lt;id&gt;.xml); every row's model and tags are the picked environment's.
/// </summary>
[DataFixture]
public class NpcRowEnvironmentSweepTests
{
    /// <summary>The npc elements of the data in table order (id, the element holding the environments).</summary>
    internal static IEnumerable<(int Id, XElement Npc)> Npcs(PackSet packs)
    {
        foreach (var entry in packs.List("Xml").Where(e => (e.StartsWith("npcdata/", StringComparison.OrdinalIgnoreCase) || e.StartsWith("npc/", StringComparison.OrdinalIgnoreCase))
                     && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch { continue; }
            if (entry.StartsWith("npc/", StringComparison.OrdinalIgnoreCase))
            {
                // GMS2: one file per npc, the id the file name's number, the environments on the root
                if (int.TryParse(Path.GetFileNameWithoutExtension(entry), NumberStyles.None, CultureInfo.InvariantCulture, out int fileId) && x.Root != null)
                    yield return (fileId, x.Root);
                continue;
            }
            foreach (var n in x.Descendants("npc"))
                if (int.TryParse((string)n.Attribute("id"), out int id)) yield return (id, n);
        }
    }

    [Test, GameData]
    public void EveryNpcRowIsReadFromTheEnvironmentTheClientPicks()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        string locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        // the row of an id is the last file's that has an available environment
        var wanted = new Dictionary<int, (XElement Npc, XElement Env)>();
        int multi = 0, offLocaleFirst = 0;
        foreach (var (id, n) in Npcs(packs))
        {
            if (Ms2.Ui.FeatureElements.SelectEnvironment(packs, n) is not { } picked) continue;     // none available: no row (CNpcData::Load returns false)
            wanted[id] = (n, picked);
        }
        int pass = 0;
        var failed = new List<string>();
        foreach (var (id, (n, picked)) in wanted)
        {
            var envs = n.Elements("environment").ToList();
            if (envs.Count > 1)
            {
                multi++;
                string first = (string)envs[0].Attribute("locale") ?? "";
                if (first != "" && !string.Equals(first, locale, StringComparison.OrdinalIgnoreCase)) offLocaleFirst++;
            }
            var row = table.Find(id);
            if (row == null) { failed.Add($"{id}: no row"); continue; }
            // the picked environment's own attributes win; its basic attributes (GMS2) fill what it lacks
            string tags = (string)picked.Attribute("propertyTags") ?? (string)picked.Element("basic")?.Attribute("propertyTags") ?? "";
            var want = tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string kfm = (string)picked.Element("model")?.Attribute("kfm");
            if (row.Kfm != kfm) { failed.Add($"{id}: kfm {row.Kfm} want {kfm}"); continue; }
            if (!row.PropertyTags.SequenceEqual(want)) { failed.Add($"{id}: tags {string.Join(",", row.PropertyTags)} want {tags}"); continue; }
            pass++;
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {wanted.Count} npcs, {multi} with several environments, {offLocaleFirst} with another locale's first, {pass} pass, {failed.Count} fail");
        Assert.That(failed, Is.Empty, string.Join("\n", failed.Take(20)));
        Assert.That(pass, Is.GreaterThan(1000));
    }

    [Test, GameData]
    public void TheNpcsWithAnotherLocalesFirstEnvironmentReadTheirOwn()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        string locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var offFirst = Npcs(packs).Where(t => t.Npc.Elements("environment").Take(2).Count() > 1
            && ((string)t.Npc.Element("environment").Attribute("locale") ?? "") is { Length: > 0 } l && !l.Equals(locale, StringComparison.OrdinalIgnoreCase)).Select(t => t.Id).Distinct().ToList();
        TestContext.Out.WriteLine("npcs with another locale's first environment: " + string.Join(",", offFirst));
        Assert.That(offFirst, Is.Not.Empty, "the data has npcs whose first environment is another locale's");
        foreach (int id in offFirst)
        {
            var (_, n) = Npcs(packs).Last(t => t.Id == id);
            var own = n.Elements("environment").FirstOrDefault(e => string.Equals((string)e.Attribute("locale") ?? "", locale, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty((string)e.Attribute("locale")));
            if (own == null) continue; // only other locales' environments: the sweep above covers what the client falls back to
            // no environment of the client's locale and features is available (a later build gates it off): CNpcData::Load returns false, no row
            if (Ms2.Ui.FeatureElements.SelectEnvironment(packs, n) == null) { Assert.That(table.Find(id), Is.Null, $"{id} has no available environment"); continue; }
            Assert.That(table.Find(id)!.Kfm, Is.EqualTo((string)own.Element("model")?.Attribute("kfm")), $"{id} reads the environment of the client's locale");
        }
    }
}
