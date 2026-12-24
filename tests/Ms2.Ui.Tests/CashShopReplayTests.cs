using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cash shop buy, gift, accept and pickup flow replayed from retail Cash packets (client 0x6A, server 0xAD): each server
/// answer is read by <see cref="CashPacket.Read"/> from the retail bytes and each request the dialog sends must equal the
/// retail request byte for byte. Buy: C2 (OnBuy :1058) -> S2 -> the cash inventory page -> the slot's pickup box (FUN_140b0d440,
/// cashinventorybag.cpp:1066) -> C7 (OnMessage, uicashshopdialog.cpp:485-527) -> S7 (FUN_140b08ab0, :893). Gift: C3 (OnGift
/// :1126) -> S3 (FUN_140b07cb0, :735). Accept: the page's gift box (FUN_141037360, :929) -> C6 (FUN_141039d30, :1285) -> C7 ->
/// S7. Every rejected case sends nothing.
/// </summary>
[DataFixture]
public class CashShopReplayTests
{
    const long Now = 1_800_000_000;
    const int VoucherProduct = 30000015, VoucherItem = 20300006, GiftProduct = 19, GiftItem = 20300320;
    const string Recipient = "Rowan", Sender = "Marlo";

    /// <summary>The retail sale list: product id, item id, sale price.</summary>
    static readonly (int Id, int Item, int Price)[] Catalog =
    {
        (1, 20300013, 1000), (2, 20300014, 5000), (3, 20300015, 10000), (4, 20300016, 20000), (5, 20300017, 30000),
        (19, 20300320, 50000), (20, 20300321, 100000), (30000003, 20300052, 7900), (30000005, 20300007, 14900),
        (30000006, 20300101, 20800), (30000013, 20302746, 12900), (30000015, 20300006, 9900),
    };

    static byte[] Hex(string s) => Convert.FromHexString(s);

