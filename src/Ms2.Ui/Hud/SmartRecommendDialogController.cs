using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISmartRecommendNotifyDialog (client/ms2/uismartrecommendbillingdialog.cpp:266-420, @0x14134d770, UI id 0x4e9e,
/// movie uismartrecommendnotifydialog, type name "SmartRecommendNotifyDialog"): slide-in recommendation toast opened
/// by CGuideActionSmartRecommend (guideaction.cpp:1237). Plays system_smart_recommend_dialog_open, auto-closes via
/// Invoke("Close") after SmartRecommendNotify_DurationTick, and hands the item to UISmartRecommendBillingDialog on OnBuy.
/// </summary>
public sealed class SmartRecommendNotifyDialogController : UiController
{
    public const int UiId = 0x4e9e;
    public const int PreviewSlotIconType = 0x415; // CreateItemInfoSlot(key, item, 0, 0x415, 0)
    public const string NotifyOpenSound = "system_smart_recommend_dialog_open";

    public override string Movie => "uismartrecommendnotifydialog";
    protected override string EntityMethod => "Open";
    /// <summary>GetTypeName (@0x14134d830, uismartrecommendbillingdialog.cpp:275).</summary>
    public override string TypeName => "SmartRecommendNotifyDialog";
    /// <summary>Ctor (@0x14134d770, uismartrecommendbillingdialog.cpp:271): SetFlag(0, 1) marks the toast always-on.</summary>
    public override bool AlwaysOn => true;
    /// <summary>Ctor (@0x14134d770, uismartrecommendbillingdialog.cpp:268): m_2c = 0x19.</summary>
    public override int LoadLayer => 0x19;
    /// <summary>Ctor (@0x14134d770, uismartrecommendbillingdialog.cpp:266) does not call SetTweenEnabled(1).</summary>
    protected override bool TweenEnabled => false;
    /// <summary>vfunc_43 (@0x14134d920, uismartrecommendbillingdialog.cpp:304): pDialog->vfunc_2(8, 0x28, -70).</summary>
    public override void Layout(double stageW, double stageH) => AlignTo(8, 40, -70);

    SmartRecommendItem item;
    string boundSlotKey;
    uint closeTick;

    public SmartRecommendItem Item => item;
    bool Loaded => Host?.Entity != null && !IsClosed;

    /// <summary>Opens UISmartRecommendBillingDialog (0x4e9f) with the item (uismartrecommendbillingdialog.cpp:337-344).</summary>
    public Action<SmartRecommendItem> OpenBilling = _ => { };
    /// <summary>Plays system_smart_recommend_dialog_open (uismartrecommendbillingdialog.cpp:398).</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>CMainSystem::GetServerTick (ms).</summary>
    public Func<uint> ServerTick = () => 0;
    /// <summary>Client::Constants::SmartRecommendNotify_DurationTick (+0xce80, uismartrecommendbillingdialog.cpp:399).</summary>
    public Func<uint> CloseDelayMs = () => 10_000;

    public SmartRecommendNotifyDialogController()
    {
        Unloaded += ReleasePreviewSlot;
    }

    public void SetItem(SmartRecommendItem recommendItem) => item = recommendItem;

    /// <summary>SetRecommendItem (@0x14134dc50, uismartrecommendbillingdialog.cpp:377).</summary>
    public void SetRecommendItem(int code, SmartRecommendShopTable table) => item = table?.Find(code);

    /// <summary>OnLoadInit (@0x14134d8f0 -> FUN_14134dcc0 @0x14134dcc0, uismartrecommendbillingdialog.cpp:297, 383).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (item == null) return;
        if (Model.Tables.Items.Get(item.ItemId) == null) return;
        var preview = Items.Item.CreatePlain(Model.Tables.Items, item.ItemId, item.ItemRank);
        if (preview == null) return;
        preview.Count = (uint)Math.Max(1, item.ItemCount);
        boundSlotKey = TypeName;
        Model.ItemSlots[boundSlotKey] = new ItemInfoSlot(boundSlotKey, preview, 0, PreviewSlotIconType, 0);
        Host.Invoke("Open", (object)boundSlotKey, item.ItemDescription, item.BuyButtonText, item.NpcImageType);
        PlaySound(NotifyOpenSound);
        uint delay = CloseDelayMs();
        closeTick = delay > 0 ? ServerTick() + delay : 0;
    }

    void ReleasePreviewSlot()
    {
        if (boundSlotKey != null && Model != null)
            Model.UnregisterItemSlot(boundSlotKey);
        boundSlotKey = null;
        closeTick = 0;
    }

    /// <summary>vfunc_72 (@0x14134db90, uismartrecommendbillingdialog.cpp:361): auto-closes after SmartRecommendNotify_DurationTick.</summary>
    public void Tick()
    {
        if (!Loaded || closeTick == 0) return;
        if (ServerTick() > closeTick)
        {
            Host.Invoke("Close");
            closeTick = 0;
        }
    }

    /// <summary>vfunc_28 (@0x14134d9d0, uismartrecommendbillingdialog.cpp:333): OnBuy and OnCloseComplete.</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("OnBuy", StringComparison.OrdinalIgnoreCase))
        {
            if (item != null) OpenBilling(item);
            return true;
        }
        if (method.Equals("OnCloseComplete", StringComparison.OrdinalIgnoreCase))
        {
            Close();
            return true;
        }
        return false;
    }
}

