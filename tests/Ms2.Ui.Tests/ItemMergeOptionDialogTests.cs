using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The item merge window (uiitemmergeoptiondialog, UI 0x4e68; needs MS2_DATA): phases, picks, CheckMerge's refusals,
/// the warn box, the sends, the close refusal in phases 4 and 5, the bag order and the option order.</summary>
[DataFixture]
public class ItemMergeOptionDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static void Packs()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
    }

    static string Hex(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray()); }

    sealed class Rig
    {
        public ItemMergeOptionDialogController C = new();
        public List<IOutPacket> Sent = new();
        public List<string> Notices = new(), Missing = new(), Chat = new();
        public List<MessageBoxData> Boxes = new();
        public Dictionary<long, Item> Inv = new();
        public List<Item> Bag = new(), Worn = new();
        public long Meso = 1000;
        public Dictionary<int, int> ById = new(), ByTag = new();
        public UiModel Model;
        public UiHost Host;

        public Rig(bool isGms2 = false)
        {
            Packs();
            Model = new UiModel(new GameTables(packs, "en")) { HasLocalPlayer = true };
            C.IsGms2 = isGms2;
            C.Send = Sent.Add;
            C.Find = u => Inv.GetValueOrDefault(u);
            C.BagItems = () => Bag;
            C.EquippedItems = () => Worn;
            C.Meso = () => Meso;
            C.CountById = i => ById.GetValueOrDefault(i);
            C.CountByTag = i => ByTag.GetValueOrDefault(i);
            C.Notice = Notices.Add;
            C.MissingBox = Missing.Add;
            C.ChatLine = Chat.Add;
            C.ShowData = b => { Boxes.Add(b); Assert.That(b.EnterAllowed, Is.False, "Enter answers box " + b.Type + ": " + b.Msg); };   // FUN_141a024a0(0)
            C.Text = k => k;
            C.ItemName = id => "item" + id;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item Add(long uid, int rarity = 3, bool fusionable = true, bool merged = false, bool worn = false)
        {
            // item data is shared per id, so the fusionable flag needs two ids
            var known = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.Where(i => !string.IsNullOrEmpty(Model.Tables.ItemName(i))).ToArray();
            if (known.Length < 2) Assert.Ignore("no two known items");
            int id = fusionable ? known[0] : known[1];
            Model.Tables.Items.Get(known[0]).Fusionable = 1;
            Model.Tables.Items.Get(known[1]).Fusionable = 0;
            var it = Item.Create(Model.Tables.Items, id, rarity);
            it.Uid = uid; it.Rarity = rarity;
            var e = new EquipItem { Id = id, Uid = uid };
            if (merged) e.Options.Stat[4][4] = 10;
            it.Record = e;
            Inv[uid] = it;
            (worn ? Worn : Bag).Add(it);
            return it;
        }

        /// <summary>Ready with an item and a material picked and a proxy asking for meso and one ingredient.</summary>
        public void Picked(long item, long material, long meso = 500, params MergeIngredient[] ing)
        {
            C.SelectItem(item);
            C.SelectMaterial(material);
            C.OnPacket(new ItemMergePacket(2) { Proxy = new MergeOptionProxy(meso, ing, Array.Empty<int>(), Array.Empty<MergeOptionRange>(), Array.Empty<MergeOptionRange>()) });
            Sent.Clear();
        }
    }

    [GameData]
    [Test]
    public void LoadSendsInfoAndStartsEmpty()
    {
        var r = new Rig();
        Assert.That(r.C.Phase, Is.EqualTo(0));
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Info())));
        Assert.That(r.Host.Child("m_itemBag"), Is.Not.Null);
        Assert.That(r.Host.Child("m_ingredientBag"), Is.Not.Null);
        Assert.That(r.Host.Child("m_merge"), Is.Not.Null);
    }

    /// <summary>An item given from outside is picked when the window can take one; one that cannot be merged is not.</summary>
    [GameData]
    [Test]
    public void AnItemItIsOpenedForIsPicked()
    {
        var r = new Rig();
        r.Add(1); r.Add(2); r.Add(3, fusionable: false);
        r.C.ResetMergeItems();
        r.C.Pick(1);
        Assert.That(r.C.ItemUid, Is.Zero, "before the answer to the opening");
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        Assert.That(r.C.ItemUid, Is.EqualTo(1));
        r.C.Pick(2);
        Assert.That(r.C.ItemUid, Is.EqualTo(2));
        r.C.Pick(3);
        Assert.That(r.C.ItemUid, Is.EqualTo(2));
    }

    /// <summary>The picked item stands in the window's slot when its materials are answered, as after a click on its tile, and is the
    /// chosen one of the list. It may lie below the rows the list shows.</summary>
    [GameData]
    [TestCase(2, true)]
    [TestCase(2, false)]
    [TestCase(30, true)]
    public void AnItemItIsOpenedForStandsInTheSlot(int uid, bool drawn)
    {
        var r = new Rig();
        for (int i = 1; i <= 40; i++) r.Add(i);
        r.C.ResetMergeItems();
        if (drawn) for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.Pick(uid);
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();       // the server's answer takes a while
        r.C.OnPacket(new ItemMergePacket(1) { Materials = new long[] { 2 } });
        for (int i = 0; i < 10; i++) r.Host.Player.Tick();
        var slot = r.Host.Get(r.Host.Entity, "m_mergeSlot");
        Assert.That(Rt.ToString(r.Host.Get(slot, "itemGUID")), Is.EqualTo(uid.ToString()));
        var list = r.Host.Child("bag", r.Host.Child("m_itemBag"));
        var marked = Enumerable.Range(0, 40).Where(i => r.Host.Invoke(list, "getRendererAt", i) is { } t && Rt.ToBoolean(r.Host.Get(t, "selected"))).ToArray();
        Assert.That(marked, Is.EqualTo(new[] { uid - 1 }), $"selectedIndex {r.Host.Get(list, "selectedIndex")}");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [GameData]
    [Test]
    public void TheBagIdGoesOnTheInnerTileList()
    {
        // ResetMergeItems (:631) and RefreshSelectedIngredient (:784) set bagId on the clip's "bag" tile list
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.SelectItem(1);
        r.C.OnPacket(new ItemMergePacket(1) { Materials = new long[] { 2 } });
        object Tiles(string clip) => r.Host.Child("bag", r.Host.Child(clip));
        Assert.That(Tiles("m_itemBag"), Is.Not.Null);
        Assert.That(Rt.ToString(r.Host.Get(Tiles("m_itemBag"), "bagId")), Is.EqualTo(r.C.MergeBag));
        Assert.That(Rt.ToString(r.Host.Get(Tiles("m_ingredientBag"), "bagId")), Is.EqualTo(r.C.MaterialBag));
    }

    [GameData]
    [Test]
    public void BagSlotsCarryTheUidAndTheMergeStep()
    {
        // FusionSlotBag::vfunc_16 (:115): flags 0x3b3 (0x100 = itemGUID) and FUN_14123a650's mergeStep (HasGroup4Options)
        var r = new Rig();
        r.Add(1); r.Add(2, merged: true);
        r.C.ResetMergeItems();
        var slots = r.C.GetBagSlotBindings(r.C.MergeBag).Select(r.C.GetBinding).ToArray();
        Assert.That(slots.Select(s => Rt.ToString(r.Host.Get(s, "itemGUID"))), Is.EquivalentTo(new[] { "1", "2" }));
        var merged = slots.Single(s => Rt.ToString(r.Host.Get(s, "itemGUID")) == "2");
        Assert.That(Rt.ToBoolean(r.Host.Get(merged, "mergeStep")), Is.True);
    }

    [GameData]
    [Test]
    public void ClickingTheBagTilesPicksTheItemAndTheMaterial()
    {
        // the tile's ButtonEvent.CLICK -> ITEM_CLICK -> onSelectItem / onSelectIngredient -> onMergeItemSelect / onMaterialItemSelect
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.ResetMergeItems();
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.C.ClickBagTile(1, false), Is.True);
        Assert.That(r.C.ItemUid, Is.EqualTo(1));
        r.C.OnPacket(new ItemMergePacket(1) { Materials = new long[] { 2 } });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.C.ClickBagTile(2, true), Is.True);
        Assert.That(r.C.MaterialUid, Is.EqualTo(2));
        Assert.That(r.C.ClickBagTile(99, true), Is.False);
    }

    [GameData]
    [Test]
    public void ThePriceIsTheMergeButtonsLabel()
    {
        // ShowMergePrice (:794): ASButton::FUN_1422cdfb0 sets the button's label member to the meso cost text
        var r = new Rig();
        r.C.Text = k => k == "s_item_merge_option_consume_meso" ? "{0} meso" : k;
        string Label() => Rt.ToString(r.Host.Get(r.Host.Child("m_merge"), "label"));
        r.C.ShowMergePrice(false);
        Assert.That(Label(), Is.EqualTo("0 meso"));
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2, 400000);      // the mode 2 preview shows its price
        Assert.That(Label(), Is.EqualTo("400,000 meso"));
        r.C.OnCallback("onResetDialog", Array.Empty<object>());
        Assert.That(Label(), Is.EqualTo("400,000 meso"), "m_spProxy is kept by onResetDialog (:565)");
    }

    /// <summary>The global ShowMergePrice (@0x140da5940 in its exe) writes the price only for an item: onResetDialog hands it none.</summary>
    [GameData]
    [Test]
    public void TheGlobalPriceGoesBackToZeroOnAReset()
    {
        var r = new Rig(isGms2: true);
        r.C.Text = k => k == "s_item_merge_option_consume_meso" ? "{0} meso" : k;
        string Label() => Rt.ToString(r.Host.Get(r.Host.Child("m_merge"), "label"));
        r.Add(1); r.Add(2);
        r.C.ResetMergeItems();
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.C.ClickBagTile(1, false), Is.True);
        r.C.OnPacket(new ItemMergePacket(1) { IsGms2 = true, Proxy = new MergeOptionProxy(400000, Array.Empty<MergeIngredient>(),
            Array.Empty<int>(), Array.Empty<MergeOptionRange>(), Array.Empty<MergeOptionRange>()) { Step = 1 } });
        Assert.That(Label(), Is.EqualTo("400,000 meso"));
        r.C.OnCallback("onResetDialog", Array.Empty<object>());
        Assert.That(Label(), Is.EqualTo("0 meso"));
    }

    [Test]
    [GameData]
    public void UserDataAnswersTooltipsByGuidAndIdAndIsMergeable()
    {
        // vfunc_45 (:448): getTooltipByGUID = FUN_1409e0d40 of FindMergeItem, getTooltipByID = FUN_1409e1770(id, rank)
        var r = new Rig();
        var it = r.Add(41);
        var byUid = r.C.GetUserData("getTooltipByGUID", new object[] { "41" });
        Assert.That(byUid["itemName"], Is.EqualTo(r.Model.Tables.ItemName(it.ItemId)));
        Assert.That(r.C.GetUserData("getTooltipByGUID", new object[] { "42" }), Is.Null);
        var byId = r.C.GetUserData("getTooltipByID", new object[] { (uint)it.ItemId, 2u });
        Assert.That(byId["itemName"], Is.EqualTo(r.Model.Tables.ItemName(it.ItemId)));
        Assert.That(byId["itemGrade"], Is.EqualTo(2));
        int missing = UiDataRows.MissingItemId(r.Model.Tables.Items);
        if (UiDataRows.IsKr(packs)) Assert.That(missing, Is.EqualTo(1));
        Assert.That(r.C.GetUserData("getTooltipByID", new object[] { (uint)missing, 2u }), Is.Null);
        Assert.That(r.C.GetUserValue("isMergeable", Array.Empty<object>()), Is.EqualTo(true));
    }

    [GameData]
    [Test]
    public void InfoSubZeroIsPhaseOneAndSelectionIsIgnoredBefore()
    {
        var r = new Rig();
        r.Add(1);
        r.Sent.Clear();
        r.C.SelectItem(1);
        Assert.That((r.C.Phase, r.Sent.Count), Is.EqualTo((0, 0)));
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        Assert.That(r.C.Phase, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void PicksSendSelectionAndPreview()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Sent.Clear();
        r.C.SelectItem(1);
        Assert.That(r.C.Phase, Is.EqualTo(2));
        Assert.That(r.C.Special, Is.False);
        r.C.SelectMaterial(2);
        Assert.That(r.C.Phase, Is.EqualTo(3));
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.Selection(1)), Hex(ItemMergeRequest.Preview(1, 2)) }));
    }

    [GameData]
    [Test]
    public void PickingAMergedItemMarksItSpecial()
    {
        var r = new Rig();
        r.Add(1, merged: true);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.SelectItem(1);
        Assert.That(r.C.Special, Is.True);
    }

    [GameData]
    [Test]
    public void CheckMergeRefusalsInClientOrder()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckNoItem));
        r.C.SelectItem(1);
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckNoMaterial));
        r.Picked(1, 2, 500, new MergeIngredient(900, 0, 3));
        r.Meso = 499;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckLackMeso));
        r.Meso = 500;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckLackMaterial));
        r.ById[900] = 3;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckOk));
    }

    [GameData]
    [Test]
    public void ABagItemThatComesOrChangesCountsTheIngredientsAgain()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        var ready = new List<bool>();
        r.Host.Invoked += (_, method, args) => { if (method == "setStaticIngredient") ready.Add(Rt.ToBoolean(r.Host.Get(args[0], "ready"))); };
        r.C.OnBagItemAddedOrUpdated();
        Assert.That(ready, Is.Empty, "no item picked");
        r.Picked(1, 2, 500, new MergeIngredient(20000004, 0, 3));
        Assert.That(ready, Is.EqualTo(new[] { false }), "the preview, none held");
        r.ById[20000004] = 3;
        r.C.OnBagItemAddedOrUpdated();
        Assert.That(ready, Is.EqualTo(new[] { false, true }), "three came into the bag");
        r.Inv.Remove(1);
        r.C.OnBagItemAddedOrUpdated();
        Assert.That(ready, Has.Count.EqualTo(2), "the picked item is gone");
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>ApplyMergeItem (uiitemmergeoptiondialog.cpp:669): an ingredient without item data has no row and leaves "ready"
    /// alone; the next one keeps its number.</summary>
    [GameData]
    [Test]
    public void AnIngredientWithoutItemDataHasNoRow()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        object rows = null;
        r.Host.Invoked += (_, method, args) => { if (method == "setStaticIngredient") rows = args[0]; };
        const int Unknown = 1999999999;
        Assert.That(r.Model.Tables.Items.Get(Unknown), Is.Null);
        r.ById[20000004] = 3;
        r.Picked(1, 2, 500, new MergeIngredient(Unknown, 0, 3), new MergeIngredient(20000004, 0, 3));
        Assert.That(Rt.IsNullish(r.Host.Get(rows, "ingredient1")), Is.True);
        Assert.That(Rt.ToInt32(r.Host.Get(r.Host.Get(rows, "ingredient2"), "itemID")), Is.EqualTo(20000004));
        Assert.That(Rt.ToBoolean(r.Host.Get(rows, "ready")), Is.True);
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckLackMaterial), "the merge itself still asks for it");
    }

    [GameData]
    [Test]
    public void IngredientWithATagCountsByTag()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2, 0, new MergeIngredient(900, 7, 2));
        r.ById[900] = 5;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckLackMaterial));
        r.ByTag[7] = 2;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckOk));
    }

    [GameData]
    [Test]
    public void RefusedMergeShowsItsNoticeAndSendsNothing()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.OnCallback("onMerge", Array.Empty<object>());
        r.Picked(1, 2, 500, new MergeIngredient(900, 0, 3));
        r.Meso = 0;
        r.C.ClickMerge();
        r.Meso = 500;
        r.C.ClickMerge();
        Assert.That(r.Notices, Is.EqualTo(new[]
        {
            "s_item_merge_option_error_invalid_mergeitem",
            "s_item_merge_option_error_lack_meso",
            "s_item_merge_option_error_lack_material",
        }));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.Phase, Is.EqualTo(3));
    }

    [GameData]
    [Test]
    public void MergeSendsAndEntersPhaseFiveWhichRefusesClose()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        Assert.That(r.C.CanClose, Is.True);
        r.C.ClickMerge();
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Merge(1, 2))));
        Assert.That((r.C.Phase, r.C.CanClose), Is.EqualTo((5, false)));
    }

    /// <summary>A second press before the server's answer sends nothing: the movie leaves its button on until then, and the server would
    /// take a second crystal and its materials for an item merged a moment ago, with no question. The answer, a refusal or a new pick
    /// opens it again.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void AMergeIsSentOncePerAnswer(bool isGms2)
    {
        var r = new Rig(isGms2);
        var item = r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        string merge = Hex(ItemMergeRequest.Merge(1, 2));
        int Merges() { int n = r.Sent.Select(Hex).Count(h => h == merge); r.Sent.Clear(); return n; }
        r.Picked(1, 2);
        r.C.OnCallback("onMerge", Array.Empty<object>());
        r.C.OnCallback("onMerge", Array.Empty<object>());
        r.C.ClickMerge();
        Assert.That(Merges(), Is.EqualTo(1), "three presses");
        r.C.ShowMergeError(1);
        r.C.ClickMerge(); r.C.ClickMerge();
        Assert.That(Merges(), Is.EqualTo(1), "after a refusal");
        r.C.ShowMergeResult(item);
        r.C.ClickMerge(); r.C.ClickMerge();
        Assert.That(Merges(), Is.EqualTo(1), "after the result");
        r.C.ResetDialog();
        r.Picked(1, 2);
        r.C.ClickMerge(); r.C.ClickMerge();
        Assert.That(Merges(), Is.EqualTo(1), "after a new pick");
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_item_merge_option_error_lack_material" }), "a dropped press says nothing");
    }

    /// <summary>Two answers to the question of a merged item send one merge.</summary>
    [GameData]
    [Test]
    public void TheMergedItemsQuestionSendsOneMerge()
    {
        var r = new Rig();
        r.Add(1, merged: true); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.ClickMerge(); r.C.ClickMerge();
        foreach (var box in r.Boxes.ToArray()) box.Callback(0, box);
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.Merge(1, 2)) }));
    }

    /// <summary>An item picked in the phone bag while the window asks or merges is taken as soon as that is over, however it ends.</summary>
    [GameData]
    [TestCase("no")]
    [TestCase("refused")]
    [TestCase("done")]
    public void AnItemPickedDuringAMergeIsTakenAfterIt(string end)
    {
        var r = new Rig();
        var item = r.Add(1, merged: true); r.Add(2); r.Add(3);
        r.C.ResetMergeItems();
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.ClickMerge();
        var box = r.Boxes.Single();
        if (end != "no") box.Callback(0, box);
        r.Sent.Clear();
        r.C.Pick(3);
        Assert.That((r.Sent.Count, r.C.ItemUid), Is.EqualTo((0, 1L)), "while it waits");
        if (end == "no") box.Callback(1, box);
        else if (end == "refused") r.C.ShowMergeError(1);
        else { r.C.ShowMergeResult(item); r.C.ResetDialog(); }
        Assert.That(r.C.ItemUid, Is.EqualTo(3));
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.Selection(3)) }));
        Assert.That(r.C.Phase, Is.EqualTo(2));
    }

    [GameData]
    [Test]
    public void MergedItemAsksFirstAndTheFirstButtonSends()
    {
        var r = new Rig();
        r.Add(1, merged: true); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.ClickMerge();
        Assert.That(r.Sent, Is.Empty);
        Assert.That((r.C.Phase, r.C.CanClose), Is.EqualTo((4, false)));
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(ItemMergeOptionDialogController.WarnBoxType));
        box.Callback(1, box);
        Assert.That(r.Sent, Is.Empty);
        box.Callback(0, box);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Merge(1, 2))));
        Assert.That(r.C.Phase, Is.EqualTo(5));
    }

    /// <summary>The GMS2 client merges the two items the movie names (@0x140da2d40). A click on another item waits for the server's answer
    /// before the movie shows it: until then the button still means the pair that is shown.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void TheGms2ButtonMergesThePairTheMovieShows(bool merged)
    {
        var r = new Rig(true);
        r.Add(1, merged: merged); r.Add(2); r.Add(3, merged: merged);
        r.Picked(1, 2);
        r.C.SelectItem(3);                                         // clicked, not answered
        r.Sent.Clear();
        r.C.OnCallback("onMerge", new object[] { "1", "2" });
        foreach (var box in r.Boxes) box.Callback(0, box);
        Assert.That(r.Boxes, Has.Count.EqualTo(merged ? 1 : 0));
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.Merge(1, 2)) }));
        r.Sent.Clear();
        r.C.ShowMergeError(1);
        r.Notices.Clear();
        r.C.OnCallback("onMerge", new object[] { "1", "" });       // no material shown: the one of before is not taken for it
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { "s_item_merge_option_error_invalid_material" }));
    }

    /// <summary>Two presses put two questions up, one on the other. Answered with the first merge in between, the lower one would take a
    /// second crystal: only the last question merges.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void AQuestionUnderAnotherMergesNothing(bool isGms2)
    {
        var r = new Rig(isGms2);
        var item = r.Add(1, merged: true); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.ClickMerge(); r.C.ClickMerge();
        Assert.That(r.Boxes, Has.Count.EqualTo(2));
        r.Boxes[1].Callback(0, r.Boxes[1]);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        r.C.ShowMergeResult(item);
        r.Boxes[0].Callback(0, r.Boxes[0]);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the lower question");
    }

    /// <summary>The GMS2 client keeps the item and the material in the question (@0x140da2d40, answered @0x140da6b90): another pick while
    /// it is open does not change what is merged. Its dialog has no phases, so it closes at any time.</summary>
    [GameData]
    [Test]
    public void TheGms2QuestionMergesWhatItAskedAbout()
    {
        var r = new Rig(true);
        r.Add(1, merged: true); r.Add(2); r.Add(3); r.Add(4);
        r.Picked(1, 2);
        r.C.ClickMerge();
        var box = r.Boxes.Single();
        Assert.That(box.Args, Is.EqualTo(new[] { "1", "2" }));
        Assert.That((r.C.CanClose, r.C.EscapeKey()), Is.EqualTo((true, false)), "the question is open");
        r.C.SelectItem(3); r.C.SelectMaterial(4);
        r.Sent.Clear();
        box.Callback(0, box);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Merge(1, 2))));
        Assert.That((r.C.CanClose, r.C.EscapeKey()), Is.EqualTo((true, false)), "the merge is sent");
    }

    [GameData]
    [Test]
    public void MaterialLookupIsInventoryOnly()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.FindBag = u => r.Bag.FirstOrDefault(i => i.Uid == u);
        int shown = 0;
        r.Host.Invoked = (_, method, _) => { if (method == "setIngredient") shown++; };
        r.C.SelectItem(1);
        r.C.SelectMaterial(2);
        r.C.OnPacket(new ItemMergePacket(2));
        Assert.That(shown, Is.EqualTo(1), "a bag item shows in the material slot");
        r.Bag.RemoveAll(i => i.Uid == 2);                  // only equipped now
        r.C.OnPacket(new ItemMergePacket(2));
        Assert.That(shown, Is.EqualTo(1), "a worn one does not");
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckNoMaterial));
    }

    [GameData]
    [Test]
    public void OptionChoiceWithAMissingItemKeepsThePhase()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.Inv.Remove(1);
        int phase = r.C.Phase;
        r.C.OnPacket(new ItemMergePacket(4) { Normal = 4, Value = 10 });
        Assert.That(r.C.Phase, Is.EqualTo(phase));
    }

    [GameData]
    [Test]
    public void SelectingAMissingItemKeepsSpecial()
    {
        var r = new Rig();
        r.Add(1, merged: true);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.SelectItem(1);
        Assert.That(r.C.Special, Is.True);
        r.C.SelectItem(99);
        Assert.That(r.C.Special, Is.True);
    }

    [GameData]
    [Test]
    public void OptionChoiceAnswerIsPhaseFourAndTheChoiceIsSent()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.OnPacket(new ItemMergePacket(4) { Normal = 4, Value = 10 });
        Assert.That(r.C.Phase, Is.EqualTo(4));
        r.C.OnCallback("onMergeSelectOption", new object[] { true });
        r.C.OnCallback("onMergeSelectOption", new object[] { false });
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.ChoiceOf(1)), Hex(ItemMergeRequest.ChoiceOf(0)) }));
    }

    [GameData]
    [Test]
    public void AfterTheMoldAnimationTheButtonSendsTheRadioChoice()
    {
        // mode 4 (uiitemmergeoptiondialog.cpp:906-907): selectOption (the old option's radio selected, doMerge and
        // doSelectOption set), then onMerge plays the mold; its end (onShowResult -> updateBag) clears doMerge while the mold
        // is on "show", so the button's onClickMerge takes the radio branch: onMergeSelectOption(selectedIndex == 1)
        var r = new Rig();
        r.Add(1, merged: true); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.OnPacket(new ItemMergePacket(4) { Normal = 4, Value = 10 });
        var h = r.Host;
        int ticks = 0;
        for (; ticks < 2000 && Rt.ToBoolean(h.Get(h.Entity, "m_merging")); ticks++) h.Player.Tick();
        Assert.That(Rt.ToBoolean(h.Get(h.Entity, "m_merging")), Is.False, $"the mold animation ended ({ticks} ticks)");
        var merge = h.Child("m_merge");
        Assert.That(Rt.ToBoolean(h.Get(h.Get(merge, "data"), "doMerge")), Is.False, "doMerge cleared by updateBag");
        var select = h.Get(h.Get(h.Entity, "m_mold"), "fusionOptionSelect");
        if (Rt.IsNullish(select)) Assert.Ignore("this data's merge movie has no option choice panel (m_mold.fusionOptionSelect)");
        Assert.That(Rt.ToBoolean(h.Get(h.Get(select, "oldOption"), "selected")), Is.True, "selectOption picks the old option");
        h.Set(h.Get(select, "newOption"), "selected", true);
        r.Sent.Clear();
        h.Invoke(merge, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemMergeRequest.ChoiceOf(1)) }), "the new option kept");
    }

    [GameData]
    [Test]
    public void ResultIsPhaseSixAndClearsTheTalk()
    {
        var r = new Rig();
        var it = r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.TalkId = 5;
        r.C.ShowMergeResult(it);
        Assert.That((r.C.Phase, r.C.TalkId, r.C.CanClose), Is.EqualTo((6, 0, true)));
    }

    [GameData]
    [Test]
    public void ResultTalkAndDebugCommands()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.TalkId = 3; r.C.TalkConstant = 9;
        r.C.OnCallback("onShowResult", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(new ItemMergeResultTalkRequest(false, 0, 9, 3))));
        r.Sent.Clear();
        r.C.OnCallback("onDebug", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty);
        r.C.DebugLevelNow = 50;
        r.C.OnCallback("onDebug", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemMergeRequest.Material(1, 2))));
    }

    [GameData]
    [Test]
    public void ResetDialogRebuildsTheBagAndIsPhaseOne()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2, 500);
        r.C.OnCallback("onResetDialog", Array.Empty<object>());
        Assert.That((r.C.Phase, r.C.Proxy.Meso, r.Sent.Count), Is.EqualTo((1, 500L, 0)));
    }

    [GameData]
    [Test]
    public void BagHoldsOnlyFusionableSortedEquippedMergedThenRarity()
    {
        var r = new Rig();
        r.Add(1, rarity: 5);
        r.Add(2, rarity: 3, fusionable: false);
        r.Add(3, rarity: 4, merged: true);
        r.Add(4, rarity: 1, worn: true);
        r.Add(5, rarity: 4);
        r.C.ResetMergeItems();
        Assert.That(r.C.MergeItems.Select(i => i.Uid), Is.EqualTo(new long[] { 4, 3, 1, 5 }));
        Assert.That(r.C.GetBagSlotBindings(r.C.MergeBag).Count(), Is.EqualTo(4));
    }

    [GameData]
    [Test]
    public void MaterialBagFollowsTheModeOneUids()
    {
        var r = new Rig();
        r.Add(1); r.Add(2, rarity: 5); r.Add(3, fusionable: false);
        r.C.OnPacket(new ItemMergePacket(1) { Materials = new long[] { 1, 2, 3, 99 } });
        // RefreshMaterialBag (:779) binds m_items190 as sent: no fusionable test (crystals are not fusionable), no sort
        Assert.That(r.C.MaterialItems.Select(i => i.Uid), Is.EqualTo(new long[] { 1, 2, 3 }));
        Assert.That(r.C.GetBagSlotBindings(r.C.MaterialBag).Count(), Is.EqualTo(3));
    }

    [GameData]
    [Test]
    public void MissingItemAnswersGiveBoxAndChatAndPhaseOne()
    {
        var r = new Rig();
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 2, ItemId = 123 });
        Assert.That((r.Missing.Count, r.Chat.Count, r.C.Phase), Is.EqualTo((1, 1, 1)));
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 1, ItemId = 123, Uid = 77 });
        Assert.That((r.Missing.Count, r.C.Phase), Is.EqualTo((2, 1)));
    }

    [GameData]
    [Test]
    public void ErrorCodesMapToTheirNotices()
    {
        var r = new Rig();
        foreach (int e in new[] { 3, 4, 1, 9, 5, 6, 7, 2, 8, 0 }) r.C.ShowMergeError(e);
        Assert.That(r.Notices, Is.EqualTo(new[]
        {
            "s_item_merge_option_error_invalid_mergeitem", "s_item_merge_option_error_invalid_material",
            "s_item_merge_option_error_lack_material", "s_item_merge_option_error_unknown",
            "s_item_merge_option_error_invalid_merge_scroll", "s_item_merge_option_error_invalid_revert_rank",
            "s_item_merge_option_error_invalid_revert_option", "s_item_merge_option_error_lack_meso",
        }));
    }

    /// <summary>FUN_1419d1490 / ShowMergeResult (uiitemmergeoptiondialog.cpp:905, :917): the item's full name in its rarity's colour.</summary>
    [GameData]
    [Test]
    public void TheResultNamesTheItemInFullAndInItsColour()
    {
        var r = new Rig();
        var it = r.Add(1, rarity: 4); r.Add(2);
        it.EnchantLevel = 15;
        string name = Ms2.Ui.Items.ItemTooltip.FormatName(r.Model.Tables, it);
        Assert.That(name, Does.StartWith("+15 "));
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        r.C.ShowMergeResult(it);
        for (int i = 0; i < 400; i++) r.Host.Player.Tick();
        Assert.That(TooltipTests.TextFields(r.Host.Player.Stage).Any(t => t.Text?.Contains(name) == true), "the movie shows the full name");
        Assert.That(r.C.ColoredName(it), Is.EqualTo($"<FONT color='#{r.Model.Tables.Items.TextColor(4):x}'>{name}</FONT>"));
    }

    /// <summary>The option texts are the options' own value texts (:871-895, GetCurrentOption :1088-1120), the ones the item tooltip
    /// writes: every stat and every special but the skill tiers, on the loaded data.</summary>
    [GameData]
    [Test]
    public void EveryOptionTextIsTheTooltipsValueText()
    {
        var r = new Rig();
        var o = r.Model.Tables.ItemOptions;
        int checkedOptions = 0;
        for (int stat = 0; stat < 0x23; stat++)
        {
            string format = o.StatValueText(stat);
            if (format.Length == 0) continue;
            string want = o.IsStatRate(stat) ? Ms2.Quest.ClientFormat.Format(o.StatRateText(stat), 12.5f) : Ms2.Quest.ClientFormat.Format(format, 125);
            Assert.That(r.C.StatOptionText(stat, 125), Is.EqualTo(want), $"stat {stat}");
            checkedOptions++;
        }
        for (int sp = 1; sp < 0xcf; sp++)
        {
            string format = o.SpecialValueText(sp);
            if (format.Length == 0 || Ms2.Ui.Skills.SkillTierOptionTable.IsTierAbility(sp)) continue;
            string want = o.IsSpecialRate(sp) ? Ms2.Quest.ClientFormat.Format(o.SpecialRateText(sp), 12.5f) : Ms2.Quest.ClientFormat.Format(format, 125);
            Assert.That(r.C.SpecialOptionText(sp, 125), Is.EqualTo(want), $"special {sp}");
            checkedOptions++;
        }
        Assert.That(checkedOptions, Is.GreaterThan(100));
    }

    /// <summary>ShowOptionPreview (:688-701) sorts the normal and the special options in one list: the special 26 stands before the
    /// stat 15 in the constructor's table.</summary>
    [GameData]
    [Test]
    public void ThePreviewSortsBothKindsTogether()
    {
        var r = new Rig();
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Add(1); r.Add(2);
        r.C.SelectItem(1);
        r.C.SelectMaterial(2);
        r.C.OnPacket(new ItemMergePacket(2) { Proxy = new MergeOptionProxy(1, Array.Empty<MergeIngredient>(), Array.Empty<int>(),
            new[] { new MergeOptionRange(15, 1, 2), new MergeOptionRange(4, 1, 2) }, new[] { new MergeOptionRange(26, 1, 2) }) });
        var t = r.Model.Tables;
        string[] names = { t.StatName(4), t.SpecialAbilityName(26), t.StatName(15) };
        r.C.Text = k => k == "s_item_merge_option_current" ? "{0}" : k;
        string[] lines = r.C.PreviewText().Split('\n');
        Assert.That(lines, Has.Length.EqualTo(3));
        for (int i = 0; i < 3; i++) Assert.That(lines[i], Does.StartWith(names[i] + " "), $"line {i}");
    }

    /// <summary>CanShowTooltip (:1074-1080): no slot tooltip while the movie merges.</summary>
    [GameData]
    [Test]
    public void TheSlotsShowNoTooltipWhileAMergeRuns()
    {
        var r = new Rig();
        r.Add(1);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.C.ResetMergeItems();
        string slot = r.C.GetBagSlotBindings(r.C.MergeBag).First();
        Assert.That(r.C.GetSlotTooltip(slot), Is.Not.Empty);
        r.Host.Set(r.Host.Entity, "m_merging", true);
        Assert.That(r.C.GetSlotTooltip(slot), Is.Empty);
        r.Host.Set(r.Host.Entity, "m_merging", false);
        Assert.That(r.C.GetSlotTooltip(slot), Is.Not.Empty);
    }

    [Test]
    public void OptionOrderFollowsTheConstructorTable()
    {
        string Name((int, int) o) => o.ToString();
        Assert.That(ItemMergeOptionDialogController.CompareOptions((4, 0), (7, 0), Name), Is.LessThan(0));
        Assert.That(ItemMergeOptionDialogController.CompareOptions((-1, 26), (0, 0), Name), Is.GreaterThan(0));
        Assert.That(ItemMergeOptionDialogController.CompareOptions((-1, 55), (999, 0), Name), Is.LessThan(0));
        Assert.That(ItemMergeOptionDialogController.CompareOptions((998, 0), (999, 0), Name), Is.LessThan(0));
    }

    [GameData]
    [Test]
    public void CloseClearsThePicksAndRaisesClosed()
    {
        var r = new Rig();
        r.Add(1); r.Add(2);
        r.C.OnPacket(new ItemMergePacket(0) { Sub = 0 });
        r.Picked(1, 2);
        int closed = 0; r.C.Closed += () => closed++;
        r.C.Close();
        r.C.Close();
        Assert.That((r.C.ItemUid, r.C.MaterialUid, r.C.Phase, closed), Is.EqualTo((0L, 0L, 0, 1)));
    }

    /// <summary>A skill level-up tier shows GetSATypeName alone: the merge result (FUN_1419d1490, uiitemmergeoptiondialog.cpp:880)
    /// and the current option (GetCurrentOption, :1116).</summary>
    [GameData]
    [Test]
    public void ASkillTierOptionShowsItsNameAlone()
    {
        var r = new Rig();
        var t = r.Model.Tables;
        for (int sa = 0x4d; sa <= 0x5a; sa++)
        {
            Assert.That(t.SpecialAbilityName(sa), Is.Not.Empty, $"{sa:x}");
            Assert.That(r.C.SpecialOptionText(sa, 3), Is.EqualTo(t.SpecialAbilityName(sa)), $"{sa:x}");
        }
        Assert.That(r.C.SpecialOptionText(0x5b, 3), Is.Not.EqualTo(t.SpecialAbilityName(0x5b)), "a plain special keeps its value");
        var it = r.Add(1, merged: false, worn: true);
        it.Record.Options.Special[4][0x50] = 2;
        Assert.That(r.C.CurrentOptionText(it), Is.EqualTo(t.SpecialAbilityName(0x50)));
    }

    /// <summary>
    /// GMS2 item merge flow (companion KMS tests: <see cref="LoadSendsInfoAndStartsEmpty"/>,
    /// <see cref="PicksSendSelectionAndPreview"/>, <see cref="ResultIsPhaseSixAndClearsTheTalk"/>):
    /// skips KMS Info=0 handshake to start at phase 1, reads GMS2 Stage (0) and Select (1) with tag ingredients and float
    /// rates, populates GMS2 setOptionPreview (currentGrade/step1/option1) and setResult (option1..option5).
    /// </summary>
    [GameData("gms2")]
    [Test]
    public void Gms2MergeSkipsInfoHandshakeAndCompletesFlow()
    {
        var r = new Rig(isGms2: true);
        r.C.Text = k => r.Model.Tables.Common(k) ?? k;
        Assert.That(r.C.Phase, Is.EqualTo(1), "GMS2 starts at phase 1 without an Info handshake");
        Assert.That(r.Sent, Is.Empty, "GMS2 sends no Info=0 request on load");

        var gear = r.Add(1, rarity: 3, fusionable: true);
        var crystal = r.Add(2, rarity: 3, fusionable: false);
        r.C.ResetMergeItems();
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        // Click gear tile -> phase 2, GMS2 wire mode 0 (Stage)
        Assert.That(r.C.ClickBagTile(1, false), Is.True);
        Assert.That(r.C.Phase, Is.EqualTo(2));
        var selReq = (ItemMergeRequest)r.Sent.Single();
        var w = new ByteWriter(); selReq.Write(w, ProtocolProfile.Gms2);
        Assert.That(w.ToArray()[0], Is.EqualTo((byte)0));
        r.Sent.Clear();

        // Receive GMS2 mode 0 (Stage: crystal uid list)
        r.C.OnPacket(new ItemMergePacket(0) { IsGms2 = true, Materials = new long[] { 2 } });
        Assert.That(r.C.MaterialItems.Select(i => i.Uid), Is.EqualTo(new long[] { 2 }));
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        // Click crystal tile -> phase 3, GMS2 wire mode 1 (SelectCrystal)
        Assert.That(r.C.ClickBagTile(2, true), Is.True);
        Assert.That(r.C.Phase, Is.EqualTo(3));
        var prevReq = (ItemMergeRequest)r.Sent.Single();
        w = new ByteWriter(); prevReq.Write(w, ProtocolProfile.Gms2);
        Assert.That(w.ToArray()[0], Is.EqualTo((byte)1));
        r.Sent.Clear();

        // Receive GMS2 mode 1 (Select: tag 101 = Onix, flat stat 4 and rate special 21)
        var proxy = new MergeOptionProxy(500, new[] { new MergeIngredient(0, 101, 20) }, Array.Empty<int>(),
            new[] { new MergeOptionRange(4, 3, 7, 0f, 0f) },
            new[] { new MergeOptionRange(21, 0, 0, 0.01f, 0.025f) }) { Step = 1 };
        r.C.OnPacket(new ItemMergePacket(1) { IsGms2 = true, Proxy = proxy });

        // GMS2 Onix tag 101 normalizes to canonical Onix tag
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckLackMaterial));
        r.ByTag[ItemTags.ByName("Onix")] = 20;
        Assert.That(r.C.CheckMerge(), Is.EqualTo(ItemMergeOptionDialogController.CheckOk));

        // GMS2 movie's m_optionPreview.instance.m_contents received the step1/option1 child
        var contents = r.Host.Get(r.Host.Get(r.Host.Child("m_optionPreview"), "instance"), "m_contents");
        Assert.That(Rt.ToInt32(r.Host.Get(contents, "numChildren")), Is.GreaterThan(0), "GMS2 setOptionPreview populates step1/option1");

        // ClickMerge -> phase 5, GMS2 wire mode 2 (Empower)
        r.C.ClickMerge();
        Assert.That(r.C.Phase, Is.EqualTo(5));
        var mergeReq = (ItemMergeRequest)r.Sent.Single();
        w = new ByteWriter(); mergeReq.Write(w, ProtocolProfile.Gms2);
        Assert.That(w.ToArray()[0], Is.EqualTo((byte)2));

        // ShowMergeResult with GMS2 Empowerment1 rate option -> populates option1 and phase 6
        gear.Record.Options = ItemOptions.ForGms2();
        gear.Record.Options.Special[4][21] = 0;
        gear.Record.Options.SpecialRate[4][21] = 0.02f;
        r.C.ShowMergeResult(gear);
        Assert.That(r.C.Phase, Is.EqualTo(6));
        var opt1 = r.Host.Get(r.Host.Get(r.Host.Child("m_mold"), "fusionResult"), "option1");
        Assert.That(Rt.ToBoolean(r.Host.Get(opt1, "visible")), Is.True, "GMS2 setResult populates option1");
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Get(opt1, "textField"), "htmlText")), Does.Contain("2.0%"));
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheDialogSitsBesideTheTalkWindowAndShrinksWhenItWouldLeaveTheTop()
    {
        // vfunc_43 (@0x1419cec20, uiitemmergeoptiondialog.cpp:476-503): y = lower cut + 12, x = illust x - 80; Align(5, x, y - ceil(height));
        // an origin above the stage is scaled by y0 / (ceil(height) / 100) + xscale percent and aligned again with the scaled height.
        var r = new Rig();
        var e = (AsDisplayObject)r.Host.Entity;
        double X() => Rt.ToNumber(r.Host.Get(e, "x"));
        double Y() => Rt.ToNumber(r.Host.Get(e, "y"));
        r.C.Layout(1280, 720);
        (double fx, double fy) = (X(), Y());
        double h = Math.Ceiling(Rt.ToNumber(r.Host.Get(e, "height")));

        r.C.TalkWindow = () => (800, 500);
        r.C.Layout(1280, 720);
        Assert.That((X(), Y()), Is.EqualTo((500d - 80, 812 - h)), "(illust x - 80, line + 12 - GetHeightCeil)");
        Assert.That(e.scaleX, Is.EqualTo(1).Within(1e-6), "inside the stage: not scaled");

        // A talk window whose sums hit -1 leaves the dialog where it is (the return at :497), it does not go to top centre.
        r.C.TalkWindow = () => (-13, 500);
        r.C.Layout(1280, 720);
        Assert.That((X(), Y()), Is.EqualTo((500d - 80, 812 - h)), "line -13: y is -1, not moved");
        r.C.TalkWindow = () => (800, 79);
        r.C.Layout(1280, 720);
        Assert.That((X(), Y()), Is.EqualTo((500d - 80, 812 - h)), "illust x 79: x is -1, not moved");

        r.C.TalkWindow = () => (50, 500);
        r.C.Layout(1280, 720);
        double y0 = 62 - h;
        Assert.That(y0, Is.LessThan(0), "the case needs a dialog taller than the line");
        float scale = (float)(y0 / ((float)h / 100.0f) + 100.0);
        Assert.That(e.scaleX * 100, Is.EqualTo(scale).Within(0.01), "scaled to y0 / (height / 100) + xscale percent");
        Assert.That(e.scaleY * 100, Is.EqualTo(scale).Within(0.01));
        Assert.That(Y(), Is.EqualTo(62 - (int)((float)h * scale / 100.0f)).Within(0.01), "aligned again with the scaled height");

        e.scaleX = 1; e.scaleY = 1;
        r.C.TalkWindow = () => null;
        r.C.Layout(1280, 720);
        Assert.That((X(), Y()), Is.EqualTo((fx, fy)), "no talk window: Align(1, 0, 0)");
        Assert.That(r.Host.RT.Errors, Is.Empty);
    }
}
