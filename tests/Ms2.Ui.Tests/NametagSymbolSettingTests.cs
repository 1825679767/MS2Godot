using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UINameTagSymbolSettingDialog (uinametagsymbolsettingdialog.cpp) over its movie (needs MS2_DATA): the rows the table
/// gives the player, the OK that sends Insignia, the cancel, and the table's order and hidden rule.</summary>
[NonParallelizable]   // sets MsTime's process-wide zone
[DataFixture]
public class NametagSymbolSettingTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        packs = TestData.Packs(DataSets.Dir());
        src = TestData.Movies(packs);
    }

    static readonly NametagSymbols.Player Level21 = new(21, 0, 0, Array.Empty<uint>(), 0);

    static (NametagSymbolSettingController c, UiHost host, List<IOutPacket> sent) Open(ushort current = 0)
    {
        Packs();
        var sent = new List<IOutPacket>();
        var c = new NametagSymbolSettingController { Player = () => Level21, Current = () => current, Send = sent.Add };
        if (packs.FindByFileName("Resource/Gfx", c.Movie + ".gfx") == null) Assert.Ignore("no " + c.Movie + " in this data");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (c, host, sent);
    }

    [Test]
    [GameData]
    public void TheListHoldsTheTableRowsThatAreNotHidden()
    {
        var (c, h, _) = Open();
        var t = c.Model.Tables.NametagSymbols;
        var expected = t.Ids.Where(id => t.Get(id) != null && !t.IsHiddenFor(id, Level21)).ToList();
        Assert.That(expected, Is.Not.Empty);
        Assert.That(c.Rows, Is.EqualTo(expected), "table order, hidden rows left out");
        var dp = h.Get(h.Child("m_list"), "dataProvider");
        Assert.That(Rt.ToInt32(h.Get(dp, "length")), Is.EqualTo(expected.Count));
    }

    [Test]
    [GameData]
    public void TheWornSymbolIsSelected()
    {
        var (c0, _, _) = Open();
        if (c0.Rows.Count < 2) Assert.Ignore("fewer than two symbols");
        ushort wear = c0.Rows[1];
        var (c, h, _) = Open(wear);
        Assert.That(Rt.ToInt32(h.Get(h.Child("m_list"), "selectedIndex")), Is.EqualTo(1));
        Assert.That(c.Rows[1], Is.EqualTo(wear));
    }

    [Test]
    [GameData]
    public void OkSendsTheKnownIdAndCloses()
    {
        var (c, _, sent) = Open();
        ushort id = c.Rows[0];
        Assert.That(c.OnCallback("onOk", new object[] { (int) id }), Is.True);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new InsigniaRequest(id) }));
        Assert.That(c.IsClosed, Is.True);
    }

    [Test]
    [GameData]
    public void OkWithAnUnknownIdSendsNothing()
    {
        var (c, _, sent) = Open();
        Assert.That(c.Model.Tables.NametagSymbols.Exists(0x7ffe), Is.False);
        Assert.That(c.OnCallback("onOk", new object[] { 0x7ffe }), Is.True);
        Assert.That(sent, Is.Empty);
    }

    [Test]
    [GameData]
    public void CancelClosesWithoutSending()
    {
        var (c, _, sent) = Open();
        Assert.That(c.OnCallback("onCancel", Array.Empty<object>()), Is.True);
        Assert.That(sent, Is.Empty);
        Assert.That(c.IsClosed, Is.True);
    }

    [Test]
    [GameData]
    public void AHiddenSymbolIsOneWithHideSymbolAndAnUnmetCondition()
    {
        Packs();
        var t = GameTables.Shared(packs, "en").NametagSymbols;
        foreach (var id in t.Ids)
        {
            var s = t.Get(id)!;
            Assert.That(t.IsHiddenFor(id, Level21), Is.EqualTo(s.HideSymbol != 0 && t.CheckCondition(id, Level21) == 0), $"symbol {id}");
        }
        Assert.That(t.Exists(t.Ids.FirstOrDefault()), Is.EqualTo(t.Ids.Count > 0));
    }

    [Test]
    [GameData]
    public void EachConditionFollowsTheClientRuleAtItsEdge()
    {
        // CheckCondition (@0x1406c5d60, nametagsymboltable.cpp:236): every condition the data uses, met at its threshold and
        // not met one step under it. Server time 2024-06-15; the birthday is the same month or the next one.
        Packs();
        var t = GameTables.Shared(packs, "en").NametagSymbols;
        var titles = t.Ids.Select(t.Get).Where(x => x.Condition == NametagSymbols.Condition.Title).Select(x => x.Code).ToArray();
        long now = new DateTimeOffset(2024, 6, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long june = new DateTimeOffset(2000, 6, 10, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        long july = new DateTimeOffset(2000, 7, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var met = new NametagSymbols.Player(50, 100, 50, titles, 1000, now, now + 1, june, 2, 5, new[] { (t.EnchantItemGrade, t.EnchantLevel) }, _ => true);
        var under = new NametagSymbols.Player(49, 99, 49, Array.Empty<uint>(), 999, now, now, july, 1, 4,
            new[] { (t.EnchantItemGrade - 1, t.EnchantLevel), (t.EnchantItemGrade, t.EnchantLevel - 1) }, _ => false);
        var saved = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            var seen = new HashSet<NametagSymbols.Condition>();
            foreach (var id in t.Ids)
            {
                var c = t.Get(id).Condition;
                seen.Add(c);
                bool rule = NametagSymbols.IsEvaluated(c) && c is not (NametagSymbols.Condition.TencentVip or NametagSymbols.Condition.Tgp)
                    && (c != NametagSymbols.Condition.ReturnUser || t.MentoringShowIcon);
                Assert.That(t.CheckCondition(id, met), Is.EqualTo(rule ? 1u : 0u), $"symbol {id} {c} met");
                Assert.That(t.CheckCondition(id, under), Is.Zero, $"symbol {id} {c} one step under");
            }
            TestContext.Out.WriteLine("conditions: " + string.Join(",", seen));
            Assert.That(seen, Is.Not.Empty);
            Assert.That(NametagSymbols.IsEvaluated(NametagSymbols.Condition.Burning), Is.True, "the burning events are fed");
            foreach (var id in t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.Birthday))
                Assert.That(t.CheckCondition(id, met with { Birthday = 0 }), Is.Zero, "no birthday set");
            foreach (var id in t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.SurvivalLevel))
                Assert.That(t.IconRanked(id, met with { SurvivalLevel = 30 }), Is.EqualTo(t.Get(id).Icon + "_25"), "the survival step under 30");
        }
        finally { Ms2.Net.MsTime.Restore(saved); }
    }

    [Test]
    [GameData]
    public void TheBestEnchantIsTheHigherLevelThenTheHigherRarity()
    {
        // PC::FUN_141661e40 (pc.cpp:3282-3310): the items under the grade or the level constants drop out, the rest sort by
        // enchant level, then rarity (Unk_PCEnchantOrder), and the first gives "grade" (level) and "rank" (rarity).
        Packs();
        var t = GameTables.Shared(packs, "en").NametagSymbols;
        int g = t.EnchantItemGrade, l = t.EnchantLevel;
        Assert.That(t.BestEnchant(null), Is.Null);
        Assert.That(t.BestEnchant(new[] { (g - 1, l + 5), (g, l - 1) }), Is.Null, "under the grade or under the level");
        Assert.That(t.BestEnchant(new[] { (g, l), (g + 1, l), (g, l + 2) }), Is.EqualTo((l + 2, g)), "the higher level first");
        Assert.That(t.BestEnchant(new[] { (g, l + 1), (g + 2, l + 1), (g + 1, l + 1) }), Is.EqualTo((l + 1, g + 2)), "then the higher rarity");
    }

    [Test]
    [GameData]
    public void BestEnchantForIsZeroAllocAndSkipsScanWhenNotEnchant()
    {
        // UINameTag::Entity::FUN_141a5ff60 (uinametag.cpp:518-526) & PC::FUN_141661e40 (pc.cpp:3282-3310):
        // no list allocation or item-table scan on stat ticks when the worn insignia is not Condition.Enchant,
        // and zero-allocation scan directly over IReadOnlyList<EquipItem> when it is.
        Packs();
        var t = GameTables.Shared(packs, "en").NametagSymbols;
        ushort enchantId = t.Ids.FirstOrDefault(i => i != 0 && t.Get(i).Condition == NametagSymbols.Condition.Enchant);
        ushort otherId = t.Ids.FirstOrDefault(i => i != 0 && t.Get(i).Condition != NametagSymbols.Condition.Enchant);
        Assert.That(enchantId, Is.Not.Zero, "an enchant symbol");
        Assert.That(otherId, Is.Not.Zero, "a non-enchant symbol");

        int g = t.EnchantItemGrade, l = t.EnchantLevel;
        var worn = new List<EquipItem>
        {
            new() { Id = 1, Slot = 0, Rarity = g + 2, Enchant = new ItemEnchant { Level = l + 8 } },                   // empty slot ignored
            new() { Id = 2, Slot = (EquipSlot)1, Rarity = g + 2, Enchant = new ItemEnchant { Level = l + 7 } },        // skin item ignored
            new() { Id = 3, Slot = (EquipSlot)2, Rarity = g, Enchant = new ItemEnchant { Level = l + 1 } },
            new() { Id = 4, Slot = (EquipSlot)3, Rarity = g + 1, Enchant = new ItemEnchant { Level = l + 4 } },
        };
        int lookups = 0;
        Func<int, bool> isShownGame = id => { lookups++; return id != 2; };

        // warmup
        Assert.That(t.BestEnchantFor(otherId, worn, isShownGame), Is.Null);
        Assert.That(lookups, Is.Zero, "non-enchant insignia must not scan worn items");
        Assert.That(t.BestEnchantFor(enchantId, worn, isShownGame), Is.EqualTo((l + 4, g + 1)));
        Assert.That(lookups, Is.EqualTo(3), "slot 0 skipped before item lookup, skin item filtered");

        (int Level, int Rarity)? sink = null;
        lookups = 0;
        long otherBytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++) sink = t.BestEnchantFor(otherId, worn, isShownGame);
        });
        Assert.That(otherBytes, Is.Zero, "non-enchant BestEnchantFor must allocate 0 bytes");
        Assert.That(lookups, Is.Zero, "non-enchant BestEnchantFor must do 0 item lookups");

        long enchantBytes = Ms2Godot.Tests.Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++) sink = t.BestEnchantFor(enchantId, worn, isShownGame);
        });
        Assert.That(enchantBytes, Is.Zero, "enchant BestEnchantFor must allocate 0 bytes");
        Assert.That(sink, Is.EqualTo((l + 4, g + 1)));
    }

    [Test]
    [GameData]
    public void TheNameTagIconFollowsGetIcon()
    {
        // GetIcon (@0x1406c6360, nametagsymboltable.cpp:304), the name tag's icon: the trophy step of the proxy's tally (the
        // bare icon without a proxy), level50..level90 by the level (none under 50 or from 100), and GetIconRanked otherwise.
        // Both data sets hold a trophy and a level symbol, and commonNameTag's classes are nametag_mark_trophy1000..3000 and
        // nametag_mark_level50..90 (no bare "trophy" or "level" class).
        Packs();
        var t = GameTables.Shared(packs, "en").NametagSymbols;
        var p = new NametagSymbols.Player(55, 650, 0, Array.Empty<uint>(), 0);
        var trophies = t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.TrophyPoint).ToList();
        var levels = t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.Level).ToList();
        Assert.That(trophies, Is.Not.Empty, "a trophy symbol");
        Assert.That(levels, Is.Not.Empty, "a level symbol");
        foreach (var id in trophies)
        {
            string icon = t.Get(id).Icon;
            Assert.That(t.Icon(id, p, null), Is.EqualTo(icon), "no proxy: the bare icon");
            Assert.That(t.Icon(id, p, 0), Is.EqualTo(icon + "1000"));
            Assert.That(t.Icon(id, p, 1999), Is.EqualTo(icon + "1000"));
            Assert.That(t.Icon(id, p, 2000), Is.EqualTo(icon + "2000"));
            Assert.That(t.Icon(id, p, 2999), Is.EqualTo(icon + "2000"));
            Assert.That(t.Icon(id, p, 3000), Is.EqualTo(icon + "3000"));
        }
        foreach (var id in levels)
        {
            Assert.That(t.Icon(id, p with { Level = 49 }, null), Is.Empty, "under level 50");
            Assert.That(t.Icon(id, p with { Level = 50 }, null), Is.EqualTo("level50"));
            Assert.That(t.Icon(id, p with { Level = 59 }, null), Is.EqualTo("level50"));
            Assert.That(t.Icon(id, p with { Level = 60 }, 5000), Is.EqualTo("level60"));
            Assert.That(t.Icon(id, p with { Level = 99 }, null), Is.EqualTo("level90"));
            Assert.That(t.Icon(id, p with { Level = 100 }, null), Is.Empty, "past the last step");
        }
        foreach (var id in t.Ids.Where(i => t.Get(i).Condition is not (NametagSymbols.Condition.TrophyPoint
                     or NametagSymbols.Condition.Level or NametagSymbols.Condition.TencentVip)))
            Assert.That(t.Icon(id, p, 2500), Is.EqualTo(t.IconRanked(id, p)), $"symbol {id}: GetIconRanked");
        foreach (var id in t.Ids.Where(i => t.Get(i).Condition == NametagSymbols.Condition.TencentVip))
            Assert.That(t.Icon(id, p, null), Is.EqualTo(t.Get(id).Icon + "0"), "grade 0 off the Tencent build");
        Assert.That(t.Icon(65535, p, 2500), Is.Empty, "an unknown id");
    }
}