/// <summary>
/// UISmartRecommendBillingDialog (client/ms2/uismartrecommendbillingdialog.cpp:102-263, @0x14134c9d0, UI id 0x4e9f,
/// movie uismartrecommendbillingdialog, type name "SmartRecommendBillingDialog"): confirms purchasing a recommended item
/// with mesos (mode 1) or a required item (mode 2), validates client-side balances (notices 0x34 / 0x4b), sends
/// SendOp::SmartRecommendBilling (0x64 KMS / 0x65 GMS2), and closes both dialogs on accepted reply (0xA0 KMS / 0xA2 GMS2).
/// </summary>
public sealed class SmartRecommendBillingDialogController : UiController
{
    public const int UiId = 0x4e9f;
    public const int PreviewSlotIconType = 0x415;
    public const int LackMesoNoticeId = 0x34; // FUN_141275260(0x34, 1, 1) (uismartrecommendbillingdialog.cpp:186)
    public const int LackItemNoticeId = 0x4b; // FUN_141275260(0x4b, 1, 1) (uismartrecommendbillingdialog.cpp:196)

    public override string Movie => "uismartrecommendbillingdialog";
    protected override string EntityMethod => "Open";
    /// <summary>GetTypeName (@0x14134ca70, uismartrecommendbillingdialog.cpp:109).</summary>
    public override string TypeName => "SmartRecommendBillingDialog";
    /// <summary>Ctor (@0x14134c9d0, uismartrecommendbillingdialog.cpp:104): m_2c = 0x1a.</summary>
    public override int LoadLayer => 0x1a;
    /// <summary>Ctor (@0x14134c9d0, uismartrecommendbillingdialog.cpp:102) does not call SetTweenEnabled(1).</summary>
    protected override bool TweenEnabled => false;
    /// <summary>vfunc_43 (@0x14134cb60, uismartrecommendbillingdialog.cpp:137): pDialog->vfunc_2(0, 0, 0).</summary>
    public override void Layout(double stageW, double stageH) => AlignTo(0, 0, 0);

    SmartRecommendItem item;
    string boundSlotKey;
    bool confirmPending;

    public SmartRecommendItem Item => item;

