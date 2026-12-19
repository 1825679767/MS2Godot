using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Tables;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The item option readers of Ms2.Formats.Tables (ItemOptionConstantTable, ItemOptionRandomTable, ItemOptionVariationTable),
/// which a server takes without the rest of the client code, give what the tooltip's own tables give
/// (<see cref="Items.ItemOptionTables"/>): the constant options of every item whose constant code has rows, at every rarity,
/// and the same random options from the same random numbers.
/// </summary>
[DataFixture]
public class ClientOptionTablesParityTests
{
    static RowPick Pick(PackSet packs) =>
        new(LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabledByName(packs, f), f => LobbyFeatures.LevelOf(packs, f));

    static XElement Root(PackSet packs, string path) =>
        packs.Exists("Xml", path) ? GameStrings.Parse(packs.Read("Xml", path)).Root : null;

    /// <summary>The constant options of <paramref name="ranks"/> at <paramref name="rarity"/> the way ApplyConstantOptions sets
    /// them: names to stat or special ids, a formula stat through the item formula, a value above 0, the last one winning.</summary>
    static (Dictionary<int, int> Stat, Dictionary<int, int> Special) Apply(Items.ItemOptionTables t, Items.ItemData d,
        List<ItemOptionConstantTable.Rank> ranks, int rarity)
    {
        var stat = new Dictionary<int, int>();
        var special = new Dictionary<int, int>();
        if (ItemOptionConstantTable.Find(ranks, rarity) is not { } rank) return (stat, special);
        foreach (var v in rank.Values)
        {
            int s = t.FindStatByName(v.Name);
            if (s != -1)
            {
                int value = rank.Formula ? Items.ItemOptionConstantFormula.ResolveValue(d, s, v.LuaIndex, v.Amount, rarity) : v.Amount;
                if (value > 0) stat[s] = value;
                continue;
            }
            int sp = t.FindSpecialByName(v.Name);
            if (sp != 0 && v.Amount > 0) special[sp] = v.Amount;
        }
        return (stat, special);
    }