    static byte[] OutBytes(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static CashPacket Read(byte[] b) => CashPacket.Read(new ByteReader(b));

    static void WriteData(ByteWriter w, int productId, int itemId, long price, byte canRefund)
    {
        w.WriteInt(productId); w.WriteUnicodeString(""); w.WriteInt(itemId); w.WriteByte(1);
        w.WriteLong(price); w.WriteLong(price); w.WriteByte(0); w.WriteByte(1); w.WriteByte(1);
        w.WriteInt(0); w.WriteInt(1); w.WriteByte(1); w.WriteByte(canRefund);
        w.WriteLong(0); w.WriteLong(0); w.WriteLong(0); w.WriteByte(0); w.WriteInt(0); w.WriteInt(0);
    }

    sealed record Row(int SubId, int Serial, int ProductId, int ItemId, byte Flags = 1, string From = "", string Message = "",
        byte CanRefund = 0);

    /// <summary>A mode 5 page of code 1 in the reader's layout (CCashInventoryProduct::Read, then its product data).</summary>
    static byte[] Page(int page, params Row[] rows)
    {
        var w = new ByteWriter();
        w.WriteByte(5); w.WriteInt(1); w.WriteInt(page); w.WriteInt(rows.Length);
        foreach (var r in rows)
        {
            w.WriteInt(r.SubId); w.WriteInt(r.Serial); w.WriteInt(0); w.WriteInt(1); w.WriteByte(r.Flags);
            w.WriteUnicodeString(r.From); w.WriteUnicodeString(r.Message);
            WriteData(w, r.ProductId, r.ItemId, 100, r.CanRefund);
        }
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static byte[] Code(byte mode, int code)
    {
        var w = new ByteWriter();
        w.WriteByte(mode); w.WriteInt(code);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    /// <summary>Mode 3: the code, then the name the client reads for every code (FUN_140b07cb0, :737-738).</summary>
    static byte[] GiftCode(int code)
    {
        var w = new ByteWriter();
        w.WriteByte(3); w.WriteInt(code); w.WriteUnicodeString("");
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    sealed class Rig
    {
        public readonly CashMarketState State = new();
        public readonly List<IOutPacket> Sent = new(), StateSent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public readonly List<MarketBillParam> Bills = new();
        public readonly List<int> ErrorBoxes = new(), Notices = new(), ResultBoxes = new();
        public readonly List<string> Gifts = new();
        public readonly List<CashPickupResult> Picked = new();
        public int RegionValue;
        public bool Shift, PreviewKey;
        public CashShopDialogController C;
        public UiModel Model;
        public UiHost Host;

        public byte[][] SentBytes => Sent.Select(OutBytes).ToArray();
        public MessageBoxData UseSlot(int index, int button)
        {
            int before = Boxes.Count;
            Assert.That(C.OnCallback("notifySlotUse", new object[] { C.InventorySlots[index], button }), Is.True);
            return Boxes.Count > before ? Boxes[^1] : null;
        }
    }

    static void Run(int region, Action<Rig> body)
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        foreach (int id in new[] { VoucherItem, GiftItem })
            if (tables.Items.Get(id) == null) Assert.Ignore($"item {id} is not in this data set");
        var rig = new Rig { Model = new UiModel(tables) { HasLocalPlayer = true }, RegionValue = region };
        rig.State.Region = () => rig.RegionValue;
        rig.State.Send = p => rig.StateSent.Add(p);
        rig.State.ErrorBoxId += rig.ErrorBoxes.Add;
        rig.State.ErrorNotice += (id, _) => rig.Notices.Add(id);
        rig.State.ResultBoxId += rig.ResultBoxes.Add;
        rig.State.GiftSent += rig.Gifts.Add;
        rig.State.PickedUp += rig.Picked.Add;
        rig.C = new CashShopDialogController(rig.State)
        {
            Send = p => rig.Sent.Add(p),
            ShowBoxId = _ => { },
            ShowBox = b => rig.Boxes.Add(b),
            TextId = id => "t" + id.ToString("x"),
            TextKey = k => k,
            ServerTime = () => Now,
            OpenMarketBill = p => rig.Bills.Add(p),
            ShiftHeld = () => rig.Shift,
            ActionKeyDown = a => a == CashShopDialogController.PreviewAction && rig.PreviewKey,
        };
        var (rt, player) = src.Open(rig.C.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        rig.Host = new UiHost(player, rig.C, rig.Model);
        Assert.That(rig.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            // Balance 1,000,000 (mode 1), then the retail sale list.
            rig.State.Apply(Read(Hex("010100000040420f00")));
            rig.State.Apply(new CashPacket(CashPacketKind.SaleList, 0, 1, 0, 0, false, 0, "",
                Catalog.Select(p => new CashSaleProduct(p.Id, p.Price, Data(p.Id, p.Item, p.Price))).ToArray(),
                Array.Empty<CashInventoryProduct>(), Array.Empty<int>()));
            rig.Sent.Clear();
            body(rig);
            Assert.That(rt.Errors, Is.Empty);
        }
        finally
        {
            rig.Host.Unload();
        }
    }

    static CashProductData Data(int id, int item, long price) =>
        new(id, "", item, 1, price, price, 0, 1, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0);

    [Test, GameData]
    public void TheRetailBuyIsReplayedFromTheBillToThePickup()
    {
        Run(0, r =>
        {
            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { VoucherProduct.ToString() }), Is.True);
            var bill = r.Bills.Single();
            bill.Buy(bill, new Dictionary<int, long> { [0] = 9900 });
            Assert.That(r.SentBytes, Is.EqualTo(new[] { Hex("028fc3c90101000000") }), "C2 as retail");

            var bought = Read(Hex("020100000030b4c351010000008fc3c901"));
            Assert.That((bought.Kind, bought.BoughtProductIds.Single()), Is.EqualTo((CashPacketKind.BuyResult, VoucherProduct)));
            r.State.Apply(bought);
            Assert.That(r.Sent, Has.Count.EqualTo(1), "no waiting product");

            // The page brings the bought row (serial 0x51c3b430, sub id 0x0008446e) into the KR bag.
            r.State.Apply(Read(Page(1, new Row(0x0008446e, 0x51c3b430, VoucherProduct, VoucherItem))));
            Assert.That(r.StateSent, Is.Empty, "no automatic pickup in KR");
            Assert.That(r.C.InventorySlots, Is.EqualTo(new[] { "CashShopDialog.0" }));
            Assert.That(r.C.GetBagSlotBindings("CashShopDialog"), Is.EqualTo(new[] { "CashShopDialog.0" }));
            Assert.That(r.Model.ItemSlots["CashShopDialog.0"].Item.ItemId, Is.EqualTo(VoucherItem));
            Assert.That(r.Model.ItemSlots["CashShopDialog.0"].IconType, Is.EqualTo(CashShopDialogController.InventoryIconType));
            var tip = r.C.GetSlotTooltip("CashShopDialog.0");
            Assert.That(tip?["enableUseDbClick"], Is.EqualTo("ta5d"));
            Assert.That(r.Boxes, Is.Empty, "a bought row is no gift");

            var box = r.UseSlot(0, 0);
            Assert.That(box, Is.Not.Null);
            Assert.That((box.Type, box.Msg, box.Extra, box.Listener), Is.EqualTo((0x1d, "ta56", $"pickup:{0x51c3b430},{0x0008446e}", (IMessageBoxListener)r.C)));
            Assert.That(box.ItemEntry.Item.ItemId, Is.EqualTo(VoucherItem));
            r.Sent.Clear();
            Assert.That(r.C.OnMessageBox(null, 1, box.Extra), Is.True);
            Assert.That(r.Sent, Is.Empty, "no sends nothing");
            Assert.That(r.C.OnMessageBox(null, 0, box.Extra), Is.True);
            Assert.That(r.SentBytes, Is.EqualTo(new[] { Hex("0730b4c3516e4408000100000000") }), "C7 as retail");

            var picked = Read(Hex("070100000030b4c3516e440800010000008fc3c901"));
            r.State.Apply(picked);
            Assert.That(r.Picked, Is.EqualTo(new[] { new CashPickupResult(0x51c3b430, 0x0008446e, 1, VoucherProduct) }));
            Assert.That(r.ResultBoxes, Is.EqualTo(new[] { 0xa65 }), "KR pickup box");
            Assert.That(r.ErrorBoxes.Concat(r.Notices), Is.Empty);

            // The second retail buy and the product 3 pair read the same way.
            Assert.That(OutBytes(CashRequest.Buy(30000005, 1)), Is.EqualTo(Hex("0285c3c90101000000")));
            Assert.That(Read(Hex("0201000000cb8a6b540100000085c3c901")).BoughtProductIds, Is.EqualTo(new[] { 30000005 }));
            Assert.That(OutBytes(CashRequest.Pickup(0x546b8acb, 0x0006b561, 1, 0)), Is.EqualTo(Hex("07cb8a6b5461b506000100000000")));
            Assert.That(Read(Hex("0701000000cb8a6b5461b506000100000085c3c901")).Pickup,
                Is.EqualTo(new CashPickupResult(0x546b8acb, 0x0006b561, 1, 30000005)));
            Assert.That(Read(Hex("0201000000a59c3f440100000003000000")).BoughtProductIds, Is.EqualTo(new[] { 3 }));
            Assert.That(Read(Hex("0701000000a59c3f44348206000100000003000000")).Pickup,
                Is.EqualTo(new CashPickupResult(0x443f9ca5, 0x00068234, 1, 3)));
        });
    }

    [Test, GameData]
    public void TheRetailGiftAndItsAcceptAreReplayed()
    {
        Run(0, r =>
        {
            Assert.That(r.C.OnCallback("onBuyProduct", new object[] { GiftProduct.ToString() }), Is.True);
            var bill = r.Bills.Single();
            bill.GiftBuy(bill, new Dictionary<int, long> { [0] = 50000 }, Recipient, "ayaya");
            var confirm = r.Boxes.Single();
            confirm.Callback(0, confirm);
            var w = new ByteWriter();
            w.WriteUnicodeString(Recipient); w.WriteUnicodeString("ayaya");
            var expect = Hex("031300000001000000").Concat(w.Buffer.AsSpan(0, w.Length).ToArray()).ToArray();
            Assert.That(r.SentBytes, Is.EqualTo(new[] { expect }), "C3 in the retail layout");

            var sw = new ByteWriter();
            sw.WriteByte(3); sw.WriteInt(1); sw.WriteUnicodeString(Recipient);
            r.State.Apply(Read(sw.Buffer.AsSpan(0, sw.Length).ToArray()));
            Assert.That(r.Gifts, Is.EqualTo(new[] { Recipient }));

            // A received gift (sub id 0x00088f01, serial 0x51311ed5) not yet accepted asks; the yes sends C6.
            r.Boxes.Clear(); r.Sent.Clear();
            r.State.Apply(Read(Page(1, new Row(0x00088f01, 0x51311ed5, GiftProduct, GiftItem, 0, Sender, "hi"))));
            var accept = r.Boxes.Single();
            Assert.That((accept.Type, accept.Msg, accept.Args), Is.EqualTo((0x11, "ta66", new List<string> { 0x51311ed5.ToString(), 0x00088f01.ToString() })));
            Assert.That(accept.ItemEntry.Item.ItemId, Is.EqualTo(GiftItem));
            Assert.That(accept.ItemEntry.Item.Count, Is.EqualTo(1u));
            Assert.That(accept.Callback(1, accept), Is.True);
            Assert.That(r.Sent, Is.Empty, "no sends nothing");
            Assert.That(accept.Callback(0, accept), Is.True);
            Assert.That(r.SentBytes, Is.EqualTo(new[] { Hex("06d51e3151018f0800") }), "C6 as retail");

            // The accepted row (flag set) asks no more; its pickup is the retail C7, its result the S7.
            r.Boxes.Clear(); r.Sent.Clear();
            r.State.Apply(Read(Page(1, new Row(0x00088f01, 0x51311ed5, GiftProduct, GiftItem, 1, Sender, "hi"))));
            Assert.That(r.Boxes, Is.Empty);
            var box = r.UseSlot(0, 1);
            r.C.OnMessageBox(null, 0, box.Extra);
            Assert.That(r.SentBytes, Is.EqualTo(new[] { Hex("07d51e3151018f08000100000000") }), "C7 as retail");
            r.State.Apply(Read(Hex("0701000000d51e3151018f08000100000013000000")));
            Assert.That(r.Picked.Single(), Is.EqualTo(new CashPickupResult(0x51311ed5, 0x00088f01, 1, GiftProduct)));

            // The second retail accept.
            Assert.That(OutBytes(CashRequest.GiftAccept(0x5130f617, 0x00088f01)), Is.EqualTo(Hex("0617f63051018f0800")));
            Assert.That(OutBytes(CashRequest.Pickup(0x5130f617, 0x00088f01, 1, 0)), Is.EqualTo(Hex("0717f63051018f08000100000000")));
            Assert.That(Read(Hex("070100000017f63051018f08000100000013000000")).Pickup,
                Is.EqualTo(new CashPickupResult(0x5130f617, 0x00088f01, 1, GiftProduct)));
        });
    }

    [Test, GameData]
    public void RejectedPickupsAndGiftBoxesSendNothing()
    {
        Run(0, r =>
        {
            r.State.Apply(Read(Page(1,
                new Row(0x0008446e, 0x51c3b430, VoucherProduct, VoucherItem, CanRefund: 1),
                new Row(2, 0x200, GiftProduct, GiftItem, 0, ""),                       // no sender: no accept box
                new Row(3, 0x300, GiftProduct, GiftItem, 1, Sender, "hi"),             // accepted: no accept box
                new Row(4, 0x400, GiftProduct, 99999999, 0, Sender, "hi"))));          // an item the data lacks: skipped
            Assert.That(r.Boxes, Is.Empty);
            Assert.That(r.C.InventorySlots, Has.Count.EqualTo(4));

            r.Shift = true;
            Assert.That(r.UseSlot(0, 0), Is.Null, "a double click with Shift held");
            r.Shift = false;
            r.PreviewKey = true;
            Assert.That(r.UseSlot(0, 1), Is.Null, "a right click with the preview key is the preview");
            r.PreviewKey = false;
            Assert.That(r.UseSlot(3, 0), Is.Null, "a slot without an item");
            Assert.That(r.UseSlot(0, 2), Is.Null, "another button");
            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "Inventory.0", 0 }), Is.False, "another bag's slot");

            var box = r.UseSlot(0, 1);
            Assert.That((box.Msg, box.Extra), Is.EqualTo(("ta57", $"pickup:{0x51c3b430},{0x0008446e}")), "a refundable product's text");

            Assert.That(r.C.OnMessageBox(null, 0, "pickup:1"), Is.False);
            Assert.That(r.C.OnMessageBox(null, 0, "pickup:1,2,3"), Is.False);
            Assert.That(r.C.OnMessageBox(null, 0, "pickup:1:2"), Is.False);
            Assert.That(r.C.OnMessageBox(null, 0, "pickup:999,541806"), Is.True, "no such row");
            Assert.That(r.C.OnMessageBox(null, 0, $"pickup:{0x51c3b430},7"), Is.True, "no such sub id");
            Assert.That(r.C.OnMessageBox(null, 0, $"retraction:{0x51c3b430},{0x0008446e}"), Is.True, "the refund ask is not made");
            Assert.That(r.C.OnMessageBox(null, 1, box.Extra), Is.True);
            Assert.That(r.Sent, Is.Empty);
            Assert.That(r.StateSent, Is.Empty);
        });
    }

    /// <summary>S5 (cashinventorybag.cpp:848-877): KR rebuilds the bag; JP (CashRegionSelectC) picks the first row up at once
    /// (SendCashMode7 flag 1); NA does neither. S7 (:897-924): KR box 0xa65, JP 0xa61 for a product id in [900000, 1000000)
    /// else 0xa60, NA none.</summary>
    [Test, GameData]
    public void TheRegionPicksTheBagTheAutomaticPickupAndThePickupBox()
    {
        foreach (int region in new[] { 1, 2 })
            Run(region, r =>
            {
                r.State.Apply(Read(Page(1, new Row(0x0008446e, 0x51c3b430, VoucherProduct, VoucherItem),
                    new Row(5, 0x500, GiftProduct, GiftItem, 0, Sender, "hi"))));
                Assert.That(r.C.InventorySlots, Is.Empty, "the bag is rebuilt in KR only");
                Assert.That(r.Boxes, Is.Empty, "no accept boxes without the bag");
                if (region == 1)
                    Assert.That(r.StateSent.Select(OutBytes), Is.EqualTo(new[] { Hex("0730b4c3516e4408000100000001") }),
                        "JP picks the first row up");
                else Assert.That(r.StateSent, Is.Empty);
                r.State.Apply(Read(Page(2)));
                Assert.That(r.StateSent, Has.Count.EqualTo(region == 1 ? 1 : 0), "an empty page picks nothing up");

                r.State.Apply(Read(Hex("070100000030b4c3516e440800010000008fc3c901")));
                var w = new ByteWriter();
                w.WriteByte(7); w.WriteInt(1); w.WriteInt(1); w.WriteInt(2); w.WriteInt(1); w.WriteInt(950000);
                r.State.Apply(Read(w.Buffer.AsSpan(0, w.Length).ToArray()));
                Assert.That(r.ResultBoxes, Is.EqualTo(region == 1 ? new[] { 0xa60, 0xa61 } : Array.Empty<int>()));
                Assert.That(r.Picked, Has.Count.EqualTo(2));
                Assert.That(r.Sent, Is.Empty);

                r.State.SendPickup(1, 2, 1, 0);
                Assert.That(r.StateSent.Last(), Is.EqualTo(CashRequest.Pickup(1, 2, 1, 0)), "a manual pickup is never held back");
            });
        Run(0, r =>
        {
            r.State.SendPickup(1, 2, 1, 1);
            Assert.That(r.StateSent, Is.Empty, "KR sends no automatic pickup");
        });
    }

    [Test, GameData]
    public void TheGiftRefundAndPickupErrorsShowTheClientBoxes()
    {
        Run(0, r =>
        {
            var gift = new (int Code, int Box)[]
            {
                (1000, 0xa97), (0x3e9, 0xa98), (0x3ea, 0xa99), (0x3eb, 0xa9a), (3, 0xa7d), (4, 0xa9c), (0x16, 0xa7f), (0x1a, 0xa80),
                (0x1e, 0xa81), (0x1f, 0xa82), (0x2afa, 0xa85), (0x1d4eb, 0xa8a), (0x2ee1, 0xa86), (0x2ee2, 0xa87), (0x2f08, 0xa88),
                (0x2f0c, 0xa89), (0x1d4fe, 0xa8b),
            };
            foreach (var (code, _) in gift) r.State.Apply(Read(GiftCode(code)));
            r.State.Apply(Read(GiftCode(0xff)));
            r.State.Apply(Read(GiftCode(2)));
            Assert.That(r.ErrorBoxes, Is.EqualTo(gift.Select(g => g.Box)));
            Assert.That(r.Notices, Is.EqualTo(new[] { 0xa83, 0xa9b }));
            Assert.That(r.Gifts, Is.Empty);

            r.ErrorBoxes.Clear(); r.Notices.Clear();
            var w = new ByteWriter();
            w.WriteByte(4); w.WriteInt(1); w.WriteInt(7); w.WriteInt(8); w.WriteInt(9);
            r.State.Apply(Read(w.Buffer.AsSpan(0, w.Length).ToArray()));
            foreach (int code in new[] { 2, 4, 7, 8, 3 }) r.State.Apply(Read(Code(4, code)));
            Assert.That(r.ResultBoxes, Is.EqualTo(new[] { 0xa64 }));
            Assert.That(r.ErrorBoxes, Is.EqualTo(new[] { 0xa93, 0xa94, 0xa95, 0xa96 }));
            Assert.That(r.Notices, Is.EqualTo(new[] { 0xa92 }));

            r.ErrorBoxes.Clear(); r.Notices.Clear(); r.ResultBoxes.Clear();
            foreach (int code in new[] { 2, 3, 0xff, 5 }) r.State.Apply(Read(Code(7, code)));
            Assert.That(r.ErrorBoxes, Is.EqualTo(new[] { 0xa8f, 0xa90 }));
            Assert.That(r.Notices, Is.EqualTo(new[] { 0xa91, 0xa8e }));
            Assert.That(r.Picked.Concat<object>(r.ResultBoxes.Cast<object>()), Is.Empty);
            Assert.That(r.Sent.Concat(r.StateSent), Is.Empty);
        });
    }

    [Test, GameData]
    public void ClosingTheDialogClearsTheBagAtOnce()
    {
        Run(0, r =>
        {
            r.State.Apply(Read(Page(1, new Row(0x0008446e, 0x51c3b430, VoucherProduct, VoucherItem))));
            Assert.That(r.C.InventorySlots, Has.Count.EqualTo(1));
            Assert.That(r.Model.ItemSlots.ContainsKey("CashShopDialog.0"), Is.True);

            // Close (uicashshopdialog.cpp:375-381) clears the bag before the close tween ends.
            r.C.Close();
            Assert.That(r.C.CloseAsked, Is.True);
            Assert.That(r.C.InventorySlots, Is.Empty);
            Assert.That(r.Model.ItemSlots.ContainsKey("CashShopDialog.0"), Is.False);

            // A slot click during the tween asks nothing.
            Assert.That(r.C.OnCallback("notifySlotUse", new object[] { "CashShopDialog.0", 0 }), Is.False);
            Assert.That(r.Boxes, Is.Empty);

            // A late page with a gift not accepted yet: no bag, no accept box.
            r.State.Apply(Read(Page(1, new Row(5, 0x500, GiftProduct, GiftItem, 0, Sender, "hi"))));
            Assert.That(r.C.InventorySlots, Is.Empty);
            Assert.That(r.Model.ItemSlots.ContainsKey("CashShopDialog.0"), Is.False);
            Assert.That(r.Boxes, Is.Empty);
            Assert.That(r.Sent.Concat(r.StateSent), Is.Empty);
        });
    }
}
