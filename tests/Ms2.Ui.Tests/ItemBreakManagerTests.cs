using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CItemBreakManager (itembreakmanager.cpp): the add/remove refusals, the confirm boxes, each send and the packet's changes.</summary>
public class ItemBreakManagerTests
{
    readonly Dictionary<long, Item> inv = new();
    readonly List<IOutPacket> sent = new();
    readonly List<(int Id, int Arg)> noticeIds = new();
    readonly List<(int Id, int Min, int Max)> counts = new();
    readonly List<string> noticeKeys = new();
    readonly List<MessageBoxData> boxes = new();
    readonly List<string> sounds = new();
    ItemBreakManager m;
    string typed = "";

    [SetUp]
    public void Setup()
    {
        inv.Clear(); sent.Clear(); noticeIds.Clear(); counts.Clear(); noticeKeys.Clear(); boxes.Clear(); sounds.Clear(); typed = "";
        m = new ItemBreakManager
        {
            Find = u => inv.GetValueOrDefault(u),
            Send = sent.Add,
            NoticeId = (i, a) => noticeIds.Add((i, a)),
            NoticeCount = (i, min, max) => counts.Add((i, min, max)),
            NoticeKey = noticeKeys.Add,
            ShowBox = boxes.Add,
            Sound = sounds.Add,
            InputText = _ => typed,
            DialogOpen = true,
        };
        m.SendMode0(1);
        sent.Clear();
    }

    Item Make(long uid, int rarity = 3, uint count = 1, uint slotMax = 1, bool skin = false)
    {
        var d = new ItemData { Id = 11000000 + (int)uid, SlotMax = slotMax, EnableBreak = 1 };
        if (skin) d.SkinType = 1;
        var it = Item.Create(d, rarity);
        it.Uid = uid; it.Count = count; it.Rarity = rarity;
        inv[uid] = it;
        return it;
    }

