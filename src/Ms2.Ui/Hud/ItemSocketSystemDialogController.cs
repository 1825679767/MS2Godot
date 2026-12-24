using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The socket window, UIItemSocketSystemDialog (client/ms2/uiitemsocketsystemdialog.cpp, UI id 0x4f0a, type name
/// "ItemSocketSystemDialog", movie uiitemsocketsystemdialog). A tab shell over five pages: gem upgrade (0), gem put on / off (1),
/// socket unlock (2), socket transfer (3, feature 0xa7) and gem swap (4, feature 0x10f). OnLoadComplete fills the tab rows and
/// invokes initData; the movie's onChangeTab switches the page (FUN_140f69a60). The packet handler 0xde (ItemSocketSystem) turns
/// the input back on and hands the packet to the current page (vfunc_5).
/// </summary>
public sealed class ItemSocketSystemDialogController : ModalDialogController
{
    public override string Movie => "uiitemsocketsystemdialog";
    protected override bool TweenEnabled => true;   // UIItemSocketSystemDialog ctor: SetTweenEnabled(1) (uiitemsocketsystemdialog.cpp:144)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemSocketSystemDialog";

    public const int UiId = 0x4f0a;
    public override int TypeId => UiId;

    /// <summary>The features that add the transfer and the swap tabs (OnLoadComplete, vfunc_65).</summary>
    public const int TransferFeature = 0xa7, SwapFeature = 0x10f;

    /// <summary>The dialog calls the movie raises, which UIDialog's vfunc_28 answers before this dialog's own (the base
    /// <see cref="UiController"/> takes them): the close button, the drag bar, the top-most layer and the closing tween's end.</summary>
    public static readonly string[] DialogCalls = { "onCloseDialog", "OnStartDrag", "OnStopDrag", "OnTopMostLayer", "OnEndClose" };
    /// <summary>The tab strip's change (vfunc_28's _stricmp "OnChangeTab"): the new tab's index.</summary>
    public const string ChangeTabCall = "onChangeTab";

    /// <summary>The tab names in tab id order (the rows' "$s_itemsocketsystem_tab_" + name labels).</summary>
    public static readonly string[] TabNames = { "gemstone_upgrade", "gemstone_puton_off", "socket_unlock", "socket_transfer", "gemstone_swap" };

    readonly ItemSocketSystemPage[] pages = new ItemSocketSystemPage[5];
    ItemSocketSystemPage page;

    /// <summary>m_nTab: the tab the window opens on (SelectTab before the open).</summary>
    public int Tab { get; private set; }
    /// <summary>m_pPage: the page shown now.</summary>
    public ItemSocketSystemPage Page => page;
    public IReadOnlyList<ItemSocketSystemPage> Pages => pages;

    // ---- the host's services ----------------------------------------------------------------------------------------

    /// <summary>Send an outbound packet (true: sent).</summary>
    public Func<IOutPacket, bool> Send = _ => false;
    /// <summary>GetItemsInCategory(n) of the local inventory: the bag's own items (CItem, the inventory's records).</summary>
    public Func<int, IEnumerable<Item>> InventoryItems = _ => Array.Empty<Item>();
    /// <summary>CEquipment::CollectShownItemsInLayer(list, layer) of the local player.</summary>
    public Func<int, IEnumerable<Item>> WornItems = _ => Array.Empty<Item>();
    /// <summary>FUN_141425750(uid, &amp;restore): the inventory's item of the uid, else the worn one (restore = worn).</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>FUN_1414258e0(uid): the uid is an inventory item (not a worn one).</summary>
    public Func<long, bool> InInventory = _ => false;
    /// <summary>Unk_Inventory::CountOf(id, rarity): the bag's count of an item at a grade.</summary>
    public Func<int, int, int> CountOf = (_, _) => 0;
    /// <summary>GetItemCountByTag(tag): the bag's count of a string tag's items.</summary>
    public Func<int, int> CountByTag = _ => 0;
    /// <summary>DAT_143ab2898: the meso.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>DAT_143ab2914: the GM level.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>The local character's id and name (CItem::BindToCharacter of a gem the page builds).</summary>
    public Func<(long Id, string Name)> Me = () => (0, "");
    /// <summary>GetRegion(): the client region (0 for the KR client); region 3 has its own gem fee (FUN_1406284f0).</summary>
    public int Region;
    /// <summary>FUN_141658f30: the PC bang grade is set (the unlock page's PC bang equipment).</summary>
    public Func<bool> PcBang = () => false;
    /// <summary>IsVip: the premium time is running (the unlock page's vip equipment).</summary>
    public Func<bool> Vip = () => false;
    /// <summary>CGameRule::GetSaleGemStoneUpgradeRate (@0x140478f60): the running SaleGemStoneUpgrade events' largest rate.</summary>
    public Func<uint> GemStoneUpgradeSaleRate = () => 0;
    /// <summary>The local player's CEquipment::GetAbilityRate of an ability (0xac the gem upgrade sale); 0 without the HUD.</summary>
    public Func<int, float> AbilityRate = _ => 0f;
    /// <summary>GenerateUniqueId: a uid for an item the page builds.</summary>
    public Func<long> NextUid;
    /// <summary>ShowMessageBox: show a box.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>A page's vfunc_2 with m_restoreInventory: the equipment refresh (FUN_1411e7660) and the MyInfo dialog's
    /// MarkDirty (10001), after a worn item's socket changed.</summary>
    public Action RestoreInventory;

    /// <summary>FUN_1412752d0(key, 1) and ShowSystemNotice(text, 1, 1): a system notice text.</summary>
    public event Action<string> NoticeText;
    /// <summary>PlaySystemSound(key, "").</summary>
    public event Action<string> PlaySound;

    long localUid = -1;

    internal long GenerateUniqueId() => NextUid?.Invoke() ?? localUid--;
    internal void Notice(string text) => NoticeText?.Invoke(text);
    internal void Sound(string key) => PlaySound?.Invoke(key);

    /// <summary>The common string of a key (GetStringCommonByKey).</summary>
    public Func<string, string> Text;
    internal string T(string key) => Text != null ? Text(key) ?? key : Model?.Tables.Common(key) ?? key;
    internal bool Feature(int id) => Model != null && Model.IsFeatureEnabled(id);

    public ItemSocketSystemDialogController()
    {
        SetPage(0, new GemStoneUpgradePage());
        SetPage(1, new GemStoneManagePage());
        SetPage(2, new SocketUnlockPage());
        SetPage(3, new SocketTransferPage());
        SetPage(4, new GemStoneSwapPage());
    }

    void SetPage(int tab, ItemSocketSystemPage p) { pages[tab] = p; p?.Attach(this); }

    /// <summary>NotifyGameEventChanged: the gem upgrade page's OnGameEventChanged (@0x140f7a440, registered by its vfunc_7 :1569).</summary>
    public void OnGameEventChanged(string eventName) => (pages[0] as GemStoneUpgradePage)?.OnGameEventChanged(eventName);

    /// <summary>The page of a tab id (null when its feature is off, vfunc_65's creation).</summary>
    public ItemSocketSystemPage PageOf(int tab) =>
        tab is < 0 or > 4 ? null
        : tab == 3 && !Feature(TransferFeature) ? null
        : tab == 4 && !Feature(SwapFeature) ? null
        : pages[tab];

    /// <summary>OnLoadComplete: a tab row per enabled tab (FUN_1418fff20: tabIndex, label, the tooltip), the selected row is the
    /// one of m_nTab, then root.initData(rows, selected).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        var root = Host.Entity;
        if (root == null) return;
        var rows = new List<object>();
        int selected = 0;
        for (int tab = 0; tab < TabNames.Length; tab++)
        {
            if (tab == 3 && !Feature(TransferFeature)) continue;
            if (tab == 4 && !Feature(SwapFeature)) continue;
            if (tab == Tab) selected = rows.Count;
            rows.Add(Host.Obj(("tabIndex", tab), ("label", "$s_itemsocketsystem_tab_" + TabNames[tab]),
                ("tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", "$s_itemsocketsystem_tab_tooltip_" + TabNames[tab]),
                    ("align", "topLeft")))));
        }
        Host.Invoke(root, "initData", DataProvider(rows), selected);
    }

    /// <summary>ASDataProvider (asdataprovider.cpp:18): initData's first parameter is a scaleform.clik.data.DataProvider.</summary>
    object DataProvider(IEnumerable<object> values)
    {
        var dp = Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());
        foreach (var v in values) Host.Invoke(dp, "push", v);
        return dp;
    }

    /// <summary>vfunc_28 after UIDialog's: OnChangeTab(PopInt) (FUN_140f69a60), else the current page's vfunc_3.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals(ChangeTabCall, StringComparison.OrdinalIgnoreCase))
        {
            ShowTab(args is { Length: > 0 } ? (int)Rt.ToInt32(args[0]) : 0);
            return true;
        }
        return page?.OnCallback(name, args ?? Array.Empty<object>()) == true;
    }

    /// <summary>FUN_140f69a60(n): the page hidden; a tab in range with a page becomes the page, shown over the movie root
    /// (vfunc_4); a missing page keeps the old one hidden.</summary>
    public void ShowTab(int tab)
    {
        page?.Hide();
        if (tab is < 0 or > 4) return;
        var next = PageOf(tab);
        if (next == null) return;
        page = next;
        if (Host?.Entity is { } root) page.Show(root);
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid)
    {
        FirstItem = uid;
        if (TabFor(uid) is var tab && page != PageOf(tab)) SelectTab(tab);
        PickFirst();
    }

    /// <summary>The tab where an item's sockets are: its gemstones, or the unlocking while none is open.</summary>
    int TabFor(long uid) => FindItem(uid)?.Record?.Socket is { } s && s.Gems.Count == 0 ? 2 : 1;

    void PickFirst()
    {
        if (FirstItem == 0 || Host?.Entity == null || IsClosed || page == null || page != PageOf(TabFor(FirstItem))) return;
        var item = FindItem(FirstItem);
        FirstItem = 0;
        if (item == null) return;
        if (page is GemStoneManagePage manage) manage.SelectEquipment(item);
        else if (page is SocketUnlockPage unlock) unlock.SelectSourceItem(item);
    }

    /// <summary>SelectTab(n): an open window changes its tab (root.changeTab(n), which raises onChangeTab); a closed one keeps
    /// the tab for its next open.</summary>
    public void SelectTab(int tab)
    {
        if (!IsClosed && Host?.Entity is { } root) { Host.Invoke(root, "changeTab", tab); return; }
        Tab = tab;
    }

    /// <summary>The packet handler 0xde (@0x140f69b50): nothing while closing or without a root; the input back on
    /// (FUN_1412761e0(root, 1)), then the page's vfunc_5.</summary>
    public void OnPacket(ItemSocketSystemPacket p)
    {
        if (IsClosed || p == null || Host?.Entity is not { } root) return;
        SetInput(root, true);
        page?.OnPacket(p);
    }

    /// <summary>An inventory item was added (the item events' vfunc_2), removed (vfunc_3) or changed (vfunc_4): the page that
    /// registered for them (its vfunc_7) gets it.</summary>
    public void ItemAdded(Item item) { if (!IsClosed) page?.ItemAdded(item); }
    public void ItemRemoved(Item item, bool updating) { if (!IsClosed) page?.ItemRemoved(item, updating); }
    public void ItemUpdated(Item item) { if (!IsClosed) page?.ItemUpdated(item); }

    /// <summary>FUN_1412761e0 / FUN_140f6d620: mouseChildren and mouseEnabled of a clip.</summary>
    internal void SetInput(object clip, bool on)
    {
        if (clip == null) return;
        Host.Set(clip, "mouseChildren", on);
        Host.Set(clip, "mouseEnabled", on);
    }

    /// <summary>vfunc_67 (close): the page hidden (vfunc_1), then vfunc_26: no page, each page's vfunc_2, tab 0.</summary>
    public override void Close()
    {
        page?.Hide();
        page = null;
        foreach (var p in pages) p?.Close();
        Tab = 0;
        base.Close();
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => page?.GetBagSlotBindings(bag) ?? base.GetBagSlotBindings(bag);
    public override object GetBinding(string name) => page?.GetBinding(name) ?? base.GetBinding(name);
    public override IDictionary<string, object> GetSlotTooltip(string name) => page?.GetSlotTooltip(name) ?? base.GetSlotTooltip(name);
}

