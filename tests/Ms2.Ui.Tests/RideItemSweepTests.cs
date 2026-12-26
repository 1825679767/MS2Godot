using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every ride item (type 9) of a data set names a riding row: GetRideeId (itemdata.cpp:1173), the row MyPC::UseRideeItem
/// (@0x14152ba80) summons. Every item reaches a default row (the battle and object rows are the npc and object mounts, no
/// item names one); the two-seat rows (a &lt;passengers&gt; seat list: KMS 36 of them, GMS2 none) and the swimming ones
/// (enableSwim) are counted. The KMS items sit in group files (itemdata/NNN.xml), the GMS2 ones one per file (item/...).
/// </summary>
[DataFixture]
public class RideItemSweepTests
{
    static IEnumerable<int> ItemIds(PackSet p)
    {
        var files = p.List("Xml").Where(e => e.EndsWith(".xml", StringComparison.Ordinal)).ToList();
        var groups = files.Where(e => e.StartsWith("itemdata/", StringComparison.Ordinal)).ToList();
        if (groups.Count > 0)
        {
            foreach (var g in groups)
                foreach (var it in PackXml.Parse(p.Read("Xml", g)).Root.Elements("item"))
                    if (int.TryParse((string)it.Attribute("id"), out int id)) yield return id;
            yield break;
        }
        foreach (var e in files.Where(e => e.StartsWith("item/", StringComparison.Ordinal)))
            if (int.TryParse(e[(e.LastIndexOf('/') + 1)..^4], out int id)) yield return id;
    }

    [Test]
    [GameData]
    public void EveryRideItemNamesADefaultRidingRow()
    {
        var p = TestData.Packs(DataSets.Dir());
        var items = new ItemDataTable(p);
        int n = 0;
        var bad = new List<string>();
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var rows = new HashSet<int>();
        int twoSeat = 0, swim = 0;
        var sample = new SortedDictionary<string, int>(StringComparer.Ordinal);     // one item per kind, for the live run
        foreach (int id in ItemIds(p).Distinct())
        {
            if (items.Get(id) is not { Type: 9 } d) continue;
            n++;
            string path = $"riding/{d.RideeId:D8}.xml";
            if (d.RideeId == 0 || !p.Exists("Xml", path)) { bad.Add($"{id}: no riding row {d.RideeId}"); continue; }
            if (!rows.Add(d.RideeId)) continue;
            var riding = PackXml.Parse(p.Read("Xml", path)).Root.Element("riding");
            var basic = riding?.Element("basic");
            string kind = (string)basic?.Attribute("type") ?? "";
            if (kind != "default") bad.Add($"{id}: riding {d.RideeId} type '{kind}'");
            kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            sample.TryAdd(kind, id);
            if (riding.Element("passengers")?.Elements("passenger").Any() == true) { twoSeat++; sample.TryAdd("two-seat", id); }
            if ((string)basic?.Attribute("enableSwim") is "1" or "true") { swim++; sample.TryAdd("swim", id); }
        }
        TestContext.WriteLine($"{n} ride items, {rows.Count} riding rows: {string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}"))}; two-seat {twoSeat}, swim {swim}; " +
                             $"items {string.Join(", ", sample.Select(k => $"{k.Key} {k.Value}"))}");
        Assert.That(n, Is.GreaterThan(300));
        Assert.That(swim, Is.GreaterThan(0), "a swimming mount has an item");
        // keyed on what the data is, not on which variable holds it: a GMS2 folder in MS2_DATA (the GMS2 leg of the gate) has no two-seat rows
        if (LobbyFeatures.LocaleOf(p) != "NA") Assert.That(twoSeat, Is.GreaterThan(30), "the KMS and Chinese two-seat mounts have items");
        else Assert.That(twoSeat, Is.Zero, "GMS2 has no two-seat mounts");
        Assert.That(bad, Is.Empty);
    }
}
