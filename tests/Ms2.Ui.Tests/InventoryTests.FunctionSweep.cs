using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>
    /// Every function name of the data (restore and GMS2), used through UseItem with no window wired: a name the client's
    /// RegisterItemUseFuncs lacks is the plain use request FUN_140a63880(item, "") (UseItem, unit_140d1ae30_itemfunctiondispatch.cpp:526),
    /// so the server does the rest; a name it has runs its own handler, which the controller either ran (a box, a send, a
    /// window hook) or raised for its window to answer (<see cref="ItemFunctionSweepTests"/> lists the table).
    /// </summary>
    [Test]
    [GameData]
    public void EveryItemFunctionNameOfTheDataIsUsedThroughItsHandlerOrThePlainRequest()
    {
        var packs = Packs();
        var items = NewModel().Tables.Items;
        var first = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (items.Get(id) is { HasFunction: true } d && !first.ContainsKey(d.FunctionName)) first[d.FunctionName] = id;
        var plainWrong = new List<string>();
        var raisedNames = new List<string>();
        foreach (var (name, id) in first)
        {
            var (c, _, item, sent, _, raised) = UseSetup(name, id);
            InventoryController.ClearLimitedUses();
            c.UseItem(item, true);
            bool own = InventoryController.OwnUseFunctions.Contains(name);
            if (!own)
            {
                if (!sent.SequenceEqual(new[] { (50L, "") }) || raised.Count != 0) plainWrong.Add($"{name} (sent {sent.Count}, raised {raised.Count})");
            }
            else if (raised.Contains("notifySlotUse")) raisedNames.Add(name);
        }
        TestContext.Out.WriteLine("raised with no window wired: " + string.Join(", ", raisedNames));
        Assert.That(plainWrong, Is.Empty, "a name outside the client's table is the plain use request");
        Assert.That(raisedNames.Except(WindowNames), Is.Empty, "a name raised with no window must be one reviewed to have its window hook in the game scene");
    }

    /// <summary>The names of the client's table (RegisterItemUseFuncs, itemfunctiondispatch.cpp:373) whose handler opens a
    /// window or starts a mode the controller does not own (UseItem :490 looks the name up, the handler runs
    /// there): the controller raises "notifySlotUse" and the game scene's hook (HudScene) answers. The restore and GMS2 data
    /// each use a subset (QuestStart only in GMS2, ItemMergeRevert and the Lullu boxes only in restore).</summary>
    static readonly string[] WindowNames =
    {
        "BlueprintImport", "CallAirTaxi", "CallBlackMarket", "CallMedic", "CreateReactor", "FishingRod", "InstallBillBoard",
        "ItemChangeBeauty", "ItemExchangeScroll", "ItemExtraction", "ItemMergeRevert", "OpenBank", "OpenDungeonItemBox",
        "OpenGachaBox", "OpenInstrument", "OpenItemBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple", "OpenMassive", "OpenWebPage",
        "PetExtraction", "PetTraining", "QuestScroll", "QuestStart", "RecallGuild", "RecallWedding", "SelectItemBox", "SuperWorldChat",
        "UGCMapPackage", "WeddingChat",
    };

    /// <summary>InvenSlot::vfunc_0 (invenslot.cpp:1521-1548): an ItemExchangeScroll item's tooltip is the compare tooltip of its
    /// exchange result (left, flags 0x800, "itemEquip" = s_word_compose_result) and the scroll (right, flags 0x80, the
    /// enablePuton hint of Common 0x75a). The row is found by the scroll's item id (GetData(GetItemId)).</summary>
    [Test]
    [GameData]
    public void AnExchangeScrollSlotShowsItsExchangeResultAgainstTheScroll()
    {
        var packs = Packs();
        var t = NewModel().Tables;
        int id = ItemFunctionSweepTests.ItemIds(packs).Distinct().OrderBy(i => i)
            .FirstOrDefault(i => t.Items.Get(i) is { FunctionName: "ItemExchangeScroll" } && t.ExchangeScroll(i) is { } r && t.Items.Get(r.Exchange.Id) != null);
        if (id == 0) Assert.Ignore("no ItemExchangeScroll item has a row of its own id with a known result in this data");
        var (c, model, item, _, _, _) = UseSetup("ItemExchangeScroll", id);
        var row = model.Tables.ExchangeScroll(id);
        Assert.That(c.ShowTab(id / 10000000), Is.True);
        var tip = c.GetSlotTooltip("InventoryDialog.0");
        Assert.That(tip["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
        var lhs = (IDictionary<string, object>)tip["lhsTooltip"];
        var rhs = (IDictionary<string, object>)tip["rhsTooltip"];
        Assert.That((lhs["itemName"], rhs["itemName"]), Is.EqualTo((model.Tables.ItemName(row.Exchange.Id), model.Tables.ItemName(id))));
        Assert.That((lhs["itemEquip"], rhs["itemEquip"]), Is.EqualTo((model.Tables.Common("s_word_compose_result"), "")));
        Assert.That((lhs["enablePuton"], rhs["enablePuton"]), Is.EqualTo(("", model.Tables.Common(0x75a))));
    }
}
