using Ms2.Quest;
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

/// <summary>The beauty shop dialog (uibeautyshopdialog, UIBeautyShopDialog @0x1418c80b0 and friends; needs MS2_DATA): the state of
/// mode 0, the gate of the other modes, the result boxes of mode 8, the fee per page, the buy and the close question. Texts are not
/// compared, so no language's strings.</summary>
[DataFixture]
public class BeautyShopDialogTests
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

    sealed class Cust : IBeautyCustomize
    {
        public int EditItemId { get; set; }
        bool changes;
        public bool HasChanges { get => changes || IsEditItemAdded || IsEditItemColorChanged; set => changes = value; }   // as Customize::FUN_140cd2a00
        public bool HasStyleChanges { get; set; }
        public bool IsEditItemAdded { get; set; }
        public bool IsEditItemColorChanged { get; set; }
        public bool IsDragging { get; set; }
        public bool CommitSends = true;
        public List<string> Calls = new();
        public void UpdateEditItems() => Calls.Add("update");
        public bool CommitSlot(int s) { Calls.Add("commit" + s); return CommitSends; }
        public void RestoreSlot(int s) => Calls.Add("restore" + s);
        public int Stops;
        public void StopDrag() => Stops++;
    }

    static readonly BeautyPayment Pay = new(1, 0, 5000, "");
    static readonly BeautyPayment Recolor = new(1, 0, 700, "");

    sealed class Rig
    {
        public BeautyShopDialogController C = new();
        public Cust Cu = new();
        public List<IOutPacket> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public List<string> Notices = new();
        public List<int> NoticeTypes = new();
        public List<bool> NoticeLogs = new();
        public List<string> Setfee = new();
        public int Left, Closed, NotEnoughCalls, UnavailableCalls;
        public long Wallet = 6000;
        public UiHost Host;

        public Rig(bool load = true)
        {
            Packs();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            C.Customize = Cu;
            C.Send = Sent.Add;
            C.ShowData = Boxes.Add;
            C.ShowNotice += (text, type, log) => { Notices.Add(text); NoticeTypes.Add(type); NoticeLogs.Add(log); };
            C.Left += () => Left++;
            C.Closed += () => Closed++;
            C.CanPay = (_, amount) => amount <= Wallet;   // the amount decides: a wrong price passed on shows
            C.CommitSendsPorted = true; C.StyleSelectPorted = true;
            C.NotEnough = _ => NotEnoughCalls++;
            C.Unavailable = () => UnavailableCalls++;
            C.FeePriceText = (f, a) => "p" + a;
            C.SlotOfKind = k => 40 + k;
            if (!load) { Model = model; return; }
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            Host = new UiHost(p, C, model);
            Assert.That(Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 10; i++) p.Tick();
            Model = model;
        }
        public UiModel Model;

        public static BeautyShopPacket Open(int page = 1, int shopId = 7) => new(0)
        {
            Kind = page, SlotCount = 3, SavedStyles = 1, Context = 0x1122334455L,
            Shop = new BeautyShopData(shopId, 1, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[] { new BeautyShopItem(100, 0, 0, 0, 0, new BeautyPayment(1, 0, 9000, "")) },
        };
    }

    /// <summary>The shop's worn slot is FUN_140f01070 by default (kind 1 -> slot 1); unset, Leave restored slot 0.</summary>
    [Test]
    [GameData]
    public void LeaveRestoresTheSlotOfTheShopKind()
    {
        Packs();
        var cu = new Cust();
        var c = new BeautyShopDialogController { Customize = cu };    // the default SlotOfKind, none set by a host
        c.OnPacket(Rig.Open(1));
        c.Leave();
        Assert.That(cu.Calls, Is.EqualTo(new[] { "restore1" }));
    }

    [GameData]
    [Test]
    public void ADragOnTheAvatarTakesTheCapPreviewOffAndTheCloseEndsIt()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.Cu.EditItemId = 100;
        var l = (IItemDragListener)r.C;
        foreach (var tell in new Action[] { l.OnPartWheel, () => l.OnPartDragStarted(100), () => l.OnPartTurned(100, -5) })
        {
            r.C.PreviewWithCap = true;
            Assert.That(r.C.PreviewWithCap, Is.True);
            tell();
            Assert.That(r.C.PreviewWithCap, Is.False);
        }
        r.C.PreviewWithCap = true;
        l.OnPartDragStarted(101);
        Assert.That(r.C.PreviewWithCap, Is.True, "another item's drag");
        r.C.Close();
        Assert.That(r.Cu.Stops, Is.GreaterThan(0));
    }

    [GameData]
    [Test]
    public void ModeZeroStoresTheShopAndBuildsThePageOnLoad()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(2));
        Assert.That(r.C.Page, Is.EqualTo(2));
        Assert.That(r.C.SaleEventId, Is.EqualTo(7));
        Assert.That(r.C.SavedStyles, Is.EqualTo(3), "slot count byte");
        Assert.That(r.C.StyleCount, Is.EqualTo(1), "saved style count byte");
        Assert.That(r.C.Context, Is.EqualTo(0x1122334455L));
        Assert.That(r.C.Items, Has.Count.EqualTo(1));
        Assert.That(r.C.PageBuilt, Is.True);
        Assert.That(r.Host.Child("m_save"), Is.Not.Null);
    }

    [GameData]
    [Test]
    public void ModeZeroBeforeTheMovieLoadsBuildsAtLoad()
    {
        var r = new Rig(false);
        r.C.OnPacket(Rig.Open());
        Assert.That(r.C.PageBuilt, Is.False);
        Assert.That(r.C.Shop, Is.Not.Null);
    }

    [GameData]
    [Test]
    public void AClosedDialogIgnoresTheGatedModes()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.Close();
        Assert.That(r.Closed, Is.EqualTo(1));
        r.C.Waiting = true;
        int style = r.C.StyleCount;
        r.C.OnPacket(new BeautyShopPacket(0x10));
        r.C.OnPacket(new BeautyShopPacket(0x11));
        r.C.OnPacket(new BeautyShopPacket(0xc) { CouponId = 0 });
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 7 });
        Assert.That(r.C.StyleCount, Is.EqualTo(style));
        Assert.That(r.Notices, Is.Empty);
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.C.Waiting, Is.True, "m_2d8 is only reset after the gate");
    }

    [GameData]
    [Test]
    public void StyleSavedModesCountAndNotify()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.OnPacket(new BeautyShopPacket(0x10));
        Assert.That(r.C.StyleCount, Is.EqualTo(2));
        Assert.That(r.Notices, Has.Count.EqualTo(1));
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { SystemTextController.Warning }), "mode 0x10: type 1 Warning");
        r.C.OnPacket(new BeautyShopPacket(0x11));
        Assert.That(r.C.StyleCount, Is.EqualTo(3));
        Assert.That(r.Notices, Has.Count.EqualTo(2));
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { SystemTextController.Warning, SystemTextController.Warning }), "mode 0x11: type 1 Warning");
        r.C.OnPacket(new BeautyShopPacket(0xc) { CouponId = 0 });
        Assert.That(r.Notices, Has.Count.EqualTo(3));
        Assert.That(r.NoticeTypes[^1], Is.EqualTo(SystemTextController.Info), "mode 0xc: type 3 Info (uibeautyshopdialog.cpp:1570)");
        Assert.That(r.NoticeLogs, Is.EqualTo(new[] { true, true, true }), "modes 0x10, 0x11, 0xc log to chat (bLog = 1)");
    }

    /// <summary>The global client (0x140d03560) has no result 7: its colour, silent, slot and unavailable results are one lower, and the
    /// Korean numbers it does not know show the error box with the number.</summary>
    [GameData("gms2")]
    [Test]
    public void TheGlobalBuyResultsAreOneLower()
    {
        var r = new Rig();
        r.C.IsGms2 = true;
        r.C.OnPacket(Rig.Open());
        void Result(int result) => r.C.OnPacket(new BeautyShopPacket(8) { Result = result });
        Result(0x11);
        Assert.That(r.Boxes, Is.Empty);
        Result(BeautyResult.NotEnough);
        Result(0x13);
        Assert.That((r.NotEnoughCalls, r.UnavailableCalls, r.Boxes.Count), Is.EqualTo((1, 1, 0)));
        Result(0xb);
        Result(0x12);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { r.Model.Tables.Common("s_beauty_msg_error_color"), r.Model.Tables.Common("s_beauty_msg_error_style_slot_max") }));
        r.Boxes.Clear();
        foreach (int code in new[] { 7, 0xc, 0x14 }) Result(code);
        Assert.That(r.Boxes.Select(b => b.Msg), Is.EqualTo(new[] { 7, 0xc, 0x14 }.Select(code => Ms2.Quest.ClientFormat.Format(r.Model.Tables.Common(0x272), code))));
    }

    [GameData]
    [Test]
    public void ModeEightBoxesAndNotEnough()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.Waiting = true;
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.Silent });
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.C.Waiting, Is.False);
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.NotEnough });
        Assert.That(r.NotEnoughCalls, Is.EqualTo(1));
        Assert.That(r.Boxes, Is.Empty);
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.Unavailable });
        Assert.That((r.UnavailableCalls, r.Boxes.Count), Is.EqualTo((1, 0)), "result 0x14: FUN_14134a120(4, 0, 0), no box");
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.ColorError });
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.SlotMax });
        Assert.That(r.Boxes, Has.Count.EqualTo(2));
        Assert.That(r.Left, Is.EqualTo(0));
        r.C.OnPacket(new BeautyShopPacket(8) { Result = BeautyResult.MessageBoxOk });
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 0x33 });
        Assert.That(r.Boxes, Has.Count.EqualTo(4));
        r.Boxes[2].Callback(0, null);
        r.Boxes[3].Callback(0, null);
        Assert.That(r.Left, Is.EqualTo(2), "ok leaves the page");
    }

    [GameData]
    [Test]
    public void ResultZeroHitsTheDefaultBox()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        r.C.Waiting = true;
        // @0x1418c80b0 mode 8 has no case 0: the default box (0x272); m_2d8 is reset first, as for every gated mode
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 0 });
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.C.Waiting, Is.False);
    }

    [GameData]
    [Test]
    public void FeeFollowsThePage()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        Assert.That(r.C.GetFee(out uint p0), Is.SameAs(Pay)); Assert.That(p0, Is.EqualTo(0u), "nothing changed");
        r.Cu.IsEditItemAdded = true; r.Cu.EditItemId = 100;
        Assert.That(r.C.GetFee(out uint p1).Amount, Is.EqualTo(9000)); Assert.That(p1, Is.EqualTo(9000u), "the row's own price");
        r.Cu.IsEditItemAdded = false; r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.GetFee(out uint p2), Is.SameAs(Recolor)); Assert.That(p2, Is.EqualTo(700u));
        r.C.Page = BeautyShopDialogController.PageSpecial;
        Assert.That(r.C.GetFee(out uint p3), Is.SameAs(Pay)); Assert.That(p3, Is.EqualTo(5000u));
    }

    [GameData]
    [Test]
    public void BuyWithoutMoneySendsNothing()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.Wallet = 0;
        Assert.That(r.C.Buy(), Is.False);
        Assert.That(r.NotEnoughCalls, Is.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.C.Waiting, Is.False);
        Assert.That(r.Cu.Calls, Is.Empty);
    }

    [GameData]
    [Test]
    public void SpecialBuySendsModeSevenAfterRestoring()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        Assert.That(r.C.Buy(), Is.True);
        Assert.That(r.Sent.Select(Bytes).Single(), Is.EqualTo(Bytes(new BeautyBuyRequest(7, false, 0x1122334455L))));
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore41" }));
        Assert.That(r.C.Waiting, Is.True);
    }

    [GameData]
    [Test]
    public void OtherPagesCommitTheSlotAndSendNothing()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.Buy(), Is.True);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "commit41" }));
    }

    /// <summary>The fee is checked at the price after the sale (uibeautyshopdialog.cpp:1835): 5000 is over the wallet of 4000, half of it is not.</summary>
    [GameData]
    [Test]
    public void TheWalletIsCheckedAgainstThePriceAfterTheSale()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.Wallet = 4000;
        Assert.That(r.C.Buy(), Is.False, "the full price is over the wallet");
        r.C.Sales.Apply(new GameEventMessage(0, System.Array.Empty<ShutdownInteractObjectEvent>(), System.Array.Empty<int>(), false)
            { BeautySaleEvents = new[] { new BeautyShopSaleEvent(1, 7, 5000, 0) } });
        r.Sent.Clear();
        Assert.That(r.C.Buy(), Is.True, "half the price is within it");
        Assert.That(r.Sent, Has.Count.EqualTo(1));
    }

    /// <summary>After the send the shop root's input is off (FUN_1412761e0(m_30, 0), uibeautyshopdialog.cpp:1860) until the answer
    /// (:1885): a Save and OK before it send no second buy.</summary>
    [GameData]
    [Test]
    public void AfterABuyTheShopTakesNoInputUntilTheAnswer()
    {
        var r = new Rig();
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        Assert.That(r.C.OnCallback("OnClickSave", System.Array.Empty<object>()), Is.True);
        opened.Single().Answer(0, false);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.C.InputOff, Is.True);
        Assert.That(r.C.OnCallback("OnClickSave", System.Array.Empty<object>()), Is.False, "no callback reaches the shop");
        r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.OnCallback("OnClickSave", System.Array.Empty<object>()), Is.False);
        Assert.That(opened, Has.Count.EqualTo(1), "no second bill opens");
        Assert.That(r.Sent, Has.Count.EqualTo(1), "no second buy goes out");
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 0 });
        Assert.That(r.C.InputOff, Is.True, "a result of 0 keeps it off");
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 0x33 });
        Assert.That(r.C.InputOff, Is.False, "an answer other than 0 turns it on");
    }

    /// <summary>Every shop kind's slot (hair, makeup, face, and the skin's slot 0) with the avatar's own Customize and the real movie: the save
    /// button is off while nothing is changed (Customize::FUN_140cd2a00, uibeautyshopdialog.cpp:1401-1431), so a click opens no bill; a change turns
    /// it on, and taking the change back turns it off again. A bill answered after the change is gone sends nothing and leaves the shop open to
    /// input (no answer would ever come); with the change the buy goes out and the input waits.</summary>
    [GameData]
    [Test]
    public void SavingAnUnchangedSlotNeverLocksTheShop()
    {
        foreach (int kind in new[] { 1, 2, 3, 4 })
        {
            string why = "shop kind " + kind;
            var r = new Rig();
            int slot = BeautyStyleDialogController.SlotOfKind(kind);
            var a = new BeautyCustomizeTests.Avatar();
            foreach (var s in new[] { EquipSlot.HR, EquipSlot.FA, EquipSlot.FD })
            {
                a.Items.Add(new EquipItem { Id = 100 + (int)s, Uid = (int)s, Slot = s, Appearance = new[] { 1f, 1f } });
                a.Real.Add((int)s);
            }
            var cust = new BeautyCustomize(a);
            var bills = new List<BillData>();
            r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
            r.C.Customize = cust;
            r.C.WireCommit(cust);
            r.C.OpenBill = bills.Add;
            r.Wallet = long.MaxValue;
            cust.SelectSlot(slot);
            var open = Rig.Open(kind == 4 ? BeautyShopDialogController.PageSkin : BeautyShopDialogController.PageItems);
            open.Shop = open.Shop with { Category = kind };
            r.C.OnPacket(open);
            for (int i = 0; i < 5; i++) r.Host.Player.Tick();
            r.Sent.Clear();

            void Change(bool on, bool refresh = true)
            {
                if (slot == 0) a.Skin[0] = on ? 77 : 10;
                else
                {
                    var item = a.Clone(a.Items.Single(i => (int)i.Slot == slot));
                    item.Appearance = new[] { on ? 1.2f : 1f, 1f };
                    a.Equip(item);
                }
                if (refresh) r.C.RefreshButtons();
            }
            bool SaveOn()
            {
                var save = r.Host.Child("m_save");
                bool on = Ms2.Avm2.Rt.ToBoolean(r.Host.Get(save, "enabled"));
                Assert.That(Ms2.Avm2.Rt.ToBoolean(r.Host.Get(save, "mouseEnabled")), Is.EqualTo(on), why + ": the movie's button takes the mouse only while it is on");
                return on;
            }
            void ClickSave()
            {
                r.Host.Player.Advance(1000, 3);   // the button's ButtonDelayTimer drops a click soon after the last one
                r.Host.Invoke(r.Host.Child("m_save"), "dispatchEvent", r.Host.RT.Construct(r.Host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
            }

            Assert.That(SaveOn(), Is.False, why + ": nothing changed");
            r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
            Assert.That(bills, Is.Empty, why + ": the save that is off opens no bill");
            Assert.That(r.C.Buy(), Is.False, why);
            Assert.That((r.C.InputOff, r.C.Waiting, r.Sent.Count), Is.EqualTo((false, false, 0)), why + ": nothing sent, nothing waited for");

            Change(true);
            Assert.That(SaveOn(), Is.True, why + ": changed");
            Change(false);
            Assert.That(SaveOn(), Is.False, why + ": changed and put back");

            Change(true);
            Change(false, refresh: false);   // the change goes without a word to the shop
            Assert.That(SaveOn(), Is.True, why + ": the button is still lit");
            ClickSave();
            Assert.That((bills.Count, SaveOn()), Is.EqualTo((0, false)), why + ": no bill, and the button goes off instead of doing nothing for ever");

            Change(true);
            ClickSave();
            Assert.That(bills, Has.Count.EqualTo(1), why + ": the click opens the bill");
            Change(false, refresh: false);   // a server update puts the slot back behind the bill
            bills[0].Answer(0, false);
            Assert.That((r.C.InputOff, r.C.Waiting, r.Sent.Count), Is.EqualTo((false, false, 0)), why + ": the change is gone, the shop stays open");
            Assert.That(SaveOn(), Is.False, why + ": with nothing left to save the button is off");

            Change(true);
            Assert.That(SaveOn(), Is.True, why + ": changed again");
            ClickSave();
            Assert.That(bills, Has.Count.EqualTo(2), why + ": the shop still takes a save");
            bills[1].Answer(0, false);
            Assert.That((r.C.InputOff, r.C.Waiting, r.Sent.Count), Is.EqualTo((true, true, 1)), why + ": sent, then waiting");
        }
    }

    /// <summary>The item event listeners (vfunc_21/24/25, uibeautyshopdialog.cpp:896-925) run FUN_1418ca240 (:1868): a successful buy
    /// (result 0) unlocks through them; vfunc_21 keeps the new item on the special page only (m_2c8).</summary>
    [GameData]
    [Test]
    public void TheItemEventTurnsTheInputBackOnAfterABuy()
    {
        var r = new Rig();
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        opened.Single().Answer(0, false);
        r.C.OnPacket(new BeautyShopPacket(8) { Result = 0 });
        Assert.That(r.C.InputOff, Is.True);
        r.Cu.Calls.Clear();
        r.C.OnItemPutOn(Kept(501));
        Assert.That(r.C.InputOff, Is.False, "the shop takes input again");
        Assert.That(r.C.Waiting, Is.False);
        Assert.That(r.Cu.Calls, Is.Not.Empty, "the slot is restored");
        Assert.That(r.C.NewItemId, Is.EqualTo(501));
        r.C.OnItemEvent(777);
        Assert.That(r.C.NewItemId, Is.EqualTo(501), "vfunc_24 does not keep the item");
    }

    /// <summary>FUN_1418ca240 (:1868) without a Customize (m_1b8 == 0) clears the wait and returns: the input stays off, nothing is
    /// restored; vfunc_21 still keeps the item on the special page. Without the movie (m_30 == 0) nothing happens at all.</summary>
    [GameData]
    [Test]
    public void TheItemEventWithoutACustomizeOrAMovieDoesLess()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.C.InputOff = true; r.C.Waiting = true;
        r.C.Customize = null;
        r.C.OnItemPutOn(Kept(501));
        Assert.That(r.C.Waiting, Is.False);
        Assert.That(r.C.InputOff, Is.True, "no restore, no input on");
        Assert.That(r.C.NewItemId, Is.EqualTo(501));
        var n = new Rig(load: false);
        n.C.InputOff = true; n.C.Waiting = true;
        n.C.OnItemPutOn(Kept(501));
        Assert.That((n.C.InputOff, n.C.Waiting, n.C.NewItemId), Is.EqualTo((true, true, 0)), "no movie attached");
    }

    /// <summary>FUN_1418ca400 (:1876) runs the hair apply effect in each item event that has a Customize, after the slot is restored; the
    /// early outs (no Customize, no movie) skip it.</summary>
    [GameData]
    [Test]
    public void TheItemEventPlaysTheHairApplyEffectOnlyPastTheEarlyOuts()
    {
        var r = new Rig();
        int effects = 0;
        r.C.PlayHairApplyEffect = () => { effects++; Assert.That(r.Cu.Calls, Is.Not.Empty, "after the restore"); };
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.Cu.Calls.Clear();
        r.C.OnItemEvent();
        Assert.That(effects, Is.EqualTo(1));
        r.C.OnItemEvent(777);
        Assert.That(effects, Is.EqualTo(2), "every item event");
        r.C.Customize = null;
        r.C.OnItemPutOn(Kept(501));
        Assert.That(effects, Is.EqualTo(2), "m_1b8 == 0 returns before it");
        var n = new Rig(load: false);
        n.C.PlayHairApplyEffect = () => effects++;
        n.C.OnItemPutOn(Kept(501));
        Assert.That(effects, Is.EqualTo(2), "no movie attached");
    }

    /// <summary>An item event before any buy leaves the input on; m_2b8 stays when there is no local player (a null answer).</summary>
    [GameData]
    [Test]
    public void TheKeptWornItemStaysWithoutALocalPlayer()
    {
        var r = new Rig();
        var bills = new List<BillData>();
        r.C.OpenBill = bills.Add;
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.C.OnItemEvent();
        Assert.That(r.C.InputOff, Is.False);
        r.C.OldItem = Kept(400);
        r.C.WornItem = _ => null;
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        bills.Single().Answer(0, false);
        Assert.That(r.C.OldItemId, Is.EqualTo(400), "no local player: unchanged");
    }

    [GameData]
    [Test]
    public void TheItemIsKeptOnlyOnTheSpecialPage()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.C.OnItemPutOn(Kept(501));
        Assert.That(r.C.NewItemId, Is.EqualTo(0));
    }

    /// <summary>Mode 0xb opens the style select only when both ids are the kept ones (:1541-1548).</summary>
    [GameData]
    [Test]
    public void TheStyleAnswerOpensOnlyForTheKeptItems()
    {
        var r = new Rig();
        var opened = new List<int>();
        r.C.ItemInfo = id => { opened.Add(id); return new List<(string, object)> { ("iconPath", "x") }; };
        r.C.WornItem = _ => Kept(400);
        var bills = new List<BillData>();
        r.C.OpenBill = bills.Add;
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        bills.Single().Answer(0, false);
        Assert.That(r.C.OldItemId, Is.EqualTo(400), "m_2b8 is kept with the send");
        r.C.OnItemPutOn(Kept(501));
        opened.Clear();   // BuildItems calls ItemInfo on Open and OnItemEvent; check only what mode 0xb opens
        r.C.OnPacket(new BeautyShopPacket(0xb) { OldItemId = 400, NewItemId = 999 });
        Assert.That(opened, Is.Empty, "the new id differs");
        r.C.OnPacket(new BeautyShopPacket(0xb) { OldItemId = 401, NewItemId = 501 });
        Assert.That(opened, Is.Empty, "the old id differs");
        r.C.OnPacket(new BeautyShopPacket(0xb) { OldItemId = 400, NewItemId = 501 });
        Assert.That(opened, Is.EqualTo(new[] { 400, 501 }));
        Assert.That(r.C.StyleSelectOpen, Is.True, "m_2b5 = 1");
    }

    /// <summary>The style select rows (:2019-2054): the old row's itemname is rewritten only when the shop has a return coupon; the coupon
    /// line is the item icon with vspace -6 (FUN_1418fe870 writes the offset it is handed), added only with item data for the coupon.</summary>
    [GameData]
    [Test]
    public void TheStyleSelectRowsCarryTheCouponLineOnlyWithACoupon()
    {
        var r = new Rig();
        r.C.ItemName = id => "n" + id;
        r.C.ItemInfo = id => new List<(string, object)> { ("itemname", "raw"), ("itemid", id.ToString()) };
        var open = Rig.Open(BeautyShopDialogController.PageSpecial);
        r.C.OnPacket(open);
        var (cur, nw) = r.C.StyleSelectRows(400, 501);
        Assert.That(cur.Single(m => m.Name == "itemname").Value, Is.EqualTo("raw"), "no return coupon: the row keeps WriteItemInfo's name");
        Assert.That((string)nw.Single(m => m.Name == "itemname").Value, Is.Not.EqualTo("raw"));
        Assert.That(nw.Single(m => m.Name == "itemid").Value, Is.EqualTo("501"));

        open.Shop = open.Shop with { ReturnCouponId = 9 };
        r.C.OnPacket(open);
        (cur, _) = r.C.StyleSelectRows(400, 501);
        string plain = (string)cur.Single(m => m.Name == "itemname").Value;
        Assert.That(plain, Is.Not.EqualTo("raw"));
        Assert.That(plain, Does.Not.Contain("export_common_icon_item_9"), "no item data for the coupon: no coupon line");

        r.C.HasItemData = id => id == 9;
        (cur, _) = r.C.StyleSelectRows(400, 501);
        string withLine = (string)cur.Single(m => m.Name == "itemname").Value;
        Assert.That(withLine, Does.Contain("export_common_icon_item_9"));
        Assert.That(withLine, Does.Contain("vspace='-6'"));
        Assert.That(withLine, Does.StartWith(plain));
    }

    static EquipItem Kept(int id) => new() { Id = id, Uid = id, Slot = EquipSlot.HR };

    /// <summary>The old and new hair of the style select are the kept items themselves (:1498-1506, kept at :1849 and :896-905): their
    /// colours and lengths, also when both have one id, and whatever was written to the worn items since.</summary>
    [GameData]
    [Test]
    public void TheStyleSelectPreviewsTheKeptItemsWithTheirColoursAndLengths()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        var bills = new List<BillData>();
        r.C.OpenBill = bills.Add;
        EquipItem Hair(long uid, int color, float length) => new()
        {
            Id = 400, Uid = uid, Slot = EquipSlot.HR, Color = new EquipColor(default, default, default, color, 1), Appearance = Enumerable.Repeat(length, 14).ToArray(),
        };
        EquipItem old = Hair(7, 3, 0.3f), put = Hair(8, 5, 0.9f);
        r.C.WornItem = _ => old;
        var on = new List<EquipItem>();
        r.C.EquipKept = on.Add;
        r.C.OnCallback("OnClickSave", System.Array.Empty<object>());
        bills.Single().Answer(0, false);
        old.Appearance[0] = 5f;   // the worn item is written to after the send
        r.C.OnItemPutOn(put);
        put.Appearance[0] = 6f;
        for (int turn = 0; turn < 2; turn++)
        {
            on.Clear();
            r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 0 });
            r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 1 });
            Assert.That(on.Select(i => (i.Uid, i.Color.Index, i.Appearance[0])), Is.EqualTo(new[] { (7L, 3, 0.3f), (8L, 5, 0.9f) }));
            foreach (var i in on) i.Appearance[0] = 9f;   // a preview that is written to leaves the kept item
        }
    }

    /// <summary>Nothing kept: the select equips nothing (Customize::EquipItem of a null item, customize.cpp:1670).</summary>
    [GameData]
    [Test]
    public void TheStyleSelectWithoutAKeptItemEquipsNothing()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        int on = 0;
        r.C.EquipKept = _ => on++;
        r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 0 });
        r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 1 });
        Assert.That(on, Is.EqualTo(0));
    }

    /// <summary>OnClickRandomSelect (:828): slot -1 asks the 0x272 box (the first button leaves); another slot restores the worn slot and,
    /// on the special page, sends mode 0xc with it; the dialog is closed after. onChangeSelectedIndexItem (:839) previews the kept item.</summary>
    [GameData]
    [Test]
    public void TheStyleSelectCallbacksSendTheSlotAndPreviewTheKeptItem()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        r.C.OldItem = Kept(400); r.C.NewItem = Kept(501);
        var eq = new List<int>();
        r.C.EquipKept = i => eq.Add(i.Id);
        r.C.StyleSelectOpen = true;
        r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 0 });
        r.C.OnCallback("onChangeSelectedIndexItem", new object[] { 1 });
        r.C.OnCallback("onChangeSelectedIndexItem", new object[] { -1 });
        Assert.That(eq, Is.EqualTo(new[] { 400, 501 }));
        r.C.OnCallback("OnClickRandomSelect", new object[] { -1 });
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.C.StyleSelectOpen, Is.False);
        r.Cu.Calls.Clear();
        r.C.OnCallback("OnClickRandomSelect", new object[] { 1 });
        Assert.That(r.Cu.Calls, Is.EqualTo(new[] { "restore41" }));
        Assert.That(r.Sent.Single(), Is.EqualTo(new BeautySlotRequest(1)));
        r.Sent.Clear();
        r.C.OnPacket(Rig.Open(1));
        r.C.OnCallback("OnClickRandomSelect", new object[] { 1 });
        Assert.That(r.Sent, Is.Empty, "mode 0xc only on the special page");
    }

    [GameData]
    [Test]
    public void UnportedCommitSendsAndTheUnportedStyleAnswerDoNothing()
    {
        var r = new Rig();
        r.C.CommitSendsPorted = false;
        r.C.OnPacket(Rig.Open(1));
        r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.Buy(), Is.False);
        Assert.That(r.Cu.Calls, Is.Empty, "no local commit without its send");
        Assert.That(r.C.InputOff, Is.False);
        r.C.StyleSelectPorted = false;
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageSpecial));
        Assert.That(r.C.Buy(), Is.False);
        Assert.That(r.Sent, Is.Empty, "no mode-7 send without the 0xb answer");
        Assert.That(r.Cu.Calls, Is.Empty);
    }

    [GameData]
    [Test]
    public void BuyWithoutACustomizeDoesNothing()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(2));
        r.C.Customize = null;
        Assert.That(r.C.Buy(), Is.False);
        Assert.That(r.Sent, Is.Empty);
    }

    [GameData]
    [Test]
    public void CloseAsksOnlyWhenChanged()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.C.RequestClose();
        Assert.That(r.Left, Is.EqualTo(1));
        Assert.That(r.Boxes, Is.Empty);
        r.Cu.HasChanges = true;
        r.C.RequestClose();
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That(r.Left, Is.EqualTo(1), "asked, not left");
        r.Boxes[0].Callback(1, null);
        Assert.That(r.Left, Is.EqualTo(1));
        r.Boxes[0].Callback(0, null);
        Assert.That(r.Left, Is.EqualTo(2));
    }

    [GameData]
    [Test]
    public void TheSpecialPageLeavesWithoutAsking()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(2));
        r.Cu.HasChanges = true;
        r.C.RequestClose();
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Left, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void TheBillOfAnUnchangedPageIsFree()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        var b = r.C.BuildBill();
        Assert.That(b.Total, Is.EqualTo(0u));
        r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.BuildBill().Total, Is.EqualTo(700u));
        r.C.FeePriceText = null;
        Assert.That(r.C.BuildBill(), Is.Null, "without the price text nothing is guessed");
    }

    static BeautyShopPacket OpenWithCoupon(int page, int coupon) => new(0)
    {
        Kind = page, SlotCount = 3, SavedStyles = 1, Context = 1,
        Shop = new BeautyShopData(7, 1, coupon, false, 0, 0, false, Pay, Recolor),
        Items = new[] { new BeautyShopItem(100, 0, 0, 0, 0, new BeautyPayment(1, 0, 9000, "")) },
    };

    [GameData]
    [Test]
    public void SaveHandsTheBillToTheBillDialog()
    {
        var r = new Rig();
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        r.C.OnPacket(Rig.Open(2));
        r.Cu.IsEditItemColorChanged = true;
        r.C.ClickSave();
        var d = opened.Single();
        Assert.That((d.ShopKind, d.FeeType), Is.EqualTo((1, 1)));
        Assert.That(d.Rows, Has.Count.EqualTo(1));
        Assert.That(d.CheckText, Is.Empty, "no display coupon: the normal mode");
        Assert.That(d.Warning, Is.Empty);
        d.Answer(0, false);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the dialog's answer reaches the buy");
    }

    [GameData]
    [Test]
    public void SaveOffersTheCouponLineOnlyForAShopWithADisplayCoupon()
    {
        var r = new Rig();
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        r.C.OnPacket(OpenWithCoupon(1, 5));
        r.Cu.IsEditItemColorChanged = true;
        r.C.ClickSave();
        var d = opened.Single();
        Assert.That(d.CheckText, Is.Not.Empty, "check box mode");
        Assert.That(d.Checked, Is.False, "no sale coupon in the bag");
    }

    [GameData]
    [Test]
    public void SaveOpensNothingWithoutTheDialogOrTheRows()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.C.ClickSave();   // no OpenBill: nothing happens
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        r.C.Customize = null;     // BuildBillRows @0x1418ca510 has no rows without a Customize
        r.C.ClickSave();
        Assert.That(opened, Is.Empty, "no Customize, nothing opens");
        r.C.Customize = r.Cu;
        r.C.Page = 0;             // nor on page 0
        r.C.ClickSave();
        Assert.That(opened, Is.Empty, "page 0, nothing opens");
    }

    /// <summary>OnClickSave: the sale coupon is offered only while the fee after the sale is not 0.</summary>
    [GameData]
    [Test]
    public void ADiscountedFeeOfZeroClearsTheCoupon()
    {
        foreach (bool free in new[] { false, true })
        {
            var r = new Rig();
            var opened = new List<BillData>();
            r.C.OpenBill = opened.Add;
            r.C.HasItemWithTag = t => t == 9;
            r.C.OnPacket(new BeautyShopPacket(0)
            {
                Kind = 1, SlotCount = 3, SavedStyles = 1, Context = 1,
                Shop = new BeautyShopData(7, 1, 5, false, 0, 9, false, Pay, Recolor),
                Items = new[] { new BeautyShopItem(100, 0, 0, 0, 0, new BeautyPayment(1, 0, 9000, "")) },
            });
            if (free) r.C.Sales.Apply(new GameEventMessage(0, System.Array.Empty<ShutdownInteractObjectEvent>(), System.Array.Empty<int>(), false)
                { BeautySaleEvents = new[] { new BeautyShopSaleEvent(1, 7, 10000, 0) } });
            r.Cu.IsEditItemColorChanged = true;
            r.C.ClickSave();
            Assert.That(opened.Single().Checked, Is.EqualTo(!free), free ? "a free fee offers no coupon" : "the coupon is offered");
        }
    }

    /// <summary>The bill is modal (UIModalDialog vfunc_8 @0x141a55380, uimodaldialog.cpp:32): behind it the shop takes no callback.</summary>
    [GameData]
    [Test]
    public void BehindAnOpenBillTheShopTakesNoCallback()
    {
        var r = new Rig();
        var opened = new List<BillData>();
        r.C.OpenBill = opened.Add;
        bool open = true;
        r.C.BillIsOpen = () => open;
        r.C.OnPacket(Rig.Open(2));
        r.Cu.IsEditItemColorChanged = true;
        Assert.That(r.C.OnCallback("OnClickSave", System.Array.Empty<object>()), Is.False);
        Assert.That(opened, Is.Empty, "the save does nothing behind the bill");
        Assert.That(r.C.OnCallback("OnClickClose", System.Array.Empty<object>()), Is.False);
        Assert.That(r.C.IsClosed, Is.False);
        open = false;
        Assert.That(r.C.OnCallback("OnClickSave", System.Array.Empty<object>()), Is.True);
        Assert.That(opened, Has.Count.EqualTo(1), "with the bill gone the shop takes it again");
    }

    [GameData]
    [Test]
    public void TheBillClosesWhenTheShopCloses()
    {
        var r = new Rig();
        int closed = 0;
        r.C.CloseBill = () => closed++;
        r.C.OnPacket(Rig.Open(2));
        r.C.Close();
        Assert.That(closed, Is.EqualTo(1));
    }

    [GameData]
    [Test]
    public void ASaleEventUpdatesTheOpenBill()
    {
        var r = new Rig();
        var prices = new List<uint>();
        r.C.UpdateBill = prices.Add;
        r.C.OnPacket(Rig.Open(1));
        r.Cu.IsEditItemColorChanged = true;
        r.C.OnSaleEvent();
        Assert.That(prices, Has.Count.EqualTo(1));
    }

    [GameData]
    [Test]
    public void ABillAnswerOfZeroBuysAndOtherAnswersDoNot()
    {
        var r = new Rig();
        r.C.OnPacket(WithCoupon(Rig.Open(2)));
        r.C.HasItemWithTag = t => t == 9;
        r.C.OnBillAnswer(1, false);
        Assert.That(r.Sent, Is.Empty);
        r.C.OnBillAnswer(0, true);
        Assert.That(r.Sent.Select(Bytes).Single(), Is.EqualTo(Bytes(new BeautyBuyRequest(7, true, 0x1122334455L))));
    }

    static BeautyShopPacket WithCoupon(BeautyShopPacket p) { p.Shop = p.Shop with { SaleCouponTag = 9 }; return p; }

    /// <summary>A bill answered with the coupon ticked when the bag no longer holds one (used up, expired, sold): nothing is sent and no money
    /// is taken, a notice says why and the shop stays open; the next save without the coupon goes out. On the item page and the special page.</summary>
    [GameData]
    [Test]
    public void ACouponGoneBehindTheBillSendsNothingAndKeepsTheShopOpen()
    {
        foreach (int page in new[] { BeautyShopDialogController.PageItems, BeautyShopDialogController.PageSpecial })
        {
            var r = new Rig();
            bool held = true;
            var bills = new List<BillData>();
            r.C.OpenBill = bills.Add;
            r.C.HasItemWithTag = t => held && t == 9;
            r.C.OnPacket(WithCoupon(Rig.Open(page)));
            r.Cu.IsEditItemColorChanged = true;
            r.Wallet = long.MaxValue;   // the fee could be paid: the bill did not say so
            r.C.ClickSave();
            held = false;
            r.Cu.Calls.Clear();
            bills.Single().Answer(0, true);
            Assert.That((r.Sent.Count, r.C.InputOff, r.C.Waiting), Is.EqualTo((0, false, false)), "page " + page);
            Assert.That(r.Cu.Calls, Is.Empty, "the change stays on the avatar");
            Assert.That((r.Notices.Count, r.NotEnoughCalls), Is.EqualTo((1, 0)));
            Assert.That(r.Notices[0], Is.Not.Empty);
            r.C.ClickSave();
            bills[1].Answer(0, false);
            Assert.That((r.C.InputOff, r.C.Waiting), Is.EqualTo((true, true)), "the shop still sells, page " + page);
        }
    }

    [GameData]
    [Test]
    public void AGatedModeBeforeTheMovieLoadsDoesNothing()
    {
        var r = new Rig(false);
        r.C.OnPacket(Rig.Open());
        Assert.DoesNotThrow(() => r.C.OnPacket(new BeautyShopPacket(8) { Result = 0x33 }));
        Assert.DoesNotThrow(() => r.C.OnPacket(new BeautyShopPacket(0x10)));
        Assert.DoesNotThrow(() => r.C.OnPacket(new BeautyShopPacket(0xc)));
        Assert.That(r.Boxes, Is.Empty);
    }

    // ---- the host side: BeautyShopFlow, what HudScene.Beauty drives --------------------------------------------------------

    sealed class FlowRig
    {
        public BeautyShopFlow Flow = new();
        public List<BeautyShopDialogController> Shown = new();
        public List<string> Logs = new();
        public int Exits;
        public Cust Cu;
        public int Unloads;
        public Player Player;

        // a controller on its real movie, as MovieDialog attaches it
        BeautyShopDialogController Make()
        {
            Packs();
            var c = new BeautyShopDialogController();
            var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            p.Translate = k => k.TrimStart('$');
            var host = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true });
            Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            Player = p;
            c.Unloaded += () => Unloads++;
            return c;
        }
        public void Tick(int n) { for (int i = 0; i < n; i++) Player.Tick(); }
        public FlowRig(bool withCustomize)
        {
            Cu = withCustomize ? new Cust() : null;
            Flow.CreateCustomize = () => Cu;
            Flow.CreateController = Make;
            Flow.Show = Shown.Add;
            Flow.ExitSubScene = () => Exits++;
            Flow.Log = Logs.Add;
        }
    }

    [Test]
    public void WithoutACustomizeTheDialogDoesNotOpen()
    {
        var f = new FlowRig(false);
        Assert.That(f.Flow.Open(), Is.False);
        Assert.That(f.Shown, Is.Empty);
        Assert.That(f.Flow.IsOpen, Is.False);
        f.Flow.OnPacket(Rig.Open());
        Assert.That(f.Logs, Has.Count.EqualTo(2));
    }

    [GameData]
    [Test]
    public void LeavingClosesTheDialogAndItOpensAgain()
    {
        var f = new FlowRig(true);
        Assert.That(f.Flow.Open(), Is.True);
        Assert.That(f.Flow.IsOpen, Is.True);
        Assert.That(f.Flow.Open(), Is.False, "already open");
        var c = f.Flow.Current;
        Assert.That(c.Customize, Is.SameAs(f.Cu));
        c.Leave();
        f.Tick(120);
        Assert.That(f.Unloads, Is.EqualTo(1), "the movie is handed back to the host");
        Assert.That(f.Exits, Is.EqualTo(1));
        Assert.That(f.Flow.Current, Is.Null);
        Assert.That(f.Flow.IsOpen, Is.False);
        Assert.That(f.Flow.Open(), Is.True, "a second open after leaving");
        Assert.That(f.Shown, Has.Count.EqualTo(2));
        Assert.That(f.Cu.Calls, Is.EqualTo(new[] { "restore0" }), "FUN_1418c9cd0 restores the worn slot first");
    }

    [GameData]
    [Test]
    public void PacketsReachTheDialogOnlyWhileOpen()
    {
        var f = new FlowRig(true);
        f.Flow.OnPacket(Rig.Open());
        Assert.That(f.Logs, Has.Count.EqualTo(1));
        f.Flow.Open();
        f.Flow.OnPacket(Rig.Open(2));
        Assert.That(f.Flow.Current.Page, Is.EqualTo(2));
    }

    [GameData]
    [Test]
    public void TheOpenRequestGoesOutOnlyWhenTheDialogOpens()
    {
        var f = new FlowRig(false);
        var sent = new List<long>();
        f.Flow.SendOpenRequest = sent.Add;
        Assert.That(f.Flow.OpenFor(new BeautyReq(1, 77)), Is.False, "no customize: the dialog stays shut");
        Assert.That(sent, Is.Empty, "no request for a dialog that never opened");

        var g = new FlowRig(true);
        g.Flow.SendOpenRequest = sent.Add;
        Assert.That(g.Flow.OpenFor(new BeautyReq(1, 78)), Is.True);
        Assert.That(sent, Is.EqualTo(new long[] { 78 }));
        Assert.That(g.Flow.OpenFor(new BeautyReq(1, 79)), Is.False, "already open");
        Assert.That(sent, Is.EqualTo(new long[] { 78 }), "no second request while open");
    }

    [GameData]
    [Test]
    public void ASceneTeardownRestoresTheSlotWithoutTheHostHook()
    {
        var f = new FlowRig(true);
        Assert.That(f.Flow.Open(), Is.True);
        f.Flow.Shutdown();
        Assert.That(f.Cu.Calls, Does.Contain("restore0"), "FUN_1418c9cd0 restores the worn slot");
        Assert.That(f.Exits, Is.EqualTo(0), "no camera / sub scene hook while the scene goes away");
        Assert.That(f.Flow.IsOpen, Is.False);
        f.Flow.Shutdown();
    }

    [Test]
    public void TheHudSceneUnsubscribesTheBeautyWatchersWithTheScene()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string beauty = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.Beauty.cs"));
        string hud = File.ReadAllText(Path.Combine(dir.FullName, "game", "ui", "HudScene.cs"));
        Assert.That(beauty, Does.Contain("live.BeautyRequested -="));
        Assert.That(beauty, Does.Contain("live.BeautyPacketReceived -="));
        Assert.That(beauty, Does.Contain("beautyFlow.Shutdown()"), "the teardown runs the close path, not a bare Close");
        Assert.That(beauty, Does.Contain("beautyStyleFlow.Shutdown()"), "the style dialog goes with the scene too");
        Assert.That(hud, Does.Contain("unwatchBeauty?.Invoke()"), "the scene's teardown runs it");
        Assert.That(beauty, Does.Not.Contain("beautyWatched"), "no once-forever flag that survives a rebuilt scene");
    }

    /// <summary>The ctor's SetFlag(0, 1) (uibeautyshopdialog.cpp:512) and vfunc_13 (:588): the shop is always on, so the field
    /// Esc's open-dialog test and close-all pass it; Esc asks RequestClose (the ask when changed, the sub-scene exit through
    /// Left) and is taken, also while the style select is open, which keeps the shop.</summary>
    [GameData]
    [Test]
    public void EscAsksTheCloseAndTheFieldWalksPassTheShop()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        UiController[] registry = { r.C };
        Assert.That(r.C.AlwaysOn, Is.True);
        Assert.That(DialogGates.AnyClosable(registry), Is.False, "always on: no closable dialog for the field Esc");
        DialogGates.CloseAll(registry);
        Assert.That(r.C.IsClosed, Is.False, "CloseAllDialogs passes an always-on dialog");

        r.Cu.HasChanges = true;
        Assert.That(DialogGates.EscapeKey(registry), Is.True, "the shop takes Esc");
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "changed: the close ask (common 0x271)");
        Assert.That(r.Left, Is.EqualTo(0));
        Assert.That(r.C.IsClosed, Is.False, "asked, not closed");

        r.C.StyleSelectOpen = true;
        Assert.That(DialogGates.EscapeKey(registry), Is.True, "taken while the style select is open (m_2b5)");
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "no second ask");

        r.C.StyleSelectOpen = false; r.Cu.HasChanges = false;
        Assert.That(DialogGates.EscapeKey(registry), Is.True);
        Assert.That(r.Left, Is.EqualTo(1), "unchanged: it leaves (RequestClose -> Left)");
    }

    static bool SaveEnabled(Rig r) => Rt.ToBoolean(r.Host.Get(r.Host.Child("m_save"), "enabled"));

    /// <summary>OnChangeItem (@0x1418c4550, uibeautyshopdialog.cpp:673-691): the picked row is the list's row of the index (else a blank one
    /// of the item id); a worn item is not put on again, an unworn one is previewed; the page selects the id.</summary>
    [GameData]
    [Test]
    public void ChangeItemPicksTheRowAndPreviewsAnUnwornItem()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        var calls = new List<string>();
        var worn = new HashSet<int> { 55 };
        r.C.IsItemShown = worn.Contains;
        r.C.EquipPreview = id => calls.Add("equip" + id);
        r.C.SelectId = id => calls.Add("select" + id);
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { "100", 0 }), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "equip100", "select100" }), "unworn: previewed, then selected");
        calls.Clear();
        r.C.OnCallback("OnChangeItem", new object[] { "55", 5 });
        Assert.That(calls, Is.EqualTo(new[] { "select55" }), "worn: not put on again");
        calls.Clear();
        r.Cu.EditItemId = 55;
        r.C.OnCallback("OnChangeItem", new object[] { "55", 5 });
        Assert.That(calls, Is.Empty, "the edit item itself: nothing");
    }

    /// <summary>Without a local player (no IsItemShown) the preview path returns false and the page selects the id at once (:684-690).</summary>
    [GameData]
    [Test]
    public void ChangeItemWithoutAPlayerSelectsTheId()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        var calls = new List<string>();
        r.C.SelectId = id => calls.Add("select" + id);
        r.C.EquipPreview = id => calls.Add("equip" + id);
        r.C.OnCallback("OnChangeItem", new object[] { "100", 0 });
        Assert.That(calls, Is.EqualTo(new[] { "select100" }));
    }

    /// <summary>A picked row the player's level does not reach turns the save button off and the reset on (@0x1418c7ab0 :1417-1429).</summary>
    [GameData]
    [Test]
    public void APickedRowOfAHigherLevelDisablesSave()
    {
        var r = new Rig();
        r.C.PlayerLevel = () => 10;
        var open = Rig.Open(1);
        open.Items = new[]
        {
            new BeautyShopItem(100, 0, 5, 0, 0, new BeautyPayment(1, 0, 9000, "")),
            new BeautyShopItem(101, 0, 50, 0, 0, new BeautyPayment(1, 0, 9000, "")),
        };
        r.C.OnPacket(open);
        r.Cu.HasChanges = true;
        r.C.OnCallback("OnChangeItem", new object[] { "100", 0 });
        Assert.That(SaveEnabled(r), Is.True, "level 5 <= 10");
        r.C.OnCallback("OnChangeItem", new object[] { "101", 1 });
        Assert.That(SaveEnabled(r), Is.False, "level 50 > 10");
        r.C.OnCallback("OnChangeItem", new object[] { "100", 0 });
        Assert.That(SaveEnabled(r), Is.True);
    }

    /// <summary>An achieve the player has not reached locks the row as well; a locked palette colour locks the pick (FUN_140f02790, @0x140f02a80).</summary>
    [GameData]
    [Test]
    public void ALockedAchieveOrColourDisablesSave()
    {
        var r = new Rig();
        var open = Rig.Open(1);
        open.Items = new[] { new BeautyShopItem(100, 0, 0, 7, 2, new BeautyPayment(1, 0, 9000, "")) };
        r.C.OnPacket(open);
        r.Cu.HasChanges = true;
        r.C.AchieveLocked = (a, g) => a == 7 && g == 2;
        r.C.OnCallback("OnChangeItem", new object[] { "100", 0 });
        Assert.That(SaveEnabled(r), Is.False, "achieve 7 grade 2 not reached");
        r.C.AchieveLocked = (_, _) => false;
        r.C.OnCallback("OnChangeItem", new object[] { "100", 0 });
        Assert.That(SaveEnabled(r), Is.True);
        r.C.IsPaletteColorLocked = (p, sn) => p == 3 && sn == 9;
        r.C.OnCallback("OnChangeColor", new object[] { 0, "x", r.Host.Obj(("colorSN", 9u), ("paletteID", 3u)) });
        Assert.That(SaveEnabled(r), Is.False, "palette colour locked");
    }

    /// <summary>OnChangeColor (:692-708): the colour serial number and the palette id of the third argument are applied to the edit item.</summary>
    [GameData]
    [Test]
    public void ChangeColorAppliesThePalette()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        (uint, uint)? got = null;
        r.C.ApplyPalette = (p, c) => got = (p, c);
        r.C.OnCallback("OnChangeColor", new object[] { 0, "x", r.Host.Obj(("colorSN", 12u), ("paletteID", 4u)) });
        Assert.That(got, Is.EqualTo(((uint)4, (uint)12)));
        Assert.That(r.C.PickedColor, Is.EqualTo(((uint)4, (uint)12)));
        got = null;
        r.C.OnCallback("OnChangeColor", new object[] { 0, "x" });
        Assert.That(got, Is.Null, "fewer than three arguments: nothing");
    }

    /// <summary>OnChangeDetailColor (:709-723; @0x140f024e0): the picked palette is cleared, the colour is set with type 0 or 2, and the
    /// tooltip object gets its colorTooltip.</summary>
    [GameData]
    [Test]
    public void ChangeDetailColorSetsTheColorAndTheTooltip()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        r.C.OnCallback("OnChangeColor", new object[] { 0, "x", r.Host.Obj(("colorSN", 12u), ("paletteID", 4u)) });
        var got = new List<(int, int)>();
        r.C.SetColors = (v, t) => got.Add((v, t));
        var tip = r.Host.Obj(("colorTooltip", "none"));
        r.C.OnCallback("OnChangeDetailColor", new object[] { 0xAABBCCu, 1, 170u, 187u, 204u, tip });
        r.C.OnCallback("OnChangeDetailColor", new object[] { 0x112233u, 0, 17u, 34u, 51u, tip });
        Assert.That(got, Is.EqualTo(new[] { (0xAABBCC, 2), (0x112233, 0) }));
        Assert.That(r.C.PickedColor, Is.EqualTo(((uint)0, (uint)0)), "a detail colour clears the palette pick");
        Assert.That(Rt.ToString(r.Host.Get(tip, "colorTooltip")), Is.Not.EqualTo("none"), "the tooltip was set");
    }

    /// <summary>OnChangeDegree / Position / Size (:724-757) turn the preview box off and refresh the buttons.</summary>
    [GameData]
    [Test]
    public void DegreePositionSizeTurnThePreviewBoxOff()
    {
        foreach (var name in new[] { "OnChangeDegree", "OnChangePosition", "OnChangeSize" })
        {
            var r = new Rig();
            r.C.OnPacket(Rig.Open(1));
            var caps = new List<bool>();
            r.C.ApplyCapPreview = caps.Add;
            r.C.PreviewWithCap = true;
            Assert.That(r.C.OnCallback(name, new object[] { 3 }), Is.True, name);
            Assert.That(caps, Is.EqualTo(new[] { false }), name);
            Assert.That(r.C.PreviewWithCap, Is.False, name);
        }
    }

    /// <summary>OnCheckPreviewWithCap (:814-828): hair shop only; the cap slot follows the box, and a hidden cap slot gives the notice.</summary>
    [GameData]
    [Test]
    public void CheckPreviewWithCapFollowsTheBoxAndNoticesAHiddenCap()
    {
        var r = new Rig();
        r.C.CapSlotHidden = () => true;
        r.C.OnPacket(Rig.Open(1));   // kind 1 = hair
        var caps = new List<bool>();
        r.C.ApplyCapPreview = caps.Add;
        r.C.OnCallback("OnCheckPreviewWithCap", new object[] { true });
        Assert.That(caps, Is.EqualTo(new[] { true }));
        Assert.That(r.C.PreviewWithCap, Is.True);
        Assert.That(r.Notices, Has.Count.EqualTo(1), "the cap slot is hidden: the notice");
        Assert.That(r.NoticeTypes, Is.EqualTo(new[] { SystemTextController.Warning }), "0x270: type 1 Warning");
        Assert.That(r.NoticeLogs, Is.EqualTo(new[] { false }), "uibeautyshopdialog.cpp:824: FUN_141275260(0x270, 1, 0) does not log to chat");
        r.C.OnCallback("OnCheckPreviewWithCap", new object[] { false });
        Assert.That(caps, Is.EqualTo(new[] { true, false }));
        Assert.That(r.Notices, Has.Count.EqualTo(1), "no notice when unchecking");

        var r2 = new Rig();
        var o2 = Rig.Open(1);
        o2.Shop = o2.Shop with { Category = 2 };   // not hair
        r2.C.OnPacket(o2);
        r2.C.ApplyCapPreview = caps.Add;
        caps.Clear();
        r2.C.OnCallback("OnCheckPreviewWithCap", new object[] { true });
        Assert.That(caps, Is.Empty, "other shops ignore the box");
    }

    /// <summary>The notice of another outfit tab (uibeautyshopdialog.cpp:1679-1700, 1769-1779): a tab that ran out shows a box whose OK looks at the worn cap again, a
    /// chosen tab does it at once; the hair shop only.</summary>
    [GameData]
    [Test]
    public void AnExpiredOutfitTabAsksAndLooksAtTheCapAgain()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open(1));
        var caps = new List<bool>();
        int looked = 0;
        r.C.ApplyCapPreview = caps.Add;
        r.C.IsEquipCap = () => { looked++; return true; };
        r.C.PreviewWithCap = true;
        r.C.OnCodiTabChanged(false);
        Assert.That(r.Boxes, Has.Count.EqualTo(1));
        Assert.That((r.Boxes[0].Type, looked), Is.EqualTo((0, 0)));
        Assert.That(r.Boxes[0].InvokeCallback(1, null), Is.True);
        Assert.That(looked, Is.Zero, "only OK");
        Assert.That(r.Boxes[0].InvokeCallback(0, null), Is.True);
        Assert.That((looked, caps.Single()), Is.EqualTo((1, true)));
        r.C.PreviewWithCap = false;
        r.C.OnCodiTabChanged(true);
        Assert.That(r.Boxes, Has.Count.EqualTo(1), "a chosen tab shows no box");
        Assert.That((looked, caps[^1]), Is.EqualTo((2, false)));
    }

    /// <summary>Customize::Equipment::SendColors / SendAdded / SendModified / SendRemoved (customize.cpp:1421-1489) and
    /// CItem::WriteItemBody (item.cpp:799, itemextradata.cpp:193,513,646,784) wired through BeautyShopFlow and
    /// BeautyShopDialogController.WireCommit on both KMS (with Context) and GMS2 (without Context).</summary>
    [GameData]
    [Test]
    public void WiredCommitSendsExactBeautyPacketsForAddedModifiedColorsAndRejectsUnaffordable()
    {
        static byte[] Bytes(IProfileOutPacket p, ProtocolProfile prof)
        {
            var w = new Maple2.PacketLib.Tools.ByteWriter();
            p.Write(w, prof);
            return w.Buffer.AsSpan(0, w.Length).ToArray();
        }

        var me = new MyCharacter
        {
            User = new UserBlock { Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = new List<EquipItem>
            {
                new EquipItem
                {
                    Id = 10200001, Uid = 10, Slot = EquipSlot.HR,
                    Color = new EquipColor(new Rgba(10, 20, 30, 255), default, default, 1, 2),
                    Appearance = CreateItem.DefaultAppearance(EquipSlot.HR),
                },
            },
            Outfit2 = new List<EquipItem>(),
        };
        var avatar = new BeautyOwnAvatar(me, _ => 0);
        long nextUid = -1;
        var cust = new BeautyCustomize(avatar)
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = _ => true,
            NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);

        var r = new Rig();
        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.CommitSendsPorted = false;
        r.C.StyleSelectPorted = false;
        r.C.WireCommit(cust);
        Assert.That((r.C.CommitSendsPorted, r.C.StyleSelectPorted), Is.EqualTo((true, true)));

        var open = Rig.Open(BeautyShopDialogController.PageItems);
        open.Context = 0x1122334455667788L;
        r.C.HasItemWithTag = t => t == 9;
        r.C.OnPacket(WithCoupon(open));

        // Preview a new hair (added item)
        var addedHair = cust.CreateItem(10200099);
        addedHair.Color = new EquipColor(new Rgba(0x11, 0x22, 0x33, 0xFF), default, default, 5, 7);
        addedHair.Appearance[0] = 0.75f;
        cust.Equip(addedHair, (int)EquipSlot.HR);

        // Unaffordable buy refuses and sends nothing
        r.C.CanPay = (_, _) => false;
        r.C.OnBillAnswer(0, false);
        Assert.That(r.Sent, Is.Empty, "unaffordable buy sends nothing");

        // Affordable buy with coupon checked commits slot 1 -> BeautyAddedRequest (mode 3)
        r.C.CanPay = (_, _) => true;
        r.C.OnBillAnswer(0, true);
        var addedPkt = r.Sent.OfType<BeautyAddedRequest>().Single();
        Assert.That((addedPkt.ShopId, addedPkt.FreeTry, addedPkt.ItemId, addedPkt.Context),
            Is.EqualTo(((byte)0, (byte)1, 10200099, 0x1122334455667788L)));
        // KMS: 1 (mode) + 1 (shop) + 1 (freeTry) + 4 (id) + 8 (context) + 20 (EquipColor) + 56 (14 hair floats) = 91 bytes
        var kmsBytes = Bytes(addedPkt, ProtocolProfile.Kms2525);
        Assert.That(kmsBytes.Length, Is.EqualTo(91));
        Assert.That(kmsBytes[0], Is.EqualTo(3));
        // GMS2 omits the 8-byte Context: 83 bytes
        var gmsBytes = Bytes(addedPkt, ProtocolProfile.Gms2);
        Assert.That(gmsBytes.Length, Is.EqualTo(83));
        Assert.That(gmsBytes[0], Is.EqualTo(3));

        // Modified color on original item + skin color change -> BeautyColorsRequest (mode 6) + BeautyModifiedRequest (mode 5)
        r.Sent.Clear();
        r.C.OnItemEvent();
        avatar.SetSkinColor(0, 0x00AABBCC);
        me.Equips[0].Color = new EquipColor(new Rgba(0x44, 0x55, 0x66, 0xFF), default, default, 9, 2);
        cust.SelectSlot((int)EquipSlot.HR);
        r.C.OnBillAnswer(0, false);
        var colorPkt = r.Sent.OfType<BeautyColorsRequest>().Single();
        Assert.That((colorPkt.ShopId, colorPkt.Color0, colorPkt.FreeTry), Is.EqualTo(((byte)0, 0x00AABBCC, (byte)0)));
        var modPkt = r.Sent.OfType<BeautyModifiedRequest>().Single();
        Assert.That((modPkt.ShopId, modPkt.FreeTry, modPkt.Uid), Is.EqualTo(((byte)0, (byte)0, 10L)));
        // Mode 5: 1 (mode) + 1 (shop) + 1 (freeTry) + 8 (uid) + 20 (EquipColor) + 56 (14 hair floats) = 87 bytes
        Assert.That(Bytes(modPkt, ProtocolProfile.Kms2525).Length, Is.EqualTo(87));

        // SendRemoved callback emits BeautyRemovedRequest (mode 4)
        r.Sent.Clear();
        cust.SendRemoved(me.Equips[0]);
        var remPkt = r.Sent.OfType<BeautyRemovedRequest>().Single();
        Assert.That(remPkt.Uid, Is.EqualTo(10L));
    }

    [GameData]
    [Test]
    public void PurchaseSyncKeepsNewHairAndSkinColorAfterOnItemEventAndLeave()
    {
        // Customize::vfunc_21/24/25 (customize.cpp:2171,2201,2215): sync clone snapshot before UIBeautyShopDialog::OnItemEvent
        var oldHair = new EquipItem { Uid = 10, Id = 10200001, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) };
        var equips = new List<EquipItem> { oldHair };
        var me = new MyCharacter
        {
            User = new UserBlock { Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = equips,
            Outfit2 = new List<EquipItem>(),
        };
        var avatar = new BeautyOwnAvatar(me, _ => 0);
        long nextUid = -1;
        var cust = new BeautyCustomize(avatar)
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = _ => true,
            NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);

        var r = new Rig();
        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.WireCommit(cust);
        r.C.OnPacket(Rig.Open(BeautyShopDialogController.PageItems));

        // Preview new hair, then server equips the purchased hair with a new real UID and fires OwnItemPutOn
        var previewHair = cust.CreateItem(10200099);
        cust.Equip(previewHair, (int)EquipSlot.HR);
        var serverHair = new EquipItem { Uid = 999, Id = 10200099, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) };
        me.Equips = new List<EquipItem> { serverHair };
        r.C.OnItemPutOn(serverHair);
        Assert.That((me.Equips[0].Uid, me.Equips[0].Id), Is.EqualTo((999L, 10200099)), "OnItemEvent must keep the purchased hair");

        // Server updates color on the purchased hair via ItemUpdate
        var dyedColor = new EquipColor(new Rgba(0x12, 0x34, 0x56, 0xFF), default, default, 3, 4);
        me.Equips[0].Color = dyedColor;
        r.C.OnItemEvent(serverHair.Id);
        Assert.That(me.Equips[0].Color.Primary, Is.EqualTo(dyedColor.Primary), "OnItemEvent must keep the updated hair color");

        // Server updates skin color via UserSkinColor (0x30)
        me.User.Skin = new SkinColor(new Rgba(0x22, 0x33, 0x44, 0xFF), new Rgba(0x55, 0x66, 0x77, 0xFF));
        cust.SaveColors();
        r.C.OnItemEvent();

        // Leaving the shop must retain the purchased hair, color, and skin color instead of reverting to the pre-purchase snapshot
        r.C.Leave();
        Assert.That((me.Equips[0].Uid, me.Equips[0].Id), Is.EqualTo((999L, 10200099)), "Leave must not revert to pre-purchase hair");
        Assert.That(me.Equips[0].Color.Primary, Is.EqualTo(dyedColor.Primary));
        Assert.That(me.User.Skin.Primary, Is.EqualTo(new Rgba(0x22, 0x33, 0x44, 0xFF)));
    }

    static List<int> FindColorableHairIds(GameTables tables, int want)
    {
        var found = new List<int>(want);
        for (int id = 10200001; id <= 10200400 && found.Count < want; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.ForItem(d);
            if (m is { ColorEnabled: true } && tables.ColorPalettes.Rows(m.Palette).Count > 0)
                found.Add(id);
        }
        return found;
    }

    /// <summary>SetGuideInfo (@0x1418cb750, uibeautyshopdialog.cpp:2081-2108): the hair and makeup shops show the guide panel
    /// (guideCategory "hair" / "makeUp" with the Client::Constants movie path), the other kinds leave it hidden.</summary>
    [GameData]
    [TestCase(BeautyShopDialogController.KindHair, true)]
    [TestCase(BeautyShopDialogController.KindMakeup, true)]
    [TestCase(4, false)]
    public void TheHairAndMakeupShopsShowTheGuidePanel(int kind, bool shown)
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var hairs = FindColorableHairIds(tables, 1);
        Assume.That(hairs.Count, Is.EqualTo(1));
        r.Cu.EditItemId = hairs[0];
        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems, SlotCount = 3, SavedStyles = 0, Context = 42,
            Shop = new BeautyShopData(7, kind, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[] { new BeautyShopItem(hairs[0], 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")) },
        });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        var guide = r.Host.Child("m_movieGuideDialog");
        if (!shown)
        {
            Assert.That(guide == null || !Equals(r.Host.Get(guide, "visible"), true), "no guide info: the movie makes no panel");
            return;
        }
        {
            Assert.That(guide, Is.Not.Null, "the movie places the panel");
            Assert.That(r.Host.Get(guide, "visible"), Is.EqualTo(true));
            string left = Rt.ToString(r.Host.Get(r.Host.Get(guide, "m_descLeftClick"), "text"));
            Assert.That(left, Is.Not.Empty, "the category's mouse hint is set");
            // the movie's VideoPlayer (BeautyShopGuideMovieDialog.initData: 320x200, looped, play(path)) is what the host's MovieVideo
            // draws: it is on the stage, plays the category's path from Client::Constants, and its stop (close) takes it off
            var player = r.Host.Get(guide, "m_moviePlayer") as AsVideo;
            Assert.That(player, Is.Not.Null, "the guide movie has its VideoPlayer");
            string want = kind == BeautyShopDialogController.KindHair ? tables.HairGuideMoviePath : tables.MakeUpGuideMoviePath;
            Assert.That(want, Does.EndWith(kind == BeautyShopDialogController.KindHair ? "Customize_Hair.usm" : "Customize_MakeUp.usm"));
            Assert.That(PlayerField(r.Host, player, "m_url"), Is.EqualTo(want), "it plays the category's guide movie");
            Assert.That(Rt.ToBoolean(PlayerField(r.Host, player, "m_loop")), Is.True, "looped (setLoop(true))");
            Assert.That(Rt.ToBoolean(PlayerField(r.Host, player, "m_stop")), Is.False, "playing");
            Assert.That(player.OnStage, Is.True);
        }
    }

    /// <summary>A scaleform.ms2.video.VideoPlayer's own field, read as the host's MovieVideo reads it.</summary>
    static object PlayerField(UiHost host, object v, string name)
    {
        object r = null;
        var n = new Name(name, new[] { Ns.Public, Ns.Protected, Ns.Get(NsKind.Internal, "scaleform.ms2.video") });
        host.RT.Guard("get " + name, () => r = host.RT.GetProperty(v, n));
        return r;
    }

    /// <summary>Runtime failing-before test for UIBeautyShopDialog::BuildPage -> vfunc_84/vfunc_87 (@0x1418c5dc0/:1084):
    /// uses only pre-existing controller API so it compiles and fails at runtime against the unfixed base.</summary>
    [GameData]
    [Test]
    public void BuildPagePopulatesMovieStyleListFromServerItems()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var hairs = FindColorableHairIds(tables, 2);
        Assert.That(hairs.Count, Is.EqualTo(2));
        int wornId = hairs[0], shopId = hairs[1];
        r.Cu.EditItemId = wornId;
        r.C.ItemInfo = id =>
        {
            var d = tables.Items.Get(id);
            if (d == null) return null;
            return new (string, object)[]
            {
                ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", ItemIcon.Path(id, d.SlotIcon)),
                ("editable", false), ("isSkinBg", false), ("isHideSlot", false), ("itemmovie", ""),
            };
        };
        var pkt = new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            SavedStyles = 0,
            Context = 42,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[] { new BeautyShopItem(shopId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")) },
        };
        r.C.OnPacket(pkt);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        var customStyle = r.Host.Child("m_customStyle");
        Assert.That(customStyle, Is.Not.Null);
        var dp = r.Host.Get(r.Host.Get(customStyle, "m_items"), "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(dp, "length")), Is.GreaterThanOrEqualTo(2),
            "uibeautyshopdialog style list must be populated on BuildPage");
        var row0 = r.Host.Invoke(dp, "requestItemAt", 0);
        var row1 = r.Host.Invoke(dp, "requestItemAt", 1);
        Assert.That(Rt.ToString(r.Host.Get(row0, "itemid")), Is.EqualTo(wornId.ToString()));
        Assert.That(Rt.ToString(r.Host.Get(row1, "itemid")), Is.EqualTo(shopId.ToString()));
    }

    /// <summary>UIBeautyShopDialog::FUN_1418c8ee0 (:1658-1659), ShowItem (@0x1418c7180 :1247), vfunc_84/vfunc_87 (@0x1418c5dc0/:1084),
    /// FUN_1418c6580 (:1122), FUN_1418c6870 (:1155), SelectAndShowItem (:1327), OnClickReset (:1902) and FUN_1418ca240 (:1878):
    /// BuildPage populates both the style grid (worn hair first, deduplicated, achieve-missing rows hidden, level-locked marked) and the
    /// colour palette; OnChangeItem updates buildCurrentItem; OnClickReset and OnItemEvent rebuild the grid.</summary>
    [GameData]
    [Test]
    public void BuildPagePopulatesStyleGridAndColorPaletteAndChangeItemUpdatesPalette()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var hairs = FindColorableHairIds(tables, 4);
        Assert.That(hairs.Count, Is.EqualTo(4), "data set has at least 4 colorable hairs");
        int wornId = hairs[0], shopA = hairs[1], lockedLvl = hairs[2], hiddenAch = hairs[3];

        var wornHair = new EquipItem { Uid = 10, Id = wornId, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) };
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = new List<EquipItem> { wornHair },
            Outfit2 = new List<EquipItem>(),
        };
        var avatar = new BeautyOwnAvatar(me, _ => 0);
        long nextUid = -1;
        var cust = new BeautyCustomize(avatar)
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = id => tables.Items.Get(id) != null,
            NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);

        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.PlayerLevel = () => me.User.Level;
        r.C.HasItemData = id => tables.Items.Get(id) != null;
        r.C.ItemInfo = id =>
        {
            var d = tables.Items.Get(id);
            if (d == null) return null;
            return new (string, object)[]
            {
                ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", ItemIcon.Path(id, d.SlotIcon)),
                ("editable", false), ("isSkinBg", false), ("isHideSlot", false), ("itemmovie", ""),
            };
        };
        r.C.AchieveRowLock = (ach, _) => ach == 999999 ? (false, false) : (true, false);
        r.C.IsItemShown = id => me.Equips.Any(e => e.Id == id);
        r.C.EquipPreview = id =>
        {
            var item = cust.CreateItem(id);
            if (item != null) cust.Equip(item, (int)EquipSlot.HR);
        };
        r.C.SelectId = cust.SelectId;
        int showCalls = 0;
        r.C.CurrentItemData = (id, mode, flags) =>
        {
            showCalls++;
            return ItemColoringPayload.BuildBeautyItem(cust, id, mode, flags, tables);
        };

        var pkt = new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            SavedStyles = 0,
            Context = 42,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[]
            {
                new BeautyShopItem(shopA, 2, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
                new BeautyShopItem(wornId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
                new BeautyShopItem(lockedLvl, 0, 50, 0, 0, new BeautyPayment(1, 0, 530, "")),
                new BeautyShopItem(hiddenAch, 0, 0, 999999, 1, new BeautyPayment(1, 0, 530, "")),
            },
        };
        r.C.OnPacket(pkt);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        Assert.That(r.Host.Player.RT.Errors, Is.Empty);
        Assert.That(r.C.BuiltItemIds, Is.EqualTo(new[] { wornId, shopA, lockedLvl }),
            "worn hair first, deduplicated, achieve-missing row hidden");

        var customStyle = r.Host.Child("m_customStyle");
        Assert.That(customStyle, Is.Not.Null);
        var itemsList = r.Host.Get(customStyle, "m_items");
        var dp = r.Host.Get(itemsList, "dataProvider");
        int dpLen = Rt.ToInt32(r.Host.Get(dp, "length"));
        Assert.That(dpLen, Is.GreaterThanOrEqualTo(3), "TileCacheList dataProvider must be populated");

        var row0 = r.Host.Invoke(dp, "requestItemAt", 0);
        var row1 = r.Host.Invoke(dp, "requestItemAt", 1);
        var row2 = r.Host.Invoke(dp, "requestItemAt", 2);
        Assert.That((Rt.ToString(r.Host.Get(row0, "itemid")), Rt.ToBoolean(r.Host.Get(row0, "my")), Rt.ToInt32(r.Host.Get(row0, "idx"))),
            Is.EqualTo((wornId.ToString(), true, 1)), "row 0 is worn hair with its shop index");
        Assert.That((Rt.ToString(r.Host.Get(row1, "itemid")), Rt.ToBoolean(r.Host.Get(row1, "my")), Rt.ToInt32(r.Host.Get(row1, "saleTag")), Rt.ToBoolean(r.Host.Get(row1, "saleLock"))),
            Is.EqualTo((shopA.ToString(), false, 2, false)), "row 1 is unlocked shop item");
        Assert.That((Rt.ToString(r.Host.Get(row2, "itemid")), Rt.ToBoolean(r.Host.Get(row2, "saleLock"))),
            Is.EqualTo((lockedLvl.ToString(), true)), "row 2 is level-locked");

        // Colour palette populated via ShowItem -> buildCurrentItem
        var customColor = r.Host.Child("m_customColor");
        Assert.That(customColor, Is.Not.Null);
        var colorList = r.Host.Get(customColor, "m_colorList");
        var colorDp = r.Host.Get(colorList, "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(colorDp, "length")), Is.GreaterThan(0), "colour palette must be populated");

        // Selecting another hairstyle via OnChangeItem previews it and calls ShowItem
        int beforePick = showCalls;
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { shopA.ToString(), 0 }), Is.True);
        Assert.That(showCalls, Is.GreaterThan(beforePick), "OnChangeItem must invoke ShowItem");
        Assert.That(cust.EditItemId, Is.EqualTo(shopA));
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Child("m_save"), "enabled")), Is.True);

        // Reset restores worn hair and rebuilds the list (vfunc_85)
        Assert.That(r.C.OnCallback("OnClickReset", Array.Empty<object>()), Is.True);
        Assert.That(cust.EditItemId, Is.EqualTo(wornId));
        Assert.That(r.C.BuiltItemIds[0], Is.EqualTo(wornId));

        // After a buy completes (OnItemEvent), vfunc_84 rebuilds the grid with the newly worn hair first
        me.Equips = new List<EquipItem> { new() { Uid = 555, Id = shopA, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) } };
        r.C.OnItemPutOn(Kept(shopA));
        Assert.That(r.C.BuiltItemIds, Is.EqualTo(new[] { shopA, wornId, lockedLvl }), "new worn hair moves to row 0");
    }

    /// <summary>UIBeautyShopDialog::vfunc_86 (@0x1418c5ec0, uibeautyshopdialog.cpp:1054-1079): PageColors on ShopKind 4
    /// populates buildCurrentItem with skincolor and skinSelectedIndex. GMS2 data has no item 10100001 (companion:
    /// <see cref="Gms2SkinColorPageReturnsNullPayloadWhenAvatarColorItemAbsent"/>).</summary>
    [GameData("kms")]
    [Test]
    public void SkinColorPagePopulatesSkinPaletteViaVfunc86()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no avatar colour item 10100001, so no skin palette");
        var r = new Rig();
        var tables = r.Model.Tables;
        var hair = FindColorableHairIds(tables, 1)[0];
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Skin = new SkinColor(new Rgba(0xee, 0xd0, 0xb0, 0xff), new Rgba(0xcc, 0xaa, 0x88, 0xff)) },
            Equips = new List<EquipItem> { new() { Uid = 10, Id = hair, Slot = EquipSlot.HR } },
            Outfit2 = new List<EquipItem>(),
        };
        var cust = new BeautyCustomize(new BeautyOwnAvatar(me, _ => 0))
        {
            IsAvatarColorId = id => id == WornEquipment.AvatarColorItemId,
        };
        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.IsItemShown = _ => false;
        r.C.SelectId = cust.SelectId;
        r.C.SkinColorData = id => ItemColoringPayload.BuildBeautySkinColor(cust, id, tables);

        var pkt = new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageColors,
            Shop = new BeautyShopData(7, 4, 0, false, 0, 0, false, Pay, Recolor),
        };
        r.C.OnPacket(pkt);
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();

        Assert.That(r.Host.Player.RT.Errors, Is.Empty);
        var customColor = r.Host.Child("m_customColor");
        Assert.That(customColor, Is.Not.Null);
        var colorList = r.Host.Get(customColor, "m_colorList");
        var colorDp = r.Host.Get(colorList, "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(colorDp, "length")), Is.GreaterThan(0), "skin colour palette must be populated");
    }

    /// <summary>GetPaletteId (@0x1418cbdc0, uibeautyshopdialog.cpp:2193-2205): the talking npc's own palette replaces the skin item's
    /// when the colour table has one of the npc's id. Npc 11000072 sells ten colours more than the item's palette.</summary>
    [GameData("kms")]
    [Test]
    public void TheSkinColoursAreTheTalkingNpcsPalette()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has no avatar colour item 10100001, so no skin palette");
        var r = new Rig();
        var tables = r.Model.Tables;
        var cust = new BeautyCustomize(new BeautyOwnAvatar(new MyCharacter
        {
            User = new UserBlock { Level = 10 }, Equips = new List<EquipItem>(), Outfit2 = new List<EquipItem>(),
        }, _ => 0));
        int Colours(int npc)
        {
            r.C.NpcPalette = npc;
            var d = ItemColoringPayload.BuildBeautySkinColor(cust, WornEquipment.AvatarColorItemId, tables, shopPalette: r.C.ShopPalette);
            return ((System.Collections.ICollection)d["skincolor"]).Count;
        }
        int own = tables.ItemModels.ForItem(tables.Items.Get(WornEquipment.AvatarColorItemId)).Palette;
        Assert.That(Colours(0), Is.EqualTo(tables.ColorPalettes.Rows(own).Count).And.EqualTo(20));
        Assert.That(Colours(11000072), Is.EqualTo(30));
        Assert.That(Colours(11000001), Is.EqualTo(20), "an npc without a palette of its own");
        Assert.That(r.C.ShopPalette, Is.EqualTo(0));
    }

    /// <summary>The shop palette on both data sets: every npc palette of the colour table is used, an id without one is 0.</summary>
    [GameData]
    [Test]
    public void TheShopPaletteIsTheNpcsOnlyWhenTheTableHasIt()
    {
        var r = new Rig();
        Assert.That(r.Model.Tables.ColorPalettes.Rows(11000072).Count, Is.GreaterThan(0));
        r.C.NpcPalette = 11000072;
        Assert.That(r.C.ShopPalette, Is.EqualTo(11000072));
        r.C.NpcPalette = 11000001;
        Assert.That(r.C.ShopPalette, Is.EqualTo(0));
    }

    /// <summary>GMS2 companion for <see cref="SkinColorPagePopulatesSkinPaletteViaVfunc86"/>: GMS2 data has no item 10100001,
    /// so BuildBeautySkinColor returns null cleanly without throwing.</summary>
    [GameData("gms2")]
    [Test]
    public void Gms2SkinColorPageReturnsNullPayloadWhenAvatarColorItemAbsent()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        Assert.That(tables.Items.Get(WornEquipment.AvatarColorItemId), Is.Null);
        var hair = FindColorableHairIds(tables, 1)[0];
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10 },
            Equips = new List<EquipItem> { new() { Uid = 10, Id = hair, Slot = EquipSlot.HR } },
            Outfit2 = new List<EquipItem>(),
        };
        var cust = new BeautyCustomize(new BeautyOwnAvatar(me, _ => 0))
        {
            IsAvatarColorId = id => id == WornEquipment.AvatarColorItemId,
        };
        Assert.That(ItemColoringPayload.BuildBeautySkinColor(cust, WornEquipment.AvatarColorItemId, tables), Is.Null);
    }

    /// <summary>The global skin shop takes its colours from the gender's base skin item (defaultitems slot SK), not from the
    /// avatar colour item, which its older data lacks.</summary>
    [GameData("gms2")]
    [TestCase(0, 1)]
    [TestCase(1, 2)]
    public void TheGlobalSkinColoursAreTheGendersSkinItems(int gender, int item)
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        Packs();
        int skin = WornEquipment.SkinColorItem(packs, gender);
        Assert.That(skin, Is.EqualTo(item));
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Gender = (byte)gender },
            Equips = new List<EquipItem> { new() { Uid = 10, Id = FindColorableHairIds(tables, 1)[0], Slot = EquipSlot.HR } },
            Outfit2 = new List<EquipItem>(),
        };
        var cust = new BeautyCustomize(new BeautyOwnAvatar(me, _ => 0)) { IsAvatarColorId = id => id == skin };
        r.C.Customize = cust;
        r.C.IsItemShown = _ => false;
        r.C.SelectId = cust.SelectId;
        r.C.SkinColorItem = () => skin;
        r.C.SkinColorData = id => ItemColoringPayload.BuildBeautySkinColor(cust, id, tables);
        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageColors,
            Shop = new BeautyShopData(7, 4, 0, false, 0, 0, false, Pay, Recolor),
        });
        for (int i = 0; i < 5; i++) r.Host.Player.Tick();
        Assert.That(r.Host.Player.RT.Errors, Is.Empty);
        var colours = r.Host.Get(r.Host.Get(r.Host.Child("m_customColor"), "m_colorList"), "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(colours, "length")), Is.GreaterThan(0));
        Assert.That(cust.EditItemId, Is.EqualTo(item));
        // its second colour is the palette's channel 1 as the skin's always is, so a character's own colours are found in the list
        var row = tables.ColorPalettes.Rows(tables.ItemModels.ForItem(tables.Items.Get(item)).Palette).Last(x => x.Ch1 != x.Ch2);
        cust.SetSkinColor(0, unchecked((int)row.Ch0));
        cust.SetSkinColor(1, unchecked((int)row.Ch1));
        foreach (var (list, at) in new[]
        {
            (ItemColoringPayload.BuildBeautySkinColor(cust, item, tables), ("skincolor", "skinSelectedIndex")),
            (ItemColoringPayload.BuildBeautyItem(cust, item, 1, 1, tables), ("color", "colorSelectedIndex")),
        })
        {
            var shown = (List<Dictionary<string, object>>)list[at.Item1];
            Assert.That((int)list[at.Item2], Is.GreaterThanOrEqualTo(0), at.Item1);
            Assert.That(shown[(int)list[at.Item2]]["ch2Color"], Is.EqualTo(row.Ch1), at.Item1);
        }
    }

    /// <summary>The Korean client always uses the avatar colour item.</summary>
    [GameData("kms")]
    [Test]
    public void TheKoreanSkinColoursAreTheAvatarColourItems()
    {
        DataSets.IgnoreWhenKmsSlotHoldsGms2Data("GMS2 data has the global rule");
        Packs();
        Assert.That(WornEquipment.SkinColorItem(packs, 0), Is.EqualTo(WornEquipment.AvatarColorItemId));
        Assert.That(WornEquipment.SkinColorItem(packs, 1), Is.EqualTo(WornEquipment.AvatarColorItemId));
    }

    [Test, GameData]
    public void PreviewStyleAndColorRevertOnDefaultAndLeaveWithoutBuying()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var hairs = FindColorableHairIds(tables, 2);
        int wornId = hairs[0], shopA = hairs[1];
        var model = tables.ItemModels.ForItem(tables.Items.Get(wornId));
        var rows = tables.ColorPalettes.Rows(model.Palette);
        Assert.That(rows.Count, Is.GreaterThanOrEqualTo(2));
        var origRow = rows[0];
        var newRow = rows[1];
        static Rgba WordToRgba(uint v) => new((byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24));
        var origColor = new EquipColor(WordToRgba(origRow.Ch0), WordToRgba(origRow.Ch1), WordToRgba(origRow.Ch2), origRow.ColorSN, origRow.PaletteId);

        var wornHair = new EquipItem { Uid = 10, Id = wornId, Slot = EquipSlot.HR, Color = origColor, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) };
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = new List<EquipItem> { wornHair },
            Outfit2 = new List<EquipItem>(),
        };
        var avatar = new BeautyOwnAvatar(me, _ => 0);
        long nextUid = -1;
        var cust = new BeautyCustomize(avatar)
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = id => tables.Items.Get(id) != null,
            NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);
        var colorEdit = new ItemColoringOwnCustomize(cust, tables.ColorPalettes, _ => false);

        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.PlayerLevel = () => me.User.Level;
        r.C.HasItemData = id => tables.Items.Get(id) != null;
        r.C.ItemInfo = id => new (string, object)[]
        {
            ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", ""),
            ("editable", false), ("isSkinBg", false), ("isHideSlot", false), ("itemmovie", ""),
        };
        r.C.IsItemShown = id => me.Equips.Any(e => e.Id == id);
        r.C.EquipPreview = id => { if (cust.CreateItem(id) is { } it) cust.Equip(it, (int)EquipSlot.HR); };
        r.C.SelectId = cust.SelectId;
        r.C.ApplyPalette = (pal, sn) => colorEdit.ApplyPalette(pal, sn);
        int showCalls = 0;
        r.C.CurrentItemData = (id, mode, flags) => { showCalls++; return ItemColoringPayload.BuildBeautyItem(cust, id, mode, flags, tables); };

        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 42,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[]
            {
                new BeautyShopItem(shopA, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
                new BeautyShopItem(wornId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
            },
        });
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();

        int previewRedresses = 0;
        me.PreviewWornReplaced += () => previewRedresses++;

        // Pick a style and colour: live worn list updates immediately before Change and signals 3D redress
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { shopA.ToString(), 0 }), Is.True);
        Assert.That(me.Equips.Single(e => e.Slot == EquipSlot.HR).Id, Is.EqualTo(shopA));
        Assert.That(previewRedresses, Is.EqualTo(1), "picking a style must signal 3D redress");
        var swatch = r.Host.Obj(("paletteID", (uint)newRow.PaletteId), ("colorSN", (uint)newRow.ColorSN));
        Assert.That(r.C.OnCallback("OnChangeColor", new object[] { 0, "hair", swatch }), Is.True);
        Assert.That(me.Equips.Single(e => e.Slot == EquipSlot.HR).Color.Index, Is.EqualTo(newRow.ColorSN));
        Assert.That(previewRedresses, Is.EqualTo(2), "picking a colour must signal 3D redress");
        Assert.That(r.C.PickedColor, Is.EqualTo(((uint)newRow.PaletteId, (uint)newRow.ColorSN)));

        // Default (OnClickReset) restores original hair & colour, clears stale PickedColor, refreshes ShowItem, and signals 3D redress
        int showsBeforeReset = showCalls;
        int redressesBeforeReset = previewRedresses;
        Assert.That(r.C.OnCallback("OnClickReset", Array.Empty<object>()), Is.True);
        var afterReset = me.Equips.Single(e => e.Slot == EquipSlot.HR);
        Assert.That((afterReset.Id, afterReset.Color.Index), Is.EqualTo((wornId, origRow.ColorSN)));
        Assert.That(r.C.PickedColor, Is.Not.EqualTo(((uint)newRow.PaletteId, (uint)newRow.ColorSN)), "Default must not retain picked colour");
        Assert.That(showCalls, Is.GreaterThan(showsBeforeReset), "Default must refresh colour UI via ShowItem");
        Assert.That(previewRedresses, Is.GreaterThan(redressesBeforeReset), "Default must signal 3D redress");
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Child("m_save"), "enabled")), Is.False);
        Assert.That(Rt.ToBoolean(r.Host.Get(r.Host.Child("m_reset"), "enabled")), Is.False);

        // Pick a style and Leave without buying: reverts worn list to original hair and signals 3D redress
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { shopA.ToString(), 0 }), Is.True);
        Assert.That(me.Equips.Single(e => e.Slot == EquipSlot.HR).Id, Is.EqualTo(shopA));
        int beforeLeave = previewRedresses;
        r.C.Leave();
        Assert.That(me.Equips.Single(e => e.Slot == EquipSlot.HR).Id, Is.EqualTo(wornId));
        Assert.That(previewRedresses, Is.GreaterThan(beforeLeave), "leaving without buying must signal 3D redress");
    }

    [Test, GameData]
    public void PreviewHeadgearHidesCapOnOpenTogglesBothWaysAndRestoresOnClose()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var hairs = FindColorableHairIds(tables, 2);
        int wornId = hairs[0], shopA = hairs[1];
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = new List<EquipItem>
            {
                new() { Uid = 10, Id = wornId, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
                new() { Uid = 20, Id = 11300000, Slot = EquipSlot.CP, Appearance = CreateItem.DefaultAppearance(EquipSlot.CP) },
            },
            Outfit2 = new List<EquipItem>(),
        };
        var avatar = new BeautyOwnAvatar(me, _ => 0);
        long nextUid = -1;
        var cust = new BeautyCustomize(avatar)
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = id => tables.Items.Get(id) != null,
            NewItem = id => new EquipItem { Id = id, Slot = EquipSlot.HR, Appearance = CreateItem.DefaultAppearance(EquipSlot.HR) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);

        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.PlayerLevel = () => me.User.Level;
        r.C.HasItemData = id => tables.Items.Get(id) != null;
        r.C.ItemInfo = id => new (string, object)[]
        {
            ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", ""),
            ("editable", false), ("isSkinBg", false), ("isHideSlot", false), ("itemmovie", ""),
        };
        r.C.IsEquipCap = () => me.Equips.Any(e => e.Slot == EquipSlot.CP);
        r.C.IsItemShown = id => me.Equips.Any(e => e.Id == id);
        r.C.EquipPreview = id => { if (cust.CreateItem(id) is { } it) cust.Equip(it, (int)EquipSlot.HR); };
        r.C.SelectId = cust.SelectId;
        r.C.ApplyCapPreview = show => { if (show) cust.ShowSlot(EquipSlot.CP); else cust.HideSlot(EquipSlot.CP); };

        int hiddenChanges = 0;
        me.HiddenSlotsChanged += () => hiddenChanges++;

        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 42,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[] { new BeautyShopItem(shopA, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")) },
        });
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();

        Assert.That(avatar.HiddenSlots, Does.Contain(EquipSlot.CP), "hair shop hides cap on open while Preview Headgear is off");
        Assert.That(me.HiddenSlots, Does.Contain(EquipSlot.CP));
        Assert.That(hiddenChanges, Is.EqualTo(1));
        Assert.That(me.Equips.Any(e => e.Slot == EquipSlot.CP), Is.True, "cap stays worn while hidden");
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Any(e => e.Slot == EquipSlot.CP), Is.False,
            "3D look must omit hidden cap slot");

        Assert.That(r.C.OnCallback("OnCheckPreviewWithCap", new object[] { true }), Is.True);
        Assert.That(avatar.HiddenSlots, Does.Not.Contain(EquipSlot.CP), "checking Preview Headgear shows cap");
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Any(e => e.Slot == EquipSlot.CP), Is.True,
            "3D look must include cap when Preview Headgear is checked");
        Assert.That(hiddenChanges, Is.EqualTo(2));

        Assert.That(r.C.OnCallback("OnCheckPreviewWithCap", new object[] { false }), Is.True);
        Assert.That(avatar.HiddenSlots, Does.Contain(EquipSlot.CP), "unchecking Preview Headgear hides cap again");
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Any(e => e.Slot == EquipSlot.CP), Is.False);
        Assert.That(hiddenChanges, Is.EqualTo(3));

        Assert.That(r.C.OnCallback("OnCheckPreviewWithCap", new object[] { true }), Is.True);
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { shopA.ToString(), 0 }), Is.True);
        Assert.That(avatar.HiddenSlots, Does.Contain(EquipSlot.CP), "picking a new style forces Preview Headgear off and hides cap");

        int beforeClose = hiddenChanges;
        r.C.Close();
        Assert.That(avatar.HiddenSlots, Does.Not.Contain(EquipSlot.CP), "closing beauty shop (vfunc_67) must restore cap");
        Assert.That(WornEquips.Look(me.Equips, me.Outfit2, true, me.HiddenSlots).Any(e => e.Slot == EquipSlot.CP), Is.True,
            "3D look must restore cap on close");
        Assert.That(hiddenChanges, Is.GreaterThan(beforeClose));
    }

    /// <summary>FUN_1418cbc70 (uibeautyshopdialog.cpp:2163-2177): isEquipCap is only true in the hair shop (ShopKind == 1);
    /// non-hair shops (makeup, face, skin) must send isEquipCap = false even when the player wears a cap.</summary>
    [Test, GameData]
    public void IsEquipCapIsGatedOnHairShopKind()
    {
        var r = new Rig();
        int capQueries = 0;
        r.C.IsEquipCap = () => { capQueries++; return true; };

        // Makeup shop (ShopKind = 2): wearing a cap must not enable Preview Headgear
        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 1,
            Shop = new BeautyShopData(8, 2, 0, false, 0, 0, false, Pay, Recolor),
        });
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(capQueries, Is.EqualTo(0), "non-hair shop must not report isEquipCap = true");

        // Hair shop (ShopKind = 1): wearing a cap enables Preview Headgear
        var rHair = new Rig();
        int hairCapQueries = 0;
        rHair.C.IsEquipCap = () => { hairCapQueries++; return true; };
        rHair.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 2,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
        });
        for (int i = 0; i < 3; i++) rHair.Host.Player.Tick();
        Assert.That(hairCapQueries, Is.EqualTo(1), "hair shop must query IsEquipCap");
        var customStyle = rHair.Host.Child("m_customStyle");
        var chk = rHair.Host.Get(customStyle, "m_checkPreviewWithCap");
        Assert.That(Rt.ToBoolean(rHair.Host.Get(chk, "enabled")), Is.True);
    }

    /// <summary>WriteItemInfo (@0x140f324f0, unit_140f32290_charactercustomizepayloadwriters.cpp:128-145):
    /// sets editable from ItemModelHead::FUN_1405471d0 (CapEditable) instead of hardcoding false.</summary>
    [Test, GameData]
    public void BuildItemRowSetsEditableFromItemModelCapEditable()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        int editableId = 0, plainId = 0;
        for (int id = 10200000; id < 10300000 && (editableId == 0 || plainId == 0); id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.ForItem(d);
            if (m == null) continue;
            if (m.CapEditable && editableId == 0) editableId = id;
            else if (!m.CapEditable && plainId == 0) plainId = id;
        }
        // Fallback across cap range if all hair presets share one CapEditable flag on a data set
        for (int id = 11300000; id < 11320000 && (editableId == 0 || plainId == 0); id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.ForItem(d);
            if (m == null) continue;
            if (m.CapEditable && editableId == 0) editableId = id;
            else if (!m.CapEditable && plainId == 0) plainId = id;
        }
        Assert.That(editableId, Is.Not.EqualTo(0), "test data must contain a CapEditable item");
        Assert.That(plainId, Is.Not.EqualTo(0), "test data must contain a non-CapEditable item");

        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10 },
            Equips = new List<EquipItem> { new() { Uid = 10, Id = plainId, Slot = EquipSlot.HR } },
            Outfit2 = new List<EquipItem>(),
        };
        var cust = new BeautyCustomize(new BeautyOwnAvatar(me, _ => 0))
        {
            SlotOfId = _ => EquipSlot.HR,
            HasItemData = id => tables.Items.Get(id) != null,
        };
        Assert.That(cust.Init(), Is.True);

        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.PlayerLevel = () => 10;
        r.C.HasItemData = id => tables.Items.Get(id) != null;

        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 9,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[]
            {
                new BeautyShopItem(plainId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
                new BeautyShopItem(editableId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")),
            },
        });
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();

        Assert.That(r.C.BuiltItemIds, Is.EqualTo(new[] { plainId, editableId }));
        var dp = r.Host.Get(r.Host.Get(r.Host.Child("m_customStyle"), "m_items"), "dataProvider");
        var row0 = r.Host.Invoke(dp, "requestItemAt", 0);
        var row1 = r.Host.Invoke(dp, "requestItemAt", 1);
        Assert.That(Rt.ToBoolean(r.Host.Get(row0, "editable")), Is.False, "non-CapEditable item must have editable = false");
        Assert.That(Rt.ToBoolean(r.Host.Get(row1, "editable")), Is.True, "CapEditable item must have editable = true");
    }

    /// <summary>
    /// UIBeautyShopDialog::BuildBillRows (@0x1418ca510, uibeautyshopdialog.cpp:1944) and FUN_1418cb920 (:2070):
    /// without a custom ItemName hook, BeautyShopDialogController must still resolve item names from Model.Tables
    /// so the ShopKind 1 bill populates m_list.category and the coupon checkbox includes the display coupon's name.
    /// </summary>
    [Test, GameData]
    public void BeautyShopBillResolvesEditItemAndCouponNamesFromModelTablesByDefault()
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        int hairId = 0, couponId = 0;
        for (int id = 10200001; id <= 10200200 && hairId == 0; id++)
            if (!string.IsNullOrEmpty(tables.ItemName(id))) hairId = id;
        for (int id = 20300001; id <= 20301000 && couponId == 0; id++)
            if (!string.IsNullOrEmpty(tables.ItemName(id))) couponId = id;
        Assert.That(hairId, Is.Not.EqualTo(0));
        Assert.That(couponId, Is.Not.EqualTo(0));

        r.Cu.EditItemId = hairId;
        r.Cu.IsEditItemColorChanged = true;
        BillData opened = null;
        r.C.OpenBill = b => opened = b;
        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 1,
            Shop = new BeautyShopData(7, BeautyShopDialogController.KindHair, couponId, false, 0, 0, false, Pay, Recolor),
        });
        r.C.ClickSave();

        Assert.That(opened, Is.Not.Null);
        Assert.That(opened!.Category, Is.EqualTo(tables.ItemName(hairId)), "bill category must resolve the edit item's name");
        Assert.That(opened.CheckText, Does.Contain(tables.ItemName(couponId)), "coupon line must include the display coupon's name");
    }

    /// <summary>The first item in [<paramref name="from"/>, <paramref name="to"/>] whose model gives a controller of
    /// <paramref name="kind"/> with every flag of <paramref name="flags"/>, and a check on its lists.</summary>
    static int FindCustomizable(GameTables tables, int from, int to, ItemCustomizeModel.Kind kind, int flags, Func<ItemCustomizeModel, bool> ok)
    {
        for (int id = from; id <= to; id++)
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            var m = tables.ItemModels.CustomizeFor(d);
            if (m.Type == kind && (m.EditFlags & flags) == flags && ok(m)) return id;
        }
        return 0;
    }

    /// <summary>A shop of <paramref name="kind"/> open over the player wearing <paramref name="wornId"/> in <paramref name="slot"/>,
    /// with ShowItem's payload the real BuildBeautyItem, and the item picked (OnChangeItem) so it is the edit item.</summary>
    static (Rig R, MyCharacter Me, BeautyCustomize Cust) CustomizeShop(int wornId, EquipSlot slot, int kind)
    {
        var r = new Rig();
        var tables = r.Model.Tables;
        var me = new MyCharacter
        {
            User = new UserBlock { Level = 10, Skin = new SkinColor(new Rgba(1, 2, 3, 255), new Rgba(4, 5, 6, 255)) },
            Equips = new List<EquipItem> { new() { Uid = 10, Id = wornId, Slot = slot, Appearance = CreateItem.DefaultAppearance(slot) } },
            Outfit2 = new List<EquipItem>(),
        };
        long nextUid = -1;
        var cust = new BeautyCustomize(new BeautyOwnAvatar(me, _ => 0))
        {
            SlotOfId = _ => slot,
            HasItemData = id => tables.Items.Get(id) != null,
            NewItem = id => new EquipItem { Id = id, Slot = slot, Appearance = CreateItem.DefaultAppearance(slot) },
            NextUid = () => nextUid--,
        };
        Assert.That(cust.Init(), Is.True);
        r.C.Customize = cust;
        r.C.SlotOfKind = BeautyStyleDialogController.SlotOfKind;
        r.C.PlayerLevel = () => me.User.Level;
        r.C.HasItemData = id => tables.Items.Get(id) != null;
        r.C.ItemInfo = id => new (string, object)[]
        {
            ("itemname", tables.ItemName(id)), ("itemid", id.ToString()), ("iconpath", ""),
            ("editable", false), ("isSkinBg", false), ("isHideSlot", false), ("itemmovie", ""),
        };
        r.C.IsItemShown = id => me.Equips.Any(e => e.Id == id);
        r.C.EquipPreview = id => { if (cust.CreateItem(id) is { } it) cust.Equip(it, (int)slot); };
        r.C.SelectId = cust.SelectId;
        r.C.CurrentItemData = (id, mode, flags) => ItemColoringPayload.BuildBeautyItem(cust, id, mode, flags, tables);
        r.C.OnPacket(new BeautyShopPacket(0)
        {
            Kind = BeautyShopDialogController.PageItems,
            SlotCount = 3,
            Context = 42,
            Shop = new BeautyShopData(7, kind, 0, false, 0, 0, false, Pay, Recolor),
            Items = new[] { new BeautyShopItem(wornId, 0, 0, 0, 0, new BeautyPayment(1, 0, 530, "")) },
        });
        for (int i = 0; i < 3; i++) r.Host.Player.Tick();
        Assert.That(r.C.OnCallback("OnChangeItem", new object[] { wornId.ToString(), 0 }), Is.True);
        Assert.That(cust.EditItemId, Is.EqualTo(wornId), "the picked item must be the edit item");
        return (r, me, cust);
    }

    /// <summary>UIBeautyShopDialog's item controller (uibeautyshopdialog.cpp:724-757, FUN_140f32a70): a hair whose model has
    /// &lt;customize&gt; shows its size and position pickers in ShowItem's option, OnChangePosition puts every pony part at the
    /// preset's position and rotation, OnChangeSize sets a part's scale; the shop then has a change to pay for.</summary>
    [Test, GameData]
    public void TheHairControllerPickersSetTheWornHairsPositionAndSize()
    {
        var tables = new Rig(load: false).Model.Tables;
        int hair = FindCustomizable(tables, 10200001, 10209999, ItemCustomizeModel.Kind.Hair, 8,
            m => m.PonyCustoms.Count > 0 && m.PonyCustoms[0].Count >= 2 && m.Positions.Count >= 2);
        Assert.That(hair, Is.Not.Zero, "no hair with a position list in the data");
        var part = tables.ItemModels.CustomizeFor(tables.Items.Get(hair));
        TestContext.Progress.WriteLine($"hair {hair}: flags {part.EditFlags}, sliders {part.SliderCount}, positions {part.Positions.Count}");
        var (r, me, cust) = CustomizeShop(hair, EquipSlot.HR, BeautyShopDialogController.KindHair);

        var shown = ItemColoringPayload.BuildBeautyItem(cust, hair, 2, 0, tables);
        Assert.That(shown["optionflag"], Is.EqualTo(part.EditFlags));
        var option = (IDictionary<string, object>)shown["option"];
        Assert.That(((List<object>)option["posdata"]).Count, Is.EqualTo(part.Positions.Count));

        AssertShapeRow(r, changed: false);
        Assert.That(r.C.OnCallback("OnChangePosition", new object[] { 1 }), Is.True);
        AssertShapeRow(r, changed: true);
        var app = me.Equips.Single(e => e.Slot == EquipSlot.HR).Appearance;
        var p = part.PonyCustoms[0][1];
        Assert.That(new[] { app[1], app[2], app[3], app[4], app[5], app[6] },
            Is.EqualTo(new[] { p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.X, p.Rotation.Y, p.Rotation.Z }), "pony part 0 at preset 1");
        Assert.That(part.Selected(app), Is.EqualTo(1));
        var pos = (List<object>)((IDictionary<string, object>)ItemColoringPayload.BuildBeautyItem(cust, hair, 2, 0, tables)["option"])["posdata"];
        Assert.That(((IDictionary<string, object>)pos[1])["selected"], Is.EqualTo(1), "the picker shows preset 1 selected");
        Assert.That(cust.IsEditItemAppearanceChanged, Is.True);

        if ((part.EditFlags & 3) != 0)
        {
            var range = part.RangeAt(0);
            float mid = (range.Min + range.Max) / 2 + (range.Max - range.Min) / 4;
            Assert.That(r.C.OnCallback("OnChangeSize", new object[] { 0, (double)mid }), Is.True);
            float want = range.Reverse ? range.Max - mid + range.Min : mid;
            Assert.That(me.Equips.Single(e => e.Slot == EquipSlot.HR).Appearance[0], Is.EqualTo(want).Within(1e-4));
        }
    }

    /// <summary>The makeup controller of a face decal (CMakeupController): ShowItem's option carries the angle and the position
    /// list; OnChangeDegree keeps the angle in radians, OnChangePosition moves the decal to the preset's x and y.</summary>
    [Test, GameData]
    public void TheDecalControllerPickersSetTheWornDecalsAngleAndPlace()
    {
        var tables = new Rig(load: false).Model.Tables;
        int decal = FindCustomizable(tables, 10300001, 10309999, ItemCustomizeModel.Kind.Decal, 0, m => m.EditFlags != 0);
        if (decal == 0) decal = FindCustomizable(tables, 10400001, 10409999, ItemCustomizeModel.Kind.Decal, 0, m => m.EditFlags != 0);
        Assert.That(decal, Is.Not.Zero, "no face decal with a controller flag in the data");
        var part = tables.ItemModels.CustomizeFor(tables.Items.Get(decal));
        TestContext.Progress.WriteLine($"decal {decal}: flags {part.EditFlags}, positions {part.Positions.Count}");
        var (r, me, cust) = CustomizeShop(decal, EquipSlot.FD, 2);

        var shown = ItemColoringPayload.BuildBeautyItem(cust, decal, 2, 0, tables);
        Assert.That(shown["optionflag"], Is.EqualTo(part.EditFlags));
        var option = (IDictionary<string, object>)shown["option"];
        float[] App() => me.Equips.Single(e => e.Slot == EquipSlot.FD).Appearance;
        if ((part.EditFlags & 4) != 0)
        {
            Assert.That(option.ContainsKey("degreedata"), Is.True);
            Assert.That(r.C.OnCallback("OnChangeDegree", new object[] { 90 }), Is.True);
            Assert.That(App()[3], Is.EqualTo(MathF.PI / 2).Within(1e-4), "the angle kept in radians");
            var deg = (IDictionary<string, object>)((IDictionary<string, object>)ItemColoringPayload.BuildBeautyItem(cust, decal, 2, 0, tables)["option"])["degreedata"];
            Assert.That((double)deg["cur"], Is.EqualTo(90).Within(1e-3));
        }
        if ((part.EditFlags & 8) != 0 && part.Positions.Count >= 2)
        {
            Assert.That(r.C.OnCallback("OnChangePosition", new object[] { 1 }), Is.True);
            Assert.That((App()[0], App()[1]), Is.EqualTo((part.Positions[1].Position.X, part.Positions[1].Position.Y)));
        }
        if ((part.EditFlags & 3) != 0)
        {
            var range = part.RangeAt(0);
            float v = range.Min + (range.Max - range.Min) * 0.75f;
            Assert.That(r.C.OnCallback("OnChangeSize", new object[] { 0, (double)v }), Is.True);
            Assert.That(App()[2], Is.EqualTo(range.Reverse ? range.Max - v + range.Min : v).Within(1e-4));
        }
        Assert.That(cust.IsEditItemAppearanceChanged, Is.True);
        AssertShapeRow(r, changed: true);
    }

    /// <summary>The bill of an edit item with the same style and colour (BuildBillRows @0x1418ca510,
    /// uibeautyshopdialog.cpp:1960-1970): a changed shape is the crop row with the fee's text of 0, else the "none" row with
    /// the common default text. Both are free.</summary>
    static void AssertShapeRow(Rig r, bool changed)
    {
        r.C.FeePriceText = (_, amount) => "p" + amount;
        string Text(string key) => r.Host.Player.Translate?.Invoke(key) ?? "";
        var bill = r.C.BuildBill();
        Assert.That(bill, Is.Not.Null);
        Assert.That((bill.Detail, bill.PriceText, bill.Total), Is.EqualTo(changed
            ? (Text("$s_beauty_crop"), "p0", 0u)
            : (Text("$s_beauty_none"), r.Model.Tables.Common("s_beauty_fee_default"), 0u)));
    }

    static ItemCustomizeModel Hair(string customize, string scale = "<scale min=\"0.5\" max=\"1.5\" />") =>
        ItemCustomizeModel.Read(System.Xml.Linq.XElement.Parse(
            $"<ItemModel>{customize}<slots><slot name=\"HR\">{scale}<asset name=\"a\" />" +
            "<asset name=\"b\" pony=\"1\"><custom icon=\"\" position=\"1,2,3\" rotation=\"0,0,0\" /></asset>" +
            "<asset name=\"c\" pony=\"1\"><custom icon=\"\" position=\"4,5,6\" rotation=\"0,0,0\" /></asset></slot></slots></ItemModel>"));

    /// <summary>CPonyTailController::vfunc_14 (ponytailphysxhelper.cpp:423-431) applies a pony hair's size through SetPartTransform,
    /// which sets part scale 0 and 1 (itemugcmesh.cpp:382-383): the one slider sizes both parts (appearance floats 0 and 7).</summary>
    [Test]
    public void APonyHairsSizeSetsBothPartsScale()
    {
        var part = Hair("<customize scale=\"1\" translation=\"1\" />");
        Assert.That((part.Type, part.Morph, part.SliderCount, part.EditFlags), Is.EqualTo((ItemCustomizeModel.Kind.Hair, false, 1, 9)));
        var app = CreateItem.DefaultAppearance(EquipSlot.HR);
        app[0] = app[7] = 1f;
        Assert.That(part.SetSize(app, 0, 1.25f), Is.True);
        Assert.That((app[0], app[7]), Is.EqualTo((1.25f, 1.25f)), "m_fScale[0] and m_fScale[1]");
        Assert.That(part.GetSize(app, 0), Is.EqualTo(1.25f));
    }

    /// <summary>CItemCustomizeController::vfunc_8 (itemcustomizecontroller_1.cpp:250) sizes only an enabled controller and a value
    /// &gt;= 0 (a NaN fails the compare): no size flag, a NaN, an infinity or a negative value leaves the item as it was.</summary>
    [Test]
    public void SetSizeRefusesANonSizeAndAControllerWithoutSize()
    {
        var part = Hair("<customize scale=\"1\" translation=\"1\" />", "<scale min=\"0\" max=\"2\" />");
        var app = CreateItem.DefaultAppearance(EquipSlot.HR);
        app[0] = app[7] = 1f;
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0.5f })
        {
            Assert.That(part.SetSize(app, 0, bad), Is.False, bad.ToString());
            Assert.That((app[0], app[7]), Is.EqualTo((1f, 1f)), bad + ": unchanged");
        }
        var reversed = Hair("<customize scale=\"1\" />", "<scale min=\"0\" max=\"2\" reverse=\"1\" />");
        Assert.That(reversed.SetSize(app, 0, 3f), Is.False, "a reversed range: 2 - 3 + 0 is below 0");
        var fixedSize = Hair("<customize scale=\"0\" translation=\"1\" />");
        Assert.That(fixedSize.SetSize(app, 0, 1.5f), Is.False, "no size flag: the controller is not enabled for a size");
        Assert.That((app[0], app[7]), Is.EqualTo((1f, 1f)));
        Assert.That(part.SetSize(app, 0, 0f), Is.True, "0 is a size");
    }

    /// <summary>A preview item the player does not own starts from its extra data's vfunc_4 (CItemData::CreateExtraData,
    /// itemdata.cpp:1430-1450, from CItem::FUN_140523c40 in CloneItems::CreateItem): a hair that takes its size from the item gets a
    /// value of its &lt;scale&gt; list and a pony preset's position (CHairExtraData::vfunc_4, itemextradata.cpp:588-621), not size 0;
    /// a face decal its scale (CDecalExtraData::vfunc_4) and a cap its m_f58 (CCapExtraData::vfunc_4) the same way.</summary>
    [Test, GameData]
    public void AFreshPreviewItemStartsFromItsModelsValuesNotZero()
    {
        var tables = new Rig(load: false).Model.Tables;
        var slots = new BeautyItemSlots(tables.Items.Get, tables.ItemModels.Get) { Customize = tables.ItemModels.CustomizeFor, Rng = new Random(7) };
        static bool Listed(ItemCustomizeModel m) => m.RangeAt(0).Values is { Count: > 0 } v && v.All(x => x > 0);

        int hair = FindCustomizable(tables, 10200001, 10209999, ItemCustomizeModel.Kind.Hair, 0, m => m.Scale && Listed(m) && m.PonyCustoms.Any(l => l.Count > 0));
        Assert.That(hair, Is.Not.Zero, "a hair with a size flag, a scale list and pony presets");
        var hm = tables.ItemModels.CustomizeFor(tables.Items.Get(hair));
        for (int n = 0; n < 8; n++)
        {
            var a = slots.NewItem(hair).Appearance;
            Assert.That(a, Has.Length.EqualTo(14));
            Assert.That(hm.RangeAt(0).Values, Does.Contain(a[0]), $"{hair}: part 0 scale");
            float s1 = a[7];
            Assert.That(hm.RangeAt(1).Values is { Count: > 0 } v1 ? v1.Contains(s1) : s1 == 1f, Is.True, $"{hair}: part 1 scale {s1}");
            var first = hm.PonyCustoms.First(l => l.Count > 0);
            var pos = new System.Numerics.Vector3(a[1], a[2], a[3]);
            var rot = new System.Numerics.Vector3(a[4], a[5], a[6]);
            Assert.That(first.Any(p => p.Position == pos && p.Rotation == rot), Is.True, $"{hair}: part 0 sits at a preset");
            Assert.That(hm.GetSize(a, 0), Is.GreaterThan(0f), $"{hair}: the size slider starts at the item's size");
        }

        int cap = FindCustomizable(tables, 11300001, 11309999, ItemCustomizeModel.Kind.Cap, 0, Listed);
        Assert.That(cap, Is.Not.Zero, "a cap with a scale list");
        var cm = tables.ItemModels.CustomizeFor(tables.Items.Get(cap));
        var ca = slots.NewItem(cap).Appearance;
        Assert.That(ca, Has.Length.EqualTo(13));
        Assert.That(cm.RangeAt(0).Values, Does.Contain(ca[12]), $"{cap}: m_f58");

        int decal = FindCustomizable(tables, 10300001, 10309999, ItemCustomizeModel.Kind.Decal, 0, m => m.Positions.Count > 0);
        if (decal == 0) decal = FindCustomizable(tables, 10400001, 10409999, ItemCustomizeModel.Kind.Decal, 0, m => m.Positions.Count > 0);
        Assert.That(decal, Is.Not.Zero, "a face decal with presets");
        var dm = tables.ItemModels.CustomizeFor(tables.Items.Get(decal));
        var da = slots.NewItem(decal).Appearance;
        Assert.That(da, Has.Length.EqualTo(4));
        Assert.That(dm.RangeAt(0).Values is { Count: > 0 } dv ? dv.Contains(da[2]) : da[2] == 1f, Is.True, $"{decal}: scale {da[2]}");
        Assert.That(dm.Positions.Any(p => p.Position.X == da[0] && p.Position.Y == da[1] && p.Rotation.Z == da[3]), Is.True, $"{decal}: a preset");
        TestContext.Progress.WriteLine($"fresh preview: hair {hair} cap {cap} decal {decal}");
    }

    /// <summary>The model head's transform flags (ItemModelHead::Load, itemdatastruct.cpp:941-943; FUN_1405471d0 answers any of
    /// them for the dye row's "editable" and the mirror talk) are the controller's (EditItems::GetFlags) for every hair, face decal
    /// and cap: the GMS2 presets hold them in the part's &lt;customize&gt; child (&lt;HR&gt;, &lt;FD&gt;, &lt;CP&gt;), which the head
    /// read only for a cap, so a GMS2 hair or decal with a size flag had a head without it; and the item's head (ForItem) keeps them
    /// when a GMS2 item is dyed by the palette in its own file. Every id of the hair, face, face decal and cap prefixes.</summary>
    [Test, GameData]
    public void TheModelHeadTakesThePartFlagsOfEveryHairDecalAndCap()
    {
        var tables = new Rig(load: false).Model.Tables;
        var counts = new Dictionary<ItemCustomizeModel.Kind, int>();
        var wrong = new List<string>();
        foreach (var (from, to) in new[] { (10200000, 10299999), (10300000, 10399999), (10400000, 10499999), (11300000, 11399999) })
            for (int id = from; id <= to; id++)
            {
                var d = tables.Items.Get(id);
                if (d == null) continue;
                var c = tables.ItemModels.CustomizeFor(d);
                if (c.Type == ItemCustomizeModel.Kind.None || tables.ItemModels.Get(d.ItemPreset) is not { } head) continue;
                if (c.EditFlags != 0) counts[c.Type] = counts.GetValueOrDefault(c.Type) + 1;
                var part = (c.Scale, c.Rotation, c.Translation);
                if ((head.Scale, head.Rotation, head.Translation) != part)
                    wrong.Add($"{id} {c.Type}: head {(head.Scale, head.Rotation, head.Translation)} part {part}");
                // the head the dye row and the mirror talk ask (ItemModelTable.ForItem: a GMS2 item dyed by its own palette)
                var dyed = tables.ItemModels.ForItem(d);
                if (dyed == null || (dyed.Scale, dyed.Rotation, dyed.Translation) != part)
                    wrong.Add($"{id} {c.Type}: item head {(dyed?.Scale, dyed?.Rotation, dyed?.Translation)} part {part}");
            }
        TestContext.Progress.WriteLine($"editable: {string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}"))}; wrong {wrong.Count}");
        Assert.That(counts.GetValueOrDefault(ItemCustomizeModel.Kind.Hair), Is.GreaterThan(0), "an editable hair");
        Assert.That(counts.GetValueOrDefault(ItemCustomizeModel.Kind.Decal), Is.GreaterThan(0), "an editable face decal");
        Assert.That(counts.GetValueOrDefault(ItemCustomizeModel.Kind.Cap), Is.GreaterThan(0), "an editable cap");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(20)));
    }

    /// <summary>A cap's controller (CCapExtraData): the GMS2 presets carry its flags in &lt;customize&gt;&lt;CP scale xrotation
    /// yrotation zrotation&gt;, which give the KMS element's flags on every cap both data sets have; its size is m_f58, appearance
    /// float 12 (GetPartScale of an equip subtype 0xd, itemugcmesh.cpp:336-341).</summary>
    [Test, GameData]
    public void TheCapControllerReadsItsFlagsAndSizesFloat12()
    {
        var tables = new Rig(load: false).Model.Tables;
        ItemCustomizeModel Of(int id)
        {
            var d = tables.Items.Get(id);
            Assert.That(d, Is.Not.Null, id.ToString());
            return tables.ItemModels.CustomizeFor(d);
        }
        var sized = Of(11300050);
        Assert.That((sized.Type, sized.EditFlags), Is.EqualTo((ItemCustomizeModel.Kind.Cap, 1)), "11300050: size");
        var turned = Of(11300002);
        Assert.That((turned.Type, turned.EditFlags), Is.EqualTo((ItemCustomizeModel.Kind.Cap, 4)), "11300002: rotation");
        Assert.That(Of(11300001).EditFlags, Is.Zero, "11300001: nothing");

        var app = CreateItem.DefaultAppearance(EquipSlot.CP);
        app[12] = 1f;
        var r = sized.RangeAt(0);
        float v = (r.Min + r.Max) / 2;
        float want = r.Reverse ? r.Max - v + r.Min : v;
        Assert.That(sized.SetSize(app, 0, v), Is.True);
        Assert.That(app[12], Is.EqualTo(want).Within(1e-5));
        Assert.That(sized.GetSize(app, 0), Is.EqualTo(want).Within(1e-5));
        Assert.That(turned.SetSize(app, 0, v), Is.False, "no size flag");
    }

    static AsTooltip RowTip(Rig r, int index) => r.C.GetUserValue("getTooltip", new object[] { index, null }) as AsTooltip;

    /// <summary>vfunc_45 "getTooltipFee" (@0x1418c5410, uibeautyshopdialog.cpp:853-867): the movie's onRollOverFee fills its fee tooltip from
    /// the bill rows. Before, the call was not answered and the tooltip stayed hidden.</summary>
    [Test]
    [GameData]
    public void TheFeeTooltipShowsTheBillRowOnRollOver()
    {
        var r = new Rig();
        r.C.ItemName = id => "item" + id;
        r.C.OnPacket(Rig.Open());
        r.Cu.EditItemId = 100; r.Cu.IsEditItemAdded = r.Cu.HasChanges = true;
        var h = r.Host;
        h.Invoke(h.Entity, "onRollOverFee", (object)null);
        var tip = h.Get(h.Entity, "m_tooltip");
        Assert.That(tip, Is.Not.Null);
        Assert.That(Rt.ToBoolean(h.Get(tip, "visible")), Is.True, "the fee tooltip shows");
        var bill = r.C.GetUserValue("getTooltipFee", Array.Empty<object>());
        Assert.That(Rt.ToString(h.Get(bill, "category")), Is.EqualTo("item100"));
        var list = h.Get(bill, "list");
        Assert.That(Rt.ToInt32(h.Get(list, "length")), Is.EqualTo(1));
        Assert.That(Rt.ToString(h.Get(h.Get(list, "0"), "strPrice")), Is.EqualTo("p9000"), "the row's own price");
        r.C.Customize = null;
        Assert.That(r.C.GetUserValue("getTooltipFee", Array.Empty<object>()), Is.Null, "nothing without a Customize");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    /// <summary>vfunc_45 "getTooltip" (:868-885) -> FUN_140f01eb0 (uibeautyshopstyledialog.cpp:604-629): the name and the price of a row;
    /// a locked row names the level, or the trophy when it needs no level; the special page charges the shop's payment.</summary>
    [Test]
    [GameData]
    public void ARowsTooltipShowsItsPriceAndWhatALockedRowNeeds()
    {
        var r = new Rig();
        r.C.ItemName = id => "item" + id;
        r.C.PlayerLevel = () => 10;
        r.C.AchieveLocked = (id, _) => id == 77;
        r.Model.RequireAchieveText = (id, grade) => $"need-{id}-{grade}";
        var pay = new BeautyPayment(1, 0, 9000, "");
        r.C.OnPacket(Rig.Open() with
        {
            Items = new[]
            {
                new BeautyShopItem(100, 0, 0, 0, 0, pay), new BeautyShopItem(101, 0, 47, 0, 0, pay), new BeautyShopItem(102, 0, 0, 77, 3, pay),
                new BeautyShopItem(103, 0, 10, 78, 1, pay),
            },
        });
        string Common(string key) => r.Model.Tables.Common(key);
        Assert.That(RowTip(r, 0)["text"], Is.EqualTo(ClientFormat.Format(r.Model.Tables.Common(0x274), "item100", "p9000")));
        Assert.That(RowTip(r, 0)["tooltipAlign"], Is.EqualTo(5));
        Assert.That(RowTip(r, 1)["text"], Is.EqualTo(ClientFormat.Format(Common("s_beauty_tooltip_price_with_requirelevel"), "item101", 47, "p9000")));
        Assert.That((string)RowTip(r, 1)["text"], Does.Contain("47").And.Contain("p9000"));
        Assert.That(RowTip(r, 2)["text"], Is.EqualTo(ClientFormat.Format(Common("s_beauty_tooltip_price_with_achieve"), "item102", "need-77-3", "p9000")));
        Assert.That((string)RowTip(r, 2)["text"], Does.Contain("need-77-3"));
        Assert.That(RowTip(r, 3)["text"], Is.EqualTo(ClientFormat.Format(r.Model.Tables.Common(0x274), "item103", "p9000")), "a met level and trophy lock nothing");
        Assert.That(RowTip(r, 4), Is.Null, "past the list");
        Assert.That(RowTip(r, -1), Is.Null, "the worn item that is not sold");
        r.C.Page = BeautyShopDialogController.PageSpecial;
        Assert.That((string)RowTip(r, 0)["text"], Does.Contain("p5000"), "the special page: the shop's payment");
        r.Model.HasLocalPlayer = false;
        Assert.That(RowTip(r, 0), Is.Null, "no local player");
    }

    /// <summary>vfunc_45 "getTooltipColor" (:886-892): the colour's tooltip, as the dye workshop's.</summary>
    [Test]
    [GameData]
    public void AColourOfThePaletteHasItsTooltip()
    {
        var r = new Rig();
        r.C.OnPacket(Rig.Open());
        var t = r.Model.Tables.ColorPalettes;
        var colour = t.Ids.SelectMany(t.Rows).First(c => c.AchieveId == 0);
        var data = r.Host.Obj(("paletteID", (uint)colour.PaletteId), ("colorSN", (uint)colour.ColorSN));
        r.C.IsFeatureEnabled = _ => false;
        var tip = r.C.GetUserValue("getTooltipColor", new object[] { 255u, 128u, 64u, 0u, data }) as AsTooltip;
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip["tooltipAlign"], Is.EqualTo(1));
        Assert.That((string)tip["text"], Does.Contain("255").And.Contain("128").And.Contain("64"));
        Assert.That(r.C.GetUserValue("getTooltipColor", new object[] { 1u }), Is.Null, "too few arguments");
    }
}