/// <summary>
/// ItemSocketSystemPageBase (client/ms2/uiitemsocketsystemdialog.cpp): a page of the socket window. vfunc_1 hides the page root,
/// vfunc_2 closes it (the equipment refresh when a worn item changed), vfunc_4 shows it (vfunc_7 builds it), vfunc_3 takes the
/// movie's callbacks, vfunc_5 the packets, vfunc_8 the error packet. The page keeps its item slot bags and info slots.
/// </summary>
public abstract class ItemSocketSystemPage
{
    /// <summary>The callbacks the pages take (the window's vfunc_28 hands them to the current page's vfunc_3, compared as the
    /// client's _stricmp): the bag selections of the one-bag upgrade page and of the two-bag pages, the action buttons, the
    /// manage page's take-off and the swap page's swap and retry.</summary>
    public const string IndexChangeSlotCall = "onIndexChangeSlot", Slot0Call = "onIndexChangeSlot0", Slot1Call = "onIndexChangeSlot1",
        ClickActionCall = "onClickAction", SocketDelCall = "onClickSocketDel", SwapCall = "onGemstoneSwap", RetryCall = "onRetry";
    protected ItemSocketSystemDialogController Owner { get; private set; }
    internal void Attach(ItemSocketSystemDialogController owner) => Owner = owner;
    protected UiHost Host => Owner?.Host;
    protected UiModel Model => Owner?.Model;
    /// <summary>m_root: the page's clip, set by vfunc_7.</summary>
    protected object Root;
    /// <summary>m_restoreInventory.</summary>
    bool restoreInventory;