    static string Bytes(IOutPacket p)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        p.Write(w);
        return Convert.ToHexString(w.ToArray());
    }

    [Test]
    public void ModeZeroClearsTheListAndSendsTheType()
    {
        var it = Make(1);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(4, 1, 1) } });
        Assert.That(m.Contains(1), Is.True);
        m.SendMode0(2);
        Assert.That((m.Type, m.Contains(1), Bytes(sent[^1])), Is.EqualTo(((byte)2, false, "0002")));
        m.ResetBreakMode();
        Assert.That((m.Type, Bytes(sent[^1])), Is.EqualTo(((byte)0, "0000")));
    }

    [Test]
    public void LockedItemIsNotBreakable()
    {
        var it = Make(1);
        Assert.That(m.CanBreakItem(it), Is.True);
        it.LockState = 1;
        Assert.That(m.CanBreakItem(it), Is.False, "locked");
        it.LockState = 0; it.UnlockTime = 500; m.ServerTime = () => 100;
        Assert.That(m.CanBreakItem(it), Is.False, "unlocking");
        m.ServerTime = () => 600;
        Assert.That(m.CanBreakItem(it), Is.True, "unlock time passed");
        Assert.That(m.CanBreakItem(null), Is.False);
    }

    [Test]
    public void SummonedPetPcBangTransferAndSkinRefuse()
    {
        var it = Make(1);
        m.SummonedPetUid = () => 1;
        Assert.That(m.CanBreakItem(it), Is.False, "the summoned pet");
        m.SummonedPetUid = () => 99;
        Assert.That(m.CanBreakItem(it), Is.True);
        it.Record = new EquipItem { Transfer = new ItemTransfer { BreakDisabled = true } };
        Assert.That(m.CanBreakItem(it), Is.False, "BreakDisabled");
        it.Record = null;
        it.Data.PCBang = true;
        Assert.That(m.CanBreakItem(it), Is.False, "PC bang");
        it.Data.PCBang = false;
        var skin = Make(2, skin: true);
        Assert.That(m.CanBreakItem(skin), Is.False, "skin without feature 0x3a");
        m.SkinFeature = () => true;
        Assert.That(m.CanBreakItem(skin), Is.False, "skin without a reward");
        m.SkinHasReward = _ => true;
        Assert.That(m.CanBreakItem(skin), Is.True);
        m.SkinHasReward = _ => false; m.HasIngredients = _ => true;
        Assert.That(m.CanBreakItem(skin), Is.True, "a skin with an ingredient entry");
        m.HasIngredients = _ => false;
        Assert.That(m.CanBreakItem(skin), Is.False);
        m.GachaBox = _ => true;
        Assert.That(m.CanBreakItem(skin), Is.True, "the gacha box path skips the rest");
        // FUN_140531510 (itembreakmanager.cpp:285-288): with content 0x71 shut down the gacha path returns 0 and the normal checks decide.
        m.Shutdown = c => c == 0x71;
        Assert.That(m.CanBreakItem(skin), Is.False, "a shut down gacha box falls back to the reward checks");
        m.HasIngredients = _ => true;
        Assert.That(m.CanBreakItem(skin), Is.True, "and passes when those pass");
        m.HasIngredients = _ => false;
        m.Shutdown = c => c == 0x54;
        Assert.That(m.CanBreakItem(skin), Is.True, "another content's shutdown leaves the gacha path");
    }

    /// <summary>
    /// CItemTransfer::CanBreak (@0x140635770, itemsocketsystemutil.cpp:2993) refuses m_b3E, which InitFromItem (:2651) sets for
    /// an item whose data has limit enableBreak 0 (the default, itemdatastruct.cpp:561). Such an item is not breakable, so the
    /// open break dialog refuses its right click with notice 0x8f6 and the bag seals it. A skin item with a cube texture mesh
    /// also needs an open socket slot.
    /// </summary>
    [Test]
    public void EnableBreakZeroIsRefusedWithTheBreakNotice()
    {
        var it = Make(1);
        Assert.That((m.CanBreakItem(it), m.CanAddItem(it)), Is.EqualTo((true, true)));
        it.Data.EnableBreak = 0;
        Assert.That((m.CanBreakItem(it), m.CanAddItem(it)), Is.EqualTo((false, false)), "enableBreak 0");
        Assert.That(m.TryAddItem(it, -1), Is.EqualTo(0));
        Assert.That((noticeIds.Single(), sent.Count), Is.EqualTo(((ItemBreakManager.NoticeBreak, int.MinValue), 0)));
        it.Data.EnableBreak = 2;
        Assert.That(m.CanBreakItem(it), Is.True, "only 0 is refused");

        var cube = Make(2, skin: true);
        cube.Data.UccMesh = "x";
        m.SkinFeature = () => true; m.SkinHasReward = _ => true;
        cube.Record = new EquipItem();
        Assert.That(m.CanBreakItem(cube), Is.False, "a cube texture skin without an open socket slot");
        cube.Record.Socket.Gems.Add(new SocketGem());
        Assert.That(m.CanBreakItem(cube), Is.True, "with an open slot");
    }

    [Test]
    public void GemsNotBreakableBlockWithABox()
    {
        var it = Make(1);
        m.GemsBreakable = _ => false;
        Assert.That(m.CanBreakItem(it), Is.False, "CanBreakItem (@0x140531270) calls FUN_140633bf0 which checks CheckGemsBreakable (itemsocketsystemutil.cpp:2390)");
        Assert.That(m.TryAddItem(it, 3), Is.EqualTo(0));
        Assert.That((boxes.Count, boxes[0].Type, sent.Count), Is.EqualTo((1, 0, 0)));
    }

    [Test]
    public void TryAddRefusesInTheClientsOrder()
    {
        Assert.That(m.TryAddItem(null, 0), Is.EqualTo(0));
        var it = Make(1);
        m.CanUseItem = _ => false;
        Assert.That(m.TryAddItem(it, 0), Is.EqualTo(0), "the item lock check");
        Assert.That(sent, Is.Empty);
        m.CanUseItem = _ => true;
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(0, 1, 1) } });
        Assert.That(m.TryAddItem(it, 0), Is.EqualTo(0));
        Assert.That(noticeKeys, Is.EqualTo(new[] { "s_itembreak_selected_item" }), "already listed");
        var skin = Make(2, skin: true);
        Assert.That(m.TryAddItem(skin, 0), Is.EqualTo(0));
        Assert.That(noticeIds[^1], Is.EqualTo((0x8f6, int.MinValue)), "type 1: transfer refuses");
        m.SendMode0(2);
        Assert.That(m.TryAddItem(skin, 0), Is.EqualTo(0));
        Assert.That(noticeIds[^1], Is.EqualTo((0x8f7, int.MinValue)), "type 2");
    }

    [Test]
    public void PlainItemSendsModeOneWithTheArgument()
    {
        var it = Make(0x0102, count: 1);
        sent.Clear();
        Assert.That(m.TryAddItem(it, 7), Is.EqualTo(1));
        Assert.That(Bytes(sent.Single()), Is.EqualTo("01" + "07000000" + "0201000000000000" + "01000000"));
        Assert.That(m.TryAddItem(Make(5), -1), Is.EqualTo(1));
        Assert.That(Bytes(sent[^1]).StartsWith("01FFFFFFFF"), Is.True, "the right-click arg -1");
    }

    [Test]
    public void StackAsksTheCountAndChecksIt()
    {
        var it = Make(9, count: 50, slotMax: 99);
        sent.Clear();
        Assert.That(m.TryAddItem(it, 2), Is.EqualTo(1));
        var box = boxes.Single();
        Assert.That((box.Type, sent.Count, box.InputDefault), Is.EqualTo((5, 0, "50")));
        typed = "0";
        Assert.That(box.Callback(0, box), Is.False, "0 is refused");
        typed = "51";
        Assert.That(box.Callback(0, box), Is.False, "above the stack");
        typed = "-5";
        Assert.That(box.Callback(0, box), Is.False, "below 0");
        // Unk_BreakMessage(0xee, 1, 1, min, max) (itembreakmanager.cpp:480)
        Assert.That(counts, Is.EqualTo(new[] { (0xee, 1, 50), (0xee, 1, 50), (0xee, 1, 50) }));
        Assert.That(noticeIds, Is.Empty);
        Assert.That(sent, Is.Empty);
        typed = "1,0";
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(Bytes(sent.Single()), Is.EqualTo("01" + "02000000" + "0900000000000000" + "0A000000"));
        sent.Clear();
        Assert.That(box.Callback(1, box), Is.True, "no sends");
        Assert.That(sent, Is.Empty);
    }

    /// <summary>The three boxes' texts are GetStringCommonByKey of the plain key (itembreakmanager.cpp:436, :458, :467), the
    /// common table's text, not a "$" Flash key.</summary>
    [Test]
    public void TheBoxesTakeTheCommonTablesTextByThePlainKey()
    {
        var common = new Dictionary<string, string>
        {
            ["s_itembreak_usedgemstone_item"] = "gems", ["s_msg_item_break"] = "count", ["s_itembreak_high_sa_option_item"] = "high",
        };
        m.Text = k => common.TryGetValue(k, out var t) ? t : null;
        m.GemsBreakable = _ => false;
        m.TryAddItem(Make(1), 0);
        m.GemsBreakable = _ => true;
        m.TryAddItem(Make(9, count: 50, slotMax: 99), 0);
        m.HighSaOption = _ => "Option";
        m.TryAddItem(Make(3, rarity: 5), 0);
        Assert.That(boxes.Select(b => b.Msg), Is.EqualTo(new[] { "gems", "count", "Option\nhigh" }));
    }

    [Test]
    public void HighSaOptionAsksToConfirmFirst()
    {
        var it = Make(3, rarity: 5);
        m.HighSaOption = _ => "Option";
        m.ItemName = _ => "Name";
        m.TextColor = rank => rank == 5 ? 0xffaa1122 : 0;
        sent.Clear();
        Assert.That(m.TryAddItem(it, -1), Is.EqualTo(1));
        var box = boxes.Single();
        // SetItemEntry(item, name, 1, 0, -1, -1, 1) (itembreakmanager.cpp:470): no count, maximum or price, the name coloured
        var row = box.ItemEntry;
        Assert.That((row.Item, row.Name), Is.EqualTo((it, "<FONT color='#ffaa1122'>Name</FONT>")));
        Assert.That((row.Count, row.Max, row.Price, row.UnitCount), Is.EqualTo((0, -1, -1, 1)));
        Assert.That((box.Type, box.ItemUid, sent.Count), Is.EqualTo((0x11, 3L, 0)));
        Assert.That(box.Msg, Does.StartWith("Option\n"));
        box.Callback(1, box);
        Assert.That(sent, Is.Empty, "no");
        box.Callback(0, box);
        Assert.That(Bytes(sent.Single()), Is.EqualTo("01" + "FFFFFFFF" + "0300000000000000" + "01000000"));
        boxes.Clear(); sent.Clear();
        it.Rarity = 4;
        m.TryAddItem(it, 0);
        Assert.That((boxes.Count, sent.Count), Is.EqualTo((0, 1)), "below rarity 5 sends at once");
    }

    [Test]
    public void BlockedItemIsNotAdded()
    {
        m.BlockAdd = _ => true;
        sent.Clear();
        Assert.That(m.TryAddItem(Make(1), 0), Is.EqualTo(1));
        Assert.That((sent.Count, boxes.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    public void RemoveNeedsABreakableItem()
    {
        var it = Make(1);
        Assert.That(m.RequestRemoveItem(it), Is.EqualTo(1));
        Assert.That(Bytes(sent.Single()), Is.EqualTo("020100000000000000"));
        it.LockState = 1; sent.Clear();
        Assert.That(m.RequestRemoveItem(it), Is.EqualTo(0));
        Assert.That((sent.Count, noticeIds.Single()), Is.EqualTo((0, (0x8f6, int.MinValue))));
    }

    [Test]
    public void CanAddItemIsBreakableAndNotListed()
    {
        var it = Make(1);
        Assert.That(m.CanAddItem(it), Is.True);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(0, 1, 1) } });
        Assert.That(m.CanAddItem(it), Is.False);
    }

    [Test]
    public void OptionsSendOnlyWithTheDialogIdle()
    {
        m.SendMode6(1, 4);
        Assert.That(sent, Is.Empty, "FUN_140532ab0 false");
        m.CanSendOptions = true;
        m.SendMode6(1, 4);
        Assert.That(Bytes(sent.Single()), Is.EqualTo("060104"));
        sent.Clear();
        Assert.That(m.SendMode3(), Is.True);
        Assert.That(Bytes(sent.Single()), Is.EqualTo("03"));
    }

    [Test]
    public void TryAddUsesCanBreakItemForBothTypes()
    {
        var locked = Make(1); locked.LockState = 1;
        Assert.That(m.TryAddItem(locked, 0), Is.EqualTo(0));
        Assert.That(noticeIds[^1], Is.EqualTo((0x8f6, int.MinValue)), "type 1: a locked item");
        m.SendMode0(2);
        Assert.That(m.TryAddItem(locked, 0), Is.EqualTo(0));
        Assert.That(noticeIds[^1], Is.EqualTo((0x8f7, int.MinValue)), "type 2: a locked item");
        sent.Clear();
        var plain = Make(3);           // not an equipment item, no skin: FUN_14053cbc0 || HasSkin fails
        Assert.That(m.TryAddItem(plain, 0), Is.EqualTo(0));
        Assert.That(noticeIds[^1], Is.EqualTo((0x8f7, int.MinValue)), "type 2: neither equipment nor skin");
        Assert.That(sent, Is.Empty);
        plain.Data.Type = 1;
        Assert.That(m.TryAddItem(plain, 0), Is.EqualTo(1));
    }

    [Test]
    public void TheFrameCheckAsksExistsNotFind()
    {
        Make(1); Make(2);
        m.OnPacket(new ItemDismantlePacket(6) { Slots = new[] { new DismantleSlot(0, 1, 1), new DismantleSlot(1, 2, 1) } });
        int finds = 0, exists = 0;
        m.Find = u => { finds++; return inv.GetValueOrDefault(u); };
        m.Exists = u => { exists++; return inv.ContainsKey(u); };
        for (int i = 0; i < 5; i++) m.RemoveMissingItems();
        _ = m.HasBreakItems;
        Assert.That(finds, Is.EqualTo(0), "Find builds an Item: not per frame");
        Assert.That(exists, Is.GreaterThan(0));
    }

    [Test]
    public void MissingItemsAreRemovedOnce()
    {
        Make(1); Make(2);
        m.OnPacket(new ItemDismantlePacket(6) { Slots = new[] { new DismantleSlot(0, 1, 1), new DismantleSlot(1, 2, 1) } });
        m.RemoveMissingItems();
        Assert.That(sent, Is.Empty);
        inv.Remove(2);
        m.RemoveMissingItems(); m.RemoveMissingItems();
        Assert.That(sent.Select(Bytes), Is.EqualTo(new[] { "020200000000000000" }), "once");
        m.OnPacket(new ItemDismantlePacket(2) { Uid = 2 });
        inv[2] = Make(2);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(1, 2, 1) } });
        inv.Remove(2);
        m.RemoveMissingItems();
        Assert.That(sent.Count, Is.EqualTo(2), "pending cleared by the mode 2 answer");
    }

    [Test]
    public void PacketsAreIgnoredWithoutTheDialog()
    {
        Make(1);
        m.DialogOpen = false;
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(0, 1, 1) } });
        Assert.That(m.Contains(1), Is.False);
        m.DialogOpen = true;
        m.SendMode0(0);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(0, 1, 1) } });
        Assert.That(m.Contains(1), Is.False, "type 0");
    }

    [Test]
    public void ModeOneSetsTheSlotRefreshesAndPlaysTheSound()
    {
        Make(1);
        var changed = new List<int>(); var refreshed = new List<long>();
        m.SlotChanged += changed.Add; m.InventoryRefresh += refreshed.Add;
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(100, 1, 1) } });
        Assert.That((m.Contains(1), changed.Count, refreshed.Count), Is.EqualTo((false, 0, 0)), "index out of range");
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(99, 1, 5) } });
        Assert.That((m.Uid(99), m.Count(99), changed, refreshed, sounds), Is.EqualTo((1L, 5u, new List<int> { 99 }, new List<long> { 1 }, new List<string> { "Extract_ItemChoice" })));
        Assert.That(m.LastItemIndex, Is.EqualTo(99));
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(3, 77, 1) } });
        Assert.That((m.Contains(77), refreshed[^1], sounds.Count), Is.EqualTo((false, 77L, 1)), "an unknown item: only the inventory refresh");
    }

    /// <summary>CUIService::ToggleDialog: the open dialog's own toggle closes it (uidialog.cpp:456); the other one is refused while
    /// it is open (vfunc_73, uidialog.cpp:568, :666), so the first keeps its list.</summary>
    [Test]
    public void OneBreakDialogRefusesTheOtherWhileItIsOpen()
    {
        const int Break = ItemBreakDialogController.UiId, Donation = ItemBreakDialogController.DonationUiId;
        foreach (var (open, asked, answer) in new[]
        {
            (0, Break, ItemBreakDialogController.ToggleAnswer.Open), (0, Donation, ItemBreakDialogController.ToggleAnswer.Open),
            (Break, Break, ItemBreakDialogController.ToggleAnswer.Close), (Donation, Donation, ItemBreakDialogController.ToggleAnswer.Close),
            (Break, Donation, ItemBreakDialogController.ToggleAnswer.Refuse), (Donation, Break, ItemBreakDialogController.ToggleAnswer.Refuse),
        })
            Assert.That(ItemBreakDialogController.Toggle(open, asked), Is.EqualTo(answer), $"{open:x} open, {asked:x} asked");
    }

    [Test]
    public void ModeTwoClearsTheSlot()
    {
        Make(1);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(2, 1, 1) } });
        var changed = new List<int>();
        m.SlotChanged += changed.Add;
        m.OnPacket(new ItemDismantlePacket(2) { Uid = 1 });
        Assert.That((m.Contains(1), changed), Is.EqualTo((false, new List<int> { 2 })));
        Assert.That(m.HasBreakItems, Is.False);
    }

    /// <summary>GetLastItemIndex (@0x140533e20): the last slot that has an object; a removed item's slot keeps it, mode 0 and a
    /// finished break drop them.</summary>
    [Test]
    public void TheLastIndexStaysWhenItsItemIsRemovedUntilTheListIsEmptied()
    {
        void List() => m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(27, 1, 1) } });
        Make(1); Make(2);
        Assert.That(m.LastItemIndex, Is.EqualTo(0));
        List();
        m.OnPacket(new ItemDismantlePacket(6) { Slots = new[] { new DismantleSlot(2, 2, 1), new DismantleSlot(40, 99, 1) } });
        Assert.That(m.LastItemIndex, Is.EqualTo(27), "an item the bag has not makes no slot");
        m.OnPacket(new ItemDismantlePacket(2) { Uid = 1 });
        Assert.That((m.Uid(27), m.LastItemIndex), Is.EqualTo((0L, 27)));
        m.OnPacket(new ItemDismantlePacket(3) { Type = 1 });
        Assert.That(m.LastItemIndex, Is.EqualTo(0), "after the break");
        List();
        m.SendMode0(1);
        Assert.That(m.LastItemIndex, Is.EqualTo(0), "after mode 0");
        List();
        m.Clear();
        Assert.That(m.LastItemIndex, Is.EqualTo(0), "after the session");
    }

    [Test]
    public void ModeThreeNeedsItsTypeThenClearsAndForwards()
    {
        Make(1);
        m.OnPacket(new ItemDismantlePacket(1) { Slots = new[] { new DismantleSlot(2, 1, 1) } });
        ItemDismantlePacket got = null; int refreshed = 0, active = 0;
        m.ResultForwarded += p => got = p; m.RefreshDialog += () => refreshed++; m.RefreshActive += () => active++;
        m.OnPacket(new ItemDismantlePacket(3) { Type = 2 });
        Assert.That((m.Contains(1), got), Is.EqualTo((true, (ItemDismantlePacket)null)), "another type");
        var rewards = new[] { new DismantleReward(5, 2) };
        m.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = rewards });
        Assert.That((m.Contains(1), got.Rewards, refreshed, active), Is.EqualTo((false, rewards, 1, 0)), "RefreshActiveDialog only, not FUN_140532220");
    }

    [TestCase(1, 0x8f6, int.MinValue)]
    [TestCase(2, 0x8f7, int.MinValue)]
    [TestCase(3, 0x43, int.MinValue)]
    [TestCase(9, 0x8f8, 9)]
    public void ModeFourNotices(int result, int id, int arg)
    {
        m.OnPacket(new ItemDismantlePacket(4) { Result = result });
        Assert.That(noticeIds.Single(), Is.EqualTo((id, arg)));
    }

    [Test]
    public void ModeFourOtherAnswers()
    {
        int reset = 0, refresh = 0, dialog = 0;
        m.ResetBreak += () => reset++; m.RefreshActive += () => refresh++; m.RefreshDialog += () => dialog++;
        m.OnPacket(new ItemDismantlePacket(4) { Result = 4 });
        Assert.That((noticeIds.Count, noticeKeys.Count, reset, refresh), Is.EqualTo((0, 0, 0, 1)));
        m.OnPacket(new ItemDismantlePacket(4) { Result = 5 });
        Assert.That(noticeKeys, Is.EqualTo(new[] { "s_itembreak_empty" }));
        m.BreakInProgress = true;
        m.OnPacket(new ItemDismantlePacket(4) { Result = 4 });
        Assert.That((reset, refresh, dialog), Is.EqualTo((1, 3, 0)), "FUN_140532220 only, not RefreshActiveDialog");
    }

    [Test]
    public void ModeFiveForwardsThePreview()
    {
        ItemDismantlePacket got = null;
        m.PreviewReceived += p => got = p;
        var pv = new[] { new DismantlePreview(1, 2, 3) };
        m.OnPacket(new ItemDismantlePacket(5) { Previews = pv });
        Assert.That(got.Previews, Is.EqualTo(pv));
    }

    [Test]
    public void MaxRarityAndBreakItemsOnlyCountInventoryItems()
    {
        Make(1, rarity: 3); Make(2, rarity: 6);
        m.OnPacket(new ItemDismantlePacket(6) { Slots = new[] { new DismantleSlot(0, 1, 1), new DismantleSlot(5, 2, 1) } });
        Assert.That((m.MaxItemRarity, m.HasBreakItems, m.LastItemIndex), Is.EqualTo((6, true, 5)));
        inv.Remove(2);
        Assert.That((m.MaxItemRarity, m.LastItemIndex), Is.EqualTo((3, 5)));
        inv.Remove(1);
        Assert.That((m.MaxItemRarity, m.HasBreakItems), Is.EqualTo((0, false)));
    }

    [Test]
    public void SkinBreakRewardMatchesPrecompiledLuaAndEnableBreak()
    {
        // Verified against calcMeratSkinItemBreakReward in KMS and GMS2 Precompiled.m2d (luautil.cpp:994, itembreakmanager.cpp:230).
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(1, 3, isNaLocale: false), Is.EqualTo((40100027, 10)));
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(2, 2, isNaLocale: false), Is.EqualTo((40100027, 5)));
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(3, 4, isNaLocale: false), Is.EqualTo((40100032, 4)));
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(5, 3, isNaLocale: false), Is.EqualTo((40100027, 3)));
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(99, 1, isNaLocale: false), Is.EqualTo((40100027, 0)));
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(6, 3, isNaLocale: false), Is.Null);
        Assert.That(ItemBreakIngredientTable.CalcMeratSkinReward(1, 3, isNaLocale: true), Is.Null, "NA locale returns empty");

        // CItemSocket::CheckGemsBreakable (itemsocket.cpp:724,821)
        var it = Make(1);
        it.Record = new EquipItem { Socket = new ItemSocket() };
        it.Record.Socket.Gems.Add(null);
        Assert.That(ItemBreakManager.AreGemsBreakable(it), Is.True);
        it.Record.Socket.Gems.Add(new SocketGem { GemId = 40200001 });
        Assert.That(ItemBreakManager.AreGemsBreakable(it), Is.False);
    }

    [Test]
    public void EnsureWiredRunsOncePerOwnerAndAllocatesZeroOnRepeatCalls()
    {
        static void WireWithClosure(ItemBreakManager b, (int MinId, int[] Calls) s)
        {
            s.Calls[0]++;
            int minId = s.MinId;
            b.HasIngredients = id => id > minId;
        }
        var mgr = new ItemBreakManager();
        var owner1 = new object();
        var owner2 = new object();
        var calls = new[] { 0 };
        var it = Make(77);
        mgr.EnsureWired(owner1, (0, calls), WireWithClosure);
        Assert.That(mgr.CanBreakItem(it), Is.True);

        // Warm-up then measure repeated CanBreakItem + EnsureWired calls (0 B allocated per call, 3 rounds for Release tiered JIT).
        for (int i = 0; i < 32; i++) mgr.EnsureWired(owner1, (0, calls), WireWithClosure).CanBreakItem(it);
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
                mgr.EnsureWired(owner1, (0, calls), WireWithClosure).CanBreakItem(it);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(calls[0], Is.EqualTo(1), "wire callback must run only once per owner");
        Assert.That(least, Is.Zero, "repeated EnsureWired + CanBreakItem must allocate 0 bytes");

        mgr.ClearWired(owner1);
        mgr.EnsureWired(owner2, (0, calls), (b, s) => { s.calls[0]++; b.SummonedPetUid = () => 77; });
        Assert.That((calls[0], mgr.CanBreakItem(it)), Is.EqualTo((2, false)));
    }
}