    [Test]
    [GameData("kms")]
    public void ConstantOptionsMatchTheTooltipTablesForEveryItemAndRarity()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the client option tables are KMS-only");
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        var constants = ItemOptionConstantTable.Read(Root(packs, "table/itemoptionconstant.xml"), Pick(packs));
        Assert.That(constants, Is.Not.Empty, "table/itemoptionconstant.xml");
        int items = 0;
        var bad = new List<string>();
        foreach (var (code, ranks) in constants)
        {
            if (g.Items.Get(code) is not { } d || d.ConstantId != code) continue;
            items++;
            for (int rarity = 1; rarity <= 6; rarity++)
            {
                var want = g.ItemOptions.ConstantOptions(d, rarity) ?? (new(), new());
                var got = Apply(g.ItemOptions, d, ranks, rarity);
                if (!got.Stat.OrderBy(p => p.Key).SequenceEqual(want.Stat.OrderBy(p => p.Key))
                    || !got.Special.OrderBy(p => p.Key).SequenceEqual(want.Special.OrderBy(p => p.Key)))
                    bad.Add($"{code}@{rarity}");
            }
        }
        Assert.That(bad, Is.Empty, $"{bad.Count} item/rarity pairs differ, first: {string.Join(" ", bad.Take(10))}");
        Assert.That(items, Is.GreaterThan(3800), "items whose own id is their constant code (3862 in the KMS data)");
    }

    [Test]
    [GameData("kms")]
    public void TheLegendaryStaffTakesItsClientConstantRowAndNoRandomOption()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the client option tables are KMS-only");
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        var d = g.Items.Get(15200151);
        Assert.That(d, Is.Not.Null, "itemdata/152.xml");
        var constants = ItemOptionConstantTable.Read(Root(packs, "table/itemoptionconstant.xml"), Pick(packs));
        var got = Apply(g.ItemOptions, d, constants[d.ConstantId], 5);
        Assert.That(got.Stat[g.ItemOptions.FindStatByName("wapmin")], Is.EqualTo(5519));
        Assert.That(got.Stat[g.ItemOptions.FindStatByName("wapmax")], Is.EqualTo(5839));
        Assert.That(got.Stat[g.ItemOptions.FindStatByName("cap")], Is.EqualTo(18));
        Assert.That(got.Stat[g.ItemOptions.FindStatByName("map")], Is.EqualTo(9));
        Assert.That(ItemOptionRandomTable.Code(d.RandomId, d.IsPetItem, d.ConstantId, 5), Is.EqualTo(0), "no randomID: no random option");
    }

    [Test]
    [GameData("kms")]
    public void RandomOptionsRollLikeTheTooltipTables()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("the client option tables are KMS-only");
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        var pick = Pick(packs);
        var randoms = ItemOptionRandomTable.Read(Root(packs, "table/itemoptionrandom.xml"), pick);
        var variations = ItemOptionVariationTable.Read(Root(packs, "table/itemoptionvariation.xml"));
        var constants = ItemOptionConstantTable.Read(Root(packs, "table/itemoptionconstant.xml"), pick);
        Assert.That(randoms, Is.Not.Empty);
        Assert.That(variations, Is.Not.Empty);
        var t = g.ItemOptions;
        bool Known(string name) => t.FindStatByName(name) != -1 || t.FindSpecialByName(name) != 0;
        int rolls = 0, nonEmpty = 0;
        var bad = new List<string>();
        foreach (int id in constants.Keys)
        {
            if (g.Items.Get(id) is not { } d || d.ConstantId != id) continue;
            for (int rarity = 1; rarity <= 6; rarity++)
            {
                int code = ItemOptionRandomTable.Code(d.RandomId, d.IsPetItem, d.ConstantId, rarity);
                Assert.That(code != 0 && randoms.ContainsKey(code) ? ItemOptionRandomTable.PickCount(randoms[code], rarity) : (int?)null,
                    Is.EqualTo(t.PickCount(d, rarity)), $"{id}@{rarity} pick count");
                if (code == 0 || !randoms.TryGetValue(code, out var row)) continue;
                for (int seed = 1; seed <= 3; seed++)
                {
                    var want = t.RollRandomOptions(d, rarity, seed);
                    var rng = DropRandom.Seeded(seed);
                    var got = ItemOptionRandomTable.Roll(row, rarity, variations, Known, () => rng.Next());
                    var stat = new Dictionary<int, int>();
                    var special = new Dictionary<int, int>();
                    foreach (var (name, value) in got)
                    {
                        int s = t.FindStatByName(name);
                        if (s != -1) stat[s] = value; else special[t.FindSpecialByName(name)] = value;
                    }
                    rolls++;
                    if (stat.Count + special.Count > 0) nonEmpty++;
                    if (!stat.OrderBy(p => p.Key).SequenceEqual(want.Stat.OrderBy(p => p.Key))
                        || !special.OrderBy(p => p.Key).SequenceEqual(want.Special.OrderBy(p => p.Key)))
                        bad.Add($"{id}@{rarity}#{seed}");
                }
            }
        }
        Assert.That(nonEmpty, Is.GreaterThan(1000), $"rolls with options ({rolls} rolls)");
        Assert.That(bad, Is.Empty, $"{bad.Count} rolls differ, first: {string.Join(" ", bad.Take(10))}");
    }

    [Test]
    [GameData("gms2")]
    public void Gms2HasNoClientOptionTablesToRead()
    {
        // GMS2 keeps its options in itemoption/ (the tooltip reads those); the client tables a server would take are absent.
        using var packs = new PackSet(DataSets.Dir());
        var pick = Pick(packs);
        Assert.That(ItemOptionConstantTable.Read(Root(packs, "table/itemoptionconstant.xml"), pick), Is.Empty);
        Assert.That(ItemOptionRandomTable.Read(Root(packs, "table/itemoptionrandom.xml"), pick), Is.Empty);
    }
}