    /// <summary>The fee per missing unit of a meso-tag ingredient (BuildIngredientRows).</summary>
    public const int FeePerUnit = 1000;
    /// <summary>The meso tag (CItem::FUN_140526320: a stringTag of 0x60).</summary>
    public const int MesoTag = 0x60;

    public bool HasRoot => Root != null;

    /// <summary>vfunc_1: the root hidden.</summary>
    public virtual void Hide() { if (Root != null) Host.SetVisible(Root, false); }

    /// <summary>vfunc_2: the root dropped; a worn item changed → the equipment refresh.</summary>
    public virtual void Close()
    {
        Root = null;
        if (restoreInventory) Owner?.RestoreInventory?.Invoke();
        restoreInventory = false;
    }

    /// <summary>vfunc_4(root): the gem table's Reload (the table here is read once from the data), vfunc_7(root), the root shown.</summary>
    public void Show(object dialogRoot)
    {
        Init(dialogRoot);
        if (Root != null) Host.SetVisible(Root, true);
    }

    /// <summary>vfunc_7: the base turns the input of a page root on (FUN_140f6d620(1)).</summary>
    protected virtual void Init(object dialogRoot) { if (Root != null) Owner.SetInput(Root, true); }

    /// <summary>vfunc_3: a movie callback (true: taken).</summary>
    public virtual bool OnCallback(string name, object[] args) => false;
    /// <summary>vfunc_5: an ItemSocketSystem packet.</summary>
    public virtual void OnPacket(ItemSocketSystemPacket p) { }

