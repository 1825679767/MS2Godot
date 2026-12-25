using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the payback window reads from each data set: the payback table, and the strings of its lines.</summary>
[DataFixture]
public class PaybackDataTests
{
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables() => tablesBySet.Value ??= GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
    static MovieSource Movies() => TestData.Movies(TestData.Packs(DataSets.Dir()));

    /// <summary>The KMS restore has the payback rows; the GMS2 client ships PaybackTable.xml with no rows (and no payback strings, no
    /// packet row), so the table is empty there and the window never opens.</summary>
    [Test]
    [GameData]
    public void ThePaybackTableLoadsItsRowsWhereThereAreSome()
    {
        var table = Tables().Payback;
        if (DataSets.HoldsKmsData)
        {
            Assert.That(table.Levels, Is.Not.Empty, DataSets.Name);
            Assert.That(table.TotalWeight, Is.GreaterThan(0u));
            Assert.That(table.Levels.Select(l => l.Level), Is.Ordered);
            Assert.That(table.MeratTotal(12345), Is.EqualTo(12345), "the shares add up to the whole amount");
        }
        else Assert.That(table.Levels, Is.Empty, DataSets.Name);
    }

    [Test]
    [GameData]
    public void TheWindowsStringsAreInTheStringTableWherePaybackIs()
    {
        if (Tables().Payback.Levels.Count == 0) { Assert.Pass($"{DataSets.Name}: no payback rows"); return; }
        foreach (var key in new[] { "s_payback_dialog_period", "s_payback_dialog_maret", "s_payback_error_uiopen_end_time" })
            Assert.That(Tables().Common(key), Is.Not.Null.And.Not.Empty, $"{DataSets.Name}: {key}");
    }

    /// <summary>PaybackTable::IsLocaleEnabled (paybacktable.cpp:112): only the Chinese client pays back in red merat, and its line says so.</summary>
    [Test]
    [GameData]
    public void OnlyTheChineseClientPaysBackInRedMerat()
    {
        bool cn = DataSets.Name == "cms2";
        Assert.That(Tables().Payback.IsLocaleEnabled, Is.EqualTo(cn));
        if (cn) Assert.That(Tables().Common("s_payback_dialog_merat_text_red_merat"), Is.Not.Null.And.Not.Empty);
    }

    static MeratProduct PaybackProduct() => new()
    {
        Kind = 0,
        Key = new MeratKey(1000200013, 0),
        Premium = new MeratPremiumProduct
        {
            Id = 1000200013, ItemId = 11300001, Grade = 1, Currency = 1, Price = 700, SalePrice = 700,
            Name = "PaybackBundle", Type = 3,
        },
    };

    /// <summary>A payback window over one product, its buys queued on a purchase queue that sends into <c>Sent</c>.</summary>
    static (PaybackDialogController Ctrl, List<MarketBillParam> Bills, List<MeretMarketBuy> Sent, List<string> Notices, List<MessageBoxData> Boxes,
        MeratPurchaseQueue Queue) Make(bool hasCurrency, int emptySlots)
    {
        var tables = Tables();
        long now = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var prod = PaybackProduct();
        var mgr = new PaybackManager
        {
            Table = new PaybackTable(XDocument.Parse("<ms2><payback adventure_level='1' payback_percent='100'/></ms2>"),
                _ => true, 20261105, 20261231, 5),
            FeatureEnabled = () => true,
            EventHeld = () => true,
            ServerNow = () => now,
            Text = k => k,
        };
        mgr.OnPacket(new PaybackProducts(new List<MeratProduct> { prod }));
        var bills = new List<MarketBillParam>();
        var sent = new List<MeretMarketBuy>();
        var notices = new List<string>();
        var boxes = new List<MessageBoxData>();
        var queue = new MeratPurchaseQueue { Send = b => { sent.Add(b); return true; }, Notice = notices.Add };
        var ctrl = new PaybackDialogController(mgr)
        {
            HasLocalPlayer = () => true,
            ShowBox = boxes.Add,
            Notice = notices.Add,
            OpenMarketBill = bills.Add,
            HasEnoughCurrency = (_, _) => hasCurrency,
            ItemTab = _ => 0,
            EmptySlotCount = _ => emptySlots,
            InventoryTabName = _ => "Gear",
            Purchases = queue,
        };
        var model = new UiModel(tables) { HasLocalPlayer = true };
        _ = new UiHost(new Ms2.Avm2.Flash.Player(new Ms2.Avm2.Runtime(),
            new System.Text.Json.Nodes.JsonObject { ["movie"] = "uipaybackdialog" }), ctrl, model);
        return (ctrl, bills, sent, notices, boxes, queue);
    }

