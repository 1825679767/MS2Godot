using System.Collections.Generic;
using System.Linq;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CItemEnchantInfo::FUN_14058c8a0: the global client (@0x140360840) without feature 0xe1 "EnchantReformation01" (0xcc on Korean
/// data) counts an item whose enchant history has an item id as damaged; the Korean one never does.</summary>
[DataFixture]
public class DamagedEnchantTests
{
    const int Reformation = 0xcc;
    static readonly PerDataSet<GameTables> tables = new();
    static UiModel NewModel() => new(tables.Value ??= new GameTables(TestData.Packs(DataSets.Dir()), "en"));

    /// <summary>The tooltip's enchant line.</summary>
    static string Line(UiModel m, Item it)
    {
        var tip = new ItemTooltip(m, 0x80);
        tip.SetItemDamage(it);
        return (string)tip.Data["itemDamage"];
    }

    static Item Gear(UiModel m, bool global, long history, int level = 5)
    {
        var d = m.Tables.Items.Ids().Select(m.Tables.Items.Get).First(x => x != null && x.IsEquipItem && !x.HasSkinType && !x.ExceptEnchant && !x.HasPeriod && !x.PCBang && !x.IsPetItem
            && m.Tables.ItemOptions.CanEnchant(Item.Create(x, 1)));
        var it = Item.Create(d, 1);
        it.Record = new EquipItem { Id = d.Id, Uid = 3, Rarity = 1, Amount = 1, Options = global ? ItemOptions.ForGms2() : new() };
        (it.Record.Enchant.Level, it.Record.Enchant.HistoryItemId, it.EnchantLevel) = (level, history, level);
        return it;
    }

    [Test, GameData]
    public void OnlyAGlobalItemWithAHistoryAndWithoutTheFeatureIsDamaged([Values] bool global, [Values] bool feature, [Values(0, 11)] long history)
    {
        var m = NewModel();
        if (feature) m.Features.Add(Reformation);
        var it = Gear(m, global, history);
        bool damaged = global && !feature && history != 0;
        Assert.That(ItemOptionReader.IsDamaged(it.Record, m), Is.EqualTo(damaged));

        var slot = new List<(string, object)>();
        Assert.That(ItemSlot.Build(slot, it, false, 1, m), Is.True);
        Assert.That(slot.Contains(("enchantBroken", 1)), Is.EqualTo(damaged), "the slot's broken look");
        Assert.That(slot, Does.Contain(("enchant", (object)5)));

        string text = Line(m, it);
        Assert.That(text.Contains(m.Tables.Common("s_itemenchant_damaged_item_tooltip")), Is.EqualTo(damaged), text);
        Assert.That(text.Contains(m.Tables.Common("s_itemenchant_valid_item")), Is.EqualTo(!damaged), text);
    }

    [Test, GameData]
    public void ADamagedItemWithoutALevelLooksWhole()
    {
        var m = NewModel();
        var slot = new List<(string, object)>();
        ItemSlot.Build(slot, Gear(m, true, 11, level: 0), false, 1, m);
        Assert.That(slot.Select(s => s.Item1), Does.Not.Contain("enchantBroken").And.Not.Contain("enchant"));
    }
}
