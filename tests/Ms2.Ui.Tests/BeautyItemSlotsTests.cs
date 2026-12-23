using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CItemData::FUN_14053d2b0 / FUN_14053d460 / FUN_14053d340 and FUN_141420f10 on synthetic item data.</summary>
[DataFixture]
public class BeautyItemSlotsTests
{
    static ItemModelTable.Model Model(params int[] types) => new(false, 0, new int[0], types);

    static (BeautyItemSlots s, Dictionary<int, ItemData> items) Make()
    {
        var items = new Dictionary<int, ItemData>();
        var models = new Dictionary<int, ItemModelTable.Model> { [1] = Model(8), [2] = Model(5, 4), [3] = Model(5), [4] = Model(1) };
        return (new BeautyItemSlots(id => items.GetValueOrDefault(id), p => models.GetValueOrDefault(p)), items);
    }

    [Test]
    public void TopBottomIsSubtype0x16AndGoesOnSlot8()
    {
        var (s, items) = Make();
        items[10] = new ItemData { Type = 1, Subtype = 0x16, ItemPreset = 4 };
        Assert.That(s.IsTopBottom(items[10]), Is.True);
        Assert.That((int)s.SlotOfId(10), Is.EqualTo(8));
        Assert.That(s.IsTwoHanded(items[10]), Is.False);
    }

    [TestCase(0x32, true), TestCase(0x38, true), TestCase(0x39, false), TestCase(0x4f, false), TestCase(0x50, true), TestCase(0x53, true), TestCase(0x54, false)]
    public void TwoHandedSubtypes(int subtype, bool expected)
    {
        var (s, _) = Make();
        Assert.That(s.IsTwoHanded(new ItemData { Type = 1, Subtype = subtype }), Is.EqualTo(expected));
    }

    [Test]
    public void ATypeSeventeenItemIsTwoHandedWhenItsModelHasBothHands()
    {
        var (s, _) = Make();
        Assert.That(s.IsTwoHanded(new ItemData { Type = 0x17, ItemPreset = 2 }), Is.True);
        Assert.That(s.IsTwoHanded(new ItemData { Type = 0x17, ItemPreset = 3 }), Is.False);
        Assert.That(s.IsHandItem(new ItemData { Type = 0x17, ItemPreset = 3 }), Is.True);
        Assert.That(s.IsHandItem(new ItemData { Type = 0x17, ItemPreset = 2 }), Is.False);
    }

    [Test]
    public void AnOrdinaryItemGoesOnItsModelsFirstGroup()
    {
        var (s, items) = Make();
        items[20] = new ItemData { Type = 1, Subtype = 5, ItemPreset = 4 };
        Assert.That((int)s.SlotOfId(20), Is.EqualTo(1));
        Assert.That((int)s.SlotOfId(99), Is.EqualTo(0));
    }

    [Test]
    public void ATwoHandedItemIsSlot5AndAPlainHandItemTakesItsModelsFirstGroupWithoutWornState()
    {
        var (s, items) = Make();
        items[30] = new ItemData { Type = 1, Subtype = 0x32, ItemPreset = 2 };
        Assert.That((int)s.SlotOfId(30), Is.EqualTo(5));
        items[31] = new ItemData { Type = 1, Subtype = 0x1e, ItemPreset = 3 };
        Assert.That((int)s.SlotOfId(31), Is.EqualTo(5));
        s.WornPairSlot = _ => 4;
        Assert.That((int)s.SlotOfId(30), Is.EqualTo(5), "worn state does not change a two-handed item");
        Assert.That((int)s.SlotOfId(31), Is.EqualTo(5));
    }

    [TestCase(0x1f), TestCase(0x22)]
    public void ASubtype0x1fOr0x22ItemNeedsTheWornPairAnswer(int subtype)
    {
        var (s, items) = Make();
        items[32] = new ItemData { Type = 1, Subtype = subtype, ItemPreset = 3 };
        Assert.That((int)s.SlotOfId(32), Is.EqualTo(0));
        Assert.That(s.NewItem(32), Is.Null, "slot 0 is the skin slot: no preview item");
        s.WornPairSlot = _ => 4;
        Assert.That((int)s.SlotOfId(32), Is.EqualTo(4));
        s.WornPairSlot = _ => 0;
        Assert.That((int)s.SlotOfId(32), Is.EqualTo(5), "no answer: the model's first group");
    }

