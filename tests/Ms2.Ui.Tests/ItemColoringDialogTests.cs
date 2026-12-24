using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;
using Maple2.PacketLib.Tools;

namespace Ms2.Ui.Tests;

/// <summary>The item colour dialog (uiitemcoloringdialog, UIItemColoringDialog @0x1419ac680 and friends; needs MS2_DATA): the page gate,
/// the result boxes of mode 8, the basket, the pay check and the 0x16 send, the flow and the talk open. Texts are not compared.</summary>
[DataFixture]
public class ItemColoringDialogTests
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

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    sealed class Cust : IItemColoringCustomize
    {
        public bool HasEditItem { get; set; } = true;
        public long EditItemUid { get; set; } = 900;
        public int EditItemId { get; set; } = 11100000;
        public int EditItemRarity { get; set; } = 1;
        public bool HasChanges { get; set; }
        public bool IsEditItemColorChanged { get; set; }
        public bool IsDragging { get; set; }
        public List<string> Calls = new();
        public void SelectUid(long uid) => Calls.Add("select" + uid);
        public void RestoreUid(long uid) => Calls.Add("restore" + uid);
        public void ApplyPalette(uint palette, uint color) => Calls.Add("palette");
        public void SetColors(int palette, int color) => Calls.Add("colors");
        public void ResetEdit() => Calls.Add("reset");
        public void RestoreAll() => Calls.Add("restoreAll");
        public int Updates, Stops;
        public bool DragAfterUpdate;
        public void UpdateEditItems() { Updates++; if (DragAfterUpdate) IsDragging = true; }
        public void StopDrag() => Stops++;
        public BeautyColorItem GetModifiedAndSelect(long uid) => new(false, false, uid, 11100000, _ => { });
        public bool TryGetEditSlotColor(out uint palette, out uint color) { palette = color = 0; return false; }
    }

    sealed class Rig
    {
        public ItemColoringDialogController C = new();
        public Cust Cu = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public int NotEnoughCalls, Closed;
        public readonly UiModel Model;
        public long Money { get => Model.Player.Mesos; set => Model.Player.Mesos = value; }

        public Rig(bool load = true)
        {
            Packs();
            var model = Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            C.Customize = Cu;
            C.Send = Sent.Add;
            C.ShowData = Boxes.Add;
            C.NotEnough = _ => NotEnoughCalls++;
            C.FeePriceText = (f, a) => "p" + a;
            C.ItemName = id => "item" + id;
            C.Closed += () => Closed++;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Money = 100_000;
            var host = new UiHost(p, C, model);
            if (load) { Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors)); for (int i = 0; i < 10; i++) p.Tick(); }
        }

        public static BeautyColoringPacket Open(int category = 5, int kind = 3, int shopId = 7) => new(1)
        {
            Kind = kind,
            Shop = new BeautyShopData(shopId, category, 0, false, 0, 0, false, new BeautyPayment(0, 0, 5000, ""), new BeautyPayment(0, 0, 700, "")),
        };
    }

    [GameData]
    [Test] public void TheShopMustBeCategory5AndKind3() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(category: 1));
        Assert.That(r.C.BuildPage(), Is.False);
        r.C.OnPacket(Rig.Open(kind: 2));
        Assert.That(r.C.BuildPage(), Is.False);
        r.C.OnPacket(Rig.Open(shopId: 0));
        Assert.That(r.C.BuildPage(), Is.False);
        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.BuildPage(), Is.True);
        Assert.That(r.C.GetPricePerItem(), Is.EqualTo(700u));
    }

    /// <summary>vfunc_15 (@0x1419ac940, uiitemcoloringdialog.cpp:347-361): the camera first, then the drag, so the camera window is
    /// off from the next frame on.</summary>
    [GameData]
    [Test] public void TheFrameRunsTheDragAfterTheCameraAndTheCloseEndsIt() {
        var r = new Rig();
        var cam = new List<bool>();
        r.C.CameraEnable = cam.Add;
        r.Cu.DragAfterUpdate = true;
        r.C.Tick();
        r.C.Tick();
        Assert.That((r.Cu.Updates, cam[0], cam[1]), Is.EqualTo((2, true, false)));
        r.C.Close();
        Assert.That(r.Cu.Stops, Is.GreaterThan(0));
    }

    [GameData]
    [Test] public void Mode8NotEnoughShowsTheFeeMessageAndNoBox() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.OnPacket(new BeautyColoringPacket(8) { Result = BeautyResult.NotEnough });
        Assert.That((r.NotEnoughCalls, r.Boxes.Count), Is.EqualTo((1, 0)));
        Assert.That(r.Cu.Calls, Does.Contain("restoreAll"));
    }

    [GameData]
    [Test] public void Mode8OtherResultShowsABoxAndLeavesWithTheEditRestored() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddPendingRequests(1);
        r.C.OnPacket(new BeautyColoringPacket(8) { Result = 5 });
        Assert.That(r.Boxes.Count, Is.EqualTo(1));
        Assert.That((r.C.Pending, r.C.Dyeing), Is.EqualTo((0, false)));
        Assert.That(r.Cu.Calls, Does.Contain("restoreAll"));
    }

    [GameData]
    [Test] public void Mode8OkOnlyShowsTheBoxAndKeepsTheEdit() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.OnPacket(new BeautyColoringPacket(8) { Result = 0 });
        Assert.That(r.Boxes.Count, Is.EqualTo(1));
        Assert.That(r.Cu.Calls, Does.Not.Contain("restoreAll"));
    }

    [GameData]
    [Test] public void OnlyTheEditItemOfTheAskedIdJoinsTheBasket() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.AddCurrentItemToBasket(1), Is.Null);
        Assert.That(r.C.Basket, Is.Empty);
        Assert.That(r.C.AddCurrentItemToBasket(11100000), Is.Not.Null);
        Assert.That(r.C.Basket.Count, Is.EqualTo(1));
        Assert.That(r.Cu.Calls, Does.Contain("reset"));
        Assert.That(r.C.GetTotalPrice(), Is.EqualTo(700));
        Assert.That(r.C.RemoveBasketItem(11100000), Is.Not.Null);
        Assert.That(r.C.Basket, Is.Empty);
    }

    [GameData]
    [Test] public void AnEmptyBasketSendsNothing() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.TryPay(), Is.True);
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test] public void ABasketThatCannotBePaidSendsNothingAndShowsNotEnough() {
        var r = new Rig { Money = 100 };
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.TryPay(), Is.False);
        Assert.That((r.Sent.Count, r.NotEnoughCalls), Is.EqualTo((0, 1)));
    }

    // FUN_141349ef0 (uiitemcoloringdialog.cpp:1166) is the money held, not the money left: a purse that covers the basket exactly pays.
    [GameData]
    [Test] public void APurseThatCoversTheBasketExactlyPays() {
        var r = new Rig { Money = 700 };
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.CanPayBasket(out _), Is.True);
        Assert.That(r.C.TryPay(), Is.True);
        Assert.That((r.Sent.Count, r.NotEnoughCalls), Is.EqualTo((1, 0)));
    }

    // The basket goes out as one request and a refusal answers all of it (uiitemcoloringdialog.cpp:852-860).
    [GameData]
    [Test] public void ARefusedBasketOfTwoCanBePaidAgain([Values(BeautyResult.NotEnough, 5)] int result) {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        (r.Cu.EditItemUid, r.Cu.EditItemId) = (901, 11200000);
        r.C.AddCurrentItemToBasket(11200000);
        Assert.That(r.C.Basket.Count, Is.EqualTo(2));
        r.C.TryPay();
        r.C.TryPay();
        Assert.That((r.Sent.Count, r.C.Pending), Is.EqualTo((1, 2)), "a second click while the request is out pays nothing");

        r.C.OnPacket(new BeautyColoringPacket(8) { Result = result });
        Assert.That((r.C.Pending, r.C.Dyeing, r.C.InputLocked), Is.EqualTo((0, false, false)));
        Assert.That((r.C.Basket.Count, r.Money, r.Sent.Count), Is.EqualTo((2, 100_000L, 1)), "the refusal changes and sends nothing");

        r.C.TryPay();
        Assert.That((r.Sent.Count, r.C.Pending), Is.EqualTo((2, 2)), "buy works again without a reopen");
        Assert.That(Bytes(r.Sent[1]), Is.EqualTo(Bytes(r.Sent[0])));
    }

    [GameData]
    [Test] public void WithoutAShopTheBasketCannotBePaid() {
        var r = new Rig();
        Assert.That(r.C.CanPayBasket(out _), Is.False);
    }

    [GameData]
    [Test] public void APurseOneShortOfTheBasketDoesNotPay() {
        var r = new Rig { Money = 699 };
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.CanPayBasket(out _), Is.False);
    }

    [GameData]
    [Test] public void TheHeldAmountFollowsThePaymentsCurrency() {
        var r = new Rig { Money = 5 };
        r.Model.Player.Tokens[4] = 11;
        r.C.ItemCount = id => id == 0 ? 22 : 99;
        r.C.GuildFund = () => 33;
        // shop currency kinds 0 mesos, 1 item (the item id is 0), 2 token 4, 10 red merat (FUN_1403baee0 -> 1, 2, 4, 9)
        Assert.That(new[] { 0, 1, 2 }.Select(k => r.C.CurrencyHeld(new BeautyPayment(k, 77, 1, ""), 1)), Is.EqualTo(new long[] { 5, 22, 11 }));
        Assert.That(r.C.CurrencyHeld(new BeautyPayment(99, 0, 1, ""), 1), Is.EqualTo(0), "an unknown kind holds nothing");
    }

    [GameData]
    [Test] public void APaidBasketSendsMode0x16WithItsItems() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.TryPay(), Is.True);
        Assert.That(r.Sent.Count, Is.EqualTo(1));
        var req = (BeautyColoringRequest)r.Sent[0];
        Assert.That(req.Items.Length, Is.EqualTo(1));
        Assert.That(Bytes(req)[0], Is.EqualTo(0x16));
        Assert.That(r.C.Dyeing, Is.True);
    }

    [GameData]
    [Test] public void TheSaveAnswerStaysUnsentWithoutAnAnsweredBill() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.OpenBill(), Is.False, "no bill dialog is set");
        Assert.That(r.Sent, Is.Empty);
    }

    [Test] [GameData] public void TheFlowStaysShutWithoutACustomize() {
        Packs();
        var flow = new ItemColoringFlow { CreateController = () => new ItemColoringDialogController() };
        Assert.That(flow.Open(), Is.False);
        Assert.That(flow.IsOpen, Is.False);
    }

    [Test] [GameData] public void TheRouterGivesTheBodyToTheOpenColoringDialog() {
        Packs();
        var cu = new Cust();
        ItemColoringDialogController made = null;
        var flow = new ItemColoringFlow { CreateCustomize = () => cu, CreateController = () => made = new ItemColoringDialogController() };
        Assert.That(flow.Open(), Is.True);
        var w = new ByteWriter(); w.WriteByte(1); w.WriteByte(3);
        w.WriteInt(11); w.WriteInt(5); w.WriteInt(5); w.WriteByte(1); w.WriteInt(6); w.WriteInt(7); w.WriteBool(false);
        for (int i = 0; i < 2; i++) { w.WriteByte(1); w.WriteInt(0); w.WriteInt(700); w.WriteShort(0); }
        BeautyPacketRouter.Route(w.Buffer[..w.Length], new BeautyShopFlow(), new BeautyStyleFlow(), _ => { }, flow);
        Assert.That((made.Kind, made.Shop.ShopId), Is.EqualTo((3, 11)));
    }

    [Test] [GameData] public void TheTalkCommandOpensTheItemColourDialog() {
        Packs();
        var flow = new ItemColoringFlow { CreateCustomize = () => new Cust(), CreateController = () => new ItemColoringDialogController() };
        int ended = 0;
        var talk = new BeautyTalkCommand { Coloring = flow, TalkNpcId = () => 5, EndTalk = () => ended++, Send = _ => { } };
        Assert.That(talk.Run(BeautyTalkCommand.ShopDialog, "itemColor"), Is.True);
        Assert.That((flow.IsOpen, ended), Is.EqualTo((true, 1)));
    }

    [GameData]
    [Test] public void OnChangeItemSkipsTheFirstStringThenReadsUidAndIndex() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { "skipped", "777", 3 }), Is.True);
        Assert.That((r.C.SelectedIndex, r.Cu.Calls), Is.EqualTo((3, new List<string> { "restore900", "select777" })));
    }

    [GameData]
    [Test] public void OnChangeItemNeedsThreeArguments() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.OnCallback("OnChangeItem", new object[] { "777", 3 });
        Assert.That((r.C.SelectedIndex, r.Cu.Calls), Is.EqualTo((-1, new List<string>())));
    }

    [GameData]
    [Test] public void ADoubleClickPaysOnceAndTheMovieWaitsForTheAnswer() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        Assert.That(r.C.InputLocked, Is.False);
        r.C.TryPay();
        r.C.TryPay();
        r.C.SendBasket();
        Assert.That((r.Sent.Count, r.C.Pending, r.C.InputLocked), Is.EqualTo((1, 1, true)));
        r.C.OnDyeApplied();
        Assert.That(r.C.InputLocked, Is.False);
    }

    [GameData]
    [Test] public void LeavingClosesTheFlow() {
        var r = new Rig();
        var flow = new ItemColoringFlow { CreateCustomize = () => r.Cu, CreateController = () => r.C };
        Assert.That(flow.Open(), Is.True);
        r.C.Leave();
        Assert.That((r.C.Closing, flow.IsOpen, r.Closed), Is.EqualTo((true, false, 1)));
    }

    [GameData]
    [Test] public void TheItemEventAfterTheSendEndsThePendingAndUnlocksTheMovie() {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.AddCurrentItemToBasket(11100000);
        r.C.TryPay();
        Assert.That((r.C.Pending, r.C.InputLocked), Is.EqualTo((1, true)));
        r.C.OnItemDyed(11100000);
        Assert.That((r.C.Pending, r.C.InputLocked, r.C.Basket.Count), Is.EqualTo((0, false, 0)));
    }

    /// <summary>The ctor's SetFlag(0, 1) (uiitemcoloringdialog.cpp:257) and vfunc_13 (:336): always on, so the field Esc's
    /// open-dialog test and close-all pass it; Esc asks RequestClose and is taken.</summary>
    [GameData]
    [Test] public void EscAsksTheCloseAndTheFieldWalksPassTheDialog()
    {
        var r = new Rig();
        int left = 0;
        r.C.Left += () => left++;
        r.C.OnPacket(Rig.Open());
        UiController[] registry = { r.C };
        Assert.That(r.C.AlwaysOn, Is.True);
        Assert.That(DialogGates.AnyClosable(registry), Is.False);
        DialogGates.CloseAll(registry);
        Assert.That(r.C.IsClosed, Is.False, "CloseAllDialogs passes an always-on dialog");
        Assert.That(DialogGates.EscapeKey(registry), Is.True, "the dialog takes Esc");
        Assert.That(left, Is.EqualTo(1), "RequestClose with the save button off leaves");
        Assert.That(r.Closed, Is.EqualTo(0), "through Left, not a direct close");
    }

    sealed class TestAvatar : IBeautyAvatar
    {
        public readonly List<EquipItem> Items = new();
        public IReadOnlyList<EquipItem> Worn => Items;
        public EquipItem Clone(EquipItem item) => new()
        {
            Id = item.Id, Uid = item.Uid, Slot = item.Slot, Rarity = item.Rarity, Amount = item.Amount,
            Color = item.Color, Appearance = item.Appearance?.ToArray(),
        };
        public void Equip(EquipItem item)
        {
            Items.RemoveAll(x => x.Uid == item.Uid || x.Slot == item.Slot);
            Items.Add(item);
        }
        public void Unequip(EquipItem item) => Items.RemoveAll(x => x.Uid == item.Uid);
        public readonly int[] Skin = new int[2];
        public bool IsRealItem(EquipItem item) => item.Uid > 0;
        public int GetSkinColor(int index) => (uint)index < 2 ? Skin[index] : 0;
        public void SetSkinColor(int index, int color) { if ((uint)index < 2) Skin[index] = color; }
        public void SetSlotHidden(EquipSlot slot, bool hidden) { }
    }

    /// <summary>
    /// PreviewItem (@0x1419b02c0, client/ms2/uiitemcoloringdialog.cpp:986-990) calls FUN_140f32290 -> buildCurrentItem to
    /// populate the dye swatch list, and OnClickReset (:508-509) calls FUN_140f328a0(n=6) -> buildResetItem to restore the
    /// swatch selection. Without CurrentItemData / ResetItemData wired, selecting a worn item leaves the swatch list empty.
    /// </summary>
    [GameData]
    [Test]
    public void PreviewItemPopulatesColorListAndResetRestoresSelection()
    {
        Packs();
        var tables = GameTables.Shared(packs, "en");
        // Find a real dyeable item in this dataset (works on both KMS and GMS2 tables)
        Ms2.Ui.Items.ItemData dyeItem = null;
        Ms2.Ui.Items.ItemModelTable.Model dyeModel = null;
        IReadOnlyList<Ms2.Ui.Items.ColorPaletteTable.Color> rows = null;
        for (int id = 11400001; id <= 11400500 && dyeItem == null; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.ForItem(d);
            if (m is not { ColorEnabled: true } || m.Palette == 0) continue;
            var r = tables.ColorPalettes.Rows(m.Palette);
            if (r.Count < 2) continue;
            dyeItem = d; dyeModel = m; rows = r;
        }
        Assert.That(dyeItem, Is.Not.Null, "dataset must have at least one dyeable item with >= 2 palette colours");

        static Rgba FromWord(uint w) => new((byte)w, (byte)(w >> 8), (byte)(w >> 16), (byte)(w >> 24));
        var c0 = rows![0];
        var c1 = rows[1];
        const long uid = 420001;
        var avatar = new TestAvatar();
        avatar.Items.Add(new EquipItem
        {
            Id = dyeItem!.Id,
            Uid = uid,
            Slot = EquipSlot.CL,
            Amount = 1,
            Color = new EquipColor(FromWord(c0.Ch0), FromWord(c0.Ch1), FromWord(c0.Ch2), c0.ColorSN, c0.PaletteId),
        });
        var cust = new BeautyCustomize(avatar);
        var own = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => dyeModel!.FirstSlotType == 2);

        var model = new UiModel(tables) { HasLocalPlayer = true };
        var ctrl = new ItemColoringDialogController
        {
            Customize = own,
            ItemName = id => tables.ItemName(id) ?? ("item" + id),
            FeePriceText = (_, a) => "p" + a,
            EquippedRows = () => new[] { new ColoringRow(uid, dyeItem.Id, tables.ItemName(dyeItem.Id) ?? "dye", "") },
        };
        var (rt, p) = src.Open(ctrl.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();

        ctrl.OnPacket(Rig.Open());
        for (int i = 0; i < 5; i++) p.Tick();

        ctrl.SelectItem(uid, 0);
        for (int i = 0; i < 5; i++) p.Tick();

        var colorPanel = host.Child("m_customColorDetail") ?? host.Child("m_customColor");
        Assert.That(colorPanel, Is.Not.Null, "movie has colour picker panel");
        var colorList = host.Get(colorPanel, "m_colorList");
        Assert.That(colorList, Is.Not.Null, "colour panel has m_colorList");
        var dp = host.Get(colorList, "dataProvider");
        Assert.That(dp, Is.Not.Null, "buildCurrentItem populates m_colorList.dataProvider");
        int count = (int)Rt.ToNumber(host.Get(dp, "length"));
        Assert.That(count, Is.GreaterThanOrEqualTo(rows.Count), "all palette swatches are listed");
        Assert.That((int)Rt.ToNumber(host.Get(colorList, "selectedIndex")), Is.EqualTo(0), "matches worn colour index 0");

        // Select a second palette swatch via m_colorList (firing OnChangeColor from Flash) and verify reset restores index 0
        host.Set(colorList, "selectedIndex", 1);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(own.IsEditItemColorChanged, Is.True, "selecting swatch 1 dyes the edit item via OnChangeColor");
        Assert.That((int)Rt.ToNumber(host.Get(colorList, "selectedIndex")), Is.EqualTo(1));

        ctrl.OnCallback("OnClickReset", Array.Empty<object>());
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(own.IsEditItemColorChanged, Is.False,
            $"reset restores the original colour (c0={c0}, c1={c1}, edit={own.EditItem?.Color}, idx={Rt.ToNumber(host.Get(colorList, "selectedIndex"))})");
        Assert.That((int)Rt.ToNumber(host.Get(colorList, "selectedIndex")), Is.EqualTo(0), "buildResetItem restores selection");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// FUN_140f32290 (unit_140f32290_charactercustomizepayloadwriters.cpp:103-107) -> FUN_140f327a0 -> FUN_140f33570:
    /// an avatar colour item (WornEquipment.AvatarColorItemId = 0x9a1d21) selected via SelectId has EditItemUid == 0
    /// and EditItem == null, and must still build both buildCurrentItem and buildResetItem payloads from skin colours 0 and 1.
    /// GMS2 data has no item 10100001 (companion: <see cref="Gms2AvatarColorItemReturnsNullWhenItemAbsent"/>).
    /// </summary>
    [GameData("kms")]
    [Test]
    public void AvatarColorItemBuildsCurrentAndResetPayloadsWithoutWornItem()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no avatar colour item 0x9a1d21");
        Packs();
        var tables = GameTables.Shared(packs, "en");
        var data = tables.Items.Get(Ms2.Ui.Items.WornEquipment.AvatarColorItemId);
        Assert.That(data, Is.Not.Null, "KMS dataset has avatar colour item 0x9a1d21");
        var model = tables.ItemModels.ForItem(data);
        Assert.That(model, Is.Not.Null);
        var rows = tables.ColorPalettes.Rows(model!.Palette);
        Assert.That(rows.Count, Is.GreaterThanOrEqualTo(2), "avatar colour palette has swatches");

        var pick = rows[1];
        var avatar = new TestAvatar();
        avatar.Skin[0] = unchecked((int)pick.Ch0);
        avatar.Skin[1] = unchecked((int)pick.Ch1);
        var cust = new BeautyCustomize(avatar) { IsAvatarColorId = id => id == Ms2.Ui.Items.WornEquipment.AvatarColorItemId };
        cust.SelectId(Ms2.Ui.Items.WornEquipment.AvatarColorItemId);
        var own = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => false);

        Assert.That(own.EditItemUid, Is.EqualTo(0));
        Assert.That(own.EditItem, Is.Null);
        Assert.That(own.EditItemId, Is.EqualTo(Ms2.Ui.Items.WornEquipment.AvatarColorItemId));

        var current = ItemColoringPayload.BuildCurrentItem(own, tables);
        Assert.That(current, Is.Not.Null, "BuildCurrentItem must succeed for avatar colour item with EditItemUid == 0");
        Assert.That(current!["color0"], Is.EqualTo(pick.Ch0));
        Assert.That(current["color2"], Is.EqualTo(pick.Ch1));
        Assert.That(current["colorSelectedIndex"], Is.EqualTo(1));
        var list = current["color"] as List<Dictionary<string, object>>;
        Assert.That(list, Is.Not.Null);
        Assert.That(list!.Count, Is.EqualTo(rows.Count));
        Assert.That(current["optionflag"], Is.EqualTo(0));

        var reset = ItemColoringPayload.BuildResetItem(own, tables);
        Assert.That(reset, Is.Not.Null, "BuildResetItem must succeed for avatar colour item with EditItemUid == 0");
        Assert.That(reset!["color0"], Is.EqualTo(pick.Ch0));
        Assert.That(reset["color2"], Is.EqualTo(pick.Ch1));
        Assert.That(reset["colorSelectedIndex"], Is.EqualTo(1));
    }

    /// <summary>GMS2 companion for <see cref="AvatarColorItemBuildsCurrentAndResetPayloadsWithoutWornItem"/>:
    /// GMS2 data has no item 10100001 (CreateLookTests), so BuildCurrentItem/BuildResetItem return null cleanly.</summary>
    [GameData("gms2")]
    [Test]
    public void Gms2AvatarColorItemReturnsNullWhenItemAbsent()
    {
        Packs();
        var tables = GameTables.Shared(packs, "en");
        Assert.That(tables.Items.Get(Ms2.Ui.Items.WornEquipment.AvatarColorItemId), Is.Null);
        var avatar = new TestAvatar();
        var cust = new BeautyCustomize(avatar) { IsAvatarColorId = id => id == Ms2.Ui.Items.WornEquipment.AvatarColorItemId };
        cust.SelectId(Ms2.Ui.Items.WornEquipment.AvatarColorItemId);
        var own = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => false);

        Assert.That(ItemColoringPayload.BuildCurrentItem(own, tables), Is.Null);
        Assert.That(ItemColoringPayload.BuildResetItem(own, tables), Is.Null);
    }

    /// <summary>
    /// Finding 4 round-trip: Rgba(B, G, R, A) packed by <see cref="ItemColoringPayload"/> preserves R and B channels so a
    /// worn item dyed with a non-grayscale palette row (R != B) matches its swatch index with colorDetail == 0.
    /// </summary>
    [GameData]
    [Test]
    public void NonGrayscalePaletteColorRoundTripsWithoutRedBlueSwap()
    {
        Packs();
        var tables = GameTables.Shared(packs, "en");
        // Pick a real dyeable equip item whose palette contains a non-grayscale row (R != B)
        Ms2.Ui.Items.ItemData chosen = null;
        Ms2.Ui.Items.ColorPaletteTable.Color chosenRow = null;
        int chosenIdx = -1;
        foreach (int id in new[] { 11300001, 11400001, 11500001, 11600001, 11700001, 11300073 })
        {
            var d = tables.Items.Get(id);
            var m = d != null ? tables.ItemModels.ForItem(d) : null;
            if (m is not { ColorEnabled: true } || m.Palette == 0) continue;
            var rows = tables.ColorPalettes.Rows(m.Palette);
            for (int i = 0; i < rows.Count; i++)
            {
                uint c0 = rows[i].Ch0;
                if (((c0 >> 16) & 0xFF) != (c0 & 0xFF) && rows[i].AchieveId == 0)
                {
                    chosen = d; chosenRow = rows[i]; chosenIdx = i; break;
                }
            }
            if (chosen != null) break;
        }
        Assert.That(chosen, Is.Not.Null, "data must have a dyeable item with a non-grayscale (R != B) palette swatch");

        var avatar = new TestAvatar();
        var worn = new EquipItem { Uid = 500, Id = chosen.Id, Slot = EquipSlot.CL };
        avatar.Items.Add(worn);
        var cust = new BeautyCustomize(avatar);
        Assert.That(cust.Init(), Is.True);
        var own = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => false);
        own.SelectUid(500);
        own.ApplyPalette((uint)chosenRow.PaletteId, (uint)chosenRow.ColorSN);

        var cur = ItemColoringPayload.BuildCurrentItem(own, tables);
        Assert.That(cur, Is.Not.Null);
        Assert.That(cur["color0"], Is.EqualTo(chosenRow.Ch0), "R and B channels must not be swapped");
        Assert.That(cur["color2"], Is.EqualTo(chosenRow.Ch2));
        Assert.That(cur["colorSelectedIndex"], Is.EqualTo(chosenIdx), "swatch index must match");
        Assert.That(cur["colorDetail"], Is.EqualTo(0), "matched swatch must stay in basic palette mode");
    }

    /// <summary>
    /// End-to-end Dye Workshop flow (uiitemcoloringdialog.cpp:1050-1118, :1017-1046, :578-591; customize.cpp:2201):
    /// pick swatch -> add to basket -> open real uibilldialog (ShopKind 0) -> confirm -> sends Beauty mode 0x16
    /// matching CCItemColoringPacket::ChangeColors -> OnItemDyed syncs Customize::CloneItems -> Leave() (RestoreAll)
    /// keeps the newly dyed colour on the worn item instead of reverting it to the pre-dye snapshot.
    /// </summary>
    [GameData]
    [Test]
    public void DyeCommitViaRealBillDialogSendsClientPacketAndPersistsColorAfterLeave()
    {
        Packs();
        var tables = GameTables.Shared(packs, "en");
        Ms2.Ui.Items.ItemData dyeItem = null;
        Ms2.Ui.Items.ItemModelTable.Model dyeModel = null;
        IReadOnlyList<Ms2.Ui.Items.ColorPaletteTable.Color> rows = null;
        for (int id = 11400001; id <= 11400500 && dyeItem == null; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.ForItem(d);
            if (m is not { ColorEnabled: true } || m.Palette == 0) continue;
            var r = tables.ColorPalettes.Rows(m.Palette);
            if (r.Count < 2) continue;
            dyeItem = d; dyeModel = m; rows = r;
        }
        Assert.That(dyeItem, Is.Not.Null);

        static Rgba FromWord(uint w) => new((byte)w, (byte)(w >> 8), (byte)(w >> 16), (byte)(w >> 24));
        var c0 = rows![0];
        var c1 = rows[1];
        var origColor = new EquipColor(FromWord(c0.Ch0), FromWord(c0.Ch1), FromWord(c0.Ch2), c0.ColorSN, c0.PaletteId);
        var dyedColor = new EquipColor(FromWord(c1.Ch0), FromWord(c1.Ch1), FromWord(c1.Ch2), c1.ColorSN, c1.PaletteId);
        const long uid = 420099;
        var avatar = new TestAvatar();
        avatar.Items.Add(new EquipItem { Id = dyeItem!.Id, Uid = uid, Slot = EquipSlot.CL, Amount = 1, Color = origColor });
        var cust = new BeautyCustomize(avatar);
        var own = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => dyeModel!.FirstSlotType == 2);

        var sent = new List<Ms2.Net.Wire.IOutPacket>();
        var model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.Merats = 5000;
        BillDialogController billCtrl = null;
        List<string> billErrors = null;
        int sumCalls = 0;

        ItemColoringDialogController ctrl = null;
        ctrl = new ItemColoringDialogController
        {
            Customize = own,
            Send = p => sent.Add(p),
            ItemName = id => tables.ItemName(id) ?? ("item" + id),
            FeePriceText = (_, a) => "p" + a,
            EquippedRows = () => new[] { new ColoringRow(uid, dyeItem.Id, tables.ItemName(dyeItem.Id) ?? "dye", "") },
            OpenBillDialog = b =>
            {
                billCtrl = new BillDialogController
                {
                    Data = new BillData
                    {
                        Answer = ctrl!.OnBillAnswer,
                        Category = b.Category,
                        Rows = new() { (b.Detail, b.PriceText) },
                        ShopKind = 0,
                        FeeType = b.Fee?.Type ?? 0,
                        FeeItemId = b.Fee?.ItemId ?? 0,
                        FeeIconTag = "",
                        Price = b.Total,
                        Checked = b.CouponOffered,
                        CheckText = b.CouponLabel ?? "",
                        Warning = tables.Common(0x997) ?? "",
                    },
                    HasPlayer = () => true,
                    PriceText = (_, _, a, _) => "p" + a,
                    ShopSale = (k, price, lv) => BillDialogController.ResolveShopSale(k, price, lv, coloring: ctrl),
                    Wallet = () => new long[] { 5000, 0, 0, 0 },
                    SumShown = (_, _, _, _) => sumCalls++,
                };
                var (brt, bp) = src.Open(billCtrl.Movie, r => r.Budget = 20_000_000);
                bp.StageW = 1280; bp.StageH = 720;
                bp.Translate = k => k.TrimStart('$');
                var bhost = new UiHost(bp, billCtrl, model);
                Assert.That(bhost.Load(), Is.True, "bill load: " + string.Join("; ", brt.Errors));
                for (int i = 0; i < 10; i++) bp.Tick();
                billErrors = brt.Errors.ToList();
            },
        };
        var (rt, p) = src.Open(ctrl.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var host = new UiHost(p, ctrl, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();

        ctrl.OnPacket(new BeautyColoringPacket(1)
        {
            Kind = 3,
            Shop = new BeautyShopData(506, 5, 0, false, 0, 0, false, new BeautyPayment(4, 0, 150, ""), new BeautyPayment(4, 0, 150, "")),
        });
        for (int i = 0; i < 5; i++) p.Tick();
        ctrl.SelectItem(uid, 0);
        for (int i = 0; i < 5; i++) p.Tick();

        // Pick swatch 1, add to basket, open real bill dialog
        ctrl.PreviewPaletteColor((uint)c1.PaletteId, (uint)c1.ColorSN);
        ctrl.RefreshButtons();
        Assert.That(ctrl.OnCallback("onClickAddBasket", new object[] { dyeItem.Id.ToString() }), Is.True);
        Assert.That(ctrl.OnCallback("OnClickSave", Array.Empty<object>()), Is.True);

        Assert.That(billCtrl, Is.Not.Null, "bill dialog opened");
        Assert.That(billErrors, Is.Empty, "bill dialog built without AS3 errors");
        Assert.That(sumCalls, Is.EqualTo(1), "bill dialog fired OnSetSumPrice");

        // Confirm the bill -> sends Beauty mode 0x16
        Assert.That(billCtrl!.OnCallback("OnSubmit", new object[] { 0.0, false }), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
        var req = sent[0] as BeautyColoringRequest;
        Assert.That(req, Is.Not.Null, "sent BeautyColoringRequest (mode 0x16)");
        Assert.That(req!.Items, Has.Length.EqualTo(1));
        Assert.That((req.Items[0].ShopFlag, req.Items[0].FreeTry, req.Items[0].Uid, req.Items[0].ItemId),
            Is.EqualTo((false, false, uid, dyeItem.Id)));

        // Verify wire bytes match CCItemColoringPacket::ChangeColors (@0x140200950)
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        req.Write(w);
        var reader = new Maple2.PacketLib.Tools.ByteReader(w.ToArray(), 0);
        Assert.That(reader.ReadByte(), Is.EqualTo(0x16)); // mode
        Assert.That(reader.ReadByte(), Is.EqualTo(1));    // count
        Assert.That(reader.ReadByte(), Is.EqualTo(1));    // present
        Assert.That(reader.ReadByte(), Is.EqualTo(0));    // shopFlag
        Assert.That(reader.ReadByte(), Is.EqualTo(0));    // freeTry
        Assert.That(reader.ReadByte(), Is.EqualTo(0));    // flag1a
        Assert.That(reader.ReadInt(), Is.EqualTo(0));     // value1c
        Assert.That(reader.ReadLong(), Is.EqualTo(0L));   // value20
        Assert.That(reader.ReadLong(), Is.EqualTo(uid));
        Assert.That(reader.ReadInt(), Is.EqualTo(dyeItem.Id));
        Assert.That(reader.ReadEquipColor(), Is.EqualTo(dyedColor));
        Assert.That(reader.Available, Is.EqualTo(0));

        // Server answers with ItemUpdate -> OnItemDyed -> user closes Dye Workshop (Leave -> RestoreAll)
        ctrl.OnItemDyed(dyeItem.Id);
        Assert.That(ctrl.Basket, Is.Empty);
        Assert.That(ctrl.Pending, Is.EqualTo(0));
        Assert.That(ctrl.InputLocked, Is.False);
        Assert.That(ctrl.Leave(), Is.True);

        Assert.That(avatar.Items[0].Color, Is.EqualTo(dyedColor),
            "closing the Dye Workshop (RestoreAll) must keep the server-confirmed dyed colour");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// UIItemColoringDialog::vfunc_45 (@0x1419ada20, uiitemcoloringdialog.cpp:523-527):
    /// getTooltipFee returns BuildBillRows as an ASArray of { category, detail, strPrice }.
    /// Driving ItemColoringDialog.onRollOverFee in uiitemcoloringdialog.swf populates and shows m_tooltip
    /// with the basket's item name and price; an empty basket returns an empty array.
    /// </summary>
    [GameData]
    [Test]
    public void GetTooltipFeePopulatesAndShowsFeeBreakdownTooltipOnRollOver()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.FeePriceText = (_, a) => "price-" + a;
        r.C.ItemName = id => "Item-" + id;

        // Empty basket: getTooltipFee returns an empty array and does not show m_tooltip
        var empty = r.C.GetUserValue("getTooltipFee", Array.Empty<object>()) as AsArray;
        Assert.That(empty, Is.Not.Null, "empty basket must return an empty AsArray");
        Assert.That(empty!.Length, Is.EqualTo(0));

        // Add one item to the basket so m_save is enabled and m_fee has a breakdown
        r.Cu.HasEditItem = true;
        r.Cu.EditItemUid = 55;
        r.Cu.EditItemId = 11400001;
        Assert.That(r.C.OnCallback("onClickAddBasket", new object[] { "11400001" }), Is.True);

        // Invoke onRollOverFee on the real movie entity (calls MS2DataModel.getUserData(..., "getTooltipFee"))
        r.C.Host.Invoke(r.C.Host.Entity, "onRollOverFee", (object)null);
        var tip = r.C.Host.Get(r.C.Host.Entity, "m_tooltip");
        Assert.That(tip, Is.Not.Null, "onRollOverFee must build export_custom_tooltip from getTooltipFee");
        Assert.That(Rt.ToBoolean(r.C.Host.Get(tip, "visible")), Is.True, "fee tooltip must be visible on hover");
        var list = r.C.Host.Get(tip, "m_list");
        Assert.That(list, Is.Not.Null);
        Assert.That(Rt.ToString(r.C.Host.Get(r.C.Host.Get(list, "detail"), "text")), Does.Contain("Item-11400001"));
        Assert.That(Rt.ToString(r.C.Host.Get(r.C.Host.Get(list, "price"), "text")), Is.EqualTo("price-700"));
        Assert.That(Rt.ToString(r.C.Host.Get(r.C.Host.Get(list, "category"), "text")), Is.Not.EqualTo("category"));
        Assert.That(r.C.Host.RT.Errors, Is.Empty);

        // Roll out hides the tooltip
        r.C.Host.Invoke(r.C.Host.Entity, "onRollOutFee", (object)null);
        Assert.That(Rt.ToBoolean(r.C.Host.Get(tip, "visible")), Is.False);
    }

    /// <summary>
    /// UIItemColoringDialog::vfunc_45 (@0x1419ada20, uiitemcoloringdialog.cpp:528-537) -> FUN_140f01670 / FUN_140f01800
    /// (uibeautyshopstyledialog.cpp:538-599): getTooltipColor returns an AsTooltip (tooltipAlign 1) with colour name/desc
    /// (tables 0x48/0x49 when stringKey != 0), RGB when feature 0xb7 is off, and RequireAchieveText when achieve-locked.
    /// Returns null when no edit item is selected.
    /// </summary>
    [GameData]
    [Test]
    public void GetTooltipColorBuildsNameRgbFeature0xb7AndAchieveLockTooltip()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        r.C.OnPacket(Rig.Open());

        // Find a real palette row (prefer one with StringKey > 0 and AchieveId > 0 if present, e.g. GMS2 achieve palette)
        Ms2.Ui.Items.ColorPaletteTable.Color plainRow = null, achieveRow = null;
        foreach (int pid in tables.ColorPalettes.Ids)
        {
            foreach (var row in tables.ColorPalettes.Rows(pid))
            {
                if (plainRow == null && row.AchieveId == 0) plainRow = row;
                if (achieveRow == null && row.AchieveId > 0) achieveRow = row;
                if (plainRow != null && achieveRow != null) break;
            }
            if (plainRow != null && achieveRow != null) break;
        }
        Assert.That(plainRow, Is.Not.Null, "dataset must have at least one palette swatch");

        var plainObj = r.C.Host.Obj(("paletteID", (uint)plainRow!.PaletteId), ("colorSN", (uint)plainRow.ColorSN));

        // No edit item selected -> null (uiitemcoloringdialog.cpp:531-533)
        r.Cu.HasEditItem = false;
        Assert.That(r.C.GetUserValue("getTooltipColor", new object[] { 255u, 128u, 64u, 0u, plainObj }), Is.Null);

        // With edit item selected and feature 0xb7 off -> RGB shown, tooltipAlign == 1
        r.Cu.HasEditItem = true;
        r.Cu.EditItemId = 11400001;
        bool feat0xb7 = false;
        r.C.IsFeatureEnabled = id => id == 0xb7 && feat0xb7;

        var tipRgb = r.C.GetUserValue("getTooltipColor", new object[] { 255u, 128u, 64u, 0u, plainObj }) as AsTooltip;
        Assert.That(tipRgb, Is.Not.Null, "unlocked swatch must return an AsTooltip");
        Assert.That(tipRgb!["tooltipAlign"], Is.EqualTo(1));
        string rgbText = tipRgb["text"] as string ?? "";
        Assert.That(rgbText, Does.Contain("255").And.Contain("128").And.Contain("64"));
        if (plainRow.StringKey != 0)
        {
            string colorName = tables.StringTableText(0x48, plainRow.StringKey);
            if (!string.IsNullOrEmpty(colorName))
                Assert.That(rgbText, Does.Contain(colorName));
        }

        // Feature 0xb7 on -> RGB hidden (only name/achieve if present, else null)
        feat0xb7 = true;
        var tipNoRgb = r.C.GetUserValue("getTooltipColor", new object[] { 255u, 128u, 64u, 0u, plainObj }) as AsTooltip;
        if (plainRow.StringKey != 0 && !string.IsNullOrEmpty(tables.StringTableText(0x48, plainRow.StringKey)))
        {
            Assert.That(tipNoRgb, Is.Not.Null);
            Assert.That(tipNoRgb!["text"] as string ?? "", Does.Not.Contain("255"));
        }
        else
        {
            Assert.That(tipNoRgb, Is.Null, "with 0xb7 hiding RGB and no StringKey/achieve, no tooltip is built");
        }

        // Achievement-locked swatch on datasets with achieve-tied palette rows (GMS2 colorpalette_achieve.xml)
        feat0xb7 = false;
        r.Model.RequireAchieveText = (aid, gr) => $"REQ-{aid}-{gr}";
        if (achieveRow != null)
        {
            var achieveObj = r.C.Host.Obj(("paletteID", (uint)achieveRow.PaletteId), ("colorSN", (uint)achieveRow.ColorSN));
            r.C.IsPaletteColorLocked = (p, s) => p == (uint)achieveRow.PaletteId && s == (uint)achieveRow.ColorSN;
            var lockedTip = r.C.GetUserValue("getTooltipColor", new object[] { 10u, 20u, 30u, 0u, achieveObj }) as AsTooltip;
            Assert.That(lockedTip, Is.Not.Null);
            Assert.That(lockedTip!["tooltipAlign"], Is.EqualTo(1));
            Assert.That(lockedTip["text"] as string ?? "", Does.Contain($"REQ-{achieveRow.AchieveId}-{achieveRow.AchieveGrade}"));

            r.C.IsPaletteColorLocked = (_, _) => false;
            var unlockedTip = r.C.GetUserValue("getTooltipColor", new object[] { 10u, 20u, 30u, 0u, achieveObj }) as AsTooltip;
            Assert.That(unlockedTip, Is.Not.Null);
            Assert.That(unlockedTip!["text"] as string ?? "", Does.Not.Contain($"REQ-{achieveRow.AchieveId}-{achieveRow.AchieveGrade}"));
        }
        Assert.That(r.C.Host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIItemColoringDialog::BuildItems (@0x1419ae170, uiitemcoloringdialog.cpp:624-627) -> FUN_1419afcd0 (@0x1419afcd0,
    /// :892-910): each item row carries a tooltipFunction that builds ASTooltip(pPc, 0x20, 2) for the worn item, used by
    /// MiniItemSlotRenderer in both Item Select (m_items) and My Cart (m_basketItems).
    /// </summary>
    [GameData]
    [Test]
    public void BuildItemsAttachesTooltipFunctionThatBuildsWornItemTooltip()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        int itemId = 0;
        for (int id = 11400001; id <= 11400500; id++)
        {
            if (tables.Items.Get(id) != null && !string.IsNullOrEmpty(tables.ItemName(id))) { itemId = id; break; }
        }
        Assert.That(itemId, Is.Not.Zero, "dataset must have a dyeable top/bottom item");

        const long uid = 778899;
        string expectedName = tables.ItemName(itemId)!;
        var wornEquip = new EquipItem { Id = itemId, Uid = uid, Slot = EquipSlot.CL, Amount = 1, Rarity = 1 };
        r.Model.HasLocalPlayer = true;
        r.Model.LocalPlayer = () => new PcInfo { CharacterId = 42, Name = "Tester", Gender = 0, Equips = new[] { wornEquip } };
        r.C.EquippedRows = () => new[] { new ColoringRow(uid, itemId, expectedName, "") };
        r.C.OnPacket(Rig.Open());

        // Inspect Item Select (m_items) renderer 0 -> MiniItemSlotRenderer.getTooltipData() invokes tooltipFunction
        var itemsList = r.C.Host.Get(r.C.Host.Entity, "m_items");
        var slot0 = r.C.Host.Invoke(itemsList, "getRendererAt", 0);
        Assert.That(slot0, Is.Not.Null, "m_items must have renderer 0");
        var tipObj = r.C.Host.Invoke(slot0, "getTooltipData") as AsObject;
        Assert.That(tipObj, Is.Not.Null, "Item Select slot must return a populated item tooltip via tooltipFunction");
        Assert.That(Rt.ToString(r.C.Host.Get(tipObj, "tooltip")), Is.EqualTo("export_common_tooltip_kindsItem"));
        Assert.That(Rt.ToString(r.C.Host.Get(tipObj, "itemName")), Does.Contain(expectedName));

        // Add item to My Cart (m_basketItems) -> basket renderer shares row data and tooltipFunction
        r.Cu.HasEditItem = true;
        r.Cu.EditItemUid = uid;
        r.Cu.EditItemId = itemId;
        r.C.Host.Invoke(r.C.Host.Entity, "forceAddBasket", 0, 1);
        var basketList = r.C.Host.Get(r.C.Host.Entity, "m_basketItems");
        var basket0 = r.C.Host.Invoke(basketList, "getRendererAt", 0);
        Assert.That(basket0, Is.Not.Null, "m_basketItems must have renderer 0");
        var basketTip = r.C.Host.Invoke(basket0, "getTooltipData") as AsObject;
        Assert.That(basketTip, Is.Not.Null, "My Cart slot must also return the item tooltip via tooltipFunction");
        Assert.That(Rt.ToString(r.C.Host.Get(basketTip, "itemName")), Does.Contain(expectedName));
        Assert.That(r.C.Host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIItemColoringDialog::vfunc_28 OnChangeDetailColor (uiitemcoloringdialog.cpp:462-472) -> FUN_140f024e0
    /// (@0x140f024e0, uibeautyshopstyledialog.cpp:655-665): sets args[5].colorTooltip from s_beauty_tooltip_color(r, g, b)
    /// so DetailPalette.onChangeColor displays the live RGB tooltip over the Custom picker marker, and previews the detail colour.
    /// </summary>
    [GameData]
    [Test]
    public void OnChangeDetailColorSetsColorTooltipAndPreviewsDetailColor()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.Cu.HasEditItem = true;
        r.Cu.EditItemUid = 55;
        r.Cu.EditItemId = 11400001;

        var outObj = r.C.Host.Obj();
        Assert.That(r.C.OnCallback("OnChangeDetailColor", new object[] { 0xFF112233u, 0u, 17u, 34u, 51u, outObj }), Is.True);

        string tip = Rt.ToString(r.C.Host.Get(outObj, "colorTooltip"));
        Assert.That(tip, Does.Contain("17").And.Contain("34").And.Contain("51"),
            "OnChangeDetailColor must set args[5].colorTooltip from s_beauty_tooltip_color(r, g, b)");
        Assert.That(r.Cu.Calls, Does.Contain("colors"), "PreviewDetailColor must still apply the colour");
        Assert.That(r.C.Host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIItemColoringDialog::Restart (@0x1419b1b50, uiitemcoloringdialog.cpp:1244-1263) -> Customize::FUN_140cd3820
    /// (@0x140cd3820, customize.cpp:2109-2117) -> RebuildEquipment (SyncEquipment): when timed outfit/codi equipment
    /// changes while the Dye Workshop is open, Restart must refresh Customize clones from the avatar's current worn set
    /// instead of restoring stale pre-expiry clones back onto the avatar.
    /// </summary>
    [GameData]
    [Test]
    public void RestartSyncsCustomizeEquipmentClonesInsteadOfRestoringStaleItems()
    {
        var r = new Rig();
        var avatar = new TestAvatar();
        avatar.Items.Add(new EquipItem { Id = 11400001, Uid = 1001, Slot = EquipSlot.CL, Amount = 1 });
        avatar.Items.Add(new EquipItem { Id = 11300001, Uid = 1002, Slot = EquipSlot.CP, Amount = 1 });
        var cust = new BeautyCustomize(avatar);
        Assert.That(cust.Init(), Is.True);
        r.C.Customize = new ItemColoringOwnCustomize(cust, r.Model.Tables.ColorPalettes, _ => false);
        bool expired = false;
        r.C.EquippedRows = () => expired
            ? new[] { new ColoringRow(1001, 11400001, "Pants", ""), new ColoringRow(1003, 11300002, "NewCap", "") }
            : new[] { new ColoringRow(1001, 11400001, "Pants", "") };
        r.C.OnPacket(Rig.Open());

        // Simulate timed outfit/codi tab change: EquipSlot.CP swaps from uid 1002 to uid 1003
        avatar.Equip(new EquipItem { Id = 11300002, Uid = 1003, Slot = EquipSlot.CP, Amount = 1 });
        expired = true;

        Assert.That(r.C.Restart(), Is.True);

        Assert.That(avatar.Items.Any(i => i.Uid == 1003), Is.True,
            "Restart must sync Customize clones to the updated worn equipment instead of overwriting uid 1003 with stale clone 1002");
        Assert.That(avatar.Items.Any(i => i.Uid == 1002), Is.False,
            "stale pre-expiry clone uid 1002 must not be restored onto the avatar");
        Assert.That(cust.IsSameUid(1003, out _), Is.True,
            "Customize clones must now contain the updated uid 1003");
        Assert.That(r.C.Listed, Does.Contain(1003L));
        Assert.That(r.C.Host.RT.Errors, Is.Empty);
    }

    /// <summary>
    /// UIItemColoringDialog::OnActiveMyCodiTabChanged (@0x1419addc0, uiitemcoloringdialog.cpp:561-575):
    /// active == false queues s_beauty_msg_restart_by_expired_codi whose OK button runs Restart (closing bill,
    /// clearing basket, syncing equipment, rebuilding items); active == true restarts when idle or leaves when dyeing.
    /// </summary>
    [GameData]
    [Test]
    public void OnActiveMyCodiTabChangedPromptsOnExpiryAndRestartsOrLeavesOnActivation()
    {
        var r = new Rig();
        bool billClosed = false, left = false;
        r.C.CloseBillDialog = () => billClosed = true;
        r.C.Left += () => left = true;
        r.C.OnPacket(Rig.Open());

        // Add item to basket and trigger timed codi tab expiry (active == false)
        r.Cu.HasEditItem = true;
        r.Cu.EditItemUid = 55;
        r.Cu.EditItemId = 11400001;
        Assert.That(r.C.OnCallback("onClickAddBasket", new object[] { "11400001" }), Is.True);
        Assert.That(r.C.Basket, Has.Count.EqualTo(1));

        r.C.OnActiveMyCodiTabChanged(false);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo(r.Model.Tables.Common("s_beauty_msg_restart_by_expired_codi") ?? ""));

        // Confirm OK (button 0) -> Restart runs, closing bill and clearing basket
        Assert.That(r.Boxes[0].Callback!(0, r.Boxes[0]), Is.True);
        Assert.That(billClosed, Is.True);
        Assert.That(r.C.Basket, Is.Empty);

        // Activation (active == true) while idle restarts directly without queueing a box
        billClosed = false;
        r.C.OnActiveMyCodiTabChanged(true);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(billClosed, Is.True);
        Assert.That(left, Is.False);

        // Activation while Dyeing (pending > 0) calls Leave()
        r.C.ItemCount = _ => 9999;
        r.C.OnCallback("onClickAddBasket", new object[] { "11400001" });
        r.C.OnBillAnswer(0, false);
        Assert.That(r.C.Dyeing, Is.True);
        r.C.OnActiveMyCodiTabChanged(true);
        Assert.That(left, Is.True);
        Assert.That(r.C.Host.RT.Errors, Is.Empty);
    }

    /// <summary>UIItemColoringDialog::vfunc_15 (@0x1419ac940, uiitemcoloringdialog.cpp:358-359) syncs camera edit enable
    /// with !Customize.IsDragging each tick, and FUN_1419afe30 (@0x1419afe30, :923) calls vfunc_8(1) to show the dialog.</summary>
    [GameData]
    [Test]
    public void TickSyncsCameraEnableWithDraggingAndBuildPageShowsEntity()
    {
        var r = new Rig();
        var cam = new List<bool>();
        r.C.CameraEnable = cam.Add;
        r.C.Host.SetVisible(r.C.Host.Entity, false);
        Assert.That(r.C.EntityShown, Is.False);

        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.EntityShown, Is.True, "BuildPage must call vfunc_8(1) to show the dialog entity");

        r.Cu.IsDragging = false;
        r.C.Tick();
        r.Cu.IsDragging = true;
        r.C.Tick();
        r.Cu.IsDragging = false;
        r.C.Tick();
        Assert.That(cam, Is.EqualTo(new[] { true, false, true }));

        r.C.Close();
        cam.Clear();
        r.C.Tick();
        Assert.That(cam, Is.Empty, "closed dialog does not drive CameraEnable");
    }

    /// <summary>uiitemcoloringdialog.cpp:1339-1342: the question about an unsaved colour names the edit item in its rarity's colour.</summary>
    [Test]
    [GameData]
    public void TheUnsavedColourQuestionShowsTheItemInItsRarityColour()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.Cu.IsEditItemColorChanged = true;
        var colours = new List<string>();
        foreach (int rarity in new[] { 1, 4 })
        {
            r.Cu.EditItemRarity = rarity;
            r.Boxes.Clear();
            r.C.AskChangeItem(901, 0, "");
            string colour = r.Model.Tables.Items.TextColor(rarity).ToString("x");
            colours.Add(colour);
            Assert.That(r.Boxes.Single().Msg, Does.Contain($"<FONT color='#{colour}'>item11100000</FONT>"));
        }
        Assert.That(colours, Is.Unique);
    }
}
