using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>
/// The Bold words' npc friendly (FindNpcData's row, npcdata.cpp:1449) against every npc row of the data set: CNpcData::Load
/// (npcdata.cpp:776) reads the environment FUN_14028f8d0 picks, which folds the available environments with
/// SelectFeatureElement (the higher feature level, then the client's locale over none), as <see cref="NpcTable"/> reads it.
/// The KMS stream reader kept the last available environment instead; the rows where the two differ (an npcdata row with a
/// locale environment before one without, or a lower feature after a higher one) are counted and must read the pick.
/// </summary>
[DataFixture]
public class BoldNpcEnvironmentSweepTests
{
    static string Friendly(XElement env) => (string)env.Attribute("friendly") ?? (string)env.Element("basic")?.Attribute("friendly");

    [Test, GameData]
    public void EveryNpcsBoldFriendlyIsThePickedEnvironments()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcTable(packs);
        var w = new ReservedWords();
        w.LoadBold(packs, (loc, feat) => Ms2.Ui.FeatureElements.IsAvailable(packs, loc ?? "", feat ?? ""), new Dictionary<int, int>());

        // the rows where the last available environment is not the picked one and their friendly differs
        var lastDiffers = new List<int>();
        foreach (var entry in packs.List("Xml").Where(e => e.StartsWith("npcdata/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch { continue; }
            foreach (var n in x.Root!.Elements("npc"))
            {
                if (!int.TryParse((string)n.Attribute("id"), out int id)) continue;
                var picked = Ms2.Ui.FeatureElements.SelectEnvironment(packs, n);
                var last = n.Elements("environment").LastOrDefault(e => Ms2.Ui.FeatureElements.IsAvailable(packs, e));
                if (picked != null && last != null && picked != last && Friendly(picked) != Friendly(last)) lastDiffers.Add(id);
            }
        }

        int checkedRows = 0;
        var wrong = new List<string>();
        foreach (var row in table.Rows)
        {
            checkedRows++;
            if (w.NpcFriendly(row.Id) is not { } f) { wrong.Add($"{row.Id}: no bold row"); continue; }
            if (f != row.Friendly) wrong.Add($"{row.Id}: bold friendly {f}, the picked environment's {row.Friendly}");
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: {checkedRows} npcs, {lastDiffers.Count} where the last available environment's friendly is not the pick's ({string.Join(",", lastDiffers.Take(20))}), {wrong.Count} wrong");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
        Assert.That(checkedRows, Is.GreaterThan(1000));
    }

    /// <summary>
    /// The fold over the available environments (FeatureElements.Fold on their attributes)
    /// picks what SelectEnvironment picks from the same elements: an environment of the client's locale before one without
    /// keeps the locale's friendly, where the last available one (the reader's old rule) is the one without.
    /// </summary>
    [Test, GameData]
    public void TheFoldKeepsTheClientsLocaleOverALaterEnvironmentWithout()
    {
        using var packs = new PackSet(DataSets.Dir());
        string mine = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var npc = XElement.Parse($"<npc id='1'><environment locale='{mine}' friendly='2' /><environment friendly='1' /></npc>");
        var rows = npc.Elements("environment").Where(e => Ms2.Ui.FeatureElements.IsAvailable(packs, e))
            .Select(e => (Feature: (string)e.Attribute("feature") ?? "", Locale: (string)e.Attribute("locale") ?? "", Friendly: (string)e.Attribute("friendly"))).ToList();
        Assert.That(rows, Has.Count.EqualTo(2), "both environments are available");
        var kept = rows[0];
        foreach (var r in rows.Skip(1)) kept = Ms2.Ui.FeatureElements.Fold(packs, kept, r, e => e.Feature, e => e.Locale);
        Assert.That(kept.Friendly, Is.EqualTo((string)Ms2.Ui.FeatureElements.SelectEnvironment(packs, npc)!.Attribute("friendly")));
        Assert.That(kept.Friendly, Is.EqualTo("2"), "the client's locale wins");
        Assert.That(rows[^1].Friendly, Is.EqualTo("1"), "the last available one is the other");
    }
}
