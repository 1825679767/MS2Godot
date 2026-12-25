using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A GMS2 item record in every place that reads its options (<see cref="ItemOptionReader"/>): nine groups, each option with a value
/// or a rate (a fraction). The expected texts are the English ones of the GMS2 data.
/// </summary>
[NonParallelizable]
[DataFixture]
public class Gms2ItemOptionTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static PackSet Packs() => packs.Value ??= TestData.Packs(DataSets.Dir());
    static UiModel NewModel() => new(GameTables.Shared(Packs(), "en"))
    {
        HasLocalPlayer = true, FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f),
    };

    const int Staff = 15000001, Axe = 15060309, Pet = 60000001;
    const int Str = 0, Asp = 0xd, Guard = 0x15, Boss = 12, Final = 7;

    static EquipItem Record(int id, int rarity = 2, long uid = 1) => new() { Id = id, Uid = uid, Rarity = rarity, Amount = 1, Options = ItemOptions.ForGms2() };
    static void Stat(EquipItem r, int group, int stat, int value, float rate = 0) { r.Options.Stat[group][stat] = value; r.Options.StatRate[group][stat] = rate; }
    static void Special(EquipItem r, int group, int special, int value, float rate = 0) { r.Options.Special[group][special] = value; r.Options.SpecialRate[group][special] = rate; }

    static Item ItemOf(UiModel m, EquipItem r) => InventoryController.ToItem(r, m.Tables.Items);
    static ItemTooltip Fill(UiModel m, EquipItem r, int flags = 0x200)
    {
        var tip = new ItemTooltip(m, flags);
        tip.Fill(ItemOf(m, r));
        return tip;
    }

    /// <summary>The text without its font tags, one line per row, with plain spaces.</summary>
    static string[] Lines(object html) => System.Text.RegularExpressions.Regex.Replace((string)html, "<[^>]*>", "").Replace('\u00a0', ' ')
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The block has the static group and the rates; the main row's stat (0x1b with 0x1c) is only left out of the constant group,
    /// and its static rows come first.</summary>
    [Test, GameData("gms2")]
    public void TheOptionBlockHasEveryGroupAndTheRates()
    {
        var m = NewModel();
        var r = Record(Staff);
        Stat(r, 0, 0x1b, 40); Stat(r, 0, 0x1c, 50); Stat(r, 0, Str, 5);
        Special(r, 1, Boss, 0, 0.054f); Stat(r, 1, 0x1c, 7);
        Special(r, 2, Final, 0, 0.022f); Stat(r, 2, Str, 9);
        Stat(r, 3, Asp, 3);
        var lines = Lines(Fill(m, r).Data["itemStatus"]);
        TestContext.Out.WriteLine(string.Join(" | ", lines));
        Assert.That(lines.Take(9), Is.EqualTo(new[]
        {
            "Basic Attributes", "• Max Attack 7", "• Strength +5", "• Damage to Boss Enemies +5.4%",
            "Bonus Attributes", "• Strength +9", "• Total Damage Bonus +2.2%", "Title Attributes", "• Attack Speed +3%",
        }));
    }

    /// <summary>The top of the range has the max mark and a high roll the best row, only from level 50 on.</summary>
    [Test, GameData("gms2")]
    public void ARandomRateIsMarkedAtTheTopOfItsRange()
    {
        var m = NewModel();
        var o = m.Tables.ItemOptions;
        var staff = m.Tables.Items.Get(Staff);
        Assert.That(o.Gms2RollRange(staff, 2, -1, Final), Is.EqualTo((20 * 0.1f, 24 * 0.1f)));
        var r = Record(Staff);
        Special(r, 2, Final, 0, 0.024f);
        var top = (string)Fill(m, r).Data["itemStatus"];
        TestContext.Out.WriteLine(top);
        Assert.That(top, Does.Contain("+2.4% (Max)"));
        var tip = new ItemTooltip(m, 0);
        string remake = tip.RemakeOptionText(ItemOf(m, r), 2, true, out int count);
        TestContext.Out.WriteLine(remake);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(remake, Does.Contain("(Range: 2.0 - 2.4)"));

        // a level 70 weapon rolls 2.4 to 3.0 %, and its table calls 2.8 a high one
        Assert.That(o.Gms2RollRange(m.Tables.Items.Get(Axe), 4, -1, Final), Is.EqualTo((24 * 0.1f, 30 * 0.1f)));
        string Text(float rate, out bool best) { var a = Record(Axe, 4); Special(a, 2, Final, 0, rate); return tip.RemakeHighRollText(ItemOf(m, a), out best); }
        Text(0.027f, out bool lowBest);
        string near = Text(0.028f, out bool nearBest);
        Assert.That((lowBest, nearBest), Is.EqualTo((false, true)));
        Assert.That(near, Does.Contain("#d659ff").And.Not.Contain("(Max)"));
        Assert.That(o.IsHighRoll(staff, 2, -1, Final, 24), Is.False, "level 10");
    }

    /// <summary>The five merge steps, each with its own merge item's range and label.</summary>
    [Test, GameData("gms2")]
    public void TheMergeBlockHasFiveSteps()
    {
        var m = NewModel();
        var o = m.Tables.ItemOptions;
        int wap = o.FindSpecialByName("improve_chaosraid_wap"), asp = o.FindSpecialByName("improve_chaosraid_asp"), hp = o.FindSpecialByName("improve_chaosraid_hp");
        var r = Record(Axe, 4);
        // 37030001: 1.2 to 8.3 %; 37030002: 1 to 8; 37030004: 75 to 509
        Special(r, 4, wap, 0, 0.083f); Special(r, 5, asp, 7); Special(r, 8, hp, 509);
        r.Options.MergeId = 37030001; r.Options.MergeIds[5] = 37030002; r.Options.MergeIds[8] = 37030004;
        var tip = Fill(m, r);
        var lines = Lines(tip.Data["itemMerge"]);
        TestContext.Out.WriteLine(string.Join(" | ", lines));
        Assert.That(lines, Is.EqualTo(new[]
        {
            "Empowerment Attributes", "• Weapon Attack in Chaos Raids +8.3% (Max)", "• Increases attack speed in Chaos Raid Dungeons by 7%.",
            "• Increases health in Chaos Raid Dungeons by 509. (Max)",
        }));
        Assert.That(tip.MergeOptionFirstLine(ItemOf(m, r)), Does.Contain("8.3%").And.Contain("(Max)"));
        Assert.That(ItemMergeOptionDialogController.HasMergedOptions(ItemOf(m, r)), Is.True);
        r.Options.Special[4].Clear();
        Assert.That(ItemMergeOptionDialogController.HasMergedOptions(ItemOf(m, r)), Is.False, "the merge window asks for the first step only");
    }

    /// <summary>The enchant and limit break rows show a rate, and a rate of the attack as what it adds to the constant and static value.</summary>
    [Test, GameData("gms2")]
    public void TheLimitBreakRowsShowRates()
    {
        var m = NewModel();
        var r = Record(Staff);
        Stat(r, 0, 0x1c, 100); Stat(r, 1, 0x1c, 20);
        r.LimitBreak.Level = 1;
        r.LimitBreak.Stat[0x1c] = 0; r.LimitBreak.StatRate[0x1c] = 0.1f;
        r.LimitBreak.Stat[Guard] = 0; r.LimitBreak.StatRate[Guard] = 0.013f;
        r.LimitBreak.Special[Boss] = 0; r.LimitBreak.SpecialRate[Boss] = 0.02f;
        // the English text file has only a marker for the block itself, so the rows are read where they are made
        var lines = Lines(Fill(m, r).LimitBreakRows(ItemOf(m, r), r, m.Tables.Items.Get(Staff)));
        TestContext.Out.WriteLine(string.Join(" | ", lines));
        Assert.That(lines, Has.Some.EqualTo("• Max Attack 12"));
        Assert.That(lines, Has.Some.EqualTo("• Perfect Guard +1.3%"));
        Assert.That(lines, Has.Some.EqualTo("• Damage to Boss Enemies +2.0%"));
    }

    /// <summary>The chat line of a top roll and the evolved pet's copied options keep the rate.</summary>
    [Test, GameData("gms2")]
    public void TheMaxStatChatLineReadsTheRate()
    {
        var m = NewModel();
        var r = Record(Staff);
        Special(r, 2, Final, 0, 0.024f); Stat(r, 2, Str, 9);
        string text = new ItemTooltip(m, 0).MaxStatLines(ItemOf(m, r), "1_" + Final + "|0_" + Str);
        TestContext.Out.WriteLine(text);
        Assert.That(text, Does.Contain("Total Damage Bonus +2.4% (Max)"));
        Assert.That(text, Does.Not.Contain("+9"), "9 is not the top");
    }

    [Test]
    public void ACopiedGroupKeepsItsRates()
    {
        var from = ItemOptions.ForGms2();
        ItemOptionReader.Set(from, 2, -1, Boss, 54, rate: true);
        ItemOptionReader.Set(from, 2, Str, 0, 9, rate: false);
        var to = ItemOptionReader.SameShape(from);
        ItemOptionReader.CopyGroup(from, to, 2);
        Assert.That(ItemOptionReader.Special(to, 2, Boss), Is.EqualTo(new OptionValue(0, 0.054f, true)));
        Assert.That(ItemOptionReader.Special(to, 2, Boss).Value.Units, Is.EqualTo(54));
        Assert.That(ItemOptionReader.Stat(to, 2, Str), Is.EqualTo(new OptionValue(9, 0, true)));
        var kms = ItemOptionReader.SameShape(new ItemOptions());
        ItemOptionReader.CopyGroup(from, kms, 2);
        Assert.That((kms.Special.Length, kms.Special[2][Boss]), Is.EqualTo((5, 54)), "a record without rates holds thousandths");
    }

    /// <summary>A pet's constant option grows per level, its rate in percent; the bonus ones are in the order of the pet table.</summary>
    [Test, GameData("gms2")]
    public void APetsOptionsAreItsTalents()
    {
        var m = NewModel();
        var r = Record(Pet, 3);
        r.PetLevel = 11;
        float factor = m.Tables.Pets.Find((uint)m.Tables.Items.Get(Pet).PetId).ConstantOptionFactor;
        Stat(r, 0, 4, 1000); Special(r, 0, Boss, 0, 0.02f);
        Stat(r, 2, Asp, 5); Stat(r, 2, 0x17, 8); Special(r, 2, Final, 0, 0.011f);
        var lines = Lines(Fill(m, r).Data["itemStatus"]);
        TestContext.Out.WriteLine($"factor {factor} max {m.Tables.PetMaxLevel}: " + string.Join(" | ", lines));
        Assert.That(lines.Take(9), Is.EqualTo(new[]
        {
            "Talents", "• Health +11000", "Base: 1000   Bonus Per Level: 1000   Max: 50000", "• Damage to Boss Enemies +2.0%",
            "Base: 2.0%   Bonus Per Level: 0.0%   Max: 2.0%", "Bonus Talents", "• Physical Attack +8", "• Attack Speed +5%", "• Total Damage Bonus +1.1%",
        }));
    }

    /// <summary>The comparison: a row for the change of the rate and one for the change of the value, over every group, and the attack grown by
    /// the enchant's rate.</summary>
    [Test, GameData("gms2")]
    public void TheComparisonAddsValuesToValuesAndRatesToRates()
    {
        var m = NewModel();
        var t = m.Tables;
        var worn = Record(Staff, 2, 10);
        worn.Slot = EquipSlot.RH;
        Stat(worn, 0, 0x1b, 40); Stat(worn, 0, 0x1c, 60); Special(worn, 1, Boss, 0, 0.02f); Stat(worn, 2, Str, 9);
        var bag = Record(Staff, 2, 11);
        Stat(bag, 0, 0x1b, 40); Stat(bag, 0, 0x1c, 60); Stat(bag, 1, 0x1b, 10); Stat(bag, 1, 0x1c, 10);
        bag.Enchant.Level = 1;
        foreach (int s in new[] { 0x1b, 0x1c }) { bag.Enchant.Options[s] = 0; bag.Enchant.OptionRates[s] = 0.1f; }
        Special(bag, 1, Boss, 0, 0.054f); Special(bag, 2, Boss, 0, 0.01f); Stat(bag, 2, Str, 5, 0.012f);
        Stat(bag, 3, Asp, 50);
        var tip = new ItemTooltip(m, 0x80) { OwnerEquipment = WornEquipment.Of(new PcInfo { Equips = new[] { worn } }, t.Items) };
        tip.Fill(ItemOf(m, bag));
        var rows = ((IEnumerable<object>)tip.Data["itemCompare"]).Cast<Dictionary<string, object>>().Select(r =>
            r["statName"] + (r.TryGetValue("statRate", out var x) ? " rate " + x : " value " + r["statValue"]) + ((bool)r["up"] ? " up" : " down")).ToList();
        TestContext.Out.WriteLine(string.Join(" | ", rows));
        // the attack: (50 + 70) * 1.1 / 2 = 66 against 50; the title group does not count. The enchant is worth 2 levels
        Assert.That(rows, Is.EqualTo(new[]
        {
            t.StatName(0x1c) + " value 16 up", t.StatName(Str) + " rate 1.2% up", t.StatName(Str) + " value 4 down",
            t.SpecialAbilityName(Boss) + " rate 4.4% up", t.Common("s_common_item_level") + " rate 2 up",
        }));
        bag.Options.TitleActive = true;
        tip.Fill(ItemOf(m, bag));
        Assert.That(((IEnumerable<object>)tip.Data["itemCompare"]).Count(), Is.EqualTo(6), "an active title counts");
    }

    /// <summary>The rows of a comparison with one worn weapon: "name rate|value text up|down".</summary>
    static List<string> CompareRows(UiModel m, EquipItem worn, EquipItem bag) => CompareRows(m, worn, ItemOf(m, bag));
    static List<string> CompareRows(UiModel m, EquipItem worn, Item item)
    {
        worn.Slot = EquipSlot.RH;
        var tip = new ItemTooltip(m, 0x80) { OwnerEquipment = WornEquipment.Of(new PcInfo { Equips = new[] { worn } }, m.Tables.Items) };
        tip.Fill(item);
        var rows = tip.Data.TryGetValue("itemCompare", out var list) ? ((IEnumerable<object>)list).Cast<Dictionary<string, object>>().Select(r =>
            r["statName"] + (r.TryGetValue("statRate", out var x) ? " rate " + x : " value " + r["statValue"]) + ((bool)r["up"] ? " up" : " down")).ToList() : new();
        TestContext.Out.WriteLine(string.Join(" | ", rows));
        return rows;
    }

    /// <summary>A made item (a preview, a shop row) is compared by the options made for it, as an item with them in its record is.</summary>
    [Test, GameData("gms2")]
    public void AMadeItemIsComparedByItsOptions()
    {
        var m = NewModel();
        var made = Item.Create(m.Tables.Items, Staff, 2);
        var bag = Record(Staff, 2, 11);
        bag.Options = new ItemTooltip(m, 0x80).MadeRecord(made).Options;
        var want = CompareRows(m, Record(Staff, 2, 10), bag);
        Assert.That(want, Is.Not.Empty.And.Some.StartsWith(m.Tables.StatName(0x1c) + " value ").And.All.EndsWith(" up"));
        Assert.That(CompareRows(m, Record(Staff, 2, 10), made), Is.EqualTo(want));
    }

    /// <summary>A rate of 10.5 thousandths counts as 11 in the comparison, as it does in its own text.</summary>
    [Test, GameData("gms2")]
    public void AComparedRateIsRoundedHalfUp()
    {
        var m = NewModel();
        var bag = Record(Staff, 2, 11);
        Special(bag, 1, Boss, 0, 0.0105f);
        Assert.That(CompareRows(m, Record(Staff, 2, 10), bag), Is.EqualTo(new[] { m.Tables.SpecialAbilityName(Boss) + " rate 1.1% up" }));
    }

    /// <summary>The attack's rate is the mean of two rates; half a tenth of it is not lost, and is a row.</summary>
    [Test, GameData("gms2")]
    public void TheMeanAttackRateKeepsHalfATenth()
    {
        var m = NewModel();
        var bag = Record(Staff, 2, 11);
        Stat(bag, 1, 0x1c, 0, 0.001f);
        var rows = CompareRows(m, Record(Staff, 2, 10), bag);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0], Does.StartWith(m.Tables.StatName(0x1c) + " rate ").And.EndWith("% up"));
    }

    /// <summary>100 grown by 15 % is 115: the client multiplies in single precision, where a double gives 114.99999.</summary>
    [Test, GameData("gms2")]
    public void AGrownAttackLosesNoPoint()
    {
        var m = NewModel();
        EquipItem Weapon(long uid) { var r = Record(Staff, 2, uid); Stat(r, 0, 0x1b, 100); Stat(r, 0, 0x1c, 100); return r; }
        var bag = Weapon(11);
        foreach (int s in new[] { 0x1b, 0x1c }) { bag.LimitBreak.Stat[s] = 0; bag.LimitBreak.StatRate[s] = 0.15f; }
        Assert.That(CompareRows(m, Weapon(10), bag), Is.EqualTo(new[] { m.Tables.StatName(0x1c) + " value 15 up" }));
    }

    /// <summary>The step of a pet's option: 1000 times 0.7 is 700 for a special ability, whose product is a single, and 699 for a stat's
    /// whole number.</summary>
    [Test]
    public void APetsStepIsRoundedLikeTheClients()
    {
        Assert.That(ItemTooltip.PetStep(new OptionValue(1000, 0, true), false, 0.7f), Is.EqualTo(700));
        Assert.That(ItemTooltip.PetStep(new OptionValue(1000, 0, true), true, 0.7f), Is.EqualTo(699));
        Assert.That(ItemTooltip.PetStep(new OptionValue(0, 0.02f, true), false, 0.7f), Is.EqualTo(0));
    }

    /// <summary>A pet's constant option without a value and a rate has no row, and no line of its growth.</summary>
    [Test, GameData("gms2")]
    public void APetsEmptyOptionHasNoRow()
    {
        var m = NewModel();
        var r = Record(Pet, 3);
        r.PetLevel = 11;
        Stat(r, 0, 4, 0); Stat(r, 0, Str, 10);
        var lines = Lines(Fill(m, r).Data["itemStatus"]);
        TestContext.Out.WriteLine(string.Join(" | ", lines));
        Assert.That(lines.Count(l => l.StartsWith("Base:", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    /// <summary>
    /// The top of a range, over every option of the data: a value of 7 is not the most of a range that ends at 7.04, and an option without
    /// a range has no top.
    /// </summary>
    [Test, GameData("gms2")]
    public void OnlyTheTopOfARangeIsMarked()
    {
        var m = NewModel();
        var o = m.Tables.ItemOptions;
        string max = Lines(m.Tables.Common("s_word_stat_max").Replace("{0}", ""))[0];
        bool Marked(int id, int rank, int stat, int special, int value, float rate)
        {
            var r = Record(id, rank);
            if (stat != -1) Stat(r, 2, stat, value, rate); else Special(r, 2, special, value, rate);
            return string.Join(" ", Lines(Fill(m, r).Data["itemStatus"])).Contains(max);
        }
        Assert.That(Marked(Staff, 2, -1, Final, 0, 0.024f), Is.True);
        Assert.That(o.Gms2RollRange(m.Tables.Items.Get(Staff), 2, -1, 0x7f), Is.EqualTo((0f, 0f)));
        Assert.That(Marked(Staff, 2, -1, 0x7f, 0, 0.0004f), Is.False, "no range");

        var seen = new HashSet<(int, string, int, int)>();
        int near = 0, exact = 0;
        foreach (var (id, _) in ItemDataTable.PerItemIndex(Packs().List("Xml")))
        {
            var d = m.Tables.Items.Get(id);
            if (d == null || d.RandomId == 0 || !d.IsEquipItem || !seen.Add((d.RandomId, d.VariationTable, d.LevelLimit, d.RandomMakeType))) continue;
            for (int rank = 1; rank <= 6 && near < 20; rank++)
                for (int i = 1; i < 0xb4 + 0x23; i++)
                {
                    int stat = i < 0xb4 ? -1 : i - 0xb4, special = i < 0xb4 ? i : 0;
                    float most = o.Gms2RollRange(d, rank, stat, special).Max;
                    int whole = (int)MathF.Round(most);
                    if ((stat != -1 ? o.IsStatRate(stat) : o.IsSpecialRate(special)) || whole == 0 || MathF.Abs(most - whole) >= 0.05f) continue;
                    bool top = MathF.Abs(most - whole) < 0.001f;
                    if (top ? exact++ >= 20 : near++ >= 20) continue;
                    Assert.That(Marked(id, rank, stat, special, whole, 0), Is.EqualTo(top), $"{id} rank {rank} stat {stat} special {special}: {whole} of {most}");
                }
        }
        TestContext.Out.WriteLine($"{near} near a whole number, {exact} whole");
        Assert.That(exact, Is.GreaterThan(0));
    }

    /// <summary>A high roll: a table's value of a special ability is compared in rounded thousandths, its value of a stat as it is.</summary>
    [Test, GameData("gms2")]
    public void AHighRollOfAnAbilityIsRounded()
    {
        var m = NewModel();
        var o = m.Tables.ItemOptions;
        int specials = 0, stats = 0;
        var seen = new HashSet<(int, string, int)>();
        foreach (var (id, _) in ItemDataTable.PerItemIndex(Packs().List("Xml")))
        {
            if (specials > 20 && stats > 20) break;
            var d = m.Tables.Items.Get(id);
            if (d == null || d.RandomMakeType != 1 || d.LevelLimit < 50 || !seen.Add((d.RandomId, d.VariationTable, d.LevelLimit))) continue;
            for (int i = 1; i < 0xb4 + 0x23; i++)
            {
                int stat = i < 0xb4 ? -1 : i - 0xb4, special = i < 0xb4 ? i : 0;
                if (stat != -1 ? o.IsStatRate(stat) : o.IsSpecialRate(special)) continue;
                float most = o.Gms2RollRange(d, 4, stat, special).Max;
                if (most == 0 || most > 5000) continue;
                int first = Enumerable.Range(1, (int)most).FirstOrDefault(n => o.Gms2HighRoll(d, 4, stat, special, n));
                if (first == 0 || o.Gms2HighRoll(d, 4, stat, special, first - 0.01f)) continue;     // the bound is not a whole number
                if (stat != -1) stats++; else specials++;
                Assert.That(o.Gms2HighRoll(d, 4, stat, special, first - 0.0002f), Is.EqualTo(stat == -1), $"{id} stat {stat} special {special} from {first}");
            }
        }
        TestContext.Out.WriteLine($"{specials} abilities, {stats} stats");
        Assert.That((specials, stats), Is.Not.EqualTo((0, stats)).And.Not.EqualTo((specials, 0)));
    }

    /// <summary>A row may give a rate to an option that is a value elsewhere: the attack gems' 0.5 to 7.5 %.
    /// They are in a made gem's tooltip, in a socket's text and in the comparison.</summary>
    [Test, GameData("gms2")]
    public void ARateOfAValueOptionIsKept()
    {
        const int AttackGem = 40200203;
        var m = NewModel();
        var o = m.Tables.ItemOptions;
        var gem = m.Tables.Items.Get(AttackGem);
        Assert.That(gem.Rank, Is.EqualTo(4));
        Assert.That(o.ConstantOptionValues(gem, 4), Is.EquivalentTo(new[] { (0x1b, 0, new OptionValue(0, 0.015f, true)), (0x1c, 0, new OptionValue(0, 0.015f, true)) }));
        var none = o.ConstantOptions(gem, 4).Value;
        Assert.That(none.Stat.Count + none.Special.Count, Is.Zero, "15 thousandths are not 15 points of attack");
        var tip = new ItemTooltip(m, 0);
        Assert.That(tip.GemOptionText(gem), Does.Contain("1.5%"));
        tip.Fill(Item.Create(gem, 4));
        var main = (Dictionary<string, object>)tip.Data["statDescription"];
        TestContext.Out.WriteLine($"{tip.GemOptionText(gem)}; {main["title"]} {main["min"]}");
        Assert.That(main["min"], Is.EqualTo("1.5%"));

        var bag = Record(Staff, 2, 11);
        bag.Socket.MaxSlot = 1;
        bag.Socket.Gems.Add(new SocketGem { GemId = AttackGem });
        Assert.That(CompareRows(m, Record(Staff, 2, 10), bag), Has.Some.EqualTo(m.Tables.StatName(0x1c) + " rate 1.5% up"));
    }

    /// <summary>The worn items' special abilities, in thousandths, have the rates.</summary>
    [Test, GameData("gms2")]
    public void TheWornAbilitiesCountTheRates()
    {
        var m = NewModel();
        var t = m.Tables;
        var worn = Record(Staff);
        worn.Slot = EquipSlot.RH;
        Special(worn, 1, Boss, 0, 0.054f); Special(worn, 2, Boss, 0, 0.01f); Special(worn, 3, Boss, 0, 0.5f);
        worn.LimitBreak.Special[Boss] = 0; worn.LimitBreak.SpecialRate[Boss] = 0.02f;
        var pc = new PcInfo { Equips = new[] { worn }, Level = 99 };
        Dictionary<int, int> Sum() => WornEquipment.Abilities(pc, t.Items, t.ItemModels, _ => true);
        Assert.That(Sum().GetValueOrDefault(Boss), Is.EqualTo(84));
        worn.Options.TitleActive = true;
        Assert.That(Sum().GetValueOrDefault(Boss), Is.EqualTo(584));
    }

    /// <summary>An item without a record gets its options as a GMS2 record, and its texts are the item table's.</summary>
    [Test, GameData("gms2")]
    public void AMadeItemHasRates()
    {
        var m = NewModel();
        int seen = 0;
        foreach (int id in new[] { Axe, Staff, 40200001 })
        {
            var d = m.Tables.Items.Get(id);
            if (m.Tables.ItemOptions.ConstantOptions(d, 3) is not var (stat, special)) continue;
            var rec = Record(id, 3);
            foreach (var (k, v) in stat) ItemOptionReader.Set(rec.Options, 0, k, 0, v, m.Tables.ItemOptions.IsStatRate(k));
            foreach (var (k, v) in special) ItemOptionReader.Set(rec.Options, 0, -1, k, v, m.Tables.ItemOptions.IsSpecialRate(k));
            foreach (var (group, st, sp, v) in m.Tables.ItemOptions.Gms2MadeOptions(d, 3))
                if (group == ItemOptionReader.Static) ItemOptionReader.Put(rec.Options, group, st, sp, v);
            var made = new ItemTooltip(m, 0);
            made.Fill(Item.Create(d, 3));
            made.Data.TryGetValue("itemStatus", out var a);
            Fill(m, rec, 0).Data.TryGetValue("itemStatus", out var b);
            TestContext.Out.WriteLine($"{id}: {a} / {b}");
            // the made one also rolls its random options
            string own = string.Join("|", Lines(b ?? "").TakeWhile(l => l[0] == '•' || l.Contains("Attributes")));
            Assert.That(string.Join("|", Lines(a ?? "")), Does.StartWith(own), id.ToString());
            seen++;
        }
        Assert.That(seen, Is.GreaterThan(0));
    }

    /// <summary>The option count of a shop's item has the static picks; the counts of the data have one number each, so the client's
    /// "from - to" texts are never needed.</summary>
    [Test, GameData("gms2")]
    public void TheOptionCountHasTheStaticPicks()
    {
        var m = NewModel();
        int rows = 0;
        foreach (string dir in new[] { "random", "static" })
            foreach (var name in Packs().List("Xml").Where(n => n.StartsWith("itemoption/option/" + dir + "/", StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal)))
                foreach (var e in GameStrings.Parse(Packs().Read("Xml", name)).Root.Elements("option"))
                {
                    var pick = ((string)e.Attribute("optionNumPick") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    rows++;
                    if (pick.Length > 1 && pick[0] != pick[1]) Assert.Fail($"{name} {(string)e.Attribute("code")}: {string.Join("-", pick)}");
                }
        Assert.That(rows, Is.GreaterThan(1000));
        int withStatic = 0;
        foreach (int id in new[] { Staff, Axe })
            for (int rank = 1; rank <= 6; rank++)
            {
                var d = m.Tables.Items.Get(id);
                int s = m.Tables.ItemOptions.StaticPickCount(d, rank), n = m.Tables.ItemOptions.PickCount(d, rank) ?? 0;
                var tip = new ItemTooltip(m, 0x800);
                tip.Fill(ItemOf(m, Record(id, rank)));
                string text = string.Join(" ", Lines(tip.Data["itemStatus"]));
                TestContext.Out.WriteLine($"{id} {rank}: static {s} random {n}: {text}");
                if (s > 0) withStatic++;
                if (s + n > 0) Assert.That(text, Does.Contain("Random Attributes: " + (s + n)));
            }
        Assert.That(withStatic, Is.GreaterThan(0));
    }
}
