using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>A drag source that is an ItemBreakSlot: the uid of the item in the named slot (null for another source).</summary>
public interface IItemBreakSlotOwner
{
    long? BreakSlotUid(string name);
}

/// <summary>
/// The item dismantle window, UIItemBreakDialog (client/ms2/uiinventorydialog.cpp, UI id 0x4e8d, type name "ItemBreakDialog",
/// movie uiitembreakdialog) and the donation variant UIItemBreakDonationDialog (0x4e8e, "ItemBreakDonationDialog"), both on
/// UIItemBreakBase with an ItemBreakSlotBag of ItemBreakSlots (itembreakslot.cpp), named "&lt;TypeName&gt;.%d". The state and
/// every refusal and send are <see cref="ItemBreakManager"/> (CItemBreakManager); this controller shows it: the bag, the
/// type and rank dropdowns, the break button's confirms, the progress calls, the preview (mode 5) and result (mode 3) rows.
/// <para>The texts come from the table the client reads each from: <see cref="Loc"/> (GFxManager::Localize, the Flash table)
/// and <see cref="Common"/> (GetStringByKey / GetStringCommonByKey / FUN_14028dfa0, the common table).</para>
/// <para>The reward rows' "toggle" is the movie's own: the client only sends it false in every row (vfunc_84 and the preview,
/// uiinventorydialog.cpp:2739, :2885) and takes no toggle call back (vfunc_28, :2751-2830).</para>
/// </summary>
public sealed class ItemBreakDialogController : UiController, IDragSlotOwner, IItemBreakSlotOwner
{
    readonly bool donation;
    public ItemBreakDialogController(bool donation = false)
    {
        this.donation = donation;
        Unloaded += () => InventoryButtons?.Invoke();     // vfunc_26 (@0x1419a1830): the unload, once the close tween is done (IsClosed)
    }

    /// <summary>The inventory window (0x4e2d) when it is open (Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d) and not closed, FUN_141924630), else null.</summary>
    public Func<UiController> OpenInventory = () => null;
    /// <summary>vfunc_66 with the inventory closed: the "openWindowPos" message to the inventory with this dialog's id.</summary>
    public event Action<int> InventoryWindowPos;

