using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The item break dialogs (uiitembreakdialog, uiitembreakdonationdialog) over the manager (needs MS2_DATA): the movie's
/// children, the sends on load / close / break, the rarity confirms, the result and preview rows, the slot paths.</summary>
[DataFixture]
public class ItemBreakDialogTests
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
        public ItemBreakDialogController C;
        public ItemBreakManager M = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Sounds = new();
        public List<(string Text, int Kind)> Lines = new();
        public Dictionary<long, Item> Inv = new();
        public UiModel Model;
        public UiHost Host;

        public Rig(bool donation = false, bool flash = false)
        {
            Packs();
            Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            M.Send = Sent.Add;
            M.Find = u => Inv.GetValueOrDefault(u);
            M.ShowBox = Boxes.Add;
            M.Sound = Sounds.Add;       // as the HUD wires it: the manager and the dialog play through the same sink
            C = new ItemBreakDialogController(donation) { Mgr = M, ShowData = Boxes.Add, ChatLine = (t, k) => Lines.Add((t, k)) };
            C.Sound += Sounds.Add;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            if (flash)
            {
                // the client's Flash table (korFlash, usmSubtitleText, stringMovie of the string folder); a missing key shows itself
                var table = GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
                p.Translate = k => table.TryGetValue(k, out var t) ? t : k;
            }
            else p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, Model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
        }

        public Item Add(long uid, int rarity = 3)
        {
            // a breakable item: CItemTransfer::CanBreak refuses one whose data has enableBreak 0
            int id = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.Concat(Enumerable.Range(11300002, 2000))
                .FirstOrDefault(i => !string.IsNullOrEmpty(Model.Tables.ItemName(i)) && Model.Tables.Items.Get(i) is { EnableBreak: not 0, HasSkinType: false });
            if (id == 0) Assert.Ignore("no known item");
            var it = Item.Create(Model.Tables.Items, id, rarity);
            it.Uid = uid; it.Rarity = rarity;
            it.Record = new EquipItem { Id = id, Uid = uid };
            Inv[uid] = it;
            return it;
        }

        public void Put(long uid, int slot, int amount = 1)
        {
            M.OnPacket(new ItemDismantlePacket(1) { Uid = uid, Slots = new[] { new DismantleSlot((ushort)slot, uid, amount) } });
        }
    }

    /// <summary>FUN_1419a1430 (uiinventorydialog.cpp:2307) sets "bagId" on the slot list the m_itemBag wrapper holds as "instance". Set on the
    /// wrapper (the old code) nothing asked GameDataModel.getBagSlotBindings, the list made no tiles and every staged item drew in no slot.</summary>
    [GameData]
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(6)]
    [TestCase(9)]
    public void TheStagedItemsGridHasATileBoundToEverySlotForEachDismantleInput(int type)
    {
        var r = new Rig();
        r.C.OnCallback("onbundletype", new object[] { type });
        r.Add(500);
        r.Put(500, 0);
        for (int i = 0; i < 30; i++) r.Host.Player.Tick();
        var list = r.Host.Get(r.Host.Child("m_itemBag"), "instance");
        Assert.That(Rt.ToString(r.Host.Get(list, "bagId")), Is.EqualTo("ItemBreakDialog"));
        Assert.That(Rt.ToNumber(r.Host.Get(r.Host.Get(list, "dataProvider"), "length")), Is.EqualTo(ItemBreakManager.Slots));
        var tiles = r.Host.Invoke(list, "getChildAt", 1);
        Assert.That(Rt.ToNumber(r.Host.Get(tiles, "numChildren")), Is.EqualTo(ItemBreakManager.Slots), "one tile per slot");
        Assert.That(r.Host.BindingNames, Does.Contain("ItemBreakDialog.0"), "the staged slot's tile asked for its binding");
        Assert.That(r.C.GetBinding("ItemBreakDialog.0"), Is.Not.Null);
        Assert.That(r.C.GetBinding("ItemBreakDialog.1"), Is.Null, "an empty slot has no binding");
    }

    [GameData]
    [Test]
    public void LoadSendsModeOneAndBindsTheBag()
    {
        var r = new Rig();
        Assert.That(r.M.DialogOpen, Is.True);
        Assert.That(r.M.Type, Is.EqualTo(1));
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.SetMode(1))));
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Child("instance", r.Host.Child("m_itemBag")), "bagId")), Is.EqualTo("ItemBreakDialog"));
        Assert.That(r.C.GetBagSlotBindings("ItemBreakDialog").Count(), Is.EqualTo(100));
        Assert.That(r.Host.Child("m_break"), Is.Not.Null);
    }

    /// <summary>UIItemBreakDonationDialog::vfunc_46 (@0x1419a5050): m_info's tooltip is the donation text.</summary>
    [GameData]
    [Test]
    public void TheDonationsInfoMarkHasTheDonationTooltip()
    {
        var r = new Rig(true);
        Assert.That(r.Host.Child("m_info"), Is.Not.Null);
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Child("m_info"), "tooltipText")), Is.EqualTo("s_itembreak_donation_tooltip_desc"));
        var text = new Rig(true, flash: true);
        Assert.That(Rt.ToString(text.Host.Get(text.Host.Child("m_info"), "tooltipText")), Is.Not.Empty.And.Not.Contains("s_itembreak"), "the data has the text");
    }

    [GameData]
    [Test]
    public void DonationLoadSendsModeTwoUnderItsOwnName()
    {
        var r = new Rig(true);
        Assert.That(r.M.Type, Is.EqualTo(2));
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.SetMode(2))));
        Assert.That(Rt.ToString(r.Host.Get(r.Host.Child("instance", r.Host.Child("m_itemBag")), "bagId")), Is.EqualTo("ItemBreakDonationDialog"));
    }

    [GameData]
    [Test]
    public void InventoryButtonsAreRefreshedWhenTheDialogIsUnloadedNotWhenTheCloseStarts()
    {
        // vfunc_26 (@0x1419a1830) is the unload, after the close tween: the inventory's open-dialog test (vfunc_55) then sees it closed
        var r = new Rig();
        var closedAtEvent = new List<bool>();
        r.C.InventoryButtons += () => closedAtEvent.Add(r.C.IsClosed);
        r.C.Close();
        for (int i = 0; i < 300 && !r.C.IsClosed; i++) r.Host.Player.Tick();
        Assert.That(r.C.IsClosed, Is.True);
        Assert.That(closedAtEvent, Is.EqualTo(new[] { true }));
    }

    [GameData]
    [Test]
    public void CloseSendsTheResetAndClosesTheManager()
    {
        var r = new Rig();
        r.Sent.Clear();
        r.C.Close();
        Assert.That(r.M.DialogOpen, Is.False);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.SetMode(0))));
    }

    [GameData]
    [Test]
    public void ListedItemIsBoundAndRemoveSendsModeTwo()
    {
        var r = new Rig();
        var it = r.Add(5);
        r.Put(5, 3);
        Assert.That(r.C.GetBinding("ItemBreakDialog.3"), Is.Not.Null);
        Assert.That(r.C.GetBinding("ItemBreakDialog.4"), Is.Null);
        Assert.That(r.C.BreakSlotUid("ItemBreakDialog.3"), Is.EqualTo(5));
        r.Sent.Clear();
        r.C.RemoveFromSlot(3);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.RemoveItem(5))));
    }

    /// <summary>The count notice 0xee takes the least and the most count, in this order.</summary>
    [GameData]
    [Test]
    public void TheCountNoticeNamesTheLeastAndTheMostCount()
    {
        Packs();
        string text = GameTables.Shared(packs, "en").Common(ItemBreakManager.CountNotice);
        Assert.That(text, Does.Contain("{0").And.Contain("{1"));
        string shown = ClientFormat.Format(text, 1, 50);
        Assert.That(shown, Does.Not.Contain("{").And.Contain("50"));
    }

    [GameData]
    [Test]
    public void ABreakSlotsRightClickTakesItsItemOutAndItsShiftClickLinksIt()
    {
        // NotifyDragSlot::SlotUse button 1 -> ItemBreakSlot::vfunc_14 (RequestRemoveItem, mode 2); the preview key: raised;
        // button 0: pushed again; SlotShiftClick -> vfunc_15 (the item linked)
        foreach (bool donation in new[] { false, true })
        {
            var r = new Rig(donation);
            r.Add(5); r.Put(5, 3);
            r.Sent.Clear();
            bool preview = false;
            var raised = new List<string>(); r.C.Button += raised.Add;
            r.C.ActionKeyDown = k => preview && k == 0x49406;
            var linked = new List<long>(); r.C.LinkItem = i => linked.Add(i.Uid);

            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(3), 1 }), Is.True);
            Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.RemoveItem(5))), $"donation {donation}");
            r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(3), 0 });
            r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(4), 1 });
            Assert.That(r.Sent.Count, Is.EqualTo(1), "button 0 and an empty slot send nothing");
            preview = true;
            r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(3), 1 });
            Assert.That((r.Sent.Count, raised.Single()), Is.EqualTo((1, "notifySlotUse")), "the preview key: the preview, raised");

            Assert.That(r.C.OnCallback("notifySlotShiftClick", new object[] { r.C.SlotName(3) }), Is.True);
            r.C.OnCallback("notifySlotShiftClick", new object[] { r.C.SlotName(4) });
            Assert.That(linked, Is.EqualTo(new[] { 5L }));
            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "Other.0", 1 }), Is.False);
        }
    }

    /// <summary>CItemBreakManager::GetSlotItemClone (@0x140531ce0): 10 of a stack of 50 listed is a slot of 10, in the link and the
    /// preview too; what is sent is the uid and count the window shows, and the bag's stack is untouched.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void APartlyListedStackShowsAndSendsTheListedCount(bool donation)
    {
        var r = new Rig(donation);
        int id = Enumerable.Range(40200001, 400).First(i => r.Model.Tables.Items.Get(i) is { IsStackable: true, HasSkinType: false, EnableBreak: not 0, SlotMax: >= 50 });
        var stack = Item.Create(r.Model.Tables.Items, id, 3);
        stack.Uid = 500; stack.Count = 50;
        stack.Record = new EquipItem { Id = id, Uid = 500 };
        r.Inv[500] = stack;
        r.Sent.Clear();
        if (donation) r.Put(500, 3, 10);        // a stack is not equipment: the server alone could list it here
        else
        {
            r.M.InputText = _ => "10";
            Assert.That(r.M.TryAddItem(stack, 3), Is.EqualTo(1));
            var box = r.Boxes.Single();
            Assert.That((box.InputDefault, r.Sent.Count), Is.EqualTo(("50", 0)));
            Assert.That(box.Callback(0, box), Is.True);
            Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.AddItem(500, 10, 3)) }), "the typed count of this uid");
            r.Put(500, 3, 10);
        }
        Assert.That(Rt.ToString(r.Host.Get(r.C.GetBinding(r.C.SlotName(3)), "itemCount")), Is.EqualTo("10"));
        Item linked = null, shown = null;
        r.C.LinkItem = i => linked = i;
        r.C.PreviewItem = i => shown = i;
        r.C.OnCallback("notifySlotShiftClick", new object[] { r.C.SlotName(3) });
        r.C.ActionKeyDown = k => k == 0x49406;
        r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(3), 1 });
        Assert.That((linked.Uid, linked.ItemId, linked.Count), Is.EqualTo((500L, id, 10u)));
        Assert.That((shown.Uid, shown.ItemId, shown.Count), Is.EqualTo((500L, id, 10u)));
        Assert.That(stack.Count, Is.EqualTo(50u), "the bag's item is not changed");
        r.C.ActionKeyDown = _ => false;
        r.Sent.Clear();
        r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(3), 1 });
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.RemoveItem(500)) }));
    }

    [GameData]
    [Test]
    public void ABreakSlotShowsNoItemOrTooltipWithoutTheLocalPlayer()
    {
        // ItemBreakSlot::vfunc_8 / vfunc_0 (itembreakslot.cpp:139, :121): no local player, 0
        var r = new Rig();
        r.Add(5); r.Put(5, 3);
        Assert.That(r.C.GetBinding(r.C.SlotName(3)), Is.Not.Null);
        Assert.That(r.C.GetSlotTooltip(r.C.SlotName(3)), Is.Not.Empty);
        r.Model.HasLocalPlayer = false;
        Assert.That(r.C.GetBinding(r.C.SlotName(3)), Is.Null);
        Assert.That(r.C.GetSlotTooltip(r.C.SlotName(3)), Is.Empty);
    }

    [GameData]
    [Test]
    public void RightClickAddOnlyWhenIdle()
    {
        var r = new Rig();
        var it = r.Add(5);
        r.Sent.Clear();
        r.C.AddFromInventory(it);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.AddItem(5, 1, -1))));
        r.Sent.Clear();
        r.C.StartBreak();
        r.C.AddFromInventory(r.Add(6));
        Assert.That(r.Sent, Is.Empty, "no add while a break runs");
    }

    /// <summary>FUN_1412751b0(BlockFormat(0xe6), 0x14) (uiinventorydialog.cpp, both dialogs; uihelpers.cpp:247): a line in the chat
    /// log, no message box.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void BreakWithNothingListedWritesAChatLineAndSendsNothing(bool donation)
    {
        var r = new Rig(donation);
        r.Sent.Clear();
        r.C.ClickBreak();
        Assert.That(r.Lines, Is.EqualTo(new[] { (r.Model.Tables.Common(0xe6), TalkKind.SystemNotice) }));
        Assert.That(r.Lines[0].Text, Is.Not.Empty);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.InProgress, Is.False);
    }

    [GameData]
    [Test]
    public void CommonRarityStartsAtOnceAndOnSendBreakSendsModeThree()
    {
        var r = new Rig();
        r.Add(5, 3); r.Put(5, 0);
        r.Sent.Clear();
        r.C.ClickBreak();
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.C.InProgress, Is.True);
        Assert.That(r.Sounds, Does.Contain("Extract_Progress"));
        Assert.That(r.C.OnCallback("onSendBreak", Array.Empty<object>()), Is.True);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.Start())));
    }

    [GameData]
    [Test]
    public void RarityFourAsksYesNoAndYesStarts()
    {
        var r = new Rig();
        r.Add(5, 4); r.Put(5, 0);
        r.C.ClickBreak();
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(ItemBreakDialogController.CommonBoxType));
        Assert.That(r.C.InProgress, Is.False);
        box.Callback(1, box);
        Assert.That(r.C.InProgress, Is.False, "no starts the break not");
        box.Callback(0, box);
        Assert.That(r.C.InProgress, Is.True);
    }

    [GameData]
    [TestCase(5)]
    [TestCase(6)]
    public void RarityFiveAndSixNeedTheCheckbox(int rarity)
    {
        var r = new Rig();
        r.Add(5, rarity); r.Put(5, 0);
        r.C.ClickBreak();
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(ItemBreakDialogController.LegendaryBoxType));
        Assert.That(box.MustCheck, Is.True);
        Assert.That(box.EnterAllowed, Is.False);
        Assert.That(r.C.InProgress, Is.False);
        box.Callback(0, box);
        Assert.That(r.C.InProgress, Is.True);
    }

    /// <summary>UIItemBreakDonationDialog's rarity 5 and 6 confirms have texts and a checkbox of their own.</summary>
    [GameData]
    [TestCase(5, "legendary")]
    [TestCase(6, "artifact")]
    public void TheDonationsRarityConfirmAsksToDonate(int rarity, string name)
    {
        string[] Texts(bool donation)
        {
            var r = new Rig(donation);
            r.Add(5, rarity); r.Put(5, 0);
            r.C.ClickBreak();
            var box = r.Boxes.Single();
            string key = (donation ? "s_itembreak_donation_" : "s_itembreak_") + name + "_item";
            Assert.That(new[] { box.Msg, box.Check0 }, Is.EqualTo(new[] { r.Model.Tables.Common(key), r.Model.Tables.Common(key + "_checkbox") }));
            Assert.That(new[] { box.Msg, box.Check0 }, Has.None.Null.And.None.Empty);
            return new[] { box.Msg, box.Check0 };
        }
        Assert.That(Texts(true), Is.Not.EqualTo(Texts(false)), "the donation is not called a dismantle");
    }

    [GameData]
    [Test]
    public void ResultRowsBindTheRewardsSkipZeroAmountAndEndTheBreak()
    {
        var r = new Rig();
        r.Add(5); r.Put(5, 0);
        r.C.StartBreak();
        int id = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.First(i => !string.IsNullOrEmpty(r.Model.Tables.ItemName(i)));
        r.M.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = new[] { new DismantleReward(id, 4), new DismantleReward(id + 1, 0) } });
        Assert.That(r.C.InProgress, Is.False);
        Assert.That(r.Sounds, Does.Contain("Extract_End"));
        Assert.That(r.M.HasBreakItems, Is.False, "mode 3 clears the list");
        Assert.That(r.Model.ItemSlots.Keys.Where(k => k.StartsWith("ItemBreakDialog_")).Count(), Is.EqualTo(1));
        r.C.Close();
        Assert.That(r.Model.ItemSlots.Keys.Where(k => k.StartsWith("ItemBreakDialog_")), Is.Empty, "close releases the bindings");
    }

    /// <summary>The rewards' and the preview's slots are released apart (ReleaseRewardBindings, ReleasePreviewBindings,
    /// uiinventorydialog.cpp:2495, :2912): a preview that follows the result, an empty one too, must not take the icons off the
    /// result's rows, nor a result those of the preview. The same items again in a new list keep their icons.</summary>
    [GameData]
    [Test]
    public void APreviewAfterTheResultKeepsTheResultsIcons()
    {
        var r = new Rig(flash: true);
        int[] ids = Enumerable.Range(40100001, 400).Where(i => r.Model.Tables.Items.Get(i) != null).Take(3).ToArray();
        Assert.That(ids, Has.Length.EqualTo(3));
        bool Icons(string pre)
        {
            for (int i = 0; i < 20; i++) r.Host.Player.Tick();
            return ids.All(id => r.Host.BindingScope(pre + id) is { } tile && !Rt.IsNullish(r.Host.Get(tile, "data")) && r.Model.ItemSlots.ContainsKey(pre + id));
        }
        void Result() => r.M.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = ids.Select(i => new DismantleReward(i, 4)).ToArray() });
        void Preview(int n) => r.M.OnPacket(new ItemDismantlePacket(5) { Previews = ids.Take(n).Select(i => new DismantlePreview(i, 4, 4)).ToArray() });
        const string Reward = "ItemBreakDialog_", Shown = "ItemBreakDialog_preview_";

        Preview(3);
        Assert.That(Icons(Shown), Is.True, "the preview");
        Preview(3);
        Assert.That(Icons(Shown), Is.True, "the same preview again");
        Result();
        Assert.That((Icons(Reward), r.Model.ItemSlots.Keys.Count(k => k.StartsWith(Shown))), Is.EqualTo((true, 3)), "the result");
        Preview(0);
        Assert.That((Icons(Reward), r.Model.ItemSlots.Keys.Count(k => k.StartsWith(Shown))), Is.EqualTo((true, 0)), "an empty preview after the result");
        Result();
        Preview(3);
        Assert.That((Icons(Reward), Icons(Shown)), Is.EqualTo((true, true)), "both lists");
        foreach (string name in ids.SelectMany(id => new[] { Reward + id, Shown + id }))
        {
            Assert.That(Rt.IsNullish(r.Host.Get(r.C.GetBinding(name), "itemCount")), Is.True, name + ": no count on the icon, the text has it");
            Assert.That(r.Model.ItemSlots[name].Flags, Is.EqualTo(0x20), name + ": the plain item tooltip");
        }
        r.C.Close();
        Assert.That(r.Model.ItemSlots.Keys.Where(k => k.StartsWith(Reward)), Is.Empty, "close releases both");
    }

    const string RewardBind = "ItemBreakDialog_", PreviewBind = "ItemBreakDialog_preview_";

    static int[] RewardIds(Rig r, int n)
    {
        int[] ids = Enumerable.Range(40100001, 400).Where(i => r.Model.Tables.Items.Get(i) != null).Take(n).ToArray();
        Assert.That(ids, Has.Length.EqualTo(n));
        return ids;
    }

    static void Ticks(Rig r, int n) { for (int i = 0; i < n; i++) r.Host.Player.Tick(); }

    /// <summary>The rows the list shows, by their slot's binding, and whether each has its item (the icon) in it.</summary>
    static string Rows(Rig r, string list)
    {
        var clip = r.Host.Child(list);
        int count = Rt.ToInt32(r.Host.Get(r.Host.Get(clip, "dataProvider"), "length"));
        var rows = new List<string>();
        for (int i = 0; i < count; i++)
        {
            var row = r.Host.Invoke(clip, "getRendererAt", i);
            if (Rt.IsNullish(row)) continue;
            var slot = r.Host.Get(row, "m_slot");
            bool icon = r.Host.Get(slot, "data") is { } d && !Rt.IsNullish(d) && !string.IsNullOrEmpty(Rt.ToString(r.Host.Get(d, "iconPath")));
            rows.Add(Rt.ToString(r.Host.Get(slot, "binding")) + (icon ? "+" : "-"));
        }
        return string.Join(",", rows);
    }

    static string All(string bind, IEnumerable<int> ids) => string.Join(",", ids.Select(i => bind + i + "+"));

    static void Result(Rig r, params int[] ids) =>
        r.M.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = ids.Select(i => new DismantleReward(i, 4)).ToArray() });
    static void Preview(Rig r, params int[] ids) =>
        r.M.OnPacket(new ItemDismantlePacket(5) { Previews = ids.Select(i => new DismantlePreview(i, 4, 4)).ToArray() });

    /// <summary>One dismantle as the server answers it: the item listed with its preview, the break, then the packets of
    /// <paramref name="order"/> (R the result, P the preview again, E the empty preview, F a refusal), with <paramref name="gap"/>
    /// frames between them. The result's rows are checked on the movie's own row clips.</summary>
    static void Dismantle(Rig r, long uid, string order, int gap, int[] ids, string step)
    {
        r.Add(uid); r.Put(uid, 0);
        Preview(r, ids);
        Ticks(r, 3);
        Assert.That(Rows(r, "m_resultPreview"), Is.EqualTo(All(PreviewBind, ids.Order())), step + ": the preview");
        r.C.ClickBreak();
        Assert.That(r.C.InProgress, Is.True, step);
        r.Inv.Remove(uid);
        foreach (char c in order)
        {
            if (c == 'R') Result(r, ids);
            else if (c == 'F') r.M.OnPacket(new ItemDismantlePacket(4) { Result = 3 });
            else Preview(r, c == 'E' ? Array.Empty<int>() : ids);
            Ticks(r, gap);
        }
        Ticks(r, 3);
    }

    /// <summary>The result keeps its icons in every order of the server's packets, at once or frames apart, while its rows come in and
    /// after, and again for a second dismantle of the same or of other items right after the first.</summary>
    [GameData]
    [Test, Combinatorial]
    public void TheResultKeepsItsIconsInEveryOrder([Values("R", "RE", "ER", "RP", "PR", "ERE", "RR", "FR", "FER")] string order, [Values(0, 1, 40)] int gap)
    {
        var r = new Rig(flash: true);
        int[] ids = RewardIds(r, 5), first = ids[..3], second = { ids[0], ids[3], ids[4] };
        Dismantle(r, 500, order, gap, first, "first");
        Assert.That(Rows(r, "m_resultTileCacheList"), Is.EqualTo(All(RewardBind, first)), "the first result");
        Ticks(r, 200);
        Assert.That(Rows(r, "m_resultTileCacheList"), Is.EqualTo(All(RewardBind, first)), "its rows all shown");

        foreach (var next in new[] { first, second })
        {
            r.Host.Invoke(r.Host.Entity, "resetBreak");     // the button on a result: the movie's own reset (onClickBreak)
            r.C.OnCallback("onResetBreak", Array.Empty<object>());
            Dismantle(r, 501, order, gap, next, "again");
            Assert.That(Rows(r, "m_resultTileCacheList"), Is.EqualTo(All(RewardBind, next)), "the next result");
            Assert.That(r.Model.ItemSlots.Keys.Count(k => k.StartsWith(RewardBind) && !k.StartsWith(PreviewBind)), Is.EqualTo(3), "no slot of an older result stays");
        }
    }

    /// <summary>Part of the list refused (mode 4 with the break running): the bag comes back with its preview's icons, the items stay
    /// listed, and the next try shows its result.</summary>
    [GameData]
    [Test]
    public void ARefusedBreakKeepsTheListAndThePreviewsIcons()
    {
        var r = new Rig(flash: true);
        int[] ids = RewardIds(r, 3);
        r.Add(500); r.Put(500, 0);
        Preview(r, ids);
        r.C.ClickBreak();
        Ticks(r, 2);
        r.M.OnPacket(new ItemDismantlePacket(4) { Result = 3 });
        Assert.That((r.C.InProgress, r.M.HasBreakItems), Is.EqualTo((false, true)));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Child("m_break"), "enabled")), Is.True, "the button works again");
        Preview(r, ids);
        Ticks(r, 3);
        Assert.That(Rows(r, "m_resultPreview"), Is.EqualTo(All(PreviewBind, ids)));
        r.C.ClickBreak();
        Result(r, ids);
        Ticks(r, 3);
        Assert.That(Rows(r, "m_resultTileCacheList"), Is.EqualTo(All(RewardBind, ids)));
    }

    /// <summary>FUN_140532ab0 -> vfunc_86 (@0x1419a2dd0) -> IsItemBagVisible (@0x1419a1660): while the result covers the bag, a
    /// right-click in the inventory and the bundle button list nothing (they went to a list the player could not see); after the
    /// movie's reset they do again.</summary>
    [GameData]
    [Test]
    public void NothingIsListedWhileTheResultCoversTheBag()
    {
        var r = new Rig();
        r.Add(5); r.Put(5, 0);
        r.C.ClickBreak();
        Result(r, RewardIds(r, 1));
        r.Sent.Clear();
        r.C.AddFromInventory(r.Add(6));
        r.C.OnCallback("OnBundleRegister", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty);
        r.Host.Invoke(r.Host.Entity, "resetBreak");
        r.C.AddFromInventory(r.Inv[6]);
        r.C.OnCallback("OnBundleRegister", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.AddItem(6, 1, -1)), Hex(ItemDismantleRequest.Options(0, 1)) }));
    }

    /// <summary>A valuable item the server lists late, with the break's animation already running or the weaker question still open,
    /// is not broken without its own question.</summary>
    [GameData]
    [TestCase(3, 4)]
    [TestCase(3, 6)]
    [TestCase(4, 5)]
    [TestCase(5, 6)]
    public void AnItemListedLateIsNotBrokenWithoutItsQuestion(int asked, int late)
    {
        foreach (bool donation in new[] { false, true })
        foreach (bool whileAsking in new[] { false, true })
        {
            if (whileAsking && asked == 3) continue;        // nothing is asked for 3 and below
            var r = new Rig(donation);
            r.Add(5, asked); r.Put(5, 0);
            r.C.ClickBreak();
            r.Add(6, late);
            if (whileAsking) r.Put(6, 1);
            if (asked > 3) r.Boxes.Single().Callback(0, r.Boxes.Single());
            if (!whileAsking) r.Put(6, 1);
            r.Sent.Clear();
            r.C.OnCallback("onSendBreak", Array.Empty<object>());
            Assert.That((r.Sent.Count, r.C.InProgress), Is.EqualTo((0, false)), $"donation {donation}, while asking {whileAsking}");
            Assert.That(r.Boxes, Has.Count.EqualTo(asked > 3 ? 2 : 1), "the question for the new item");
            var box = r.Boxes[^1];
            Assert.That(box.Type, Is.EqualTo(late == 4 ? ItemBreakDialogController.CommonBoxType : ItemBreakDialogController.LegendaryBoxType));
            box.Callback(0, box);
            r.C.OnCallback("onSendBreak", Array.Empty<object>());
            Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.Start()) }), "asked: one start");
        }
    }

    /// <summary>The start is sent for a running break of the open window only: not by a second answer, nor after a refusal or the close.</summary>
    [GameData]
    [Test]
    public void TheStartIsSentOnlyWhileABreakRuns()
    {
        var r = new Rig();
        r.Add(5, 4); r.Put(5, 0);
        r.C.ClickBreak(); r.C.ClickBreak();
        foreach (var box in r.Boxes.ToArray()) box.Callback(0, box);
        Assert.That(r.Sounds.Count(x => x == "Extract_Progress"), Is.EqualTo(1), "one break runs");
        r.M.OnPacket(new ItemDismantlePacket(4) { Result = 5 });
        r.Sent.Clear();
        r.C.OnCallback("onSendBreak", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty, "after the refusal");
        r.C.ClickBreak();
        r.Boxes[^1].Callback(0, r.Boxes[^1]);
        r.C.Close();
        r.Sent.Clear();
        r.C.OnCallback("onSendBreak", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty, "after the close");
    }

    /// <summary>The donation movie hides its button for the break and has no reset of its own: a refused donation gives it back.</summary>
    [GameData]
    [Test]
    public void ARefusedDonationCanBeTriedAgain()
    {
        var r = new Rig(true);
        r.Add(5); r.Put(5, 0);
        r.C.ClickBreak();
        object Button(string p) => r.Host.Get(r.Host.Child("m_break"), p);
        Assert.That(Rt.ToBoolean(Button("visible")), Is.False, "hidden while it runs");
        r.M.OnPacket(new ItemDismantlePacket(4) { Result = 3 });
        Ticks(r, 3);
        Assert.That((Rt.ToBoolean(Button("visible")), Rt.ToBoolean(Button("enabled"))), Is.EqualTo((true, true)));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Child("m_itemBag"), "mouseEnabled")), Is.True);
        Assert.That(r.Sounds.Count(x => x == "Extract_End"), Is.EqualTo(0));
        r.C.ClickBreak();
        r.Sent.Clear();
        r.C.OnCallback("onSendBreak", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.Start()) }));
    }

    /// <summary>One press, one sound each: the button's own click is the movie's, the start and the end of the break the window's.</summary>
    [GameData]
    [TestCase(false)]
    [TestCase(true)]
    public void ABreakPlaysItsStartAndItsEndOnce(bool donation)
    {
        var r = new Rig(donation);
        r.Add(5); r.Put(5, 0);
        Assert.That(r.Sounds, Is.EqualTo(new[] { "Extract_ItemChoice" }));
        r.Sounds.Clear();
        r.C.ClickBreak();
        Assert.That(r.Sounds, Is.EqualTo(new[] { "Extract_Progress" }));
        r.M.OnPacket(new ItemDismantlePacket(3) { Type = (byte)(donation ? 2 : 1), Rewards = Array.Empty<DismantleReward>() });
        r.M.OnPacket(new ItemDismantlePacket(5) { Previews = Array.Empty<DismantlePreview>() });
        Ticks(r, 60);
        Assert.That(r.Sounds, Is.EqualTo(new[] { "Extract_Progress", "Extract_End" }));
    }

    /// <summary>BindPreviewItem (@0x1419a4aa0) sets no count and gives no binding to an item without data; BindRewardItem sets the amount.</summary>
    [GameData]
    [Test]
    public void ThePreviewsItemHasNoAmountAndAnUnknownItemNoBinding()
    {
        var r = new Rig();
        int id = Enumerable.Range(40100001, 400).First(i => r.Model.Tables.Items.Get(i) is { SlotMax: >= 7 });
        const int unknown = 99999999;
        Assert.That(r.Model.Tables.Items.Get(unknown), Is.Null);
        r.M.OnPacket(new ItemDismantlePacket(5) { Previews = new[] { new DismantlePreview(id, 7, 9), new DismantlePreview(unknown, 1, 1) } });
        Assert.That(r.Model.ItemSlots[PreviewBind + id].Item.Count, Is.EqualTo(1));
        Ticks(r, 3);
        Assert.That(Rows(r, "m_resultPreview"), Is.EqualTo(PreviewBind + id + "+,-"));
        r.M.OnPacket(new ItemDismantlePacket(3) { Type = 1, Rewards = new[] { new DismantleReward(id, 7) } });
        Assert.That(r.Model.ItemSlots[RewardBind + id].Item.Count, Is.EqualTo(7));
    }

    [GameData]
    [Test]
    public void PreviewSkipsEmptyRangesAndBindsPerItem()
    {
        var r = new Rig();
        int id = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.First(i => !string.IsNullOrEmpty(r.Model.Tables.ItemName(i)));
        r.M.OnPacket(new ItemDismantlePacket(5) { Previews = new[] { new DismantlePreview(id, 1, 3), new DismantlePreview(id + 1, 0, 0) } });
        Assert.That(r.Model.ItemSlots.Keys.Where(k => k.StartsWith("ItemBreakDialog_preview_")).Count(), Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void BundleRegisterSendsTheTypeAndRankOnlyWhenIdle()
    {
        var r = new Rig();
        r.C.OnCallback("OnBundleType", new object[] { 6 });
        r.C.OnCallback("OnBundleRank", new object[] { 4 });
        r.Sent.Clear();
        r.C.OnCallback("OnBundleRegister", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.Options(6, 4))));
        r.C.StartBreak();
        r.Sent.Clear();
        r.C.OnCallback("OnBundleRegister", Array.Empty<object>());
        Assert.That(r.Sent, Is.Empty);
    }

    /// <summary>UIItemBreakDialog's ctor (uiinventorydialog.cpp:2535-2536): type 0, rank 1. Registering without touching the
    /// dropdowns sends the row they show, not one rank higher.</summary>
    [GameData]
    [Test]
    public void AnUntouchedBundleSendsTheRowsItShows()
    {
        var r = new Rig();
        int type = Rt.ToInt32(r.Host.Get(r.Host.Child("m_bundleTypeDropdown"), "selectedIndex"));
        int rank = Rt.ToInt32(r.Host.Get(r.Host.Child("m_bundleRankDropdown"), "selectedIndex"));
        Assert.That((type, rank), Is.EqualTo((0, 0)), "equipment, the first rank row");
        r.Sent.Clear();
        r.C.OnCallback("OnBundleRegister", Array.Empty<object>());
        Assert.That(r.Sent.Select(Hex), Is.EqualTo(new[] { Hex(ItemDismantleRequest.Options(0, 1)) }));
    }

    [GameData]
    [Test]
    public void DonationDoesNotTakeTheBundleCallbacks()
    {
        var r = new Rig(true);
        Assert.That(r.C.OnCallback("OnBundleRegister", Array.Empty<object>()), Is.False);
    }

    /// <summary>UIItemBreakDialog::vfunc_85 (uiinventorydialog.cpp:2663): the row is scrolled to as it is (SetScrollPosition(nRow)) when it is
    /// above the top row or below the 3 shown, else the position stays; a reset goes to max(last row - 2, 0).</summary>
    [Test]
    public void ScrollTargetFollowsTheClientRule()
    {
        Assert.That(ItemBreakDialogController.ScrollTarget(true, 0, 44, 0), Is.EqualTo(6));
        Assert.That(ItemBreakDialogController.ScrollTarget(true, 0, 4, 0), Is.EqualTo(0));
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 25, 99, 0), Is.EqualTo(5), "below the 3 rows: the row itself");
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 5, 99, 3), Is.EqualTo(1), "above the top");
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 12, 99, 1), Is.EqualTo(1), "row 2 is in rows 1..3: unchanged");
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 14, 99, 0), Is.EqualTo(0), "row 2 is the last of rows 0..2: unchanged");
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 15, 99, 0), Is.EqualTo(3), "row 3 is the first below rows 0..2");
        Assert.That(ItemBreakDialogController.ScrollTarget(false, 990, 44, 0), Is.EqualTo(8), "clamped to the last row");
    }

    int Scroll(Rig r) => Rt.ToInt32(r.Host.Get(r.Host.Get(r.Host.Child("m_itemBag"), "instance"), "scrollPosition"));

    static (double X, double Y) At(Rig r) =>
        (Rt.ToNumber(r.Host.Get(r.Host.Entity, "x")), Rt.ToNumber(r.Host.Get(r.Host.Entity, "y")));

    static void MoveTo(Rig r, double x, double y) { r.Host.Set(r.Host.Entity, "x", x); r.Host.Set(r.Host.Entity, "y", y); }

    /// <summary>UIItemBreakBase::vfunc_43 (@0x1419a1bb0) and vfunc_66 (@0x1419a1a80): the dialog left of the open inventory (its x
    /// minus this width, its y); the inventory closed, the "openWindowPos" message and no move.</summary>
    [GameData]
    [TestCase(false), TestCase(true)]
    public void TheDialogDocksLeftOfTheOpenInventoryAndAsksForItWhenItIsClosed(bool donation)
    {
        var r = new Rig(donation);
        var inv = new Rig();                                // any loaded window stands in for the inventory
        MoveTo(inv, 700, 90);
        MoveTo(r, 300, 200);
        var asked = new List<int>();
        r.C.InventoryWindowPos += asked.Add;

        r.C.OpenInventory = () => null;
        r.C.Layout(1280, 720);
        r.C.PlaceBesideInventory();
        Assert.That(asked, Is.EqualTo(new[] { r.C.Id }), "vfunc_66 with the inventory closed sends openWindowPos with the dialog's id");

        asked.Clear();
        r.C.OpenInventory = () => inv.C;
        MoveTo(r, 300, 200);
        r.C.PlaceBesideInventory();
        Assert.That(asked, Is.Empty, "the inventory is open: no message");
        r.C.Layout(1280, 720);
        double width = Math.Ceiling(Rt.ToNumber(r.Host.Get(r.Host.Entity, "width")));
        Assert.That(width, Is.GreaterThan(0));
        for (int i = 0; i < 60; i++) r.Host.Player.Tick();   // the opening comes to rest where the dialog was docked
        var (x, y) = At(r);
        Assert.That(x, Is.EqualTo(700 - width).Within(0.01));
        Assert.That(y, Is.EqualTo(90).Within(0.01));
    }

    /// <summary>A staged item below the 3 rows the bag shows scrolls the bag to its row (vfunc_85(false, index) from OnBagSlotChanged);
    /// one in the shown rows leaves it; one above scrolls back; the bag shows the top rows again after a break (RefreshActiveDialog).</summary>
    [GameData]
    [Test]
    public void TheBagScrollsToAStagedItemOutsideItsRowsAndBackAfterABreak()
    {
        var r = new Rig();
        r.Add(500); r.Add(501); r.Add(502);
        Assert.That(Scroll(r), Is.EqualTo(0));
        r.Put(500, 27);     // row 5
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(Scroll(r), Is.EqualTo(5), "below the shown rows");
        r.Put(501, 26);     // row 5 again, shown
        Assert.That(Scroll(r), Is.EqualTo(5), "shown: unchanged");
        r.Put(502, 2);      // row 0, above
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(Scroll(r), Is.EqualTo(0), "above the top row");
        r.Put(500, 52);     // row 10
        Assert.That(Scroll(r), Is.EqualTo(10), "row 10, below the shown rows");
        r.M.OnPacket(new ItemDismantlePacket(3) { Type = 1 });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(Scroll(r), Is.EqualTo(0), "after the break nothing is staged: the top rows");
        Assert.That(r.M.HasBreakItems, Is.False);
    }

    /// <summary>UIItemBreakDonationDialog::vfunc_85 (@0x1419a5030) is empty: a staged item below the shown rows leaves the donation
    /// bag where it is, and m_break is not touched.</summary>
    [GameData]
    [Test]
    public void TheDonationBagDoesNotScroll()
    {
        var r = new Rig(true);
        r.Add(500);
        r.Put(500, 27);     // row 5
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.M.HasBreakItems, Is.True);
        Assert.That(Scroll(r), Is.EqualTo(0));
    }

    [GameData]
    [Test]
    public void DroppedOnInventoryReplacesOrRemoves()
    {
        var r = new Rig();
        var a = r.Add(5); a.Slot = 7; r.Put(5, 2);
        var b = r.Add(6);
        r.Sent.Clear();
        r.C.DroppedOnInventory(5, b);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.AddItem(6, 1, 7))));
        r.Sent.Clear();
        r.C.DroppedOnInventory(5, null);
        Assert.That(r.Sent.Select(Hex).Single(), Is.EqualTo(Hex(ItemDismantleRequest.RemoveItem(5))));
    }

    [GameData]
    [Test]
    public void IdleTickAllocatesNothing()
    {
        // the controller's per-frame Tick (vfunc_15, HudScene.cs): RemoveMissingItems over the listed items, no Item built
        var r = new Rig();
        r.Add(5); r.Put(5, 0);
        for (int i = 0; i < 5000; i++) r.C.Tick();     // past the tiered JIT's call counting
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100_000; i++) r.C.Tick(); }), Is.LessThan(512));
    }

    /// <summary>The rank dropdown's rows: the rank's name and GetStringByKey("s_itembreak_rank_or_below") (uiinventorydialog.cpp:2609),
    /// the common table's text; no row shows a "$s_" key.</summary>
    [GameData]
    [Test]
    public void RankRowsTakeTheOrBelowTextFromTheCommonTable()
    {
        var r = new Rig(flash: true);
        string below = r.Model.Tables.Common("s_itembreak_rank_or_below");
        Assert.That(below, Is.Not.Null.And.Not.Empty, "the data's common row");
        var dp = r.Host.Get(r.Host.Child("m_bundleRankDropdown"), "dataProvider");
        int n = (int)Rt.ToNumber(r.Host.Get(dp, "length"));
        var labels = Enumerable.Range(0, n).Select(i => Rt.ToString(r.Host.Get(r.Host.Invoke(dp, "requestItemAt", i), "label"))).ToList();
        TestContext.WriteLine(string.Join(" | ", labels));
        var want = Enumerable.Range(1, 6).Select(k => r.Model.Tables.Common("s_word_rank_" + k.ToString("00")) + " " + below);
        Assert.That(labels, Is.EqualTo(want));
        Assert.That(labels.Any(l => l.Contains("s_itembreak")), Is.False);
    }

    /// <summary>The result and preview rows' text: FUN_14028dfa0 of the common table's "s_itembreak_preview_static" /
    /// "s_itembreak_preview_random" (uiinventorydialog.cpp:2736, :2878-2880).</summary>
    [GameData]
    [Test]
    public void ResultAndPreviewRowsFormatTheCommonTablesText()
    {
        var r = new Rig(flash: true);
        int id = new[] { 20000001, 20000002, 30000001, 11300001, 12000001 }.First(i => !string.IsNullOrEmpty(r.Model.Tables.ItemName(i)));
        string name = r.Model.Tables.ItemName(id);
        string fixedText = r.Model.Tables.Common("s_itembreak_preview_static"), random = r.Model.Tables.Common("s_itembreak_preview_random");
        Assert.That((fixedText, random), Is.Not.EqualTo((null as string, null as string)));
        Assert.That(r.C.RowText(id, 3, 3), Is.EqualTo(ClientFormat.Format(fixedText ?? "", name, 3u)));
        Assert.That(r.C.RowText(id, 1, 4), Is.EqualTo(ClientFormat.Format(random ?? "", name, 1u, 4u)));
        Assert.That(r.C.RowText(id, 1, 4), Does.Not.Contain("s_itembreak"));
    }

    /// <summary>OnItemDismantlePacket plays "Extract_ItemChoice" once for an added item (mode 1, itembreakmanager.cpp:379) and once for
    /// a whole list (mode 6, :405). The open dialog passed the manager's sound on to its own as well, so each played twice at once.</summary>
    [GameData]
    [TestCase(1, false)]
    [TestCase(6, false)]
    [TestCase(1, true)]
    [TestCase(6, true)]
    public void AnAddedItemPlaysItsSoundOnce(int mode, bool donation)
    {
        var r = new Rig(donation);
        r.Add(5); r.Add(6);
        r.Sounds.Clear();
        r.M.OnPacket(new ItemDismantlePacket((byte)mode) { Uid = 5, Slots = mode == 1
            ? new[] { new DismantleSlot(0, 5, 1) } : new[] { new DismantleSlot(0, 5, 1), new DismantleSlot(1, 6, 1) } });
        Assert.That(r.M.Contains(5), Is.True);
        Assert.That(r.Sounds, Is.EqualTo(new[] { "Extract_ItemChoice" }));
    }

    /// <summary>The dialog's and the manager's sounds are the client's system sound keys (s_strExtractProgress "Extract_Progress",
    /// s_strExtractEnd "Extract_End", uiinventorydialog.cpp:475-476; "Extract_ItemChoice"), each a row of table/systemsound.xml.</summary>
    [GameData]
    [Test]
    public void SoundsAreSystemSoundKeys()
    {
        var r = new Rig();
        r.Add(5); r.Put(5, 0);
        r.C.StartBreak();
        r.C.EndBreak();
        var keys = System.Xml.Linq.XDocument.Load(new MemoryStream(packs.Read("Xml", "table/systemsound.xml"))).Root.Elements()
            .Select(e => (string)e.Attribute("key")).Where(k => k != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.That(r.Sounds, Is.SupersetOf(new[] { "Extract_Progress", "Extract_End" }));
        foreach (var k in r.Sounds.Append("Extract_ItemChoice").Append(InventoryController.GenderWarningSound))
            Assert.That(keys, Does.Contain(k), k);
    }

    [GameData]
    [Test]
    public void PreviewKeyOnBreakSlotInvokesPreviewItemInsteadOfStubButton()
    {
        var r = new Rig();
        var item = r.Add(5); r.Put(5, 0);
        Item previewed = null;
        r.C.ActionKeyDown = k => k == 0x49406;
        r.C.PreviewItem = it => previewed = it;
        Assert.That(r.C.OnCallback("notifySlotUse", new object[] { r.C.SlotName(0), 1 }), Is.True);
        Assert.That(previewed?.Uid, Is.EqualTo(item.Uid));
    }

    /// <summary>
    /// FUN_1409e4950 (@0x1409e4950, astooltip.cpp:5272): a rarity-5+ level-50+ item with only a high-roll special ability
    /// (stat = -1, special = kv.Key) produces non-null <see cref="ItemBreakManager.HighSaOptionText"/> and opens the high-SA
    /// confirm box without sending dismantle mode 1. KMS-only because GMS2 variation files have no highStat
    /// (companion: Gms2ItemFileTests.TheGms2RangeIsTheSlotTablesBandTimesTheFactor).
    /// </summary>
    [GameData("kms")]
    [Test]
    public void HighRollSpecialAbilityShowsHighSaConfirmBoxWithoutSendingModeOne()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no level 50+ item with a high-roll special ability for it");
        var r = new Rig();
        var opts = r.Model.Tables.ItemOptions;
        ItemData chosen = null;
        int chosenSpecial = 0, chosenVal = 0;
        foreach (int id in new[] { 11300073, 11400073, 11500073, 11600073, 11700073, 15000073, 13200073, 11800073, 11900073, 12000073, 12100073, 12200073 })
        {
            var d = r.Model.Tables.Items.Get(id);
            if (d == null || d.LevelLimit < 50) continue;
            for (int sp = 1; sp <= 80; sp++)
            {
                var range = opts.RandomOptionRange(d, 2, -1, sp);
                if (range.Last <= 0) continue;
                int v = range.Last;
                if (opts.IsHighRoll(d, -1, sp, v) && !opts.IsHighRoll(d, 0, sp, v))
                {
                    chosen = d; chosenSpecial = sp; chosenVal = v; break;
                }
            }
            if (chosen != null) break;
        }
        Assert.That(chosen, Is.Not.Null, "KMS data must contain a level-50+ item with a high-roll special ability that stat=0 misses");

        var it = Item.Create(chosen, 5);
        it.Uid = 9901; it.Count = 1; it.Rarity = 5;
        it.Record = new EquipItem { Uid = 9901, Id = chosen.Id, Rarity = 5 };
        it.Record.Options.Special[2][chosenSpecial] = chosenVal;
        r.Inv[9901] = it;
        r.M.HasIngredients = _ => true;
        r.M.HighSaOption = item => ItemBreakManager.HighSaOptionText(item, r.Model);

        string text = ItemBreakManager.HighSaOptionText(it, r.Model);
        Assert.That(text, Is.Not.Null.And.Not.Empty, "high-roll special ability must be detected with stat = -1");

        r.Sent.Clear();
        r.Boxes.Clear();
        Assert.That(r.M.TryAddItem(it, 0), Is.EqualTo(1));
        Assert.That(r.Boxes.Count, Is.EqualTo(1));
        Assert.That(r.Boxes[0].Type, Is.EqualTo(ItemBreakManager.HighSaBoxType));
        Assert.That(r.Sent, Is.Empty, "must ask to confirm instead of sending dismantle mode 1");
    }
}
