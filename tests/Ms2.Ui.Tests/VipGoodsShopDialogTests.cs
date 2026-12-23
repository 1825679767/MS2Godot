using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIVIPGoodsShopDialog (uivipgoodsshopdialog, 0x4f1d, uivipgoodsshopdialog.cpp): loads on both KMS restore and GMS2
/// data sets, requests remaining counts (mode 3), enforces VIPServicePeriodLimitDay without opening the bill, opens
/// MarketBillDialog with mode 4 purchase callback, and displays the purchase confirmation box.
/// </summary>
[DataFixture]
public class VipGoodsShopDialogTests
{
    [Test, GameData]
    public void VipGoodsShopOpensRequestsLimitsChecksCapAndOpensBill()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new VipState();
        var sent = new List<IOutPacket>();
        var openedBills = new List<MarketBillParam>();
        var boxes = new List<string>();
        var purchasedBoxes = new List<(string Title, string Msg)>();
        long now = 1_700_000_000;
        long vipEnd = 0;

        var c = new VipGoodsShopDialogController(state)
        {
            Send = p => sent.Add(p),
            VipEndTime = () => vipEnd,
            ServerTime = () => now,
            VipPeriodLimitDays = () => 90,
            OpenMarketBill = p => openedBills.Add(p),
            ShowBox = m => boxes.Add(m),
            ShowPurchasedBox = (t, m) => purchasedBoxes.Add((t, m)),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { PremiumClubRequest.LoadGoods() }));

            var unlimited = tables.Vip.Goods.First(g => !g.HasBuyLimit && (!g.HasSalesPeriod || g.SalesEndDate >= now));
            state.ApplyGoodsRemaining(Array.Empty<(int, int)>());
            var visible = c.VisibleGoods(now);
            Assert.That(visible.Select(g => g.Id), Does.Contain(unlimited.Id));

            // Rejected case: VIP duration exceeds VIPServicePeriodLimitDay -> shows limit box, opens no bill, sends nothing.
            vipEnd = now + 100L * 86400L;
            sent.Clear();
            Assert.That(c.OnCallback("onClickBuyGoods", new object[] { unlimited.Id }), Is.True);
            Assert.That(boxes.Count, Is.EqualTo(1));
            Assert.That(openedBills, Is.Empty);
            Assert.That(sent, Is.Empty);

            // Allowed case: opens MarketBillParam, confirming sends PremiumClub mode 4 when balance suffices.
            vipEnd = now + 5L * 86400L;
            model.Player.Merats = Math.Max(unlimited.SalePrice, 100_000);
            model.Player.RedMerat = Math.Max(unlimited.SalePrice, 100_000);
            Assert.That(c.OnCallback("onClickBuyGoods", new object[] { unlimited.Id }), Is.True);
            Assert.That(openedBills.Count, Is.EqualTo(1));
            Assert.That(openedBills[0].DialogId, Is.EqualTo(VipGoodsShopDialogController.UiId));
            Assert.That(openedBills[0].Rows[0].Price, Is.EqualTo(unlimited.SalePrice));
            Assert.That(sent, Is.Empty, "opening the bill must not send before confirm");

            openedBills[0].Buy(openedBills[0], new Dictionary<int, long> { [unlimited.PayType] = unlimited.SalePrice });
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { PremiumClubRequest.PurchaseGoods(unlimited.Id) }));

            // Server mode 4 reply shows the purchased confirmation box.
            state.ApplyGoodsPurchased(unlimited.Id);
            Assert.That(purchasedBoxes.Count, Is.EqualTo(1));
            Assert.That(c.GetTooltip(new object[] { "effectIcon" }), Is.Not.Null);
        }
        finally
        {
            host.Unload();
        }
    }

    /// <summary>CMsTime::Get (mstime.h:73): the table's sale dates are local, so their times move with the server's zone.</summary>
    [Test, NonParallelizable]
    public void TheSaleDatesAreInTheServersZone()
    {
        long fields = VipTable.ParseDate("2017-06-01-10-00-00");
        var g = new VipGoods(1, fields, 0, 0, 0, 0, 0, 0, 0, 0, 0, Array.Empty<int>(), Array.Empty<int>(), Array.Empty<int>(), Array.Empty<long>());
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            Assert.That((g.SalesStartDate, g.SalesEndDate, g.HasSalesPeriod), Is.EqualTo((fields - 32400, 0L, false)));
            Assert.That(Ms2.Net.MsTime.LocalTm(g.SalesStartDate), Is.EqualTo(new DateTime(2017, 6, 1, 10, 0, 0)));
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    /// <summary>The buy limit box's date is CMsTime of (VIP end - limit window), the server's zone
    /// (uivipgoodsshopdialog.cpp:425-431): 2026-12-17 20:04 UTC = 12-18 05:04 KST = 12-17 14:04 CST.</summary>
    [Test, GameData, NonParallelizable]
    public void BuyLimitDateIsInTheServerZone()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var boxes = new List<string>();
        long now = new DateTimeOffset(2026, 12, 7, 20, 4, 5, TimeSpan.Zero).ToUnixTimeSeconds();
        var c = new VipGoodsShopDialogController(new VipState())
        {
            VipEndTime = () => now + 100L * 86400L,
            ServerTime = () => now,
            VipPeriodLimitDays = () => 90,
            ShowBox = m => boxes.Add(m),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            var goods = tables.Vip.Goods.First();
            string Expect(int y, int mo, int d, int h, int mi) => Ms2.Quest.ClientFormat.Format(
                tables.Common("s_vip_dialog_goods_buy_limit_time_string") ?? "", y, mo, d, h, mi);
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            c.OnClickBuyGoods(goods.Id);
            Ms2.Net.MsTime.SetTimeZone(21600, 0);
            c.OnClickBuyGoods(goods.Id);
            Assert.That(boxes, Has.Count.EqualTo(2));
            Assert.That(boxes[0], Does.Contain(Expect(2026, 12, 18, 5, 4)), "KST");
            Assert.That(boxes[1], Does.Contain(Expect(2026, 12, 17, 14, 4)), "CST");
        }
        finally
        {
            Ms2.Net.MsTime.Restore(zone);
            host.Unload();
        }
    }

    [Test, GameData]
    public void DoubleClickBuySendsPurchaseOnce()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new VipState();
        var sent = new List<IOutPacket>();
        var openedBills = new List<MarketBillParam>();
        long now = 1_700_000_000;
        var unlimited = tables.Vip.Goods.First(g => !g.HasBuyLimit && (!g.HasSalesPeriod || g.SalesEndDate >= now));
        model.Player.Merats = Math.Max(unlimited.SalePrice, 100_000);
        model.Player.RedMerat = Math.Max(unlimited.SalePrice, 100_000);

        var c = new VipGoodsShopDialogController(state)
        {
            Send = p => sent.Add(p),
            VipEndTime = () => 0,
            ServerTime = () => now,
            OpenMarketBill = p => openedBills.Add(p),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            sent.Clear();
            Assert.That(c.OnCallback("onClickBuyGoods", new object[] { unlimited.Id }), Is.True);
            Assert.That(openedBills.Count, Is.EqualTo(1));
            var pay = new Dictionary<int, long> { [unlimited.PayType] = unlimited.SalePrice };
            openedBills[0].Buy(openedBills[0], pay);
            openedBills[0].Buy(openedBills[0], pay);
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { PremiumClubRequest.PurchaseGoods(unlimited.Id) }),
                "double-clicking Buy must send PremiumClub mode 4 at most once");
        }
        finally
        {
            host.Unload();
        }
    }

    [Test, GameData]
    public void InsufficientBalanceRefusesPurchaseWithoutSending()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new VipState();
        var sent = new List<IOutPacket>();
        var openedBills = new List<MarketBillParam>();
        long now = 1_700_000_000;
        var priced = tables.Vip.Goods.First(g => g.SalePrice > 0 && !g.HasBuyLimit && (!g.HasSalesPeriod || g.SalesEndDate >= now));

        var c = new VipGoodsShopDialogController(state)
        {
            Send = p => sent.Add(p),
            VipEndTime = () => 0,
            ServerTime = () => now,
            OpenMarketBill = p => openedBills.Add(p),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            sent.Clear();
            Assert.That(c.OnCallback("onClickBuyGoods", new object[] { priced.Id }), Is.True);
            Assert.That(openedBills.Count, Is.EqualTo(1));

            // 0 Meret / 0 RedMeret must refuse locally (FUN_140ebc590 -> FUN_1418ff110) and send nothing.
            model.Player.Merats = 0;
            model.Player.RedMerat = 0;
            openedBills[0].Buy(openedBills[0], new Dictionary<int, long> { [3] = priced.SalePrice });
            openedBills[0].Buy(openedBills[0], new Dictionary<int, long> { [9] = priced.SalePrice });
            Assert.That(sent, Is.Empty, "unaffordable Meret/RedMeret purchase must send no PremiumClub mode 4");

            // Once funded, confirming sends PremiumClub mode 4.
            model.Player.Merats = priced.SalePrice;
            model.Player.RedMerat = priced.SalePrice;
            openedBills[0].Buy(openedBills[0], new Dictionary<int, long> { [priced.PayType] = priced.SalePrice });
            Assert.That(sent, Is.EqualTo(new IOutPacket[] { PremiumClubRequest.PurchaseGoods(priced.Id) }));
        }
        finally
        {
            host.Unload();
        }
    }

    [Test, GameData]
    public void CloseReleasesBindIdsAndBillTooltipCoversEffectAndBonusItemsWithPeriod()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new VipState();
        var openedBills = new List<MarketBillParam>();
        long now = 1_700_000_000;
        var withBonus = tables.Vip.Goods.FirstOrDefault(g => g.BonusItemIds.Count > 0 && (!g.HasSalesPeriod || g.SalesEndDate >= now))
            ?? tables.Vip.Goods.First();
        state.ApplyGoodsRemaining(new[] { (withBonus.Id, 5) });

        var c = new VipGoodsShopDialogController(state)
        {
            VipEndTime = () => 0,
            ServerTime = () => now,
            OpenMarketBill = p => openedBills.Add(p),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            Assert.That(c.Ready, Is.True);
            int boundBefore = c.BindIds.Count;
            if (withBonus.BonusItemIds.Count > 0)
            {
                Assert.That(boundBefore, Is.GreaterThan(0));
                var bonusTip = c.GetTooltip(new object[] { "bonusItem", withBonus.Id, 1 });
                Assert.That(bonusTip, Is.Not.Null);
                if (withBonus.BonusItemPeriods.Count > 0 && withBonus.BonusItemPeriods[0] > 0)
                    Assert.That(bonusTip.ContainsKey("itemUsePeriod"), Is.True, "bonus item period must populate itemUsePeriod (FUN_1409d6a40)");
            }

            // Open bill dialog and verify MarketBillDialogController.GetTooltip forwards to VipGoodsShopDialogController.BuildBillTooltip.
            Assert.That(c.OnCallback("onClickBuyGoods", new object[] { withBonus.Id }), Is.True);
            var billParam = openedBills.Single();
            Assert.That(billParam.MovieName, Is.EqualTo(c.TypeName));
            Assert.That(billParam.Tooltip, Is.Not.Null);

            var billCtrl = new MarketBillDialogController { Text = k => k, TextId = _ => "{0}" };
            billCtrl.SetParam(billParam);
            var (billRt, billPlayer) = src.Open(billCtrl.Movie, x => x.Budget = 20_000_000);
            billPlayer.StageW = 1920; billPlayer.StageH = 1080;
            var billHost = new UiHost(billPlayer, billCtrl, model);
            Assert.That(billHost.Load(), Is.True, "bill load: " + string.Join("; ", billRt.Errors));
            try
            {
                for (int i = 0; i < 30; i++) billPlayer.Tick();
                var row0Tip = billCtrl.GetTooltip(new object[] { billHost.Obj(("itemName", "vip")), 0 });
                Assert.That(row0Tip, Is.Not.Null, "bill row 0 must return VIP effect tooltip");
                if (withBonus.BonusItemIds.Count > 0)
                {
                    var row1Tip = billCtrl.GetTooltip(new object[] { billHost.Obj(("itemName", "bonus")), 1 });
                    Assert.That(row1Tip, Is.Not.Null, "bill row 1 must return bonus item tooltip");
                    if (withBonus.BonusItemPeriods.Count > 0 && withBonus.BonusItemPeriods[0] > 0)
                        Assert.That(row1Tip.ContainsKey("itemUsePeriod"), Is.True);
                }
            }
            finally
            {
                billHost.Unload();
            }

            // vfunc_67 (uivipgoodsshopdialog.cpp:151-158): Close immediately releases bindIds and clears m_bReady.
            c.Close();
            Assert.That(c.Ready, Is.False);
            Assert.That(c.BindIds, Is.Empty);
        }
        finally
        {
            host.Unload();
        }
    }
}
