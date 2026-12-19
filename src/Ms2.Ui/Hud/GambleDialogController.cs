using Ms2.Avm2;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIGambleDialog (client/ms2/uigambledialog.cpp, UI id 0x4e98, type name "GambleDialog", movie uigambledialog): the box an npc
/// talk's gamble opens (the talk action OpenGambleDialog; StartGambleDialog sends Gamble 0, CloseGambleDialog closes it). The
/// server's Gamble answer with result 1 (vfunc_79 @0x1419354f0) shows what the talk rewarded: the talk's reward items (the
/// UITalkManager's CTalkRewardData, FUN_141082d60) are bound to the movie's result slots one by one (SetResultItems
/// @0x141935710), the reward list cleared, and the box opens ("OpenBox"). The movie's "OnResult" answers the talk's next page
/// (SendNpcTalkMode2(0)), its "OnHideComplete" closes the dialog (vfunc_28 @0x141935670).
/// vfunc_43 (@0x1419353c0) puts the box under the talk window's lower cut: <see cref="Layout"/>.
/// </summary>
public sealed class GambleDialogController : UiController
{
    public override string Movie => "uigambledialog";
    /// <summary>The ctor (uigambledialog.cpp) never calls SetTweenEnabled: the dialog unloads at once.</summary>
    protected override bool TweenEnabled => false;
    /// <summary>UIGambleDialog's ctor sets m_2c to 0xc (uigambledialog.cpp:67): the Scene layer.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x1419352b0).</summary>
    public override string TypeName => Name;
    public const string Name = "GambleDialog";
    public const int UiId = 0x4e98;
    /// <summary>The slot's icon type and flags (CreateItemInfoSlot(strBind, item, i, 0x415, 0)).</summary>
    public const int IconType = 0x415;
    /// <summary>The movie's result slots: m_result_item_01 to 03 (OnResult, OnResultItem02, OnResultItem03).</summary>
    public const int MaxResults = 3;

    readonly List<string> binds = new();         // m_binds
    /// <summary>The names the result items were bound under ("GambleDialog_1" ...).</summary>
    public IReadOnlyList<string> Binds => binds;
    /// <summary>The items shown by the last result (the reward list's copy).</summary>
    public IReadOnlyList<Item> Shown => shown;
    readonly List<Item> shown = new();

    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY (uitalkcinematic.cpp:731): -1 without the talk window or its entity.</summary>
    public Func<int> LowerCutGlobalY = () => -1;