    /// <summary>FUN_141420b30 (unit_141420a70.cpp:39-108): the hand of a one-handed item that fits both.</summary>
    [Test]
    public void APairedItemTakesTheHandTheClientPicks()
    {
        const int left = 4, right = 5, dagger = 50, skin = 51, staff = 52;
        var (s, items) = Make();
        items[dagger] = new ItemData { Type = 1, Subtype = 0x1f, ItemPreset = 3 };
        items[skin] = new ItemData { Type = 1, Subtype = 0x1f, ItemPreset = 3, SkinType = 1 };
        items[staff] = new ItemData { Type = 1, Subtype = 0x32, ItemPreset = 2 };
        var worn = new Dictionary<(int Slot, int Layer), EquipItem>();
        var level = new Dictionary<EquipItem, int>();
        bool compare = true;
        s.WornPairSlot = d => s.PairSlotOf(d, (slot, layer) => worn.GetValueOrDefault((slot, layer)),
            slot => worn.GetValueOrDefault((slot, 1)) ?? worn.GetValueOrDefault((slot, 0)), compare, e => level[e]);
        void Wear(int slot, int layer, int id, int itemLevel)
        {
            var e = new EquipItem { Id = id, Slot = (EquipSlot)slot };
            worn[(slot, layer)] = e; level[e] = itemLevel;
        }

        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(right), "bare hands");
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(right), "a skin with no weapon: the model's first group");
        Wear(left, 0, dagger, 20);
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(left), "the only armed hand");
        worn.Clear();
        Wear(right, 0, dagger, 30);
        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(left), "the free hand");
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(right));
        Wear(left, 0, dagger, 20);
        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(left), "the lower item is the left one");
        compare = false;
        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(right), "without the level rule");
        compare = true;
        Wear(left, 0, dagger, 30);
        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(right), "level with each other");
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(right), "no skin yet: the right one first");
        Wear(right, 1, skin, 1);
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(left), "then the left one");
        Wear(left, 1, skin, 1);
        Assert.That((int)s.SlotOfId(skin), Is.EqualTo(right));
        worn.Clear();
        Wear(right, 0, staff, 30);
        Assert.That((int)s.SlotOfId(dagger), Is.EqualTo(right), "a two-handed weapon is replaced");
        Assert.That(s.NewItem(dagger)?.Slot, Is.EqualTo((EquipSlot)right), "the preview has its item");
    }

    [Test]
    public void ANewPreviewItemTakesTheDataRankAndTheSlotOfItsId()
    {
        var (s, items) = Make();
        items[40] = new ItemData { Type = 1, Subtype = 0x16, ItemPreset = 4, Rank = 3 };
        items[41] = new ItemData { Type = 1, Subtype = 5, ItemPreset = 4 };
        var a = s.NewItem(40);
        Assert.That((a.Id, a.Rarity, (int)a.Slot), Is.EqualTo((40, 3, 8)));
        Assert.That(s.NewItem(41).Rarity, Is.EqualTo(1));
        Assert.That(s.NewItem(99), Is.Null);
    }

    static Rgba Rgb(uint v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));

    /// <summary>CItemExtraData::InitColorsFromPalette (itemextradata.cpp:299) through GetPaletteColorOrRandom (itemdatatable.cpp:830-843):
    /// a new preview item takes the palette row of its model's defaultColorIndex, or a random row (rand() % count) when that is -1
    /// or past the palette. The list this covers: every hair of ids 10200001-10200999 whose model has a colour palette (the beauty
    /// shop's colourable hairs), split by a set and a -1 default index; the counts print for the report.</summary>
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void ANewHairPreviewItemTakesItsPaletteDefaultRowOrARandomOne(string variable)
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        int fixedRows = 0, randomRows = 0, none = 0;
        var wrong = new List<string>();
        for (int id = 10200001; id <= 10200999; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var head = tables.ItemModels.ForItem(d);
            if (head == null || head.Palette == 0) continue;
            var rows = tables.ColorPalettes.Rows(head.Palette);
            if (rows.Count == 0) continue;
            var slots = new BeautyItemSlots(tables.Items.Get, tables.ItemModels.Get) { Tables = tables, Rng = new Random(11) };
            var made = slots.NewItem(id);
            if (made == null) { none++; continue; }
            int idx = head.DefaultColor(0);
            int want = idx >= 0 && idx < rows.Count ? idx : new Random(11).Next(rows.Count);   // the same seeded draw
            if (idx >= 0 && idx < rows.Count) fixedRows++; else randomRows++;
            var row = rows[want];
            if (made.Color.Primary != Rgb(row.Ch0) || made.Color.PaletteId != row.PaletteId)
                wrong.Add($"{id}: default {idx} of {rows.Count}, wanted row {want}");
        }
        TestContext.WriteLine($"{variable}: hairs with a palette: default index set {fixedRows}, -1 or past the palette (random) {randomRows}, no slot {none}");
        Assert.That(fixedRows + randomRows, Is.GreaterThan(0), "the hairs are read");
        Assert.That(wrong, Is.Empty);
    }

    [Test]
    public void AnItemWithoutTheTablesKeepsNoDye()
    {
        var (s, items) = Make();
        items[43] = new ItemData { Type = 1, Subtype = 5, ItemPreset = 4 };
        Assert.That(s.NewItem(43).Color.IsDyed, Is.False);
    }
}