    /// <summary>Sends outbound SmartRecommendBillingRequest (SendOp 0x64 KMS / 0x65 GMS2).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>Local player's current mesos (DAT_143ab2898, uismartrecommendbillingdialog.cpp:184).</summary>
    public Func<long> PlayerMesos = () => 0;
    /// <summary>Inventory item count check (g_143ab2a90.FUN_140a5ed40, uismartrecommendbillingdialog.cpp:194).</summary>
    public Func<int, int, int, bool> HasRequiredItem = (_, _, _) => false;
    /// <summary>Shows a system notice by common string id (0x34 lack meso, 0x4b lack item).</summary>
    public Action<int> SystemNoticeId = _ => { };
    /// <summary>Called on accepted reply (mode 1, uismartrecommendbillingdialog.cpp:152-159) for reward notify &amp; closing notify toast.</summary>
    public Action<SmartRecommendItem> OnPurchaseAccepted = _ => { };

    public SmartRecommendBillingDialogController()
    {
        Unloaded += ReleasePreviewSlot;
    }

    public void SetItem(SmartRecommendItem recommendItem)
    {
        item = recommendItem;
        confirmPending = false;
    }

    /// <summary>OnLoadInit (@0x14134cb30 -> FUN_14134cfa0 @0x14134cfa0, uismartrecommendbillingdialog.cpp:130, 222).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (item == null) return;
        if (Model.Tables.Items.Get(item.ItemId) == null) return;
        var preview = Items.Item.CreatePlain(Model.Tables.Items, item.ItemId, item.ItemRank);
        if (preview == null) return;
        preview.Count = (uint)Math.Max(1, item.ItemCount);
        boundSlotKey = TypeName;
        Model.ItemSlots[boundSlotKey] = new ItemInfoSlot(boundSlotKey, preview, 0, PreviewSlotIconType, 0);
        int mode = item.RequireMoney != 0 ? 1 : 2;
        string costText = mode == 1
            ? item.RequireMoney.ToString("#,0", CultureInfo.InvariantCulture)
            : $"{Model.Tables.ItemName(item.RequireItemId) ?? ""} x{item.RequireItemCount}";
        Host.Invoke("Open", (uint)mode, boundSlotKey, Model.Tables.ItemName(item.ItemId) ?? "", item.StoreDescription, costText);
    }

    void ReleasePreviewSlot()
    {
        if (boundSlotKey != null && Model != null)
            Model.UnregisterItemSlot(boundSlotKey);
        boundSlotKey = null;
        confirmPending = false;
    }

    /// <summary>vfunc_28 (@0x14134cd00, uismartrecommendbillingdialog.cpp:174): OnConfirm and OnCancel.</summary>
    public override bool OnCallback(string method, object[] args)
    {
        if (base.OnCallback(method, args)) return true;
        if (method.Equals("OnConfirm", StringComparison.OrdinalIgnoreCase))
        {
            if (item == null || confirmPending) return false;
            if (item.RequireMoney != 0)
            {
                if (PlayerMesos() < item.RequireMoney)
                {
                    SystemNoticeId(LackMesoNoticeId);
                    return false;
                }
            }
            else if (item.RequireItemCount != 0)
            {
                if (!HasRequiredItem(item.RequireItemId, item.RequireItemRank, item.RequireItemCount))
                {
                    SystemNoticeId(LackItemNoticeId);
                    return false;
                }
            }
            confirmPending = true;
            Send(new SmartRecommendBillingRequest(item.Code));
            return true;
        }
        if (method.Equals("OnCancel", StringComparison.OrdinalIgnoreCase))
        {
            Close();
            return true;
        }
        return false;
    }

    /// <summary>vfunc_79 (@0x14134cbd0, uismartrecommendbillingdialog.cpp:145): accepted reply closes both dialogs.</summary>
    public void OnPacket(SmartRecommendBillingReply reply)
    {
        if (reply == null) return;
        if (!reply.Accepted)
        {
            confirmPending = false;
            return;
        }
        if (item != null) OnPurchaseAccepted(item);
        Close();
    }
}
