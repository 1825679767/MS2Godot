using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Tables;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The options of an item the GMS2 client makes itself (a preview, a reward, a shop or crafting row): the constant group against the data's
/// own rows and Lua chunk, and the static and random groups the client rolls beside it.</summary>
[DataFixture]
public class Gms2MadeOptionTests
{
    static readonly PerDataSet<ClientLua> luaBySet = new();

    static (PackSet Packs, ItemDataTable Items, ItemOptionTables Options) Open()
    {
        var packs = TestData.Packs(DataSets.Dir());
        return (packs, new ItemDataTable(packs), new ItemOptionTables(packs, new(), new()));
    }

    /// <summary>The rows of the data's option files by code and grade, read here apart from the client's reader: those without a locale.</summary>
    static Dictionary<(int, int), XElement> Rows(PackSet packs, string folder)
    {
        var rows = new Dictionary<(int, int), XElement>();
        foreach (var name in packs.List("Xml").Where(n => n.StartsWith(folder, StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)))
            foreach (var e in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", name)).Root.Elements("option"))
                if (((string)e.Attribute("locale") ?? "") == "") rows.Add(((int)e.Attribute("code"), (int)e.Attribute("grade")), e);
        return rows;
    }

    static double Number(XElement e, string name) => double.TryParse((string)e.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : 0;

    /// <summary>The "name,number" pairs of a pick row's attribute.</summary>
    static IEnumerable<(int Stat, int Index)> Pairs(ItemOptionTables options, string list)
    {
        var parts = (list ?? "").Split(',');
        for (int i = 0; i + 1 < parts.Length; i += 2)
            if (parts[i].Length > 0) yield return (Enumerable.Range(0, 0x23).First(s => options.StatOptionName(s) == parts[i]), int.Parse(parts[i + 1]));
    }

    static readonly (string Name, int Stat)[] Hidden = { ("hp", 4), ("ndd", 0x14), ("wap", 0x1b), ("wap", 0x1c), ("bap", 0x21) };

    /// <summary>
    /// Every item of the data that names a constant option, at each grade 1 to 6: with constantMakeType 2 each option of its pick row is what the
    /// data's own chunk answers for the item, else the options are the numbers of its row, the hidden additions included, and in both cases a number of 0 or below is no option; an item without a row
    /// of just that grade has none. The static group's range is the chunk's as well, and what is made for the group lies in it.
    /// </summary>
    [Test, GameData("gms2")]
    public void EveryItemsOptionsAreTheDatas()
    {
        var (packs, items, options) = Open();
        var lua = luaBySet.Value ??= new ClientLua(packs);
        var rows = Rows(packs, "itemoption/constant/");
        var picks = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/itemoptionpick.xml")).Root.Elements("itemOptionPick")
            .ToDictionary(e => ((int)e.Attribute("optionPickID"), (int)e.Attribute("itemGrade")));
        var wrong = new List<string>();
        int seen = 0, formulas = 0, stored = 0, nothing = 0, statics = 0;
        var done = new HashSet<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            var d = items.Get(id);
            if (d == null || (d.ConstantId == 0 && d.OptionId == 0)) continue;
            seen++;
            int job = d.RecommendJobs.FirstOrDefault(j => j > 1);
            // the options depend on nothing else of the item
            if (!done.Add($"{d.ConstantMakeType} {d.StaticMakeType} {d.ConstantId} {d.OptionId} {d.OptionRandom} {d.EquipSubtype} {job} {d.OptionLevelFactor} {d.LevelLimit} {d.RecommendJobs.Count > 1}")) continue;
            for (int grade = 1; grade <= 6; grade++)
            {
                var want = new Dictionary<int, long>();
                if (d.ConstantMakeType == 2)
                {
                    if (picks.TryGetValue((d.OptionId, grade), out var pick))
                        foreach (var (stat, index) in Pairs(options, (string)pick.Attribute("constant_value")))
                            if (Ask("constant_value_", stat, index, grade).Int(1) is var v && v > 0) { want[stat] = v; formulas++; }
                }
                else if (rows.TryGetValue((d.ConstantId, grade), out var row))
                {
                    for (int stat = 0; stat < 0x23; stat++)
                        if (stat != 0x1e && Number(row, options.StatOptionName(stat) + "_value_base") is var v && v > 0) { want[stat] = (long)v; stored++; }
                    foreach (var (name, stat) in Hidden)
                        if (want.TryGetValue(stat, out long v)) want[stat] = v * Math.Max(1, (int)Number(row, name + "calibrationfactor_rate_base")) + (long)Number(row, "hidden" + name + "add_value_base");
                }
                var got = options.ConstantOptionValues(d, grade).Where(o => o.Stat != -1 && !o.Value.HasRate).ToDictionary(o => o.Stat, o => (long)o.Value.Value);
                if (want.Count == 0) nothing++;
                if (want.Count != got.Count || want.Any(w => got.GetValueOrDefault(w.Key) != w.Value))
                    wrong.Add($"{id} grade {grade}: want {string.Join(" ", want)}, got {string.Join(" ", got)}");

                if (d.StaticMakeType != 2 || !picks.TryGetValue((d.OptionId, grade), out var from)) continue;
                var made = options.Gms2MadeOptions(d, grade, grade).Where(o => o.Group == ItemOptionReader.Static).ToDictionary(o => o.Stat, o => o.Value);
                int expected = 0;
                foreach (bool rate in new[] { false, true })
                    foreach (var (stat, index) in Pairs(options, (string)from.Attribute(rate ? "static_rate" : "static_value")))
                    {
                        var r = Ask(rate ? "static_rate_" : "static_value_", stat, index, grade);
                        double low = rate ? r.Num(1) : r.Int(1), high = rate ? r.Num(2) : r.Int(2);
                        statics++;
                        var value = made.GetValueOrDefault(stat);
                        if (!value.IsSet && low <= 0) continue;         // it rolled a 0, which is no option
                        expected++;
                        if (value.Amount < low - 1e-6 || value.Amount > high + 1e-6 || value.HasRate != rate) wrong.Add($"{id} grade {grade}: static {stat} {value} is not in {low}..{high}");
                    }
                if (made.Count != expected) wrong.Add($"{id} grade {grade}: {made.Count} static options, not {expected}");
            }

            ClientLua.Results Ask(string kind, int stat, int index, int grade) =>
                lua.Call(kind + options.StatOptionName(stat), (double)d.OptionRandom, (double)index, (double)d.EquipSubtype, (double)job, (double)d.OptionLevelFactor, (double)grade, (double)(ushort)d.LevelLimit, d.RecommendJobs.Count > 1 ? 1.0 : 0.0);
        }
        TestContext.Out.WriteLine($"items {seen}, kinds {done.Count}: {formulas} formula values, {stored} stored values, {statics} static options, {nothing} grades without a constant option");
        Assert.That(wrong, Is.Empty, $"{wrong.Count}: " + string.Join("\n", wrong.Take(20)));
        Assert.That(new[] { seen > 30000, formulas > 0, stored > 0, statics > 0 }, Is.All.True);
    }

    static string Text(ItemOptionTables o, IEnumerable<(int Group, int Stat, int Special, OptionValue Value)> made) => string.Join(" ", made.Select(m =>
        $"{m.Group}:{(m.Stat != -1 ? o.StatOptionName(m.Stat) : o.SpecialOption(m.Special))}={(m.Value.HasRate ? m.Value.Rate.ToString("0.0000", CultureInfo.InvariantCulture) : m.Value.Value)}"));

    /// <summary>The static and the random options of a made item, by its seed. The numbers are of a second implementation, written from the
    /// client's code alone: the count, one exclusive armor option, one special ability, the picks, then a roll for each option.</summary>
    [Test, GameData("gms2")]
    [TestCase(15400068, 0, "1:map=5 1:wapmax=51 2:cap=8 2:cad=20")]
    [TestCase(15400068, 1, "1:map=6 1:wapmax=59 2:str=8 2:iceDamage=0.0420")]
    [TestCase(15400068, 77, "1:map=4 1:wapmax=47 2:iceDamage=0.0420 2:parpen=0.0760")]
    [TestCase(11560959, 0, "1:hp=65 1:ndd=129")]
    [TestCase(11560959, 77, "1:hp=59 1:ndd=141")]
    public void ASeedAlwaysMakesTheSameOptions(int id, int seed, string want)
    {
        var (_, items, options) = Open();
        string got = Text(options, options.Gms2MadeOptions(items.Get(id), 4, seed));
        Assert.That(got.Split(' '), Is.EquivalentTo(want.Split(' ')), got);
        var first = options.Gms2AllOptions(items.Get(id), 4, seed);
        Assert.That(options.Gms2AllOptions(items.Get(id), 4, seed), Is.SameAs(first), "a hover of the same item makes nothing again");
    }

    /// <summary>A row for another country is not read: the pets of code 61000153 have 63 pet attack at grade 4, where the Korean row has 55.</summary>
    [Test, GameData("gms2")]
    public void ARowOfAnotherCountryIsLeftOut()
    {
        var (packs, items, options) = Open();
        var pet = ItemFunctionSweepTests.ItemIds(packs).Select(id => items.Get(id)).First(d => d?.ConstantId == 61000153);
        int bap = Enumerable.Range(0, 0x23).First(s => options.StatOptionName(s) == "bap_pet");
        Assert.That(options.ConstantOptionValues(pet, 4).Single(o => o.Stat == bap).Value.Value, Is.EqualTo(63));
    }

    /// <summary>The formula of a stat may answer a number below 0, which is no option: the recorded bags have this item with its defense alone.</summary>
    [Test, GameData("gms2")]
    public void ANumberBelowZeroIsNoOption()
    {
        var (_, items, options) = Open();
        var made = options.ConstantOptionValues(items.Get(11300957), 2);
        Assert.That(made.Select(o => (o.Stat, o.Value.Value)), Is.EqualTo(new[] { (0x14, 14) }));
        Assert.That(new[] { new OptionValue(-2, 0, true).IsSet, new OptionValue(0, -0.1f, true).IsSet, new OptionValue(1, 0, true).IsSet }, Is.EqualTo(new[] { false, false, true }));
    }

    /// <summary>The map order: 17 bins by the key's remainder, in a bin the key added last first.</summary>
    [Test]
    public void TheMapOrderIsByBins()
    {
        var random = new Random(5);
        for (int n = 0; n < 200; n++)
        {
            var keys = Enumerable.Range(0, 0xcf).OrderBy(_ => random.Next()).Take(n % 40).ToList();
            var want = Enumerable.Range(0, 17).SelectMany(bin => keys.Where(k => k % 17 == bin).Reverse()).ToList();
            Assert.That(ItemTooltip.AtlMapOrder(keys), Is.EqualTo(want));
        }
    }
}