    public virtual void ItemAdded(Item item) { }
    public virtual void ItemRemoved(Item item, bool updating) { }
    public virtual void ItemUpdated(Item item) { }

    /// <summary>The client's _stricmp of a callback name.</summary>
    protected static bool Is(string name, string call) => name.Equals(call, StringComparison.OrdinalIgnoreCase);
    protected static int IntArg(object[] args, int i) => args != null && args.Length > i ? (int)Rt.ToInt32(args[i]) : 0;

    /// <summary>SetRestoreInventory.</summary>
    protected void SetRestoreInventory() => restoreInventory = true;
    /// <summary>FUN_140f6e700(uid): a worn item marks the restore.</summary>
    protected void MarkRestoreIfWorn(long uid) { if (Owner.FindItem(uid) != null && !Owner.InInventory(uid)) SetRestoreInventory(); }

    /// <summary>FUN_140f6d620(on): the page root's input.</summary>
    protected void SetInput(bool on) => Owner.SetInput(Root, on);
    protected void Invoke(string method, params object[] args) { if (Root != null) Host.Invoke(Root, method, args); }

    // ---- the error packet ---------------------------------------------------------------------------------------------

    /// <summary>The result codes with their own text (vfunc_8): "s_itemsocketsystem_error_" + the suffix.</summary>
    static readonly Dictionary<int, string> ErrorSuffix = new()
    {
        [1] = "invalid_target", [2] = "invalid_target_gemstone", [3] = "invalid_target_ingredient", [4] = "invalid_target_ingredient_count",
        [15] = "socket_lock", [16] = "socket_used", [17] = "socket_empty", [18] = "socket_unlock_all", [20] = "gemstone_maxlevel",
        [21] = "lack_price", [23] = "bind_owner",
    };

    /// <summary>vfunc_8 (op 18): 5-12 a box of s_itemsocketsystem_error_server_default_msgbox(op, result); a named code its notice;
    /// 22 nothing; any other the notice s_itemsocketsystem_error_server_default(op, result).</summary>
    protected void OnError(ItemSocketSystemPacket p)
    {
        int result = p.Result;
        if (result is >= 5 and <= 12)
        {
            var text = ClientFormat.Format(Owner.T("s_itemsocketsystem_error_server_default_msgbox"), p.ErrorOp, result);
            Owner.ShowBox(MessageBoxQueue.CreateWithCallback(text, 0, (_, _) => true));
            return;
        }
        if (ErrorSuffix.TryGetValue(result, out var suffix)) { Error("s_itemsocketsystem_error_" + suffix); return; }
        if (result == 22) return;
        Owner.Notice(ClientFormat.Format(Owner.T("s_itemsocketsystem_error_server_default"), p.ErrorOp, result));
    }

    /// <summary>FUN_1412752d0(key, 1).</summary>
    protected void Error(string key) => Owner.Notice(Owner.T(key));

