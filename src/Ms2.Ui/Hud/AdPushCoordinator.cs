using System;
using Ms2.Net.Packets;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// CMeratMarketMan's four server-driven push paths into <see cref="AdPushDialogController"/> (UIAdPushDialog 0x4f34):
/// <list type="bullet">
/// <item><see cref="OnAdProducts"/> (CMeratMarketMan::OnAdProducts @0x140d5c2f0, meratmarketman.cpp:2129-2178): mode 0x67
/// with flag 1 pushes all pushable bundles in m_lists order (free first) and calls Refresh(FlagBundlesReady).</item>
/// <item><see cref="OnBuySucceeded"/> (CMeratMarketMan::OnBuySucceeded @0x140d5ee70, meratmarketman.cpp:2617-2665): mode 0x1e
/// updates buy/sold counts and propagates limited products to UpdateBundles (:2652-2655).</item>
/// <item><see cref="PushAdProducts"/> (CMeratMarketMan::PushAdProducts @0x140d5b880, meratmarketman.cpp:2967-2987, called from
/// CAchieveManager::NotifyClear, achievemanager.cpp:569): pushes visible bucket (achieveId, grade), minimized when
/// CFieldData::HasLimitContent(0x80), and calls Refresh(AllReadyFlags).</item>
/// <item><see cref="OnMyLevelChanged"/> (CMeratMarketMan::OnMyLevelChanged @0x140d59df0 -> FUN_140d5ba70 @0x140d5ba70,
/// meratmarketman.cpp:1569, :2991-3009): pushes visible bucket (0, 0) while LevelWatchRegistered, minimized when
/// HasLimitContent(0x80), and calls Refresh(AllReadyFlags).</item>
/// </list>
/// </summary>
public sealed class AdPushCoordinator
{
    public MeratHeldProducts Held { get; init; }
    public MeratBuyer Buyer { get; init; } = new();
    /// <summary>CFieldDataCli::HasLimitContent(0x80): pushes bundles minimized on fields that limit ad popups.</summary>
    public Func<bool> FieldLimitsAdPush = () => false;
    /// <summary>Opens or returns the active <see cref="AdPushDialogController"/> (HudScene.EnsureAdPush).</summary>
    public Func<AdPushDialogController> EnsureDialog;
    /// <summary>Returns the currently open <see cref="AdPushDialogController"/> without creating one.</summary>
    public Func<AdPushDialogController> ActiveDialog;
    /// <summary>Resolves a pending purchase's <see cref="MeratProduct"/> by queue index (CPendingBuyBase::m_spItem, :2633).</summary>
    public Func<int, MeratProduct> FindPendingProduct;

    /// <summary>SendMeretMarketMode103(1) (@0x140e3f340, unit_140e3efd0_uiadpushdialog.cpp:236).</summary>
    public Action RequestAds;
    bool entryPending;

    /// <summary>CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:714-776): at every entry of a field with a local player
    /// UIAdPushDialog (0x4f34) opens, and each open asks for the limited offers again (UIAdPushDialog::vfunc_65 @0x140e3f340,
    /// unit_140e3efd0_uiadpushdialog.cpp:230-238); the field left closed the dialog, its bundles and the held products. The
    /// field can be loaded before the own player is in: the request waits for it (<see cref="Tick"/>), once per entry.</summary>
    public void OnFieldEntry()
    {
        entryPending = true;
        Tick();
    }

    /// <summary>Sends an entry's waiting request once the local player is in.</summary>
    public void Tick()
    {
        if (!entryPending || !Buyer.HasPlayer()) return;
        entryPending = false;
        RequestAds?.Invoke();
    }