/// <summary>The break manager over the item rows of each data set.</summary>
[DataFixture]
public class ItemBreakManagerDataTests
{
    /// <summary>Every item row of the data: the break manager refuses exactly the rows whose enableBreak is 0 (and a cube texture skin
    /// without an open socket slot, which an item without a record never has; PC bang rows skipped), which
    /// the bag seals red and the dialog refuses with notice 0x8f6.</summary>
    [Test]
    [GameData]
    public void EveryItemRowWithEnableBreakZeroIsRefused()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        var m = new ItemBreakManager { SkinFeature = () => true, SkinHasReward = _ => true };
        int rows = 0, refused = 0, wrong = 0;
        var bad = new List<int>();
        for (int file = 100; file < 1000; file++)
        for (int id = file * 100000; id < (file + 1) * 100000; id++)
        {
            if (items.Get(id) is not { } d || d.PCBang) continue;
            rows++;
            var it = Item.Create(d, d.Rank);
            bool expect = d.EnableBreak != 0 && !(d.HasSkinType && d.HasCubeTextureMesh && (it.Record?.Socket?.Gems.Count ?? 0) == 0);
            if (!expect) refused++;
            if (m.CanBreakItem(it) != expect) { wrong++; if (bad.Count < 10) bad.Add(id); }
        }
        TestContext.Out.WriteLine($"{DataSets.Name}: item rows {rows}, enableBreak 0 {refused}, wrong {wrong} [{string.Join(",", bad)}]");
        Assert.That((rows > 1000, refused > 0, wrong), Is.EqualTo((true, true, 0)));
    }

    /// <summary>FUN_140530c90: the open sockets of a skin give back the percent of their cost the data's own script returns: 75 on
    /// KMS data (690 of tag 0x58: 517 a socket), nothing on GMS2 data.</summary>
    [Test]
    [GameData]
    public void OpenSkinSocketsRefundWhatTheDatasScriptGives()
    {
        using var packs = new Ms2.Formats.Pack.PackSet(DataSets.Dir());
        var items = new ItemDataTable(packs);
        bool na = Ms2.Ui.LobbyFeatures.LocaleOf(packs) == "NA";
        int tagItem = items.TagItemId(0x58);
        Assert.That(tagItem, Is.Not.Zero);
        var skin = new ItemData { SkinType = 6 };                    // no base reward in either script
        var refund = ItemBreakIngredientTable.CalcSkinIngredients(skin, 3, 2, true, na, items);
        if (na) Assert.That(refund, Is.Null);
        else Assert.That(refund, Is.EqualTo(new[] { (tagItem, 1034) }));
        Assert.That(ItemBreakIngredientTable.CalcSkinIngredients(skin, 3, 0, true, na, items), Is.Null, "no open socket");
    }
}