    // ---- items ----------------------------------------------------------------------------------------------------------

    /// <summary>FUN_140f6d670: the gem category, 6 with feature 46, else 7.</summary>
    protected int GemCategory => Owner.Feature(46) ? 6 : 7;

    /// <summary>CreateItemFromSource(id, grade, bindOwner, source): a count 1 item of the id at the grade (0: the item's rank); a
    /// bound one gets a fresh uid; the source's transfer count and lock are copied.</summary>
    protected Item CreateItemFromSource(int id, int grade, bool bindOwner, Item source)
    {
        var table = Model.Tables.Items;
        var item = Item.Create(table, id, grade != 0 ? grade : ItemTooltip.ItemRank(table, id));
        if (item == null) return null;
        if (grade != 0) item.Rarity = grade;
        item.Count = 1;
        var rec = new EquipItem { Id = id, Rarity = item.Rarity, Amount = 1, Options = Model.Tables.ItemOptions.MadeOptions(item) };
        if (bindOwner) item.Uid = rec.Uid = Owner.GenerateUniqueId();
        if (source != null)
        {
            if (source.Record?.Transfer is { } t) rec.Transfer = t.Copy();
            item.LockState = source.LockState; item.UnlockTime = source.UnlockTime;
            rec.LockState = (byte)source.LockState; rec.UnlockTime = source.UnlockTime;
        }
        item.Record = rec;
        item.MadeFromId = true;
        return item;
    }

    /// <summary>CreateGemStoneItem(info, grade, bindOwner): null without a gem; the gem item, bound to its character, locked as
    /// the socket's gem is.</summary>
    protected Item CreateGemStoneItem(SocketGem info, int grade, bool bindOwner)
    {
        if (info == null || info.GemId == 0) return null;
        var item = CreateItemFromSource(info.GemId, grade, bindOwner, null);
        if (item == null) return null;
        if (info.HasBind) { var t = item.Record.Transfer; t.HasBinding = true; t.BindingId = info.BindCharacterId; t.BindingName = info.BindName ?? ""; }
        if (info.HasLock)
        {
            item.LockState = info.LockState; item.UnlockTime = info.LockExpireTime;
            item.Record.LockState = info.LockState; item.Record.UnlockTime = info.LockExpireTime;
        }
        return item;
    }

    /// <summary>FindItemByUid(uid, items, &amp;index): uid 0 finds nothing.</summary>
    protected static Item FindItemByUid(long uid, IReadOnlyList<Item> items, out int index)
    {
        index = -1;
        if (uid == 0) return null;
        for (int i = 0; i < items.Count; i++)
            if (items[i] != null && items[i].Uid == uid) { index = i; return items[i]; }
        return null;
    }

    /// <summary>GetOwnedItemCount(item, excluded) (@0x140f6e580): the bag's count of the item at its grade (a string tag's count
    /// when the data has one), the excluded item not counted. The client flags it (SetExcluded) around the count, so it is left
    /// out wherever that count would take it: by tag, any bag item of that tag; else the same id at the same grade.</summary>
    protected int GetOwnedItemCount(Item item, Item excluded)
    {
        if (item?.Data == null) return 0;
        int tag = ItemTags.ByName(item.Data.StringTag);
        int n = tag != 0 ? Owner.CountByTag(tag) : Owner.CountOf(item.ItemId, item.Rarity);
        bool counted = excluded != null && Owner.InInventory(excluded.Uid)
            && (tag != 0 ? ItemTags.ByName(excluded.Data?.StringTag) == tag : excluded.ItemId == item.ItemId && excluded.Rarity == item.Rarity);
        if (counted) n -= (int)Math.Max(excluded.Count, 1);
        return Math.Max(n, 0);
    }

    /// <summary>GetIngredientCountText: s_common_cur_max_ingredient(_lack).</summary>
    protected string GetIngredientCountText(int have, int need) =>
        ClientFormat.Format(Owner.T(have < need ? "s_common_cur_max_ingredient_lack" : "s_common_cur_max_ingredient"), have, need);