    /// <summary>
    /// UIItemBreakBase::vfunc_43 (@0x1419a1bb0, uiinventorydialog.cpp:2442): with the inventory open, the dialog sits left of it
    /// (its x minus this width, its y); else UIDialog's.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity != null && OpenInventory() is { } inv) { PlaceLeftOf(inv); return; }
        base.Layout(stageW, stageH);
    }

    /// <summary>UIItemBreakBase::vfunc_66 (@0x1419a1a80): UIDialog's (the place it opened at), then, only with the inventory
    /// closed, the "openWindowPos" message to it with this dialog's id. With it open, the dock is <see cref="Layout"/>'s.</summary>
    public void PlaceBesideInventory()
    {
        if (Host?.Entity == null || OpenInventory() != null) return;
        InventoryWindowPos?.Invoke(Id);
    }

    /// <summary>The inventory that "openWindowPos" opened (UIInventoryDialog::vfunc_66, uiinventorydialog.cpp:1569): the two side
    /// by side (FUN_141275c30) from this dialog's place at its open.</summary>
    public void PlaceBesideOpenedInventory()
    {
        if (Host?.Entity == null || OpenInventory() is not { } inv) return;
        PlaceSideBySide(this, OpenPosition(), inv);
    }

    public override string Movie => donation ? "uiitembreakdonationdialog" : "uiitembreakdialog";
    protected override bool TweenEnabled => true;   // UIItemBreakDialog: its base UIItemBreakBase ctor SetTweenEnabled(1) (uiinventorydialog.cpp:2288)
    protected override string EntityMethod => "alignment";
    public override string TypeName => donation ? "ItemBreakDonationDialog" : "ItemBreakDialog";

    public const int UiId = 0x4e8d, DonationUiId = 0x4e8e;

    public enum ToggleAnswer { Open, Close, Refuse }

    /// <summary>CUIService::ToggleDialog of one of the two dialogs with <paramref name="openId"/> open (0 none): its own open one
    /// closes (uidialog.cpp:456); with the other one open, vfunc_73 refuses the open (uidialog.cpp:568, :666), with no notice,
    /// and the open one stays with its list.</summary>
    public static ToggleAnswer Toggle(int openId, int id) =>
        openId == 0 ? ToggleAnswer.Open : openId == id ? ToggleAnswer.Close : ToggleAnswer.Refuse;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => Id;
    public int Id => donation ? DonationUiId : UiId;
    public string Bag => TypeName;
    /// <summary>ItemBreakSlot::vfunc_8 (@0x141410370): ASSlot(2) built with flags 0x1401f; ITooltip::vfunc_0: ASTooltip flags 0x20.</summary>
    public const int SlotFlags = 0x1401f, TooltipFlags = 0x20;
    /// <summary>The icon type of BindRewardItem and BindPreviewItem (uiinventorydialog.cpp:2486, :2904): the item without its count,
    /// which the row's text has, and no drag. Their slot flags are 0, the plain item tooltip.</summary>
    public const int RewardIconType = 0x401;
    /// <summary>The confirm boxes' types: the rarity 5/6 box with its checkbox, the rarity 4 yes/no.</summary>
    public const int LegendaryBoxType = 0x19, CommonBoxType = 1;
    /// <summary>The text id of "nothing to break" (BlockFormat 0xe6) and its chat line kind (FUN_1412751b0's 0x14).</summary>
    public const int NoItemsNotice = 0xe6, NoItemsLineKind = 0x14;
    public const int TabEquip = 0, TabSkin = 1, TabGem = 6, TabPet = 9;

    public ItemBreakManager Mgr;
    /// <summary>The box is shown (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>FUN_1412751b0(text, kind) (uihelpers.cpp:247): a line in the chat log, no box.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    public event Action Closed;
    /// <summary>An inventory slot needs a redraw (UIInventoryDialog::RefreshItemSlot).</summary>
    public event Action<long> InventorySlotRefresh;
    /// <summary>The s_strExtractProgress / s_strExtractEnd sound of StartBreak / EndBreak.</summary>
    public event Action<string> Sound;
    /// <summary>Inventory UpdateButtonState + FUN_141999e00 (0x4e2d) after the load (OnLoadComplete @0x1419a1770) and the unload
    /// (vfunc_26 @0x1419a1830, uiinventorydialog.cpp:2340-2362).</summary>
    public event Action InventoryButtons;
    /// <summary>The inventory's AddFlags(7) after a reset (onResetBreak).</summary>
    public event Action InventoryReset;
    /// <summary>A callback this port does not handle, raised by name.</summary>
    public event Action<string> Button;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56): opens item preview for the slot's item.</summary>
    public Action<Item> PreviewItem;
    /// <summary>The key action held (the preview action 0x49406).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>Shift held (DragSlot::vfunc_13's check).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>FUN_140d2cfc0: the item linked into the chat input.</summary>
    public Action<Item> LinkItem;

    /// <summary>m_1f8: the bundle type; m_1fc: the bundle rank (selected index = rank - 1). They start at equipment and rank 1
    /// (UIItemBreakDialog's ctor, uiinventorydialog.cpp:2535-2536).</summary>
    public int BundleType, BundleRank = 1;
    /// <summary>m_188: the break is in progress.</summary>
    public bool InProgress { get; private set; }

    readonly List<string> rewardBinds = new(), previewBinds = new();       // m_190, m_1c8
    readonly Dictionary<int, int> typeIndex = new();
    bool closing;
    object bagChild;

    public string SlotName(int i) => Bag + "." + i.ToString(CultureInfo.InvariantCulture);

    bool ParseSlot(object name, out int index)
    {
        index = -1;
        return name is string n && n.StartsWith(Bag + ".", StringComparison.Ordinal)
            && int.TryParse(n.AsSpan(Bag.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index)
            && index >= 0 && index < ItemBreakManager.Slots;
    }

    /// <summary>GFxManager::Localize("$" + key): the Flash table's text (the key itself when it has none).</summary>
    string Loc(string key) => Host.Player.Translate?.Invoke("$" + key) ?? key;

    /// <summary>GetStringByKey / GetStringCommonByKey / FUN_14028dfa0's format: the common table's text ("" when it has none).</summary>
    string Common(string key) => Model.Tables.Common(key) ?? "";

    // ---- load / close ------------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete: the bag bound under the type name, vfunc_85(true, 0), the listener, Mode0 (1 break, 2 donation).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Mgr == null) return;
        Mgr.DialogOpen = true;
        Mgr.SlotChanged += OnSlotChanged;
        Mgr.InventoryRefresh += OnInventoryRefresh;
        Mgr.ResultForwarded += OnResult;
        Mgr.PreviewReceived += OnPreview;
        Mgr.RefreshActive += RefreshActive;
        Mgr.RefreshDialog += RefreshDialog;
        Mgr.ResetBreak += ResetBreak;
        BindItemBag();
        RefreshActive();
        if (donation) FillDonationTip();
        else { FillDropdowns(); FillTexts(); }
        Mgr.SendMode0((byte)(donation ? 2 : 1));
        UpdateCanSend();
        InventoryButtons?.Invoke();
    }

    /// <summary>Close: the reward (and preview) bindings released, the listener dropped, ResetBreakMode.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        if (Mgr != null)
        {
            Mgr.SlotChanged -= OnSlotChanged;
            Mgr.InventoryRefresh -= OnInventoryRefresh;
            Mgr.ResultForwarded -= OnResult;
            Mgr.PreviewReceived -= OnPreview;
            Mgr.RefreshActive -= RefreshActive;
            Mgr.RefreshDialog -= RefreshDialog;
            Mgr.ResetBreak -= ResetBreak;
            ReleaseRewardBindings();
            ReleasePreviewBindings();
            Mgr.DialogOpen = false;
            Mgr.BreakInProgress = false;
            Mgr.CanSendOptions = false;
            Mgr.ResetBreakMode();
        }
        base.Close();
        bagChild = null;
        Closed?.Invoke();
    }

    /// <summary>UIItemBreakBase::OnBagSlotChanged (@0x1419a1d20): the slot pushed, then vfunc_85(false, index).</summary>
    void OnSlotChanged(int i)
    {
        if (!closing) Host.Push(SlotName(i));
        ScrollBag(false, i);
    }
    void OnInventoryRefresh(long uid) => InventorySlotRefresh?.Invoke(uid);

    /// <summary>vfunc_86 (@0x1419a2dd0, @0x1419a4fd0): no break runs and the bag is shown (IsItemBagVisible @0x1419a1660). The
    /// dismantle movie hides its bag for the result and shows it again on its own reset, so this is read when it is needed.</summary>
    void UpdateCanSend() => Mgr.CanSendOptions = Mgr.DialogOpen && !InProgress && !closing && BagShown;
    bool BagShown => Host?.Entity != null && Host.Child("m_itemBag") is { } bag && Rt.ToBoolean(Host.Get(bag, "visible"));

    /// <summary>BindItemBag (FUN_1419a1430, uiinventorydialog.cpp:2307): "bagId" is the type name, set on the slot list the m_itemBag
    /// wrapper clip holds as its child "instance" (a setter on that list asks GameDataModel.getBagSlotBindings for the slot names);
    /// the wrapper itself has no such setter. The slots are pushed again.</summary>
    void BindItemBag()
    {
        if (Host?.Entity == null || closing) return;
        bagChild ??= Host.Child("instance", Host.Child("m_itemBag"));
        if (bagChild != null) Host.Set(bagChild, "bagId", Bag);
        for (int i = 0; i < ItemBreakManager.Slots; i++) Host.Push(SlotName(i));
    }

    /// <summary>CItemBreakManager::FUN_140532220 (after a result code, mode 4): vfunc_85(true, 0).</summary>
    void RefreshActive() => ScrollBag(true, 0);

    /// <summary>CItemBreakManager::RefreshActiveDialog (after a break, mode 3): FUN_1419a1430, the bag bound again, then vfunc_85(true, 0).</summary>
    void RefreshDialog()
    {
        if (Host?.Entity == null || closing || Mgr == null) return;
        BindItemBag();
        ScrollBag(true, 0);
    }

    /// <summary>UIItemBreakDialog::vfunc_85 (@0x1419a2e30, uiinventorydialog.cpp:2663): m_break is enabled while the list holds an
    /// item, then the slot list the m_itemBag wrapper holds as "instance" (the 5-column tile list) scrolls: a reset to
    /// max(last row - 2, 0), else to the row of <paramref name="index"/> when it is not among the 3 rows shown.</summary>
    void ScrollBag(bool reset, int index)
    {
        // UIItemBreakDonationDialog::vfunc_85 (@0x1419a5030) is empty: the donation dialog neither scrolls its bag nor sets m_break
        if (Host?.Entity == null || closing || Mgr == null || donation) return;
        if (Host.Child("m_break") is { } b) Host.Set(b, "enabled", Mgr.HasBreakItems);
        if (Host.Child("m_itemBag") is not { } bag || Host.Get(bag, "instance") is not { } list || Rt.IsNullish(list)) return;
        int top = Rt.ToInt32(Host.Get(list, "scrollPosition"));      // ASTileList::GetScrollPosition (astilelist.cpp:100)
        int target = ScrollTarget(reset, index, Mgr.LastItemIndex, top);
        if (reset || target != top) Host.Set(list, "scrollPosition", target);   // SetScrollPosition (astilelist.cpp:84)
    }

    /// <summary>The scroll row of vfunc_85: <paramref name="reset"/> goes to max(last / 5 - 2, 0); else the row of
    /// <paramref name="index"/> (clamped to 0..last row) when it is above the top row or below the 3 rows the bag shows
    /// (nRow &lt; top || top + 2 &lt; nRow), unchanged otherwise.</summary>
    public static int ScrollTarget(bool reset, int index, int lastIndex, int top)
    {
        if (reset) return Math.Max(lastIndex / 5 - 2, 0);
        int row = Math.Min(Math.Max(0, index / 5), lastIndex / 5);
        return row < top || top + 2 < row ? row : top;
    }

    // ---- the type and rank dropdowns, the texts (UIItemBreakDialog::vfunc_46) ----------------------------------------

    void FillDropdowns()
    {
        typeIndex.Clear();
        if (Host.Child("m_bundleTypeDropdown") is { } type)
        {
            var dp = Host.Get(type, "dataProvider");
            if (!Rt.IsNullish(dp))
            {
                Host.Invoke(dp, "cleanUp");
                int n = 0;
                void Row(int t, string name)
                {
                    Host.Invoke(dp, "push", new Dictionary<string, object> { ["type"] = t, ["label"] = Loc("s_inventory_tab_" + name) });
                    typeIndex[t] = n++;
                }
                Row(TabEquip, "equip");
                if (Model.IsFeatureEnabled(0x3a)) Row(TabSkin, "skin");
                if (Model.IsFeatureEnabled(0x2e)) Row(TabGem, "gem");
                Row(TabPet, "pet");
                Host.Set(type, "menuRowCount", (uint)Math.Max(n, 1));
                Host.Set(type, "selectedIndex", typeIndex.TryGetValue(BundleType, out int sel) ? sel : 0);
                Host.Invoke(type, "invalidate");
                Host.Invoke(type, "validateNow");
            }
        }
        if (Host.Child("m_bundleRankDropdown") is { } rank)
        {
            var dp = Host.Get(rank, "dataProvider");
            if (!Rt.IsNullish(dp))
            {
                Host.Invoke(dp, "cleanUp");
                string below = Common("s_itembreak_rank_or_below");     // GetStringByKey (uiinventorydialog.cpp:2609)
                for (int r = 1; r < 7; r++)
                    Host.Invoke(dp, "push", new Dictionary<string, object> { ["rank"] = r, ["label"] = RankName(r) + " " + below });
                Host.Set(rank, "menuRowCount", 6u);
                Host.Set(rank, "selectedIndex", BundleRank - 1);
                Host.Invoke(rank, "invalidate");
                Host.Invoke(rank, "validateNow");
            }
        }
    }

    string RankName(int rank) => Model.Tables.Common("s_word_rank_" + rank.ToString("00", CultureInfo.InvariantCulture));

    void FillTexts()
    {
        bool skin = Model.IsFeatureEnabled(0x3a), socket = Model.IsFeatureEnabled(0x2e);
        if (Host.Child("m_desc") is { } desc)
        {
            string text = Rt.IsNullish(Host.Get(desc, "text")) ? "" : Rt.ToString(Host.Get(desc, "text"));
            if (skin) text = text + ", " + Loc("s_itembreak_desc_skin");
            if (socket) text = text + ", " + Loc("s_itembreak_desc_socket");
            Host.Set(desc, "text", text);
        }
        if (Host.Child("m_info") is { } info)
        {
            string tip = Loc("s_itembreak_tooltip_desc");
            if (skin) tip += "\n" + Loc("s_itembreak_tooltip_skin");
            if (socket) tip += "\n" + Loc("s_itembreak_tooltip_socket");
            Host.Set(info, "tooltipText", tip);
        }
    }

    /// <summary>UIItemBreakDonationDialog::vfunc_46 (@0x1419a5050): only m_info's tooltip, the donation text.</summary>
    void FillDonationTip()
    {
        if (Host.Child("m_info") is { } info) Host.Set(info, "tooltipText", Loc("s_itembreak_donation_tooltip_desc"));
    }

    // ---- progress ----------------------------------------------------------------------------------------------------

    /// <summary>StartBreak: Invoke "startBreak", m_188 = 1, the s_strExtractProgress sound.</summary>
    public void StartBreak()
    {
        InProgress = true;
        Mgr.BreakInProgress = true;
        UpdateCanSend();
        if (Host.Entity != null) Host.Invoke(Host.Entity, "startBreak");
        Sound?.Invoke("Extract_Progress");                     // s_strExtractProgress (uiinventorydialog.cpp:476, :2514)
    }

    /// <summary>EndBreak: Invoke "endBreak", m_188 = 0, the s_strExtractEnd sound ("Extract_End").</summary>
    public void EndBreak()
    {
        InProgress = false;
        Mgr.BreakInProgress = false;
        UpdateCanSend();
        if (Host.Entity != null) Host.Invoke(Host.Entity, "endBreak");
        Sound?.Invoke("Extract_End");                          // s_strExtractEnd (:475, :2526)
    }

    /// <summary>ResetBreak: m_188 = 0, Invoke "resetBreak". The donation movie has no such method and keeps the button it hid at the
    /// start of the break: a refused donation left the original's window with nothing to press. Here its button and bag come back.</summary>
    public void ResetBreak()
    {
        InProgress = false;
        Mgr.BreakInProgress = false;
        if (Host.Entity == null) return;
        if (donation)
        {
            if (Host.Child("m_breakMovie") is { } anim) Host.Invoke(anim, "gotoAndStop", 1);
            // what the movie's private setEnableUiCmponent(true) sets
            if (Host.Child("m_itemBag") is { } bag) { Host.Set(bag, "mouseEnabled", true); Host.Set(bag, "mouseChildren", true); }
            if (Host.Child("m_break") is { } button) { Host.Set(button, "enabled", true); Host.Set(button, "visible", true); }
        }
        else Host.Invoke(Host.Entity, "resetBreak");
        UpdateCanSend();
    }

    // ---- result and preview rows -------------------------------------------------------------------------------------

    /// <summary>@0x1419a1fb0: the slots of the result's rows. A preview after a result leaves them alone.</summary>
    void ReleaseRewardBindings()
    {
        foreach (var b in rewardBinds) Model.UnregisterItemSlot(b);
        rewardBinds.Clear();
    }

    /// <summary>@0x1419a4c80: the slots of the preview's rows.</summary>
    void ReleasePreviewBindings()
    {
        foreach (var b in previewBinds) Model.UnregisterItemSlot(b);
        previewBinds.Clear();
    }

    /// <summary>BindRewardItem (@0x1419a1dc0): the item made at its own rank with the amount, bound as "&lt;type&gt;_&lt;id&gt;";
    /// BindPreviewItem (@0x1419a4aa0): the same without an amount, as "&lt;type&gt;_preview_&lt;id&gt;". No binding ("") for an unknown item.</summary>
    string BindReward(List<string> binds, string suffix, int itemId, uint? amount)
    {
        string bind = TypeName + "_" + suffix + itemId.ToString(CultureInfo.InvariantCulture);
        var item = Item.CreatePlain(Model.Tables.Items, itemId, Model.Tables.Items.Get(itemId)?.Rank ?? 0);
        if (item == null) return "";
        if (amount is uint n) item.SetCountClamped((int)n);
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, item, 0, RewardIconType, 0);
        binds.Add(bind);
        return bind;
    }

    string ItemDisplayName(int itemId) => Model.Tables.ItemName(itemId);

    /// <summary>vfunc_84 (mode 3 rewards): the old result's bindings released; a row per reward with an amount, then "setResult"
    /// {dp} and EndBreak. The donation dialog only releases and ends.</summary>
    void OnResult(ItemDismantlePacket p)
    {
        if (Host?.Entity == null || closing) return;
        ReleaseRewardBindings();
        if (donation) { EndBreak(); return; }
        var rows = new List<object>();
        foreach (var r in p.Rewards ?? Array.Empty<DismantleReward>())
        {
            if (r.Amount == 0) continue;
            string text = RowText(r.ItemId, (uint)r.Amount, (uint)r.Amount);
            string bind = BindReward(rewardBinds, "", r.ItemId, (uint)r.Amount);
            rows.Add(Host.Obj(("slotBinding", bind), ("toggle", false), ("text", text)));
        }
        Host.Invoke(Host.Entity, "setResult", Host.Obj(("dp", DataProvider(rows))));
        EndBreak();
    }

    /// <summary>vfunc_(mode 5 preview): by item id (the last duplicate wins), nothing for a 0..0 range, a fixed text when low
    /// equals high, else the random one; "setPreview" {dp}.</summary>
    void OnPreview(ItemDismantlePacket p)
    {
        if (Host?.Entity == null || closing || donation) return;
        ReleasePreviewBindings();
        var byId = new SortedDictionary<int, DismantlePreview>();
        foreach (var v in p.Previews ?? Array.Empty<DismantlePreview>()) byId[v.ItemId] = v;
        var rows = new List<object>();
        foreach (var (id, v) in byId)
        {
            if (v.Low == 0 && v.High == 0) continue;
            string text = RowText(id, (uint)v.Low, (uint)v.High);
            string bind = BindReward(previewBinds, "preview_", id, null);
            rows.Add(Host.Obj(("slotBinding", bind), ("toggle", false), ("text", text)));
        }
        Host.Invoke(Host.Entity, "setPreview", Host.Obj(("dp", DataProvider(rows))));
    }

    /// <summary>A result or preview row's text: FUN_14028dfa0 of "s_itembreak_preview_static" (the item's name, the amount) when
    /// low equals high, else of "s_itembreak_preview_random" (the name, low, high) (uiinventorydialog.cpp:2736, :2878-2880).</summary>
    internal string RowText(int itemId, uint low, uint high) => low == high
        ? ClientFormat.Format(Common("s_itembreak_preview_static"), ItemDisplayName(itemId), low)
        : ClientFormat.Format(Common("s_itembreak_preview_random"), ItemDisplayName(itemId), low, high);

    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    // ---- callbacks ---------------------------------------------------------------------------------------------------

    /// <summary>vfunc_28: onClickBreak (the rarity confirms), onSendBreak, and the break dialog's onResetBreak,
    /// OnBundleType, OnBundleRank, OnBundleRegister. The slots' NotifyDragSlot callbacks: <see cref="SlotUse"/> and
    /// <see cref="SlotShiftClick"/>.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Mgr == null) return false;
        switch (name.ToLowerInvariant())
        {
            case "onclickbreak": ClickBreak(); return true;
            case "onsendbreak": SendBreak(); return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick": return SlotShiftClick(args);
        }
        if (donation) return false;
        switch (name.ToLowerInvariant())
        {
            case "onresetbreak": InventoryReset?.Invoke(); return true;
            case "onbundletype": BundleType = args.Length > 0 ? Rt.ToInt32(args[0]) : 0; return true;
            case "onbundlerank": BundleRank = args.Length > 0 ? Rt.ToInt32(args[0]) : 1; return true;
            case "onbundleregister": UpdateCanSend(); Mgr.SendMode6((byte)BundleType, (byte)BundleRank); return true;
        }
        return false;
    }

    /// <summary>The break button: nothing listed is the 0xe6 chat line; rarity 5 and 6 ask with a must-check checkbox, rarity 4 a
    /// plain yes/no (0x8f9, donation 0x8fa), otherwise the break starts. Yes (result 0) starts it.</summary>
    public void ClickBreak()
    {
        if (!Mgr.HasBreakItems)
        {
            ChatLine(Model.Tables.Common(NoItemsNotice), NoItemsLineKind);
            return;
        }
        int rarity = Mgr.MaxItemRarity;
        bool Confirm(int result, MessageBoxData _) => ConfirmStart(result, rarity);
        if (rarity is 5 or 6)
        {
            // UIItemBreakDonationDialog's own texts say donate, not dismantle
            string key = (donation ? "s_itembreak_donation_" : "s_itembreak_") + (rarity == 6 ? "artifact_item" : "legendary_item");
            var box = MessageBoxQueue.Create(LegendaryBoxType, Model.Tables.Common(key), null, "");
            box.SetButtonPreset(1);
            box.MustCheck = true;
            box.EnterAllowed = false;
            box.SetCheckbox0(Model.Tables.Common(key + "_checkbox"), false);
            box.Callback = Confirm;
            ShowData(box);
        }
        else if (rarity == 4)
        {
            var box = MessageBoxQueue.Create(CommonBoxType, Model.Tables.Common(donation ? 0x8fa : 0x8f9), null, "");
            box.Callback = Confirm;
            ShowData(box);
        }
        else { askedRarity = rarity; StartBreak(); }
    }

    /// <summary>The highest rarity the running break's question covered (3 and below ask nothing).</summary>
    int askedRarity;
    const int UnaskedRarity = 3;
    bool AskedForAll => Mgr.MaxItemRarity <= Math.Max(askedRarity, UnaskedRarity);

    /// <summary>The answer of a rarity question. A break that runs already is not started again, and an item listed after the question
    /// (the server's answer came late) that needs a stronger one asks again; the original starts the break in both cases.</summary>
    bool ConfirmStart(int result, int rarity)
    {
        if (result != 0 || closing || InProgress) return true;
        askedRarity = rarity;
        if (AskedForAll) StartBreak();
        else ClickBreak();
        return true;
    }

    /// <summary>onSendBreak, the point of the animation where the original sends the start. Only a running break of the open window
    /// sends it, and not over an item that joined the list during the animation and needs a question the player was not asked: the
    /// break is taken back and the question comes. The original sends in every case.</summary>
    void SendBreak()
    {
        if (closing || !InProgress) return;
        if (AskedForAll) { Mgr.SendMode3(); return; }
        ResetBreak();
        RefreshActive();
        ClickBreak();
    }

    // ---- the slots (ItemBreakSlot) -----------------------------------------------------------------------------------

    /// <summary>
    /// NotifyDragSlot::SlotUse for a break slot: button 0 without Shift, DragSlot::vfunc_13 (pushed again); button 1, the
    /// preview key held (MS2DragSlot::vfunc_19, the slot enabled by its ctor) the preview (not ported: raised), else
    /// ItemBreakSlot::vfunc_14 (itembreakslot.cpp:95): <see cref="RemoveFromSlot"/>.
    /// </summary>
    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) Host.Push(SlotName(i)); }
        else if (button == 1)
        {
            if (ActionKeyDown(0x49406))
            {
                if (PreviewItem != null)
                {
                    if (ItemOf(i) is { } pv && IsPreviewHudOn()) PreviewItem(pv);
                }
                else Button?.Invoke("notifySlotUse");
            }
            else RemoveFromSlot(i);
        }
        return true;
    }

    /// <summary>NotifyDragSlot::SlotShiftClick, ItemBreakSlot::vfunc_15 (itembreakslot.cpp:105): the item linked
    /// (FUN_140d2cfc0), then DragSlot::vfunc_15 (pushed again).</summary>
    bool SlotShiftClick(object[] args)
    {
        if (args.Length < 1 || !ParseSlot(args[0], out int i)) return false;
        if (ItemOf(i) is { } item) LinkItem?.Invoke(item);
        Host.Push(SlotName(i));
        return true;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag)
    {
        if (bag != Bag) return Array.Empty<string>();
        return Enumerable.Range(0, ItemBreakManager.Slots).Select(SlotName);
    }

    public override object GetBinding(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetBinding(name);
        var item = ItemOf(i);
        if (item == null || Model == null || !Model.HasLocalPlayer) return null;      // vfunc_8: no local player, none
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!ParseSlot(name, out int i)) return base.GetSlotTooltip(name);
        var item = ItemOf(i);
        if (Model == null || !Model.HasLocalPlayer) return new AsTooltip();           // vfunc_0: no local player, none
        var tip = new ItemTooltip(Model, TooltipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (item == null || !tip.Fill(item)) return new AsTooltip();
        tip.SetEnablePreview(item);                                                    // the slot is enabled (its ctor)
        return tip.Data;
    }

    /// <summary>ItemBreakSlot::vfunc_25: CItemBreakManager::GetSlotItemClone(index) (@0x140531ce0), a copy of the inventory's item
    /// with the listed count, for the slot, its tooltip, the link and the preview (an empty slot has none).</summary>
    Item ItemOf(int slot)
    {
        if (Mgr.Uid(slot) is not (long uid and not 0) || Mgr.Find(uid) is not { } held) return null;
        var item = held.Clone();
        item.SetCountClamped((int)Mgr.Count(slot));
        return item;
    }

    public long? BreakSlotUid(string name) => ParseSlot(name, out int i) && Mgr != null ? Mgr.Uid(i) : null;
    public bool IsBreakSlot(string name) => ParseSlot(name, out _);

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => ParseSlot(name, out _);
    public void RefreshSlot(string name) { if (ParseSlot(name, out _)) Host.Push(name); }
    public void SlotDragStarted(string name) { }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ItemBreakSlot::vfunc_18 (itembreakslot.cpp:89): an inventory item dropped on a slot is TryAddItem(item, slot
    /// index); the source slot is refreshed either way.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (ParseSlot(name, out int index) && Mgr != null && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid
            && inv.FindItem(uid) is { } item)
            Mgr.TryAddItem(item, index);
        sourceOwner?.RefreshSlot(source);
    }

    /// <summary>ItemBreakSlot::vfunc_14 (right-click): RequestRemoveItem for the slot's item.</summary>
    public void RemoveFromSlot(int slot)
    {
        if (Mgr != null && ItemOf(slot) is { } item) Mgr.RequestRemoveItem(item);
    }

    /// <summary>InvenSlot's use mode 8/9 (invenslot.cpp:1000): FUN_140532ab0 (the dialog open, idle and its bag shown, so not over
    /// a result), then TryAddItem(item, -1).</summary>
    public void AddFromInventory(Item item)
    {
        if (Mgr == null || item == null) return;
        UpdateCanSend();
        if (Mgr.CanSendOptions) Mgr.TryAddItem(item, -1);
    }

    /// <summary>InvenSlot::vfunc_18's ItemBreakSlot branch (invenslot.cpp:1241-1246): a listed item dragged onto an inventory
    /// slot: when it can be broken, the slot's item replaces it if that can be broken too (TryAddItem at the old slot), else the
    /// listed item is removed.</summary>
    public void DroppedOnInventory(long oldUid, Item mine)
    {
        if (Mgr == null || Mgr.Find(oldUid) is not { } old || !Mgr.CanBreakItem(old)) return;
        if (mine != null && Mgr.CanBreakItem(mine)) Mgr.TryAddItem(mine, old.Slot);
        else Mgr.RequestRemoveItem(old);
    }

    /// <summary>vfunc_15 per frame: not hidden, so the items the inventory no longer has are removed.</summary>
    public void Tick()
    {
        if (!closing && !IsClosed && Mgr != null && Mgr.DialogOpen) Mgr.RemoveMissingItems();   // vfunc_15: vfunc_55 (closed) returns first
    }
}
