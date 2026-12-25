using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// GMS2's region spawn tags (mainTags, subTags, rareDegree, difficulty on the npc file's environment &lt;basic&gt;) against every
/// npc file: each tag row is the environment the client picks (FUN_14028f8d0, FeatureElements.SelectEnvironment, as
/// CNpcData::Load, npcdata.cpp:776), never the file's first one. The files whose first environment is another one and
/// whose tags differ from the pick's are counted; their rows must hold the pick's tags. Data without the npc/ folder (KMS
/// reads table/npcregionspawndata.xml) has no such rows.
/// </summary>
[DataFixture]
public class RegionSpawnNpcEnvironmentSweepTests
{
    static string Tags(XElement env)
    {
        var b = env.Element("basic") ?? env;
        return $"{List(b, "mainTags")}|{List(b, "subTags")}|{Int(b, "rareDegree")}|{Int(b, "difficulty")}";
    }

    static string List(XElement e, string name) => string.Join(",", ((string)e.Attribute(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    static int Int(XElement e, string name) => int.TryParse((string)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    [Test, GameData]
    public void EveryNpcFilesTagRowIsThePickedEnvironments()
    {
        using var packs = new PackSet(DataSets.Dir());
        var got = RegionSpawnTable.NpcFileRows(packs).ToDictionary(r => r.NpcId.ToString(CultureInfo.InvariantCulture),
            r => $"{string.Join(",", r.Main)}|{string.Join(",", r.Sub)}|{r.RareDegree}|{r.Difficulty}");
        var files = packs.List("Xml").Where(e => e.StartsWith("npc/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal)).ToList();
        if (files.Count == 0)
        {
            Assert.That(got, Is.Empty, "no npc/ files, no rows from them");
            Assert.Pass($"{DataSets.Name}: no npc/ folder (the region spawn table file is read)");
        }
        int wanted = 0, firstDiffers = 0;
        var wrong = new List<string>();
        foreach (var name in files)
        {
            if (!long.TryParse(Path.GetFileNameWithoutExtension(name), NumberStyles.None, CultureInfo.InvariantCulture, out long id)) continue;
            XElement root;
            try { root = PackXml.Parse(packs.Read("Xml", name)).Root; } catch { continue; }
            if (root == null || Ms2.Ui.FeatureElements.SelectEnvironment(packs, root) is not { } picked) continue;
            var b = picked.Element("basic") ?? picked;
            bool tagged = !string.IsNullOrWhiteSpace((string)b.Attribute("mainTags")) || !string.IsNullOrWhiteSpace((string)b.Attribute("subTags"));
            if (root.Element("environment") is { } first && first != picked && Tags(first) != Tags(picked)) firstDiffers++;
            string key = id.ToString(CultureInfo.InvariantCulture);
            if (!tagged) { if (got.ContainsKey(key)) wrong.Add($"{id}: a row without tags in its picked environment"); continue; }
            wanted++;
            if (!got.TryGetValue(key, out var row)) wrong.Add($"{id}: no row");
            else if (row != Tags(picked)) wrong.Add($"{id}: {row}, the pick's {Tags(picked)}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {files.Count} npc files, {wanted} with tags, {got.Count} rows, {firstDiffers} whose first environment's tags are not the pick's, {wrong.Count} wrong");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
        Assert.That(got.Count, Is.EqualTo(wanted));
    }
}
