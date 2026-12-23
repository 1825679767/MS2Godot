using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIVIPDialog (client/ms2/uivipdialog.cpp, @0x140fb7dc0-0x140fb9ac0, UI id 0x4f1b, movie uivipdialog, type name "VIPDialog"):
/// the Premium Club / VIP membership window. Shows remaining VIP time (m_remainTime, m_timerIcon), lists daily benefit
/// items from <see cref="VipTable"/> in m_benefitItemList, requests claimed items on load (PremiumClub mode 1), claims
/// an item on OnClickGetItem (mode 2), and toggles the VIP goods shop (0x4f1d) on onClickBuyGoods.
/// </summary>
public sealed class VipDialogController : UiController
{
    public const int UiId = 0x4f1b;
    public const int FeatureId = 0x4a;          // Feature "VIP" (74, featuremanager.cpp:278; uigamemenudialog.cpp:1904)
    public const string BuySound = "cash_Buy";  // s_sndCashBuy (uivipdialog.cpp:39)

    public override string Movie => "uivipdialog";
    protected override bool TweenEnabled => true;   // UIVIPDialog ctor: SetTweenEnabled(1) (uivipdialog.cpp:89)
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x140fb7ee0, uivipdialog.cpp:98).</summary>
    public override string TypeName => "VIPDialog";

    readonly VipState state;
    bool subscribed;
    long lastVipEnd;
    bool lastIsVip;

    public VipDialogController(VipState state)
    {
        this.state = state;
        Unloaded += OnUnloaded;
    }

    public VipState State => state;
    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>Sends outbound PremiumClub requests (modes 1 and 2).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>PC::FUN_141662e90: local player's VIP expiration time (Unix seconds).</summary>
    public Func<long> VipEndTime = () => 0;
    /// <summary>GetServerTime: current server time (Unix seconds).</summary>
    public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>Toggles UIVIPGoodsShopDialog (0x4f1d, uivipdialog.cpp:164).</summary>
    public Action ToggleGoodsShop = () => { };
    /// <summary>Shows the claimed-benefit item box (mode 2, uivipdialog.cpp:252-260) and plays cash_Buy.</summary>
    public Action<VipBenefitItem> ShowClaimedBox = _ => { };
    /// <summary>GetItemUsableState (uivipdialog.cpp:331) of the item made from the data and rank: 0 ok, 1 locked, 2 disabled, 3 condition lock.</summary>
    public Func<ItemData, int, int> ItemUsableState = (_, _) => 0;

    /// <summary>MyPC::FUN_14152e2f0: the worn item the benefit's tooltip compares with, null for none.</summary>
    public Func<Item, Item> WornFor = _ => null;

    bool IsVip => VipEndTime() > ServerTime();

    /// <summary>OnLoadComplete (@0x140fb8040, uivipdialog.cpp:134).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Subscribe();
        UpdateRemainTime();
        RefreshBenefitList();
        Send(PremiumClubRequest.LoadClaimedItems());
        lastVipEnd = VipEndTime();
        lastIsVip = IsVip;
    }

    void Subscribe()
    {
        if (subscribed) return;
        subscribed = true;
        state.ClaimedListChanged += OnClaimedListChanged;
        state.BenefitClaimed += OnBenefitClaimed;
    }

    void OnUnloaded()
    {
        if (!subscribed) return;
        subscribed = false;
        state.ClaimedListChanged -= OnClaimedListChanged;
        state.BenefitClaimed -= OnBenefitClaimed;
    }

    void OnClaimedListChanged()
    {
        if (Loaded) RefreshBenefitList();
    }

    void OnBenefitClaimed(int benefitId)
    {
        if (!Loaded) return;
        RefreshBenefitList();
        var benefit = Model?.Tables.Vip.GetBenefitItem(benefitId);
        if (benefit != null) ShowClaimedBox(benefit);
    }

    /// <summary>vfunc_72 (@0x140fb7f80, uivipdialog.cpp:118): refreshes when VIP end time or active flag changes.</summary>
    public void Tick()
    {
        if (!Loaded) return;
        long end = VipEndTime();
        bool vip = end > ServerTime();
        if (end != lastVipEnd || vip != lastIsVip)
        {
            RefreshBenefitList();
            UpdateRemainTime();
            lastVipEnd = end;
            lastIsVip = vip;
        }
    }

    /// <summary>vfunc_28 (@0x140fb80f0, uivipdialog.cpp:148): OnClickGetItem (mode 2) and onClickBuyGoods (0x4f1d).</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("OnClickGetItem", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length > 0)
            {
                int id = (int)Rt.ToNumber(args[0]);
                Send(PremiumClubRequest.ClaimItem(id));
            }
            return true;
        }
        if (method.Equals("onClickBuyGoods", StringComparison.OrdinalIgnoreCase))
        {
            ToggleGoodsShop();
            return true;
        }
        return false;
    }

    /// <summary>vfunc_49 (@0x140fb8240, uivipdialog.cpp:171): benefitItem and effectIcon tooltips.</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        string type = args.Length > 0 ? Rt.ToString(args[0]) : "";
        if (type == "benefitItem" && args.Length > 1)
        {
            int id = (int)Rt.ToNumber(args[1]);
            var benefit = Model.Tables.Vip.GetBenefitItem(id);
            if (benefit == null) return null;
            // uivipdialog.cpp:182-191: the item with the benefit's count against the worn one, then the benefit's period
            if (Item.Create(Model.Tables.Items, benefit.ItemId, benefit.ItemRank) is not { } item) return null;
            item.SetCountClamped(benefit.ItemCount);
            var tip = new ItemTooltip(Model, 4) { Localize = k => Host?.Player?.Translate?.Invoke(k) ?? k };
            if (!tip.FillCompare(WornFor(item), item)) return null;
            if (benefit.ItemPeriod > 0) tip.SetUsePeriodMinutes(benefit.ItemId, benefit.ItemPeriod);
            return tip.Data;
        }
        if (type == "effectIcon")
        {
            var effects = Model.Tables.Vip.BenefitEffects;
            if (effects.Count == 0) return null;
            var e = effects[0];
            var level = Model.Tables.Additional.GetLevel((uint)e.EffectId, (ushort)e.EffectLevel);
            return level == null ? null : BuffTooltip.Build(Model.Tables, level, 3, 0);
        }
        return null;
    }

    /// <summary>UpdateRemainTime (@0x140fb8d10, uivipdialog.cpp:266).</summary>
    public void UpdateRemainTime()
    {
        if (!Loaded) return;
        if (Host.Child("m_remainTime") is not { } timeField) return;
        long end = VipEndTime();
        long now = ServerTime();
        if (end <= now)
        {
            Host.Set(timeField, "text", Model.Tables.Common("s_vip_dialog_end_time") ?? "");
        }
        else
        {
            long span = end - now;
            string remain = BuffTooltip.FormatTimeSpan(Model.Tables, span, true, true, false, false);
            string html = string.IsNullOrEmpty(remain)
                ? Model.Tables.Common("s_vip_dialog_remain_time_hour") ?? ""
                : ClientFormat.Format(Model.Tables.Common("s_vip_dialog_remain_time") ?? "", remain);
            Host.Set(timeField, "htmlText", html);
        }
        if (Host.Child("m_timerIcon") is { } icon)
        {
            double x = Rt.ToNumber(Host.Get(timeField, "x"));
            double y = Rt.ToNumber(Host.Get(timeField, "y"));
            double width = Math.Ceiling(Rt.ToNumber(Host.Get(timeField, "width")));
            double textWidth = Rt.ToNumber(Host.Get(timeField, "textWidth"));
            Host.Set(icon, "x", x + (width - textWidth - 30.0));
            Host.Set(icon, "y", y);
        }
    }

    /// <summary>RefreshBenefitList (@0x140fb9150, uivipdialog.cpp:298).</summary>
    public void RefreshBenefitList()
    {
        if (!Loaded) return;
        if (Host.Child("m_benefitItemList") is not { } list) return;
        Host.Invoke(list, "resetRenderer");
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        Host.Set(list, "scrollPosition", 0);

        bool vip = IsVip;
        var items = Model.Tables.Vip.BenefitItems;
        var rows = new List<object>(items.Count);
        foreach (var b in items)
        {
            var data = Model.Tables.Items.Get(b.ItemId);
            if (data == null) continue;
            var obj = Host.Obj(
                ("id", (uint)b.Id),
                ("label", Model.Tables.ItemName(b.ItemId) ?? ""),
                ("itemGrade", b.ItemRank),
                ("itemCount", (uint)b.ItemCount),
                ("iconPath", data.IconPath ?? ""),
                ("itemPcBang", data.PCBang ? 1 : 0),
                ("itemVIP", data.Vip ? 1 : 0),
                ("disableButton", state.IsBenefitClaimable(b.Id, vip) ? 0 : 1));
            int lockState = ItemUsableState(data, b.ItemRank);
            if (lockState == 2) Host.Set(obj, "disable", 1);
            else if (lockState == 1) Host.Set(obj, "itemLock", 1);
            else if (lockState == 3) Host.Set(obj, "itemConditionLock", 1);
            if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", obj);
            else rows.Add(obj);
        }
        if (Rt.IsNullish(dp))
        {
            var fresh = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
            foreach (var r in rows) Host.Invoke(fresh, "push", r);
            Host.Set(list, "dataProvider", fresh);
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }
}
