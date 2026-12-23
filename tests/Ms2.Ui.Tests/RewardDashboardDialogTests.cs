using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The field rewards window (<see cref="RewardDashboardDialogController"/>): its level bands and list, and the window over its
/// own movie on data that has it (stock data does not).</summary>
[DataFixture]
public class RewardDashboardDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
        tables = new GameTables(packs, "en");
    }

    static readonly FieldRewardItem[] NoItems = Array.Empty<FieldRewardItem>();

    [TestCase(1, 1, 9)]
    [TestCase(9, 1, 9)]
    [TestCase(10, 10, 19)]
    [TestCase(69, 60, 69)]
    [TestCase(70, 70, 0)]
    [TestCase(99, 70, 0)]
    public void ALevelsBand(int level, int min, int max) =>
        Assert.That(RewardDashboardDialogController.Band(level), Is.EqualTo((min, max)));

    [Test]
    public void TheListGoesByLevelAndLeavesOutAMapWithoutOne()
    {
        var levels = new Dictionary<int, int> { [1] = 34, [2] = 0, [3] = 8, [4] = 34, [5] = 72, [6] = 31 };
        var book = new FieldRewardBook();
        book.Apply(FieldRewardBookTests.Snapshot(1, levels.Keys.Select(m => (m, 1, NoItems)).ToArray()));
        var c = new RewardDashboardDialogController { Book = book, MapLevel = m => levels[m] };
        Assert.That(c.Listed().Select(e => (e.Field.MapId, e.Band)), Is.EqualTo(new[]
        {
            (3, (1, 9)), (6, (30, 39)), (1, (30, 39)), (4, (30, 39)), (5, (70, 0)),
        }), "of one level the packet's order");
        Assert.That(new RewardDashboardDialogController().Listed(), Is.Empty, "no book");
    }

    [Test]
    [GameData]
    public void TheWindowShowsThePickedField()
    {
        Packs();
        if (!packs.Exists("Resource/Gfx", RewardDashboardDialogController.MovieName + ".gfx")) Assert.Ignore("the data has no field rewards window");
        var ids = UiFixture.InventoryItems().Select(i => i.Id).Where(i => tables.Items.Get(i) != null).Distinct().Take(3).ToList();
        Assert.That(ids, Has.Count.EqualTo(3));
        var maps = new[] { 2000023, 2000051, 2000062 };
        var levels = new Dictionary<int, int> { [maps[0]] = 25, [maps[1]] = 4, [maps[2]] = 27 };
        var book = new FieldRewardBook { Clock = () => 0 };
        book.Apply(FieldRewardBookTests.Snapshot(7,
            (maps[0], 40, new FieldRewardItem[] { new(ids[0], 1, 5, 0), new(999999999, 1, 8, 0), new(ids[1], 1, 1234, 0) }),
            (maps[1], 12, new FieldRewardItem[] { new(ids[2], 1, 9, 0) }), (maps[2], 0, NoItems)));
        var c = new RewardDashboardDialogController { Book = book, MapLevel = m => levels[m] };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.StartsWith('$') ? k[1..] + " {0} {1}" : k;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();

        string Text(string name) => Rt.ToString(h.Get(h.Child(name), "text"));
        string Amount(int i) => Rt.ToString(h.Get(h.Child("m_amount" + i, h.Child("m_rewardPreview")), "text"));
        List<int> Rows()
        {
            var list = h.Get(h.Child("m_mapList"), "dataProvider");
            return Enumerable.Range(0, (int)Rt.ToNumber(h.Get(list, "length"))).Select(i => (int)Rt.ToNumber(h.Get(h.Invoke(list, "requestItemAt", i), "id"))).ToList();
        }

        Assert.That(Rows(), Is.EqualTo(new[] { -1, maps[1], -1, maps[0], maps[2] }), "a heading per band");
        Assert.That(c.SelectedMap, Is.EqualTo(maps[1]), "the first map is picked");
        Assert.That(Text("m_fieldName"), Is.EqualTo(tables.MapName(maps[1])));
        Assert.That((Amount(0), Amount(1)), Is.EqualTo(("9", "")));

        h.Invoke(h.Entity, "selectField", maps[0]);
        for (int i = 0; i < 3; i++) p.Tick();
        Assert.That(c.SelectedMap, Is.EqualTo(maps[0]));
        Assert.That(c.Items.Select(i => i.Data.Id), Is.EqualTo(new[] { ids[0], ids[1] }), "an item without data takes no slot");
        Assert.That((Amount(0), Amount(1), Amount(2)), Is.EqualTo(("5", "1234", "")));
        Assert.That(c.Slots, Has.Count.EqualTo(BossRewardPreviewDialogController.SlotCount));
        Assert.That(c.Slots.Select(s => model.ItemSlots[s].Item).Count(i => i != null), Is.EqualTo(2));

        var slotsBefore = c.Slots.Select(s => model.ItemSlots[s]).ToList();
        book.Apply(FieldRewardBookTests.Update(7, maps[0], ids[0], 4, 39));
        Assert.That(Amount(0), Is.EqualTo("4"), "an update shows at once");
        Assert.That(Amount(1), Is.EqualTo("1234"));
        Assert.That(Text("m_footer"), Does.Contain("39"), "its drops too");
        Assert.That(c.Slots.Select(s => model.ItemSlots[s]), Is.EqualTo(slotsBefore), "the slots stay, and with them a tooltip that is up");
        book.Apply(FieldRewardBookTests.Update(7, maps[0], 999999999, 1, 38));
        Assert.That((Amount(0), Amount(1), Amount(2)), Is.EqualTo(("4", "1234", "")), "the item without data shifts no amount");
        book.Apply(FieldRewardBookTests.Snapshot(8, (maps[2], 5, NoItems), (maps[0], 5, NoItems)));
        Assert.That(c.SelectedMap, Is.EqualTo(maps[0]), "a new list keeps the pick");
        book.Clear();
        Assert.That(Rows(), Is.Empty);
        Assert.That((c.SelectedMap, Text("m_fieldName"), c.Items.Count), Is.EqualTo((-1, "", 0)));

        c.Close();
        Assert.That(c.Slots, Is.Empty);
        Assert.That(model.ItemSlots.ContainsKey("RewardDashboardDialog.0"), Is.False);
        Assert.That(() => book.Apply(FieldRewardBookTests.Snapshot(9, (maps[0], 5, NoItems))), Throws.Nothing, "a closed window no longer listens");
        Assert.That(rt.Errors, Is.Empty);
    }

    (UiHost Host, UiModel Model, Runtime Rt, Player Player) Open(RewardDashboardDialogController c)
    {
        Packs();
        if (!packs.Exists("Resource/Gfx", RewardDashboardDialogController.MovieName + ".gfx")) Assert.Ignore("the data has no field rewards window");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.StartsWith('$') ? k[1..] + " {0} {1}" : k;
        var h = new UiHost(p, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        return (h, model, rt, p);
    }

    /// <summary>What the packet's reader lets through: any map, item, rarity and time. The window shows what it knows and throws nothing.</summary>
    [Test]
    [GameData]
    public void OddValuesDoNoHarm()
    {
        Packs();
        int id = UiFixture.InventoryItems().Select(i => i.Id).First(i => tables.Items.Get(i) != null);
        var book = new FieldRewardBook { Clock = () => 0 };
        int[] rarities = { int.MinValue, -5, 0, 7, 100, int.MaxValue };
        var m = FieldRewardBookTests.Snapshot(1, rarities.Select((r, i) => (2000023 + i, int.MaxValue, new FieldRewardItem[] { new(id, r, int.MaxValue, int.MaxValue), new(-1, r, 1, 0), new(0, r, 1, 0) }))
            .Append((-5, 1, NoItems)).Append((0, 1, NoItems)).ToArray());
        m.SecondsLeft = -1;
        book.Apply(m);
        var c = new RewardDashboardDialogController { Book = book, MapLevel = map => map > 0 ? 10 : 0 };
        var (h, model, rt, p) = Open(c);
        Assert.That(c.Listed(), Has.Count.EqualTo(rarities.Length), "an unknown map has no level and is not listed");
        for (int i = 0; i < rarities.Length; i++)
        {
            h.Invoke(h.Entity, "selectField", 2000023 + i);
            for (int t = 0; t < 3; t++) p.Tick();
            Assert.That(c.Items, Has.Count.EqualTo(1), $"rarity {rarities[i]}");
            var slot = model.ItemSlots[c.Slots[0]];
            Assert.That(() => slot.Tooltip(model), Throws.Nothing, $"rarity {rarities[i]}");
            Assert.That(slot.Value(h, model), Is.Not.Null, $"rarity {rarities[i]}");
        }
        m.SecondsLeft = int.MaxValue;
        Assert.That(() => book.Apply(m), Throws.Nothing);
        for (int t = 0; t < 40; t++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The HUD goes with the window open: the book, which lives as long as the session, no longer calls it.</summary>
    [Test]
    [GameData]
    public void AnUnwatchedWindowTakesNoChange()
    {
        var book = new FieldRewardBook { Clock = () => 0 };
        book.Apply(FieldRewardBookTests.Snapshot(1, (2000023, 40, NoItems)));
        var c = new RewardDashboardDialogController { Book = book, MapLevel = _ => 10 };
        var (_, _, rt, _) = Open(c);
        Assert.That(c.SelectedMap, Is.EqualTo(2000023));
        c.Unwatch();
        book.Clear();
        Assert.That(c.SelectedMap, Is.EqualTo(2000023), "the change did not reach it");
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ARewardsTradeCountLimitsAnItem()
    {
        Packs();
        Item First(int type) => tables.Items.Ids().Order().Where(id => tables.Items.Get(id) is { } d && d.TransferType == type).Select(id => Item.Create(tables.Items, id, 1)).First(i => i != null);
        var free = First(0);
        free.LimitTrades(3);
        Assert.That((free.MadeTransferRule, free.MadeTransferCount), Is.EqualTo((0, (uint?)null)), "an item that trades freely stays free");
        var bound = First(1);
        bound.LimitTrades(0);
        Assert.That((bound.MadeTransferRule, bound.MadeTransferCount), Is.EqualTo((0, (uint?)null)), "no count");
        bound.LimitTrades(3);
        Assert.That((bound.MadeTransferRule, bound.MadeTransferCount), Is.EqualTo((0x10, (uint?)3)));
    }
}
