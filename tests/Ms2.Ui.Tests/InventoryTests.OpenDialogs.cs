using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The right click's use mode follows the head of s_openDialogs (DAT_143af2258, uidialog.cpp:59; FUN_14140d3e0,
/// invenslot.cpp:1957-2050): the dialogs that register (UIDialog m_164) are listed at their open, moved to the head by a click
/// on them (vfunc_78, :812-815) and removed at their close (FUN_141924190, :384-388). Cases 5, 13, 15 and 18 of vfunc_14
/// (needs MS2_DATA).</summary>
public partial class InventoryTests
{
    const int WearId = 11400001, SkinWearId = 11400021;

    static UiHost LoadShared(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + ": " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 6; i++) p.Tick();
        return h;
    }

    [Test]
    [GameData]
    public void TheOpenDialogListHeadIsTheLastOpenedOrRaisedAndClosingRemovesIt()
    {
        Packs();
        var model = NewModel();
        Assert.That(model.OpenDialogHead, Is.EqualTo(0), "no dialog open");
        var lockDialog = new ItemLockDialogController();
        var revert = new ItemMergeRevertDialogController();
        LoadShared(lockDialog, model);
        Assert.That(model.OpenDialogHead, Is.EqualTo(ItemLockDialogController.UiId), "uidialog.cpp:589 AddHead");
        LoadShared(revert, model);
        Assert.That(model.OpenDialogHead, Is.EqualTo(ItemMergeRevertDialogController.UiId));
        lockDialog.BringToFront();
        Assert.That(model.OpenDialogHead, Is.EqualTo(ItemLockDialogController.UiId), "vfunc_78: MoveToHead");
        lockDialog.Close();
        Assert.That(model.OpenDialogHead, Is.EqualTo(ItemMergeRevertDialogController.UiId), "FUN_141924190: RemoveAt(Find)");
        revert.Close();
        Assert.That(model.OpenDialogHead, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ADialogThatDoesNotRegisterLeavesTheListAlone()
    {
        Packs();
        var model = NewModel();
        var (_, c, _) = Load(model);
        Assert.That(c.ListedType, Is.EqualTo(0), "the inventory's constructor does not set m_164");
        Assert.That(model.OpenDialogHead, Is.EqualTo(0));
    }

    /// <summary>A bag holding one item at slot 0 of its tab, shown.</summary>
    (UiHost, InventoryController) OneItemBag(UiModel model, EquipItem rec)
    {
        var book = new ItemBook { TabOf = id => id / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(rec.Id / 10000000, new[] { rec }));
        var (h, c, _) = Load(model, book);
        c.ShowTab(rec.Id / 10000000);
        for (int i = 0; i < 3; i++) { h.Player.Tick(); c.Process(); }
        return (h, c);
    }

    static EquipItem Wear(int id, long uid) => new() { Id = id, Uid = uid, InventorySlot = 0, Amount = 1, Rarity = 1 };

    /// <summary>Case 15 (invenslot.cpp:1068): a UGC item whose look state is 2 opens the item rename box (FUN_141405440).</summary>
    [Test]
    [GameData]
    public void ARightClickOnAUgcItemOfStateTwoOpensTheRenameBox()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var rec = Wear(WearId, 60);
        rec.HasUgc = true; rec.Ugc = new UgcLook { ItemName = "Custom", Flag30 = 1, State = 2 };
        var (_, c) = OneItemBag(model, rec);
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        c.InventoryClosed = () => false;
        var item = c.FindItem(60);
        Assert.That(c.UseMode(item, false), Is.EqualTo(15));
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(WearId), 1 });
        Assert.That(boxes, Has.Count.EqualTo(1), "the rename box");
        Assert.That(boxes[0].ArgLong(0, 0), Is.EqualTo(60L));
    }

    /// <summary>Case 18 (invenslot.cpp:1009-1015): with the extraction dialog at the head and feature 0x8f, the item goes into it.</summary>
    [Test]
    [GameData]
    public void WithTheExtractionDialogAtTheHeadARightClickDropsTheItemIntoIt()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Wear(WearId, 61));
        var dropped = new List<long>(); c.ExtractionDrop = dropped.Add;
        var item = c.FindItem(61);
        Assert.That(c.UseMode(item, false), Is.EqualTo(6), "no dialog: the equip put on");
        model.ListOpenDialog(ItemExtractionScrollDialogController.UiId);
        Assert.That(c.UseMode(item, false), Is.EqualTo(18));
        Assert.That(c.UseMode(item, true), Is.EqualTo(18), "the hint too (:1998)");
        model.FeatureEnabledByName = null; model.Features.Remove(ItemExtractionScrollDialogController.FeatureId);
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(WearId), 1 });
        Assert.That(dropped, Is.Empty, "without feature 0x8f nothing");
        model.Features.Add(ItemExtractionScrollDialogController.FeatureId);
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(WearId), 1 });
        Assert.That(dropped, Is.EqualTo(new[] { 61L }));
    }

    /// <summary>The home storage cube (0x4e78) is a bank like the storage box (0x4e47): FUN_14140d3e0 reads both (invenslot.cpp:1974), so
    /// a right click with either at the head is mode 3 and goes to the deposit.</summary>
    [Test]
    [GameData]
    public void WithTheHomeStorageCubeAtTheHeadARightClickIsTheBankDepositLikeTheStorageBox()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Wear(WearId, 65));
        var item = c.FindItem(65);
        var deposited = new List<long>(); c.BankDeposit = i => deposited.Add(i.Uid);
        foreach (int head in new[] { StoreDialogController.UiId, ObjectStoreDialogController.UiId })
        {
            model.ListOpenDialog(head);
            c.BankAllowed = _ => true;
            Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((3, 3)), $"head 0x{head:x}");
            c.BankAllowed = _ => false;
            Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((3, 0)), $"head 0x{head:x}: not allowed, no hint");
            c.BankAllowed = _ => true;
            deposited.Clear();
            c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(WearId), 1 });
            Assert.That(deposited, Is.EqualTo(new[] { 65L }), $"head 0x{head:x}");
            model.UnlistOpenDialog(head);
        }
    }

    /// <summary>The dialogs that set m_164 = 1 list their own vfunc_48: the other player's info window is 0x4ec8 (not the own 0x2711),
    /// the item remake scroll (0x4f09) and the lapenshard system (0x4f6d) list themselves.</summary>
    [Test]
    public void TheMyInfoItemRemakeAndLapenshardDialogsListTheirOwnTypes()
    {
        Assert.That(new MyInfoController().ListedType, Is.EqualTo(0x2711));
        Assert.That(new MyInfoController { PcInfoDialog = true }.ListedType, Is.EqualTo(0x4ec8));
        Assert.That(new ItemRemakeScrollDialogController().ListedType, Is.EqualTo(ItemRemakeScrollDialogController.UiId));
        Assert.That(new LapenshardSystemController().ListedType, Is.EqualTo(LapenshardSystemController.UiId));
    }

    /// <summary>The black market dialog at the head (0x4e97, :2002-2008): 11 for the click, nothing for the hint.</summary>
    [Test]
    [GameData]
    public void WithTheBlackMarketAtTheHeadTheClickIsMode11AndTheHintIsNone()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Wear(WearId, 62));
        var item = c.FindItem(62);
        model.ListOpenDialog(BlackMarketDialogController.UiId);
        Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((11, 0)));
    }

    static EquipItem Listable(int id, long uid) { var r = Wear(id, uid); r.Transfer.Rule = 4; return r; }

    /// <summary>The black market at the head (:2002-2008): the hint is 11 only for an item FUN_140633b80 allows while the register page is
    /// selected; the click is 11 either way.</summary>
    [Test]
    [GameData]
    public void TheBlackMarketHintNeedsAListableItemAndTheRegisterPage()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Listable(WearId, 64));
        var item = c.FindItem(64);
        model.ListOpenDialog(BlackMarketDialogController.UiId);
        Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((11, 0)), "register page not selected");
        c.BlackMarketRegisterPageSelected = () => true;
        Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((11, 11)));
        item.Record.Transfer.Rule = 0;
        Assert.That((c.UseMode(item, false), c.UseMode(item, true)), Is.EqualTo((11, 0)), "not listable: no hint");
    }

    /// <summary>Case 11 (invenslot.cpp:1016-1029, CanRegisterToBlackMarket :1355): a listable item is handed to the open black market with
    /// its bag slot's data; a refused one says why (the notice 0x92c, or the gem notice for reason 2) and is not handed over.</summary>
    [Test]
    [GameData]
    public void TheBlackMarketRightClickRegistersAListableItemAndSaysWhyNot()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Listable(WearId, 65));
        var notices = new List<string>(); c.NoticeText += notices.Add;
        var given = new List<(long Uid, object Slot)>(); c.BlackMarketRegister = (it, slot) => given.Add((it.Uid, slot));
        model.ListOpenDialog(BlackMarketDialogController.UiId);
        string slotName = c.SlotNameOfItem(WearId);
        c.OnCallback("notifySlotUse", new object[] { slotName, 1 });
        Assert.That(given.Select(g => g.Uid), Is.EqualTo(new[] { 65L }));
        Assert.That(given[0].Slot, Is.Not.Null, "the bag slot's data");
        Assert.That(notices, Is.Empty);

        c.FindItem(65).Record.Transfer.Rule = 0;
        c.OnCallback("notifySlotUse", new object[] { slotName, 1 });
        Assert.That(given, Has.Count.EqualTo(1), "not handed over");
        Assert.That(notices, Is.EqualTo(new[] { model.Tables.Common(0x92c) }));

        var lockedItem = Listable(WearId, 66); lockedItem.LockState = 1;
        var (_, c2) = OneItemBag(model, lockedItem);
        var boxes = new List<MessageBoxData>(); c2.ShowBox = boxes.Add;
        Assert.That(c2.CanRegisterToBlackMarket(c2.FindItem(66)), Is.False, "a locked item: the lock box, no listing");
        Assert.That(boxes, Has.Count.EqualTo(1));
    }

    /// <summary>A scripted run's pick for the register page looks over the bag's items: what it passes over raises no notice and no lock box.</summary>
    [Test]
    [GameData]
    public void ThePickOfAListableItemPassesOverTheOthersSilently()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var locked = Listable(WearId, 67); locked.LockState = 1;
        foreach (var (record, id) in new[] { (Wear(WearId, 65), 0), (locked, 0), (Listable(WearId, 66), WearId) })
        {
            var (_, c) = OneItemBag(model, record);
            var notices = new List<string>(); c.NoticeText += notices.Add;
            var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
            Assert.That(c.FirstRegisterableItemId(), Is.EqualTo(id), $"item {record.Uid}");
            Assert.That((notices.Count, boxes.Count), Is.EqualTo((0, 0)), $"item {record.Uid}");
        }
    }

    /// <summary>Case 5 (invenslot.cpp:992-998, :2032-2039): the my info dialog at the head, on its tab 1, with feature 0x8e: a skin
    /// equip item's right click puts it on with layer 1 (bCodi = HasSkin); the plain mode 6 would pick layer 2.</summary>
    [Test]
    [GameData]
    public void WithTheMyInfoDialogOnItsCodiTabASkinItemIsPutOnAsCodi()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true; model.Player.Name = "Tester";
        model.FeatureEnabledByName = null; model.Features.Add(0x8e);
        if (model.Tables.Items.Get(SkinWearId) is not { HasSkinType: true }) Assert.Ignore("no known skin item");
        var (_, c) = OneItemBag(model, Wear(SkinWearId, 63));
        c.Wearer = () => new PcInfo { Level = 50, JobGroup = 10, Equips = Array.Empty<EquipItem>() };
        var sent = new List<(long, byte, byte)>(); c.View.RequestEquip = (u, s, m) => sent.Add((u, s, m));
        var itemSounds = new List<long>(); c.ItemSound += it => itemSounds.Add(it.Uid);
        var item = c.FindItem(63);
        var info = new MyInfoController { Record = () => new PcInfo { IsLocal = true, JobGroup = 10, Equips = Array.Empty<EquipItem>() }, Inventory = c.View };
        LoadShared(info, model);
        c.FindMyInfoDialog = () => info;
        Assert.That(info.Tab, Is.EqualTo(0));
        Assert.That(model.OpenDialogHead, Is.EqualTo(0x2711), "the my info dialog registers");
        Assert.That(c.UseMode(item, false), Is.EqualTo(6), "tab 0: the plain put on");
        info.OnCallback("onChangeTab", new object[] { 1 });
        Assert.That(c.UseMode(item, false), Is.EqualTo(5));
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(SkinWearId), 1 });
        Assert.That(sent.Select(s => s.Item3), Is.EqualTo(new byte[] { 1 }), "layer 1");
        Assert.That(itemSounds, Is.EqualTo(new long[] { 63 }), "the item's material sound follows the equip request (inventory.cpp:1270-1274)");
    }

    /// <summary>Case 13 (invenslot.cpp:1030-1055) with the play instrument dialog at the head: a bag item that is no score says why.</summary>
    [Test]
    [GameData]
    public void WithTheInstrumentDialogAtTheHeadAnItemThatIsNoScoreSaysWhy()
    {
        Packs();
        var model = NewModel(); model.HasLocalPlayer = true;
        if (model.Tables.Items.Get(WearId) == null) Assert.Ignore("no known equipment item");
        var (_, c) = OneItemBag(model, Wear(WearId, 64));
        var notices = new List<string>(); c.NoticeText += notices.Add;
        var play = new PlayInstrumentDialogController();
        c.InstrumentDialog = () => play;
        model.ListOpenDialog(PlayInstrumentDialogController.UiId);
        var item = c.FindItem(64);
        Assert.That(c.UseMode(item, false), Is.EqualTo(13));
        Assert.That(c.UseMode(item, true), Is.EqualTo(0), "the hint of a non-score item");
        c.OnCallback("notifySlotUse", new object[] { c.SlotNameOfItem(WearId), 1 });
        Assert.That(model.Tables.Common("s_item_err_cannot_play_instrument"), Is.Not.Empty);
        Assert.That(notices, Is.EqualTo(new[] { model.Tables.Common("s_item_err_cannot_play_instrument") }));
    }
}
