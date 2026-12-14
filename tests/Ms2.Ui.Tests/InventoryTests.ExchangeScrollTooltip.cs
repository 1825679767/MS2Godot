using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>InvenSlot::vfunc_0's ItemExchangeScroll branch (invenslot.cpp:1523-1553): the tooltip of a scroll is the compare tooltip
/// of its exchange result (itemExchangeScrollTable.xml) against the scroll, the result on the left (needs MS2_DATA).</summary>
public partial class InventoryTests
{
    const int ExchangeScrollId = 20000478, ExchangeResultId = 20300037;

    [Test]
    [GameData]
    public void AnExchangeScrollShowsItsResultNextToIt()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(ExchangeScrollId)?.FunctionName != "ItemExchangeScroll" || model.Tables.ExchangeScroll(ExchangeScrollId) == null)
            Assert.Ignore("no known exchange scroll");
        var (_, c) = OneItemBag(model, new EquipItem { Id = ExchangeScrollId, Uid = 70, InventorySlot = 0, Amount = 1, Rarity = 1 });
        var tip = c.GetSlotTooltip("InventoryDialog.0");
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        var lhs = (IDictionary<string, object>)tip["lhsTooltip"];
        var rhs = (IDictionary<string, object>)tip["rhsTooltip"];
        Assert.That((lhs["itemName"], rhs["itemName"]), Is.EqualTo((model.Tables.ItemName(model.Tables.ExchangeScroll(ExchangeScrollId).Exchange.Id), model.Tables.ItemName(ExchangeScrollId))),
            "the result is the compared item, the scroll the item");
        Assert.That((lhs["itemEquip"], rhs["itemEquip"]), Is.EqualTo((model.Tables.Common("s_word_compose_result"), "")), "SetItemEquipBoth");
        Assert.That((lhs["enablePuton"], rhs["enablePuton"]), Is.EqualTo(("", model.Tables.Common(0x75a))), "SetEnablePutonBoth");
        Assert.That(lhs.ContainsKey("enablePreview") || rhs.ContainsKey("enablePreview"), Is.False, "no preview on the exchange branch");
    }
}
