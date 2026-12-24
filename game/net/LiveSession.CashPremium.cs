using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// Receive and send handlers for PC bang, premium club, cash shop and smart recommend billing packets.
/// </summary>
public partial class LiveSession
{
    /// <summary>Session-lived VIP claimed benefits &amp; goods counts (UIVIPDialog / UIVIPGoodsShopDialog).</summary>
    public readonly Ms2.Ui.VipState Vip = new();

    /// <summary>Session-lived PC bang play bonus &amp; gift state (UIPcBangDialog 0x4ecf, uipcbangdialog.cpp).</summary>
    public readonly Ms2.Ui.PcBangState PcBang = new();

    /// <summary>Session-lived cash shop state (CCashMarketMan, cashinventorybag.cpp).</summary>
    public readonly Ms2.Ui.CashMarketState CashMarket = new();

    /// <summary>The cash shop state's own sends (the JP page's automatic pickup) and region (DAT_143ab0248).</summary>
    void WireCashMarket()
    {
        CashMarket.Send = SendCash;
        CashMarket.Region = () => GameOptions.RegionIndex;
    }

    /// <summary>Sends an outbound Cash request (SendOp 0x6A KMS / 0x6B GMS2).</summary>
    public void SendCash(IOutPacket packet) { if (packet != null) Send(packet); }