    /// <summary>CMeratMarketMan::OnAdProducts (@0x140d5c2f0, meratmarketman.cpp:2145-2176): runs on mode 0x67 answer.</summary>
    public int OnAdProducts(int flags)
    {
        if (Held == null || (flags & 1) == 0) return 0;
        bool anyPushable = false;
        foreach (var p in Held.AdProducts)
        {
            if (p is { Kind: 0, Premium: { ValueF4: 1 } } && MeratProductRules.IsPushable(p, Buyer))
            {
                anyPushable = true;
                break;
            }
        }
        if (!anyPushable) return 0;
        var dlg = EnsureDialog?.Invoke();
        if (dlg == null) return 0;
        int added = 0;
        foreach (var kv in Held.AdBuckets)
        {
            var list = kv.Value;
            if (list == null || list.Count == 0) continue;
            int size = list.Count;
            int idx = 0;
            foreach (var p in list)
            {
                if (p == null) continue;
                if (dlg.AddBundle(p, idx, size, minimized: false) != null)
                {
                    idx++;
                    added++;
                }
            }
        }
        dlg.Refresh(AdPushDialogController.FlagBundlesReady);
        return added;
    }

    /// <summary>UIMeratMarketDialog::OnProductSelected for a bought limited product (meratmarketman.cpp:2648-2650):
    /// the open market dialog shows its new counts.</summary>
    public Action<MeratProduct> LimitedBought;

    /// <summary>CMeratMarketMan::OnBuySucceeded (@0x140d5ee70, meratmarketman.cpp:2617-2665): the pending row's product,
    /// else FUN_140d57150 (:1095, <see cref="MeratHeldProducts.FindAnswered"/>, basket included); a ugc product takes
    /// m_n3c/m_n40 (:2637-2639); a premium one its buy/sold counts, and when it has a limit the market dialog
    /// (:2648), UIAdPushDialog::UpdateBundles (:2652) and the game menu mark (:2655) refresh.</summary>
    public bool OnBuySucceeded(MeretMarketPacket packet)
    {
        if (packet?.Buy == null || !packet.Succeeded) return false;
        var b = packet.Buy;
        var product = FindPendingProduct?.Invoke(b.Index)
            ?? Held?.FindAnswered(new MeratKey(b.PremiumId, b.UgcId), b.BookmarkId);
        if (product == null) return false;
        if (product.Kind != 0)
        {
            if (product.Ugc is not { } ugc) return false;
            ugc.Value3c = packet.Ugc3c;
            ugc.Value40 = packet.Ugc40;
            return true;
        }
        if (product.Premium is not { } prem) return false;
        prem.BuyCount = packet.BuyCount;
        if (prem.Type == 6) prem.HomeSoldCount = packet.SoldCount;
        else prem.SoldCount = packet.SoldCount;
        if (MeratProductRules.HasLimit(prem))
        {
            LimitedBought?.Invoke(product);
            ActiveDialog?.Invoke()?.UpdateBundles(product);
        }
        return true;
    }

    /// <summary>CMeratMarketMan::PushAdProducts (@0x140d5b880, meratmarketman.cpp:2967-2987): pushes bucket
    /// (<paramref name="achieveId"/>, <paramref name="grade"/>) on achievement clear.</summary>
    public bool PushAdProducts(int achieveId, int grade)
    {
        if (Held == null || achieveId <= 0 || grade <= 0) return false;
        return PushBucket(unchecked((uint)achieveId), grade);
    }

    /// <summary>CMeratMarketMan::OnMyLevelChanged (@0x140d59df0 -> FUN_140d5ba70 @0x140d5ba70, meratmarketman.cpp:1569, :2991-3009):
    /// pushes bucket (0, 0) while level watch is registered.</summary>
    public bool OnMyLevelChanged()
    {
        if (Held == null || !Held.LevelWatchRegistered) return false;
        return PushBucket(0, 0);
    }

    bool PushBucket(uint achieveId, int achieveRank)
    {
        bool minimized = FieldLimitsAdPush?.Invoke() == true;
        int level = Buyer.HasPlayer() ? Buyer.Level() : 0;
        var visible = Held.GetVisiblePremiumProducts(achieveId, achieveRank, level, Buyer.LevelCap());
        if (visible.Count == 0) return false;
        var dlg = EnsureDialog?.Invoke();
        if (dlg == null) return false;
        int count = visible.Count;
        for (int i = 0; i < count; i++)
            dlg.AddBundle(visible[i], i, count, minimized);
        dlg.Refresh(AdPushDialogController.AllReadyFlags);
        return true;
    }
}