    /// <summary>CItem::FUN_140528160: the item's name in its rarity's colour.</summary>
    protected string ColoredName(Item item) => item == null ? "" :
        $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity).ToString("x", CultureInfo.InvariantCulture)}'>{Model.Tables.ItemName(item.ItemId)}</FONT>";

    /// <summary>SaleParam (ctor @0x140f7b1f0): enabled, the sale code of FUN_140627a20 (0 none, 1 the game rule's rate, 2 a
    /// larger ability rate), and the rate out of 10000.</summary>
    protected readonly record struct SaleParam(int Enabled, uint Rate);

    /// <summary>FUN_140627a20 (itemsocketsystemutil.cpp:346): the larger of the game rule's gem upgrade sale rate and the wanted
    /// (ability) rate, 0 for a gem whose equip part mask has bit 8; the code is 0 without a rate, 1 when it is the game rule's,
    /// else 2.</summary>
    public static int GemStoneSale(uint mask, uint ruleRate, uint wanted, out uint rate)
    {
        rate = ruleRate > wanted ? ruleRate : wanted;
        if ((mask & 8) > 0) rate = 0;
        if (rate == 0) return 0;
        return ruleRate == rate ? 1 : 2;
    }

    /// <summary>The gem upgrade page's sale (FUN_140f77950, unit_140f6c680_itemsocketsystempagesbase.cpp:1933-1940; the same
    /// at :1811-1815, :1979-1984 and :2089-2094): the bonus is (unsigned)(GetAbilityRate(0xac) * 10000), then FUN_140627a20
    /// with the gem row's mask.</summary>
    protected SaleParam GemStoneUpgradeSale(uint mask)
    {
        uint bonus = (uint)(Owner.AbilityRate(0xac) * 10000.0f);
        int enabled = GemStoneSale(mask, Owner.GemStoneUpgradeSaleRate(), bonus, out uint rate);
        return new SaleParam(enabled, rate);
    }

    /// <summary>FUN_140627ac0 (itemsocketsystemutil.cpp:366): the socket unlock has no game rule (its rule rate is 0), so the
    /// rate is the SA bonus, none for an item with a skin type; any rate is code 2 (the SA's).</summary>
    public static int SocketUnlockSale(int skinType, uint wanted, out uint rate)
    {
        rate = skinType > 0 ? 0 : wanted;
        return rate == 0 ? 0 : 2;
    }

    /// <summary>The unlock page's SaleParam (unit_140f7d060 :774-781, :938-946): the bonus is GetAbilityRate(0xb3) × 10000 of
    /// the local player's equipment.</summary>
    protected SaleParam SocketUnlockSaleOf(Item item)
    {
        uint bonus = (uint)(Owner.AbilityRate(0xb3) * 10000.0f);
        int enabled = SocketUnlockSale(item?.Data?.SkinType ?? 0, bonus, out uint rate);
        return new SaleParam(enabled, rate);
    }

    /// <summary>The saleDesc text of a sale: code 1 s_itemsocketsystem_gemstoneupgrade_sale_desc, code 2 ..._sa_sale_desc, with
    /// rate × 0.01; else empty (both pages use the gem upgrade's keys).</summary>
    protected string SaleDesc(SaleParam sale) => sale.Enabled switch
    {
        1 => ClientFormat.Format(Owner.T("s_itemsocketsystem_gemstoneupgrade_sale_desc"), sale.Rate * 0.01f),
        2 => ClientFormat.Format(Owner.T("s_itemsocketsystem_gemstoneupgrade_sa_sale_desc"), sale.Rate * 0.01f),
        _ => "",
    };

    /// <summary>An ingredient's needed count under a sale: FUN_140627b80 (itemsocketsystemutil.cpp:393, the rate capped by
    /// IngredientFeeReduceLimit, at least 1) while the sale is on, else the count.</summary>
    protected int NeededCount(int count, SaleParam sale) =>
        sale.Enabled != 0 ? ItemRemakeOptionDialogController.DiscountedIngredientCount(count, sale.Rate, Model.Tables.IngredientFeeReduceLimit) : count;

    /// <summary>BuildIngredientRows(name, ingredients, data, items, excluded, &amp;price, sale) (@0x140f6dc70): an item per (id,
    /// count) row, the bag, a row {binding, countText} each with the count the sale leaves; a meso-tag ingredient the bag lacks
    /// adds 1000 a unit to the price.</summary>
    protected List<object> BuildIngredientRows(string name, IReadOnlyList<int> ids, IReadOnlyList<int> counts, List<Item> items, Item excluded, out long price,
        SaleParam sale = default)
    {
        price = 0;
        items.Clear();
        var rows = new List<object>();
        var table = Model.Tables.Items;
        for (int i = 0; i < ids.Count; i++)
        {
            int id = ids[i];
            if (id == 0) continue;
            var it = Item.Create(table, id, ItemTooltip.ItemRank(table, id));
            if (it == null) continue;
            it.Count = (uint)Math.Max(i < counts.Count ? counts[i] : 1, 0);      // InitWithCount(id, rank, 0, amount)
            items.Add(it);
        }
        CreateItemSlotBag(name, items, 0x405, 0x2020);
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            int owned = GetOwnedItemCount(it, excluded), needed = NeededCount((int)it.Count, sale);
            rows.Add(Host.Obj(("binding", Idx(name, i)), ("countText", GetIngredientCountText(owned, needed))));
            if (owned < needed && IsMesoTag(it)) price += (long)(needed - owned) * FeePerUnit;
        }
        return rows;
    }

    /// <summary>UpdateIngredientCounts (@0x140f6e250): each ingredient slot's count text again with the count the sale leaves,
    /// and the price.</summary>
    protected long UpdateIngredientCounts(string name, IReadOnlyList<Item> items, Item excluded, SaleParam sale = default)
    {
        long price = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it == null) continue;
            int owned = GetOwnedItemCount(it, excluded), needed = NeededCount((int)it.Count, sale);
            if (infos.TryGetValue(Idx(name, i), out var slot)) { slot.CountText = GetIngredientCountText(owned, needed); Host.Push(slot.Name); }
            if (owned < needed && IsMesoTag(it)) price += (long)(needed - owned) * FeePerUnit;
        }
        return price;
    }

    protected static bool IsMesoTag(Item it) => it?.Data != null && ItemTags.ByName(it.Data.StringTag) == MesoTag;

    /// <summary>s_common_payment with the meso icon.</summary>
    protected string MoneyText(long meso)
    {
        var (icon, vspace) = Shop.ShopController.CurrencyIcon(1, 0);
        return icon.Length > 0 ? ClientFormat.Format(Owner.T("s_common_payment"), NumberText.Group(meso.ToString(CultureInfo.InvariantCulture)), icon, vspace) : "";
    }

    // ---- the slot bags and info slots --------------------------------------------------------------------------------

    sealed class Bag { public IReadOnlyList<Item> Items; public int Style, TipFlags; }

    readonly Dictionary<string, Bag> bags = new();
    readonly Dictionary<string, ItemInfoSlot> infos = new();

    protected static string Idx(string bag, int i) => $"{bag}.{i}";

    static bool ParseIdx(string name, string bag, out int index)
    {
        index = -1;
        var prefix = bag + ".";
        return name != null && name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out index);
    }

    /// <summary>CreateItemSlotBag(name, count, items, icon, flags): the slots "name.i" over the list (the list is the page's own,
    /// read at bind time).</summary>
    protected void CreateItemSlotBag(string name, IReadOnlyList<Item> items, int style, int tipFlags)
    {
        bags[name] = new Bag { Items = items, Style = style, TipFlags = tipFlags };
        RefreshBag(name);
    }

    protected void RefreshBag(string name)
    {
        if (Host == null || !bags.TryGetValue(name, out var b)) return;
        for (int i = 0; i < b.Items.Count; i++) Host.Push(Idx(name, i));
    }

    /// <summary>AddItemToBag (@0x140f6db00, itemsocketsystempagesbase.cpp:683): the item at the end of the list, the movie list's
    /// "add"(index) (astilelist.cpp:149), which makes the entry for it, then its slot.</summary>
    protected void AddItemToBag(Item item, string name, List<Item> items, object control)
    {
        if (Host == null || !bags.ContainsKey(name)) return;
        int index = items.Count;
        items.Add(item);
        if (control != null) Host.Invoke(control, "add", index);
        Host.Push(Idx(name, index));
    }

    /// <summary>RemoveItemAt (@0x140f6d9a0, itemsocketsystempagesbase.cpp:661): the item off the list, the bag one slot shorter
    /// (ResizeItemSlotBag @0x14141ff80: the last slot unregistered, the others filled again), then the movie list's "update"
    /// (astilelist.cpp:163), which reads the bag's slots again. Without it the list keeps an empty entry at its end.</summary>
    protected void RemoveItemAt(int index, string name, List<Item> items, object control)
    {
        if (index < 0 || index >= items.Count) return;
        items.RemoveAt(index);
        if (Host == null || !bags.ContainsKey(name)) return;
        Model?.UnregisterBinding(Idx(name, items.Count));
        RefreshBag(name);
        if (control != null) Host.Invoke(control, "update");
    }

    /// <summary>DestroyItemSlotBag: DragSlotBag::ClearSlots -> Unk_NotifyContext::UnregisterBinding per slot (dragslotbag.cpp:42).</summary>
    protected void DestroyItemSlotBag(string name)
    {
        if (bags.Remove(name, out var b)) UnregisterBag(name, b);
    }

    void UnregisterBag(string name, Bag b)
    {
        if (Model is { } m) for (int i = 0; i < b.Items.Count; i++) m.UnregisterBinding(Idx(name, i));
    }

    /// <summary>CreateItemInfoSlot(name, item, 0, icon, flags).</summary>
    protected void CreateItemInfoSlot(string name, Item item, int style, int tipFlags)
    {
        infos[name] = new ItemInfoSlot(name, item, 0, style, tipFlags);
        Host?.Push(name);
    }

    /// <summary>SetInfoSlotItem(name, item): the info slot's item (the slot keeps its icon type and flags).</summary>
    protected void SetInfoSlotItem(string name, Item item)
    {
        if (infos.TryGetValue(name, out var s)) infos[name] = new ItemInfoSlot(name, item, 0, s.IconType, s.Flags);
        else infos[name] = new ItemInfoSlot(name, item, 0, 0x405, 0x20);
        Host?.Push(name);
    }

    protected void DestroyItemInfoSlot(string name) { if (infos.Remove(name)) Model?.UnregisterBinding(name); }

    protected void RefreshInfoSlot(string name) => Host?.Push(name);

    /// <summary>ClearListSelection(bag): selectedIndex -1, invalidate.</summary>
    protected void ClearListSelection(object bag)
    {
        if (bag == null) return;
        Host.Set(bag, "selectedIndex", -1);
        Host.Invoke(bag, "invalidate");
    }

    /// <summary>SetSlotNew(i, b): root.setNew(i, b).</summary>
    protected void SetSlotNew(int index, bool isNew) => Invoke("setNew", index, isNew);

    /// <summary>The item a slot name binds, with its bag or info slot's icon type and tooltip flags.</summary>
    protected Item Resolve(string name, out int style, out int tipFlags, out bool known)
    {
        style = 0; tipFlags = 0; known = false;
        if (name == null) return null;
        if (infos.TryGetValue(name, out var info)) { known = true; style = info.IconType; tipFlags = info.Flags; return info.Item; }
        int dot = name.LastIndexOf('.');
        if (dot > 0 && bags.TryGetValue(name[..dot], out var b) && ParseIdx(name, name[..dot], out int i))
        {
            known = true; style = b.Style; tipFlags = b.TipFlags;
            return i < b.Items.Count ? b.Items[i] : null;
        }
        return null;
    }

    public virtual IEnumerable<string> GetBagSlotBindings(string bag) =>
        bags.TryGetValue(bag ?? "", out var b) ? Enumerable.Range(0, b.Items.Count).Select(i => Idx(bag, i)) : null;

    /// <summary>The slot callback a bag was made with (CreateParam m_pfnSlot): extra marks on the slot.</summary>
    protected virtual void SlotExtras(string name, Item item, List<(string, object)> slot) { }
    /// <summary>The tooltip callback a bag was made with (m_pfnTip); false: the plain tooltip.</summary>
    protected virtual bool FillTooltip(string name, Item item, ItemTooltip tip) => false;

    public virtual object GetBinding(string name)
    {
        if (Model == null) return null;
        var item = Resolve(name, out int style, out _, out bool known);
        if (!known) return null;
        if (item == null) return infos.TryGetValue(name, out var empty) ? empty.Value(Host, Model, Model.ItemSlotSources) : null;
        var slot = new List<(string, object)>();
        if (!ItemSlot.Build(slot, item, Model.HasLocalPlayer, style, Model, Model.ItemSlotSources)) return null;
        if (infos.TryGetValue(name, out var info) && info.CountText.Length > 0) { slot.RemoveAll(p => p.Item1 == "itemCount"); slot.Add(("itemCount", info.CountText)); }
        SlotExtras(name, item, slot);
        return Host.Obj(slot.ToArray());
    }

    public virtual IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (Model == null) return null;
        var item = Resolve(name, out _, out int flags, out bool known);
        if (!known) return null;
        if (item == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, flags) { Localize = k => Host?.Player.Translate?.Invoke(k) ?? k };
        if (FillTooltip(name, item, tip)) return tip.Data;
        return tip.Fill(item) ? tip.Data : new AsTooltip();
    }

    /// <summary>The page's slot bags and info slots dropped.</summary>
    protected void ClearSlots()
    {
        foreach (var (name, b) in bags) UnregisterBag(name, b);
        if (Model is { } m) foreach (var name in infos.Keys) m.UnregisterBinding(name);
        bags.Clear();
        infos.Clear();
    }

    /// <summary>The item an info slot holds now (tests and the live run's log).</summary>
    public Item InfoSlotItem(string name) => infos.TryGetValue(name, out var s) ? s.Item : null;
    /// <summary>The item list a bag shows (tests and the live run's log).</summary>
    public IReadOnlyList<Item> BagItems(string name) => bags.TryGetValue(name, out var b) ? b.Items : Array.Empty<Item>();
}
