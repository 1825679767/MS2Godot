using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class InventoryTests
{
    /// <summary>
    /// Every function name of the data (restore and GMS2), used through UseItem with no host delegate wired: a name the client's
    /// RegisterItemUseFuncs lacks is the plain use request FUN_140a63880(item, "") (UseItem, unit_140d1ae30_itemfunctiondispatch.cpp:526),
    /// so the server does the rest; a name it has runs its ported handler, which with its host delegate unset (an unwired test,
    /// offline) raises "notifySlotUse" instead (<see cref="ItemFunctionSweepTests"/> lists the table). The raised ones must be
    /// <see cref="HostHookNames"/>, the names whose handler needs a host delegate.
    /// </summary>
    [Test]
    [GameData]
    public void EveryItemFunctionNameOfTheDataIsUsedThroughItsHandlerOrThePlainRequest()
    {
        var plainWrong = new List<string>();
        var raisedNames = new List<string>();
        foreach (var (name, id) in FirstItemPerFunction())
        {
            var (c, _, item, sent, _, raised) = UseSetup(name, id);
            InventoryController.ClearLimitedUses();
            c.UseItem(item, true);
            if (!InventoryController.OwnUseFunctions.Contains(name))
            {
                if (!sent.SequenceEqual(new[] { (50L, "") }) || raised.Count != 0) plainWrong.Add($"{name} (sent {sent.Count}, raised {raised.Count})");
            }
            else if (raised.Contains("notifySlotUse")) raisedNames.Add(name);
        }
        TestContext.Out.WriteLine("raised with no host delegate wired: " + string.Join(", ", raisedNames));
        Assert.That(plainWrong, Is.Empty, "a name outside the client's table is the plain use request");
        Assert.That(raisedNames.Except(HostHookNames), Is.Empty, "a name raised with no host delegate must be one whose ported handler needs one");
    }

    /// <summary>
    /// The same names with the host delegates HudScene.OpenInventory wires (stubs here): every name of the client's table the data
    /// uses has a ported handler that answers, so nothing is raised ("notifySlotUse" is only the unwired fallback; the game
    /// scene does not answer it). A blueprint gets a UGC record, as the client's handler reads it.
    /// </summary>
    [Test]
    [GameData]
    public void EveryRegisteredItemFunctionNameOfTheDataHasAPortedHandlerThatAnswers()
    {
        var unanswered = new List<string>();
        var used = 0;
        foreach (var (name, id) in FirstItemPerFunction())
        {
            if (!InventoryController.OwnUseFunctions.Contains(name)) continue;
            var (c, _, item, _, _, raised) = UseSetup(name, id);
            WireHostHooks(c);
            if (name == "BlueprintImport") { item.Record.HasUgc = true; item.Record.Ugc = new UgcLook { Uid = 5 }; }
            InventoryController.ClearLimitedUses();
            c.UseItem(item, true);
            used++;
            if (raised.Contains("notifySlotUse")) unanswered.Add(name);
        }
        Assert.That(used, Is.GreaterThan(0), "the data has items of the client's table");
        Assert.That(unanswered, Is.Empty, "a registered name with its host delegates wired is answered by its ported handler");
    }

    static SortedDictionary<string, int> FirstItemPerFunction()
    {
        var packs = Packs();
        var items = NewModel().Tables.Items;
        var first = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
            if (items.Get(id) is { HasFunction: true } d && !first.ContainsKey(d.FunctionName)) first[d.FunctionName] = id;
        return first;
    }

    /// <summary>The host delegates of the ported handlers (HudScene.OpenInventory, WireQuestItems, WireOpenMassive), as stubs.</summary>
    static void WireHostHooks(InventoryController c)
    {
        c.RevertOpen = _ => { };
        c.OpenMultiBox = (_, _, _, _) => { };
        c.OpenSelectBox = _ => { };
        c.BlueprintOpenAnswer = (_, _) => true;
        c.OpenBlueprintCreate = _ => { };
        c.CallAirTaxi = () => { };
        c.CashCallUse = (_, _) => true;
        c.RecallGuild = _ => true;
        c.RecallWedding = _ => true;
        c.SelectSuperChat = _ => { };
        c.ToggleFishing = _ => { };
        c.CheckCreateReactor = _ => 0;
        c.OpenGachaBox = _ => { };
        c.OpenLulluBox = _ => { };
        c.OpenPetExtraction = _ => { };
        c.OpenInteriorBuild = _ => { };
        c.OpenPetBox = _ => { };
        c.OpenPetTraining = _ => { };
        c.OpenExchangeScroll = _ => { };
        c.OpenExtractionScroll = _ => { };
        c.OpenBillboard = _ => { };
        c.OpenInstrument = _ => { };
        c.DungeonRewardCount = _ => (0, 1);
        c.CanAcceptQuest = _ => true;
        c.QuestStateKnown = () => true;
        c.OpenWebPageHost = (_, _) => { };
        c.OpenMassiveWorld = () => new OpenMassiveFacts(false, true, 0, 0, true, 0, 0, 0, 0, 0);
        c.ChangeBeautyWorld = () => new ChangeBeautyFacts(true, 1f, false, false, false, false, false, 0, 0);
    }

    /// <summary>The names of the client's table (RegisterItemUseFuncs, itemfunctiondispatch.cpp:373) whose ported handler runs
    /// through a host delegate of the game scene (a window to open, a send, a world fact): with the delegate unset the
    /// controller raises "notifySlotUse" and the use is not answered. The restore and GMS2 data each use a subset (QuestStart only
    /// in GMS2, ItemMergeRevert and the Lullu boxes only in restore).</summary>
    static readonly string[] HostHookNames =
    {
        "BlueprintImport", "CallAirTaxi", "CallBlackMarket", "CallMedic", "CreateReactor", "FishingRod", "InstallBillBoard",
        "ItemChangeBeauty", "ItemExchangeScroll", "ItemExtraction", "ItemMergeRevert", "OpenBank", "OpenDungeonItemBox",
        "OpenGachaBox", "OpenInstrument", "OpenItemBox", "OpenItemBoxLullu", "OpenItemBoxLulluSimple", "OpenMassive", "OpenPetBox",
        "OpenWebPage", "PetExtraction", "PetTraining", "QuestScroll", "QuestStart", "RecallGuild", "RecallWedding", "SelectItemBox",
        "SuperWorldChat", "UGCMapPackage", "WeddingChat",
    };

    /// <summary>invenslot.cpp:1751: a skill book of the global data shows the skill it teaches beside it.</summary>
    [Test, GameData("gms2")]
    public void ASkillBookSlotShowsItsSkill()
    {
        int id = Gms2SkillBookTooltipTests.Book;
        var (c, model, _, _, _, _) = UseSetup(NewModel().Tables.Items.Get(id).FunctionName, id);
        Gms2SkillBookTooltipTests.SetPlayer(model);
        Assert.That(c.ShowTab(id / 10000000), Is.True);
        Gms2SkillBookTooltipTests.IsBook(c.GetSlotTooltip("InventoryDialog.0"), model, id);
    }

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