    /// <summary>CCashMarketMan::OnCash (@0x140b06020, cashinventorybag.cpp:304, networkservice.cpp:694).</summary>
    void OnCash(CashPacket m)
    {
        CashMarket.Apply(m);
        if (LogPackets) GD.Print($"live: Cash mode={m.Mode} kind={m.Kind} code={m.ResultCode} cash={CashMarket.Balance} enabled={CashMarket.Enabled}");
    }
    bool? pcBangFeature;
    bool PcBangFeature()
    {
        if (pcBangFeature is { } on) return on;
        try { on = Ms2.Ui.LobbyFeatures.IsEnabledByName(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), Ms2.Ui.FeatureTable.Names[Ms2.Ui.PcBangState.FeatureId - 1]); }
        catch (Exception e) { GD.Print($"live: feature table unavailable ({e.Message})"); on = false; }
        pcBangFeature = on;
        return on;
    }

    /// <summary>Sends an outbound PcBangBonus request (SendOp 0x67 KMS / 0x68 GMS2).</summary>
    public void SendPcBangBonus(IOutPacket packet) { if (packet != null) Send(packet); }

    /// <summary>UIPcBangDialog::OnPacket (@0x141323f40, uipcbangdialog.cpp:269).</summary>
    void OnPcBangBonus(PcBangBonus m)
    {
        PcBang.Apply(m, PcBangFeature(), (uint)Math.Max(0, ServerTick));
        if (LogPackets) GD.Print($"live: PcBangBonus mode={m.Mode} kind={m.Kind} grade={PcBang.PcBangGrade} bonuses={PcBang.PlayBonuses.Count} gifts={PcBang.Gifts.Count}");
    }

    /// <summary>Raised when CGuideActionSmartRecommend requests opening UISmartRecommendNotifyDialog (0x4e9e).</summary>
    public event Action<int> SmartRecommendRequested;
    /// <summary>Raised when RecvOp::SmartRecommendBilling (0xA0 KMS / 0xA2 GMS2) arrives.</summary>
    public event Action<SmartRecommendBillingReply> SmartRecommendBillingReceived;

    internal void OnSmartRecommendRequested(int code) => SmartRecommendRequested?.Invoke(code);

    /// <summary>Sends outbound SmartRecommendBillingRequest (SendOp 0x64 KMS / 0x65 GMS2).</summary>
    public void SendSmartRecommendBilling(IOutPacket packet) { if (packet != null) Send(packet); }

    void OnSmartRecommendBilling(SmartRecommendBillingReply m)
    {
        SmartRecommendBillingReceived?.Invoke(m);
        if (LogPackets) GD.Print($"live: SmartRecommendBilling accepted={m.Accepted}");
    }

    /// <summary>Raised when NotifyPcBang fires (OnSetPcbang scenestategame.cpp:7969, UIPcBangDialog::OnPacketInfo/Played).</summary>
    public event Action PcBangChanged;

    /// <summary>Sends an outbound PremiumClub request (SendOp 0x8E KMS / 0x8F GMS2).</summary>
    public void SendPremiumClub(IOutPacket packet)
    {
        if (packet == null) return;
        if (packet is PremiumClubRequest { Mode: 4 }) vipPurchaseSends++;
        Send(packet);
    }

    /// <summary>Routes PremiumClub non-zero modes (1-4) to <see cref="Vip"/>.</summary>
    bool HandlePremiumClubDialog(PremiumClub m)
    {
        switch (m.Kind)
        {
            case PremiumClubKind.ClaimedList:
                Vip.ApplyClaimedList(m.BenefitIds);
                return true;
            case PremiumClubKind.Claimed:
                if (m.BenefitIds.Count > 0) Vip.ApplyBenefitClaimed(m.BenefitIds[0]);
                return true;
            case PremiumClubKind.GoodsList:
                Vip.ApplyGoodsRemaining(m.Goods);
                return true;
            case PremiumClubKind.GoodsPurchased:
                Vip.ApplyGoodsPurchased(m.PurchasedGoodsId);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// CSceneStateGame::OnSetPcbang (@0x141733f50, scenestategame.cpp:7952): sets the field player's PC bang grade
    /// (<c>PC::FUN_141658ed0</c>); for the local player also refreshes the inventory buttons and posts NotifyPcBang.
    /// </summary>
    void OnSetPcBang(SetPcBang m)
    {
        if (m.ObjectId == selfObject)
        {
            if (Me.User != null) Me.User.PcBangGrade = m.Grade;
            InventoryButtonsDirty?.Invoke();
            PcBangChanged?.Invoke();
            RedressOwn();   // FUN_1411e7610 (pc.cpp:1816): the PC bang items are tagged again (equipment.cpp:2958-2966)
        }
        else
        {
            remote?.SetPcBangGrade(m.ObjectId, m.Grade);
        }
        if (LogPackets) GD.Print($"live: SetPcBang obj={m.ObjectId} grade={m.Grade}");
    }

    /// <summary>
    /// CNetworkService::OnPacket case RecvOp::SteamCashShop (networkservice.cpp:703) -> IClientPlatform::vfunc_42.
    /// On Nexon Korea / base platforms (CClientPlatformBase::vfunc_42, ms2clientplatformbase.cpp:338, @0x140c75cf0) this
    /// is a no-op; the packet is parsed cleanly so no unhandled-packet fault fires.
    /// </summary>
    void OnSteamCashShop(SteamCashShop m)
    {
        if (LogPackets) GD.Print($"live: SteamCashShop mode={m.Mode} kind={m.Kind} (base platform no-op)");
    }

    /// <summary>The same packet number on a global server (GMS2 @0x1406a2dc0): the merat balance goes to the wallet.</summary>
    void OnNexonCash(NexonCashMessage m)
    {
        if (m.Kind == NexonCashMessage.MeratBalance) CashBalanceReceived?.Invoke(m.Balance, m.Delta);
        else if (LogPackets) GD.Print($"live: cash message kind={m.Kind} (web checkout, not used)");
    }

    int vipClaimedReplies, vipGoodsReplies, vipPurchaseSends, vipPurchasedReplies, pcBangInfoReplies, cashBalanceReplies, cashSaleReplies, cashInvReplies, setPcBangReplies;

    async System.Threading.Tasks.Task CashPremiumStep(string step, Ui.HudScene hud,
        Func<int, System.Threading.Tasks.Task> frames, Func<Func<bool>, int, System.Threading.Tasks.Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        bool isGms2 = game?.Profile.IsGms2 ?? false;
        Action onClaimed = () => vipClaimedReplies++;
        Action onGoods = () => vipGoodsReplies++;
        Action<int> onPurchased = _ => vipPurchasedReplies++;
        Action onPcBang = () => pcBangInfoReplies++;
        Action<int> onCashBal = _ => cashBalanceReplies++;
        Action onCashSale = () => cashSaleReplies++;
        Action<int> onCashInv = _ => cashInvReplies++;
        Action onSetPcBang = () => setPcBangReplies++;
        Vip.ClaimedListChanged += onClaimed;
        Vip.GoodsListChanged += onGoods;
        Vip.GoodsPurchased += onPurchased;
        PcBang.Changed += onPcBang;
        CashMarket.BalanceChanged += onCashBal;
        CashMarket.SaleListChanged += onCashSale;
        CashMarket.InventoryPageChanged += onCashInv;
        PcBangChanged += onSetPcBang;
        try
        {
            await until(() => player != null && GodotObject.IsInstanceValid(player), 60 * 20);
            await frames(30);

            // 1. UIVIPDialog (0x4f1b): open -> sends PremiumClub(1), server replies mode 1.
            int c0 = vipClaimedReplies;
            hud.ToggleVip();
            await until(() => hud.VipDialogOpenScripted && vipClaimedReplies > c0, 60 * 5);
            await frames(15);
            shot("vip.png");
            check("vip dialog open", hud.VipDialogOpenScripted);
            check("vip mode 1 reply", vipClaimedReplies > c0);

            // 2. UIVIPGoodsShopDialog (0x4f1d): open -> sends PremiumClub(3), server replies mode 3.
            int g0 = vipGoodsReplies;
            hud.ToggleVipGoodsShop();
            await until(() => hud.VipGoodsShopOpenScripted && vipGoodsReplies > g0, 60 * 5);
            await frames(15);
            shot("vip_goods.png");
            check("vip goods dialog open", hud.VipGoodsShopOpenScripted);
            check("vip mode 3 reply", vipGoodsReplies > g0);

            // 2b. Double-click Buy on UIMarketBillDialog: sends at most one PremiumClub(4, goodsId) (1 when funded, 0 when short).
            int buyId = hud.ScriptedClickBuyFirstVipGoods();
            if (buyId > 0)
            {
                await until(() => hud.MarketBillOpenScripted, 60 * 3);
                await frames(10);
                int ps0 = vipPurchaseSends, pr0 = vipPurchasedReplies;
                hud.ScriptedMarketBillDoubleClickBuy();
                await until(() => vipPurchasedReplies > pr0, 60 * 3);
                await frames(15);
                int deltaSent = vipPurchaseSends - ps0;
                int deltaReply = vipPurchasedReplies - pr0;
                GD.Print($"live: vip goods double-click goods={buyId} sent={deltaSent} reply={deltaReply} meret={Me.MeratBalance}");
                check("vip goods double click sends <= 1", deltaSent <= 1);
                if (deltaSent == 1)
                    check("vip mode 4 reply received once", deltaReply == 1);
            }

            hud.ToggleVipGoodsShop();
            hud.ToggleVip();
            await frames(15);

            if (!isGms2)
            {
                // 3a. SetPcBang (0xB5): toggle via GM command so the field player receives SetPcBang live.
                int sp0 = setPcBangReplies;
                hud.SubmitChatLine("/pcbang 1");
                await until(() => setPcBangReplies > sp0, 60 * 5);
                check("setpcbang received", setPcBangReplies > sp0 && (Me.User?.PcBangGrade ?? 0) == 1);

                // 3b. UIPcBangDialog (0x4ecf): click upper HUD button -> sends PcBangBonus(0, 1) -> server replies Info(show=1).
                int p0 = pcBangInfoReplies;
                hud.OnUpperHudPcBangClick();
                await until(() => hud.PcBangDialogOpenScripted && pcBangInfoReplies > p0, 60 * 5);
                await frames(15);
                shot("pcbang.png");
                check("pcbang dialog open", hud.PcBangDialogOpenScripted);
                check("pcbang info reply", pcBangInfoReplies > p0);
                hud.OnUpperHudPcBangClick();
                await frames(15);
                hud.SubmitChatLine("/pcbang 0");
                await frames(15);

                // 4. UICashShopDialog (0x4ebc): open -> sends Cash(1), Cash(0), Cash(5, 1) -> server answers all 3.
                int b0 = cashBalanceReplies, s0 = cashSaleReplies, i0 = cashInvReplies;
                hud.ToggleCashShop();
                await until(() => hud.CashShopOpenScripted && cashBalanceReplies > b0 && cashSaleReplies > s0 && cashInvReplies > i0, 60 * 5);
                await frames(15);
                shot("cashshop.png");
                check("cashshop dialog open", hud.CashShopOpenScripted);
                check("cashshop replies 0/1/5", cashBalanceReplies > b0 && cashSaleReplies > s0 && cashInvReplies > i0);
                hud.ToggleCashShop();
                await frames(15);
            }

            // 5. UISmartRecommendNotifyDialog + UISmartRecommendBillingDialog (client-only synthetic offer since smartrecommendshop.xml is empty).
            var sampleItem = hud.FirstVipBenefitItemId();
            if (sampleItem > 0)
            {
                var offer = new Ms2.Ui.SmartRecommendItem(1, sampleItem, 1, 1, "Recommended", "Recommended item", "Buy", 1, 1000, 0, 1, 0);
                hud.OpenSmartRecommendNotifyItem(offer);
                await frames(30);
                shot("smart_recommend_notify.png");
                hud.OpenSmartRecommendBilling(offer);
                await frames(15);
                shot("smart_recommend_billing.png");
            }

            GD.Print($"live: cashpremium done (gms2={isGms2}, vip1={vipClaimedReplies}, vip3={vipGoodsReplies}, pcbang={pcBangInfoReplies}, setPcBang={setPcBangReplies}, cash={cashBalanceReplies}/{cashSaleReplies}/{cashInvReplies}, faults={PacketFaults})");
            check("0 packet faults", PacketFaults == 0);
        }
        finally
        {
            Vip.ClaimedListChanged -= onClaimed;
            Vip.GoodsListChanged -= onGoods;
            Vip.GoodsPurchased -= onPurchased;
            PcBang.Changed -= onPcBang;
            CashMarket.BalanceChanged -= onCashBal;
            CashMarket.SaleListChanged -= onCashSale;
            CashMarket.InventoryPageChanged -= onCashInv;
            PcBangChanged -= onSetPcBang;
        }
    }
}