    /// <summary>
    /// vfunc_43 (@0x1419353c0, uigambledialog.cpp:98-118): with the talk window's lower cut line (not -1) the entity is aligned
    /// (vfunc_2(1, 0, y)) with y = line - GetHeightCeil, so the box ends on the line; without the window it is aligned at (1, 0, 0).
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        int line = LowerCutGlobalY();
        int y = 0;
        if (line != -1) y = line - (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "height")));
        Host.Align(Host.Entity, 1, 0, y);
    }

    /// <summary>FUN_141082d60: the talk's reward items (UITalkManager::CTalkRewardData::m_items).</summary>
    public Func<IReadOnlyList<Item>> RewardItems = () => Array.Empty<Item>();
    /// <summary>FUN_141b1dbd0 (CTalkRewardData clear), after the items are bound.</summary>
    public Action ClearReward = () => { };
    /// <summary>SendNpcTalkMode2(0) (@0x141b20db0): the talk's next page request, as the movie's OnResult answers it.</summary>
    public Action SendTalkNext = () => { };

    /// <summary>Gamble answers answered with "OpenBox".</summary>
    public int Opened { get; private set; }
    /// <summary>OnResult answers the movie sent back (SendNpcTalkMode2).</summary>
    public int ResultAnswers { get; private set; }

    /// <summary>vfunc_67 @0x141935330: every bound slot destroyed, the list cleared, then UIDialog's close.</summary>
    public override void Close()
    {
        DestroyBinds();
        base.Close();
    }

    void DestroyBinds()
    {
        foreach (var b in binds) Model?.UnregisterItemSlot(b);   // DestroyItemInfoSlot
        binds.Clear();
        shown.Clear();
    }

    /// <summary>vfunc_13 (:137) returns 0: Esc passes the dialog.</summary>
    public override bool EscapeKey() => false;

    /// <summary>
    /// vfunc_79 for the Gamble packet: result 1 drops the old slots and binds the new ones (SetResultItems), then OpenBox. Any
    /// other result, or no reward items, leaves the box as it is.
    /// </summary>
    public void OnGamble(byte result)
    {
        if (Host?.Entity == null || IsClosed) return;
        if (result != Net.Packets.GambleMessage.Open) return;
        DestroyBinds();
        if (!SetResultItems()) return;
        Host.Invoke(Host.Entity, "OpenBox");
        Opened++;
    }

    /// <summary>SetResultItems @0x141935710: m_resultItemCount, each item bound ("{type}_{i}", 1-based) with its name
    /// (<see cref="ResultName"/>), the movie's bind(id, slot, name, icon, flag), then the reward list cleared. False without items.</summary>
    bool SetResultItems()
    {
        var items = RewardItems();
        if (items.Count <= 0) return false;
        Host.Set(Host.Entity, "m_resultItemCount", items.Count);
        var tooltip = new ItemTooltip(Model, 0);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item == null) continue;
            string bind = $"{TypeName}_{i + 1}";
            var (name, flag) = ResultName(item, tooltip);
            Model.ItemSlots[bind] = new ItemInfoSlot(bind, item, i, IconType, 0);   // CreateItemInfoSlot
            Host.Invoke(Host.Entity, "bind", bind, (uint)(i + 1), name, item.GetIconPath(Model.Tables) ?? "", flag);
            binds.Add(bind);
            shown.Add(item);
        }
        ClearReward();
        return true;
    }

    /// <summary>
    /// SetResultItems' name and flag of one item: "{0} X {1}" (the item name, the count) with flag 1; for a currency item
    /// (FUN_1403bafd0's pay type not 17) the amount as the currency's text instead (FUN_1418fec00(payType, count, false)), and
    /// flag 0 when that text is not empty. The client takes the currency text even when it is empty (pay type 8 has no icon).
    /// </summary>
    public (string Name, int Flag) ResultName(Item item, ItemTooltip tooltip = null)
    {
        tooltip ??= new ItemTooltip(Model, 0);
        string name = Ms2.Quest.ClientFormat.Format("{0} X {1}", tooltip.Name(item), item.Count);
        int flag = 1;
        int payType = TokenCurrency.PayTypeOfItem(item.ItemId);
        if (payType != 17)
        {
            name = PaymentText(payType, item.Count);
            if (name.Length > 0) flag = 0;
        }
        return (name, flag);
    }

    /// <summary>FUN_1418fec00(payType, amount, false) = FUN_1418fec90 (uicommon.cpp:912): pay type 2 is string 0x989 (the grouped
    /// amount, 0), else s_common_payment with the grouped amount (FUN_1409404f0) and the pay type's icon and vspace
    /// (FUN_1418fe870), "" without an icon.</summary>
    string PaymentText(int payType, long amount)
    {
        string grouped = AchieveTexts.Group(amount);
        if (payType == 2) return Ms2.Quest.ClientFormat.Format(Model.Tables.Common(0x989) ?? "", grouped, 0u);
        var (icon, vspace) = Shop.ShopController.CurrencyIcon(payType, 0, Model.IsFeatureEnabled(Feature.RedMerat));
        return icon.Length > 0 ? Ms2.Quest.ClientFormat.Format(Model.Tables.Common("s_common_payment") ?? "", grouped, icon, vspace) : "";
    }

    /// <summary>vfunc_28 @0x141935670: OnResult asks the talk's next page, OnHideComplete closes the dialog.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onresult":
                ResultAnswers++;
                SendTalkNext();
                return true;
            case "onhidecomplete":
                Close();
                return true;
        }
        return base.OnCallback(name, args);
    }
}
