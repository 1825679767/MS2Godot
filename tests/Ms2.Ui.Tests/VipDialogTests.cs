using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIVIPDialog (uivipdialog, 0x4f1b, uivipdialog.cpp) and CVIPTable (commonfiles/vipgoods.cpp) on both KMS restore
/// and GMS2 data sets. Includes a runtime failing-before test via GameMenuBindings.StateOf(entry 23 "vip").
/// </summary>
[DataFixture]
public class VipDialogTests
{
    // Runtime failing-before proof: compiles cleanly on old code (returns NotPortedListed), passes after binding entry 23.
    [Test]
    public void GameMenuVipEntryIsBoundAndGatedByFeature4a()
    {
        var vip = GameMenuTable.Defs.Single(d => d.Id == 23);
        Assert.That(vip.Name, Is.EqualTo("vip"));
        Assert.That(GameMenuBindings.StateOf(vip), Is.EqualTo(GameMenuBindings.State.Bound));
        Assert.That(GameMenuBindings.DialogOf(vip, f => f == 0x4a), Is.EqualTo(0x4f1b));
        Assert.That(GameMenuBindings.DialogOf(vip, _ => false), Is.Zero);
    }

    [Test, GameData]
    public void GameMenuRefreshMenuQueriesVipNotifyCount()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var asked = new List<int>();
        var menu = new GameMenuController
        {
            Table = GameMenuTable.Load(packs, _ => true),
            NotifyCount = id => { asked.Add(id); return 0; },
        };
        var (rt, player) = src.Open(menu.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, menu, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            asked.Clear();
            menu.RefreshMenu();
            Assert.That(asked, Does.Contain(VipDialogController.UiId),
                "GameMenuController.RefreshMenu must query notify count for UIVIPDialog (0x4f1b)");
        }
        finally
        {
            host.Unload();
        }
    }

    [Test]
    public void PremiumClubOutboundPacketFormatsAllFourModes()
    {
        Assert.That(ProtocolProfile.Kms2525.Number(Outbound.PremiumClub), Is.EqualTo((ushort)0x8E));
        Assert.That(ProtocolProfile.Gms2.Number(Outbound.PremiumClub), Is.EqualTo((ushort)0x8F));

        static byte[] Bytes(IOutPacket p)
        {
            var w = new ByteWriter();
            p.Write(w);
            return w.Buffer.AsSpan(0, w.Length).ToArray();
        }

        Assert.That(Bytes(PremiumClubRequest.LoadClaimedItems()), Is.EqualTo(new byte[] { 1 }));
        Assert.That(Bytes(PremiumClubRequest.ClaimItem(0x12D)), Is.EqualTo(new byte[] { 2, 0x2D, 0x01, 0x00, 0x00 }));
        Assert.That(Bytes(PremiumClubRequest.LoadGoods()), Is.EqualTo(new byte[] { 3 }));
        Assert.That(Bytes(PremiumClubRequest.PurchaseGoods(1001)), Is.EqualTo(new byte[] { 4, 0xE9, 0x03, 0x00, 0x00 }));
    }

    [Test, GameData]
    public void VipTableLoadsGoodsBenefitsEffectsAndNamesOnBothDataSets()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var vip = tables.Vip;
        Assert.That(vip.Goods, Is.Not.Empty, "vipgoodstable.xml should load rows for the active locale");
        Assert.That(vip.BenefitItems, Is.Not.Empty, "vipbenefititemtable.xml should load rows");
        Assert.That(vip.BenefitEffects, Is.Not.Empty, "vipbenefiteffecttable.xml should load rows");
        foreach (var g in vip.Goods)
            Assert.That(vip.GoodsName(g.Id), Is.Not.Empty, $"goods {g.Id} should have a name in stringvipgoodsname.xml");
    }

    [Test, GameData]
    public void VipDialogOpensRequestsClaimedListClaimsBenefitAndTogglesGoodsShop()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { HasLocalPlayer = true };
        var state = new VipState();
        var sent = new List<IOutPacket>();
        var claimedBoxes = new List<int>();
        bool goodsToggled = false;
        long now = 1_700_000_000;
        long vipEnd = now + 5 * 86400 + 3600;

        var c = new VipDialogController(state)
        {
            Send = p => sent.Add(p),
            VipEndTime = () => vipEnd,
            ServerTime = () => now,
            ToggleGoodsShop = () => goodsToggled = true,
            ShowClaimedBox = b => claimedBoxes.Add(b.Id),
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            for (int i = 0; i < 10; i++) player.Tick();
            Assert.That(sent.Count, Is.EqualTo(1));
            Assert.That(sent[0], Is.EqualTo(PremiumClubRequest.LoadClaimedItems()));

            var firstBenefit = tables.Vip.BenefitItems[0];
            state.ApplyClaimedList(Array.Empty<int>());
            Assert.That(state.IsBenefitClaimable(firstBenefit.Id, true), Is.True);
            Assert.That(state.GetClaimableBenefitCount(tables.Vip, true), Is.EqualTo(tables.Vip.BenefitItems.Count));

            Assert.That(c.OnCallback("OnClickGetItem", new object[] { firstBenefit.Id }), Is.True);
            Assert.That(sent[^1], Is.EqualTo(PremiumClubRequest.ClaimItem(firstBenefit.Id)));

            state.ApplyBenefitClaimed(firstBenefit.Id);
            Assert.That(state.IsBenefitClaimable(firstBenefit.Id, true), Is.False);
            Assert.That(claimedBoxes, Is.EqualTo(new[] { firstBenefit.Id }));

            Assert.That(c.OnCallback("onClickBuyGoods", Array.Empty<object>()), Is.True);
            Assert.That(goodsToggled, Is.True);

            Assert.That(c.GetTooltip(new object[] { "benefitItem", firstBenefit.Id }), Is.Not.Null);
            Assert.That(c.GetTooltip(new object[] { "effectIcon" }), Is.Not.Null);

            // uivipdialog.cpp:182-192: the item beside the worn one, with the benefit's own period
            var asked = new List<Ms2.Ui.Items.Item>();
            c.WornFor = i => { asked.Add(i); return Ms2.Ui.Items.Item.Create(tables.Items, firstBenefit.ItemId, 1); };
            var both = c.GetTooltip(new object[] { "benefitItem", firstBenefit.Id });
            Assert.That(both["tooltip"], Is.EqualTo("export_common_tooltip_tooltipCompare"));
            Assert.That(asked.Select(i => (i.ItemId, (int)i.Count)), Is.EqualTo(new[]
                { (firstBenefit.ItemId, Math.Min(firstBenefit.ItemCount, (int)tables.Items.Get(firstBenefit.ItemId).SlotMax)) }));
            c.WornFor = _ => null;
            foreach (var b in tables.Vip.BenefitItems.Where(b => b.ItemPeriod > 0))
            {
                var want = new Ms2.Ui.Items.ItemTooltip(model, 4);
                want.SetUsePeriodMinutes(b.ItemId, b.ItemPeriod);
                Assert.That(c.GetTooltip(new object[] { "benefitItem", b.Id })["itemUsePeriod"], Is.EqualTo(want.Data["itemUsePeriod"]), "benefit " + b.Id);
            }
            Assert.That(rt.Errors, Is.Empty);
        }
        finally
        {
            host.Unload();
        }
    }

    /// <summary>RefreshBenefitList's lock states (uivipdialog.cpp:331) ask for the item with the benefit's rank, and the benefit's tooltip
    /// (:182-191) carries its count and its period.</summary>
    [Test, GameData]
    public void BenefitRowsAskWithTheirRankAndTheTooltipHasTheCountAndPeriod()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, "en");
        var asked = new List<(int, int)>();
        var worn = new List<int>();
        var c = new VipDialogController(new VipState())
        {
            ItemUsableState = (d, rank) => { asked.Add((d.Id, rank)); return 3; },
            WornFor = item => { worn.Add(item.ItemId); return null; },
        };
        var (rt, player) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        player.StageW = 1280; player.StageH = 720;
        var host = new UiHost(player, c, new UiModel(tables) { HasLocalPlayer = true });
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        try
        {
            asked.Clear();
            c.RefreshBenefitList();
            var rows = tables.Vip.BenefitItems.Where(b => tables.Items.Get(b.ItemId) != null).ToList();
            Assert.That(asked, Is.EqualTo(rows.Select(b => (b.ItemId, b.ItemRank))));
            var dp = host.Get(host.Child("m_benefitItemList"), "dataProvider");
            Assert.That(Ms2.Avm2.Rt.ToNumber(host.Get(host.Invoke(dp, "requestItemAt", 0), "itemConditionLock")), Is.EqualTo(1));
            foreach (var b in rows)
            {
                var item = Ms2.Ui.Items.Item.Create(tables.Items, b.ItemId, b.ItemRank);
                item.SetCountClamped(b.ItemCount);
                var want = new Ms2.Ui.Items.ItemTooltip(host.Model, 4) { Localize = k => player.Translate?.Invoke(k) ?? k };
                want.FillCompare(null, item);
                if (b.ItemPeriod > 0) want.SetUsePeriodMinutes(b.ItemId, b.ItemPeriod);
                var got = c.GetTooltip(new object[] { "benefitItem", b.Id });
                Assert.That(got.Keys, Is.EquivalentTo(want.Data.Keys), $"benefit {b.Id}");
                foreach (var k in new[] { "itemCount", "itemUsePeriod" })
                    Assert.That(got.TryGetValue(k, out var v) ? v : null, Is.EqualTo(want.Data.TryGetValue(k, out var w) ? w : null), $"benefit {b.Id} {k}");
            }
            Assert.That(worn, Is.EqualTo(rows.Select(b => b.ItemId)));
        }
        finally
        {
            host.Unload();
        }
    }
}