    [Test]
    [GameData]
    public void OnBuyOpensBillAndConfirmSendsClientBytesWhileCancelAndRejectsSendNothing()
    {
        var (ctrl, bills, sent, _, _, _) = Make(hasCurrency: true, emptySlots: 2);
        Assert.That(ctrl.OnCallback("OnBuy", Array.Empty<object>()), Is.True);
        Assert.That(bills, Has.Count.EqualTo(1));
        var param = bills[0];
        Assert.That((param.DialogId, param.Type, param.SourceKind, param.Currency, param.Gift, param.ShopId),
            Is.EqualTo((PaybackDialogController.UiId, 1, 1, 3, false, 0)));
        Assert.That(param.Rows, Has.Count.EqualTo(1));
        Assert.That((param.Rows[0].SerialId, param.Rows[0].ItemId, param.Rows[0].Price), Is.EqualTo((1000200013, 11300001, 700L)));
        Assert.That(param.Rows[0].Icon, Is.Not.Null.And.Not.Empty, "ASSlot 0x1c03f populated");
        param.Rows[0].MarketProduct.Premium.LimitProducts.Add(new MeratPremiumProduct { Id = 1, ItemId = 11300001, Grade = 1, Quantity = 1 });
        Assert.That(param.Tooltip(new object[] { "row", 0 }, param), Is.InstanceOf<AsTooltip>(), "the bill's row has the product's tooltip");
        Assert.That(sent, Is.Empty, "opening the bill sends nothing until confirmed");

        // Cancel sends nothing
        param.Cancel?.Invoke(param);
        Assert.That(sent, Is.Empty, "cancel sends nothing");

        // Confirm sends exact MeretMarketBuyRequest (SendOp::MeretMarket mode 0x1e, uipaybackdialog.cpp:170 -> uimeratmarketcommon.cpp:543)
        param.Buy(param, new Dictionary<int, long> { [3] = 700 });
        Assert.That(sent, Has.Count.EqualTo(1));
        var b = sent[0];
        Assert.That((b.Kind, b.PremiumId, b.UgcId, b.Quantity, b.Option, b.Index, b.Total, b.ShopId, b.Gift, b.Price, b.PayType),
            Is.EqualTo((1, 1000200013, 0L, 1, 0, 0, 1, 0, 0, 700L, 3)));
        var w = new ByteWriter();
        new MeretMarketBuyRequest(b).Write(w, ProtocolProfile.Kms2525);
        var r = new ByteReader(w.ToArray());
        Assert.That(r.ReadByte(), Is.EqualTo(0x1e));
        var rt = MeretMarketBuy.Read(r, ProtocolProfile.Kms2525);
        Assert.That((rt.Kind, rt.PremiumId, rt.Quantity, rt.ShopId, rt.Price, rt.PayType),
            Is.EqualTo((1, 1000200013, 1, 0, 700L, 3)));
        Assert.That(r.Available, Is.Zero);

        // Rejected cases: insufficient currency and a full bag send nothing (FUN_140ebded0 checks only these two)
        var (noMoney, bills1, sent1, notices1, _, _) = Make(hasCurrency: false, emptySlots: 2);
        noMoney.OnCallback("OnBuy", Array.Empty<object>());
        bills1[0].Buy(bills1[0], new Dictionary<int, long> { [3] = 700 });
        Assert.That(sent1, Is.Empty, "insufficient currency sends nothing");
        Assert.That(notices1, Has.Count.EqualTo(1));

        var (fullBag, bills2, sent2, _, boxes2, _) = Make(hasCurrency: true, emptySlots: 0);
        fullBag.OnCallback("OnBuy", Array.Empty<object>());
        bills2[0].Buy(bills2[0], new Dictionary<int, long> { [3] = 700 });
        Assert.That(sent2, Is.Empty, "full bag sends nothing");
        Assert.That(boxes2, Has.Count.EqualTo(1));
    }

    /// <summary>UIMarketBillDialog::OnClickBuy (uimarketbilldialog.cpp:871-883) calls the buy then closes 0x4f17, and
    /// CMeratMarketMan::OnDialogClosed (meratmarketman.cpp:1602-1611) ends a run only when 0x4ec1 or the shop closes: the bill
    /// closing after the confirm leaves the payback buy running, so its 0x6C answer is applied; a second click on the closed bill
    /// buys nothing.</summary>
    [Test]
    [GameData]
    public void APaybackBuyKeepsRunningAfterTheBillClosesAndItsAnswerIsApplied()
    {
        var (ctrl, bills, sent, notices, _, queue) = Make(hasCurrency: true, emptySlots: 2);
        var results = new List<(string Message, bool Ok)>();
        queue.Text = id => id == 0x9f4 ? "{0}\n{1}" : "{0}";
        queue.ShowResult = (_, message, ok) => results.Add((message, ok));
        Assert.That(ctrl.OnCallback("OnBuy", Array.Empty<object>()), Is.True);
        var param = bills.Single();
        int buys = 0;
        var buy = param.Buy;
        param.Buy = (pa, prices) => { buys++; buy(pa, prices); };

        var bill = new MarketBillDialogController { Text = k => k, TextId = _ => "{0}" };
        bool unloaded = false;
        bill.Unloaded += () => unloaded = true;
        bill.SetParam(param);
        var (rt, p) = Movies().Open(bill.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, bill, new UiModel(Tables()) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();

        bill.ClickBuy();
        for (int i = 0; i < 60; i++) p.Tick();
        bill.ClickBuy();
        Assert.That((buys, sent.Count, bill.IsClosed, unloaded), Is.EqualTo((1, 1, true, true)), "one buy, the bill closed");
        Assert.That(notices, Is.Empty, "the closed bill's second click reaches no buy");
        Assert.That(queue.Running, Is.True, "closing the bill does not end the run");
        queue.ShopClosed();
        Assert.That(queue.Running, Is.True, "the shop closing (0x4e3b) ends only a shop run, not this buy type 1 run");

        queue.OnAnswer(MeretMarketPacket.Read(new ByteReader(MeretMarketPacket.WriteSucceeded(sent[0], 1, 0, 0, 0))));
        Assert.That(queue.Running, Is.False);
        Assert.That(results, Has.Count.EqualTo(1));
        Assert.That(results[0].Ok, Is.True);
        Assert.That(results[0].Message, Does.Contain(param.Rows[0].Name), "the box lists the bought row");
    }
}
