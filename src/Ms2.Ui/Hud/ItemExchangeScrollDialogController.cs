using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The exchange scroll window, UIItemExchangeScrollDialog (ms2/uiitemexchangescrolldialog.cpp, UI id 0x4f14, type name
/// "ItemExchangeScrollDialog", movie uiitemexchangescrolldialog). Using an ItemExchangeScroll item opens it on the scroll
/// (the use handler @0x140d21b90: SetScrollItem, then the open); the window shows the scroll's row of
/// itemExchangeScrollTable.xml: an exchange or trading row takes receipes, meso and ingredients for a count of the exchange item,
/// an upgrade row takes an equip dropped on its slot (ItemExchangeSlot, the server answering with the ingredients). onOk sends
/// the count; the server's result closes the window on success.
/// </summary>
public sealed class ItemExchangeScrollDialogController : UiController, IItemScrollSlotOwner
{
    public override string Movie => "uiitemexchangescrolldialog";
    protected override bool TweenEnabled => true;   // UIItemExchangeScrollDialog ctor: SetTweenEnabled(1) (uiitemexchangescrolldialog.cpp:122)
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemExchangeScrollDialog";

    /// <summary>The window's UI id (FUN_140b6ce30(0x4f14), the use handler's dialog).</summary>
    public const int UiId = 0x4f14;
    /// <summary>The ASSlot flags of ItemExchangeSlot::vfunc_8 (1) and its tooltip flags (ASTooltip(pc, 0x20, 2)).</summary>
    public const int SlotFlags = 1, TipFlags = 0x20;
    /// <summary>ItemInfoSlot::CreateParam's icon types (0x415; 0x405 for a counted ingredient) and the flags of a slot written
    /// with flag 2 (0x800).</summary>
    public const int IconType = 0x415, CountedIconType = 0x405, ShownFlags = 0x800;
    /// <summary>The debug fills' build level (DAT_143ab2914 at least 0x32).</summary>
    public const int DebugLevel = 0x32;

    /// <summary>m_uidScroll: the scroll's uid (SetScrollItem @0x140f51490), set before the open.</summary>
    public long ScrollUid { get; set; }
    /// <summary>m_uidTarget: the upgrade target the server named (FUN_140f52ca0), 0 before one.</summary>
    public long TargetUid { get; private set; }
    /// <summary>m_spExchange: the scroll's row (FUN_140f53a70).</summary>
    public ItemExchangeScrollData Row { get; private set; }
    /// <summary>m_spIngredients: the upgrade target's ingredients from the server (FUN_140f52ca0), null before.</summary>
    public IReadOnlyList<MasteryRecipeTable.Ingredient> Ingredients { get; private set; }
    /// <summary>The ok button's enabled state (m_spOk SetEnabled) and label (FUN_1422cdfb0).</summary>
    public bool OkEnabled { get; private set; }
    public string OkLabel { get; private set; }
    /// <summary>The status listener is registered (BindDebugButtons, debug mode only).</summary>
    public bool StatusRegistered { get; private set; }

    public Action<IOutPacket> Send = _ => { };
    /// <summary>g_143ab2a90.FindItemByUid.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>GetItemCountByFilter (an item id) and GetItemCountByTag (a tag) of the inventory.</summary>
    public Func<int, int> CountById = _ => 0, CountByTag = _ => 0;
    /// <summary>DAT_143ab2898: the held meso.</summary>
    public Func<long> Money = () => 0;
    /// <summary>CGameEventValueExchangeScrollSale::Get: the sale rate (per 10000) of a row id.</summary>
    public Func<int, int> SaleRate = _ => 0;
    /// <summary>CInputKeyHandler::IsDebugMode (FUN_14025e7c0).</summary>
    public Func<bool> DebugMode = () => InputKeyHandler.DebugMode;
    /// <summary>DAT_143ab2914: the build level the debug fills test.</summary>
    public Func<int> BuildLevel = () => 0;
    /// <summary>The local player's name for the value words ($MyPCName).</summary>
    public Func<string> PlayerName = () => "";
    /// <summary>Whether wire item tags use GMS2 InitItemTags indices (GMS2_64 @0x14035a260).</summary>
    public bool IsGms2;
    public Func<bool> ShiftHeld = () => false;
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public event Action<string> NoticeText;
    public event Action Closed;

    /// <summary>m_infoKeys (the ItemInfoSlot names) and m_dragKeys (the ItemExchangeSlot names, with the slot's m_nTarget and item).</summary>
    readonly List<string> infoKeys = new();
    readonly Dictionary<string, (long Target, Item Item)> dragKeys = new();
    readonly List<string> dragOrder = new();
    bool closing;

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    ItemTooltip Tip => new(Model, 0);
    int Sale => Row == null ? 0 : SaleRate(Row.Id);
    long TotalMeso(int n) => Row == null ? 0 : ItemExchangeScroll.TotalMeso(Row, Sale, n);
    object ScrollClip => Host?.Child("m_scroll");

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140f51150): m_ok, the row (FUN_140f53a70), setData (FUN_140f52880), m_scroll, BindDebugButtons.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        Row = FindRow();
        SetData();
        BindDebugButtons();
    }

    /// <summary>FUN_140f53a70 (@0x140f53a70): the row of the scroll's first function argument when its function is
    /// ItemExchangeScroll; else none.</summary>
    ItemExchangeScrollData FindRow()
    {
        var d = FindItem(ScrollUid)?.Data;
        if (d == null || d.FunctionName != "ItemExchangeScroll") return null;
        return Model?.Tables.ExchangeScroll(d.FunctionArgInt(0, 0));
    }

    /// <summary>vfunc_26 (@0x140f50f80): the info and drag slots destroyed, the uids and rows reset, the status listener off.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        ClearSlots();
        ScrollUid = 0;
        TargetUid = 0;
        Row = null;
        Ingredients = null;
        StatusRegistered = false;
        base.Close();
        Closed?.Invoke();
    }

    void ClearSlots()
    {
        if (Model != null) foreach (var k in infoKeys) Model.UnregisterItemSlot(k);
        infoKeys.Clear();
        if (Model != null) foreach (var k in dragKeys.Keys) Model.UnregisterBinding(k);
        dragKeys.Clear();
        dragOrder.Clear();
    }

    public void RequestClose() => Close();
    public override void EscapeClose() => RequestClose();

    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onCloseDialog", StringComparison.OrdinalIgnoreCase)) return false;
        RequestClose();
        return true;
    }

    // ---- the movie's commands -------------------------------------------------------------------------------------

    /// <summary>vfunc_28 (@0x140f51280): onOk with its arguments; the drag slot's notifyslotuse / notifyslotshiftclick.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onok":
                if (args.Length > 0) SendExchange(InventoryController.ArgInt(args[0]));
                return true;
            case "notifyslotuse": return SlotUse(args);
            case "notifyslotshiftclick":
                if (args.Length < 1 || !IsDragSlot(args[0] as string)) return false;
                Host.Push((string)args[0]);
                return true;
        }
        return false;
    }

    /// <summary>
    /// SendItemExchangeScrollMode1 (@0x140f53950): a count of 0 the count_check notice (7); GetExchangeErrorCode refusing its
    /// notice; else ItemExchangeScroll u8 1 with the scroll, the target and the count.
    /// </summary>
    public void SendExchange(int count)
    {
        if (count == 0) { Notice(ItemExchangeScroll.CountCheck); return; }
        int err = ErrorCode((uint)count);
        if (err != 0) { Notice(err); return; }
        Send(new ItemExchangeScrollRequest(ScrollUid, TargetUid, count));
    }

    /// <summary>GetExchangeErrorCode (@0x140f52520).</summary>
    public int ErrorCode(uint n) => ItemExchangeScroll.Check(Row, Sale, Money(), CountById, CountByTag, n);

    /// <summary>CanExchange (@0x140f524d0).</summary>
    public bool CanExchange(uint n) => ErrorCode(n) == 0;

    /// <summary>GetMaxMakeCount (@0x140f55220): 0 without the scroll held.</summary>
    public int MaxMakeCount() => FindItem(ScrollUid) == null ? 0
        : ItemExchangeScroll.MaxMakeCount(Row, Sale, Money(), CountById, CountByTag, id => Model?.Tables.Items.Get(id));

    /// <summary>GetMakeCount (@0x140f55190): m_scroll.getMakeCount(), 0 without m_scroll.</summary>
    public int MakeCount() => ScrollClip is { } s ? Rt.ToInt32(Host.Invoke(s, "getMakeCount")) : 0;

    /// <summary>FUN_140f55670 (@0x140f55670): the code's notice; false (the window closes) for 0.</summary>
    bool Notice(int code)
    {
        NoticeText?.Invoke(T(ItemExchangeScroll.NoticeKey(code)));
        return code != 0;
    }

    // ---- the answers ------------------------------------------------------------------------------------------------

    /// <summary>vfunc_79 (@0x140f51360) on ItemExchange: kind 0 the upgrade target (FUN_140f52ca0), 2 the result
    /// (FUN_140f55670; 0 closes), 3 the ingredient counts again (UpdateIngredientCounts).</summary>
    public void OnPacket(ItemExchangePacket p)
    {
        switch (p.Kind)
        {
            case 0: OnTarget(p); break;
            case 2: if (!Notice(p.Result)) Close(); break;
            case 3: UpdateIngredientCounts(); break;
        }
    }

    /// <summary>
    /// FUN_140f52ca0 (@0x140f52ca0): the ingredients kept; the scroll, the target and the row needed; then setData of type
    /// "upgrade", isReady 0, the price for 1, the recipe (requireEquip, flags 0xc, the target), the exchange (flags 6, the
    /// target) and require{n} (flags 1); ok = CanExchange(1); the target kept; BindDebugButtons.
    /// </summary>
    void OnTarget(ItemExchangePacket p)
    {
        Ingredients = p.Ingredients.Select(i => new MasteryRecipeTable.Ingredient(i.ItemId, i.Count, ItemTags.FromWire(i.Tag, IsGms2))).ToList();
        if (FindItem(p.ScrollUid) == null) return;
        if (FindItem(p.TargetUid) is not { } target) return;
        if (Row == null || Host?.Entity == null) return;
        var obj = new List<(string, object)> { ("type", "upgrade"), ("isReady", 0), ("price", NumberText.MesoText(TotalMeso(1).ToString(CultureInfo.InvariantCulture))) };
        WriteRefSlot(Row.RequireEquip, "recipe", obj, 0xc, 1, target);
        WriteRefSlot(Row.Exchange, "exchange", obj, 6, 1, target);
        for (int i = 0; i < Ingredients.Count; i++) WriteIngredientSlot(Ingredients[i], $"require{i + 1}", obj, 1, 1);
        Host.Invoke("setData", Host.Obj(obj.ToArray()));
        SetOk(CanExchange(1));
        TargetUid = p.TargetUid;
        BindDebugButtons();
    }

    /// <summary>
    /// UpdateIngredientCounts (@0x140f53300): the upgrade row's server ingredients, else the row's require; for each, the
    /// m_scroll child m_require{n}'s m_name htmlText is the held over the count for getMakeCount, and its data's
    /// itemRequireCount, itemCurrentCount and name are set again; then FUN_140f56180.
    /// </summary>
    public void UpdateIngredientCounts()
    {
        if (Host?.Entity == null || Row == null) return;
        if (ScrollClip is not { } scroll) return;
        var list = Row.Type == ItemExchangeScroll.TypeUpgrade ? Ingredients : Row.Require;
        if (list == null) return;
        int make = MakeCount();
        for (int i = 0; i < list.Count; i++)
        {
            var req = Host.Child($"m_require{i + 1}", scroll);
            if (req == null) continue;                                            // the exe tests m_scroll here, then calls on the null
            var ing = list[i];
            int have = ItemExchangeScroll.Have(ing, CountById, CountByTag);
            string text = CountText(have, make * ing.Count);
            if (Host.Child("m_name", req) is { } n) Host.Set(n, "htmlText", text);
            if (Host.Get(req, "data") is { } data and not Undefined)
            {
                Host.Set(data, "itemRequireCount", ing.Count);
                Host.Set(data, "itemCurrentCount", have);
                Host.Set(data, "name", text);
            }
        }
        RefreshMax();
    }

    /// <summary>vfunc_oa0_11 (@0x140f51460): the status listener (the meso changed) runs FUN_140f56180.</summary>
    public override void OnStatus(StatusEvent e)
    {
        if (StatusRegistered && e == StatusEvent.Meso) RefreshMax();
    }

    /// <summary>FUN_140f56180 (@0x140f56180): m_scroll.updateData({itemMaxCount: max(GetMaxMakeCount, 1)}), ok =
    /// CanExchange(GetMakeCount()).</summary>
    public void RefreshMax()
    {
        if (Host?.Entity == null || ScrollClip is not { } scroll) return;
        Host.Invoke(scroll, "updateData", Host.Obj(("itemMaxCount", Math.Max(MaxMakeCount(), 1))));
        SetOk(CanExchange((uint)MakeCount()));
    }

    // ---- setData ------------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140f52880 (@0x140f52880), also the drag slot's clear (FUN_140f52c80): type 1 FUN_140f53bb0 with ok = CanExchange(1)
    /// and the exchange title, 2 FUN_140f54120 with ok off and the upgrade title, 3 FUN_140f544d0 with ok = CanExchange(1) and
    /// the trading title; event = s_itemslot_exchange_money_sale_desc with the sale rate over 100 when the row is on sale;
    /// setData, ok, m_title.
    /// </summary>
    public void SetData()
    {
        if (Row == null || Host?.Entity == null) return;
        var obj = new List<(string, object)>();
        bool enable = false;
        string title = "";
        switch (Row.Type)
        {
            case ItemExchangeScroll.TypeExchange:
                WriteCounted(obj, "exchange", exchangeDefault: true);
                enable = CanExchange(1);
                title = "$s_item_exchange_title";
                break;
            case ItemExchangeScroll.TypeUpgrade:
                WriteUpgrade(obj);
                title = "$s_item_exchange_upgrade_title";
                break;
            case ItemExchangeScroll.TypeTrading:
                WriteCounted(obj, "trading", exchangeDefault: false);
                enable = CanExchange(1);
                title = "$s_item_exchange_trading_title";
                break;
        }
        int sale = Sale;
        obj.Add(("event", sale != 0 ? Fmt("s_itemslot_exchange_money_sale_desc", (float)(uint)sale / 100.0f) : ""));
        Host.Invoke("setData", Host.Obj(obj.ToArray()));
        SetOk(enable);
        if (Host.Child("m_title") is { } t) Host.Set(t, "text", Localize(title));
    }

    string Localize(string s) => Host?.Player?.Translate?.Invoke(s) ?? s;

    /// <summary>The count the window opens with: 1; an exchange that costs no meso opens with the most. The GMS2 client
    /// (@0x14085a9b0) always opens with 1.</summary>
    internal static int DefaultCount(bool gms2, bool exchange, long mesoOfOne, int max) => !gms2 && exchange && mesoOfOne == 0 ? max : 1;

    /// <summary>
    /// FUN_140f53bb0 (@0x140f53bb0, exchange) and FUN_140f544d0 (@0x140f544d0, trading): the most = max(GetMaxMakeCount, 1),
    /// the default (<see cref="DefaultCount"/>); the recipe (receipe, flags 0x11),
    /// the exchange (flags 2) and require{n} (flags 1) for the default; the price; itemMaxCount, itemMinCount 1,
    /// itemDefaultCount; updateCountFunction (FUN_140f54a20); enableInputCount when the exchange item stacks.
    /// </summary>
    void WriteCounted(List<(string, object)> obj, string type, bool exchangeDefault)
    {
        int max = Math.Max(MaxMakeCount(), 1), min = 1;
        int def = DefaultCount(IsGms2, exchangeDefault, TotalMeso(1), max);
        obj.Add(("type", type));
        WriteRefSlot(Row.Receipe, "recipe", obj, 0x11, def, null);
        WriteRefSlot(Row.Exchange, "exchange", obj, 2, def, null);
        for (int i = 0; i < Row.Require.Count; i++) WriteIngredientSlot(Row.Require[i], $"require{i + 1}", obj, 1, def);
        obj.Add(("price", NumberText.MesoText(TotalMeso(def).ToString(CultureInfo.InvariantCulture))));
        obj.Add(("itemMaxCount", max));
        obj.Add(("itemMinCount", min));
        obj.Add(("itemDefaultCount", def));
        obj.Add(("updateCountFunction", new AsPlainFunction(Host.RT, new NativeMethod("updateCountFunction", (_, a) => { UpdateCount(a); return null; }))));
        var d = Model?.Tables.Items.Get(Row.Exchange.Id);
        obj.Add(("enableInputCount", d != null && d.SlotMax > 1));
    }

    /// <summary>
    /// FUN_140f54120 (@0x140f54120): type "upgrade", isReady 1, the price for 1, the recipe (requireEquip, flags 0xc) and the
    /// exchange (flags 6) with no target; warning = s_itemslot_exchange_upgrade_warning with maxGrade; notify =
    /// s_itemslot_exchange_upgrade_notify with the requireEquip item's name, then ReplaceObjectAndValueWords.
    /// </summary>
    void WriteUpgrade(List<(string, object)> obj)
    {
        obj.Add(("type", "upgrade"));
        obj.Add(("isReady", 1));
        obj.Add(("price", NumberText.MesoText(TotalMeso(1).ToString(CultureInfo.InvariantCulture))));
        WriteRefSlot(Row.RequireEquip, "recipe", obj, 0xc, 1, null);
        WriteRefSlot(Row.Exchange, "exchange", obj, 6, 1, null);
        string notify = Fmt("s_itemslot_exchange_upgrade_notify", Model.Tables.ItemName(Row.RequireEquip.Id));
        var words = Model.Tables.ReservedWords;
        notify = words.ReplaceValueWords(words.ReplaceObjectWords(notify), PlayerName());
        obj.Add(("warning", Fmt("s_itemslot_exchange_upgrade_warning", Row.MaxGrade)));
        obj.Add(("notify", notify));
    }

    /// <summary>
    /// FUN_140f54a20 (@0x140f54a20), updateCountFunction(make, list, slot), with at least 3 arguments and the row: each list
    /// element's data gives the count and the held; its m_name htmlText is the held over count times make; slot.slot gets
    /// updateItemCount(exchange count times make); ok is enabled with the meso for make and every count enough, its label the
    /// price.
    /// </summary>
    public void UpdateCount(object[] a)
    {
        if (a == null || a.Length < 3 || Row == null) return;
        if (a[0] is null or Undefined || a[1] is not AsArray list || a[2] is null or Undefined) return;
        int make = Rt.ToInt32(a[0]);
        bool enough = true;
        foreach (var el in list.Items)
        {
            if (el is null or Undefined) continue;
            if (Host.Get(el, "data") is not { } data || data is Undefined) continue;
            int count = Rt.ToInt32(Host.Get(data, "itemRequireCount"));
            int have = Rt.ToInt32(Host.Get(data, "itemCurrentCount"));
            int need = count * make;
            if (have < need) enough = false;
            if (Host.Child("m_name", el) is { } n) Host.Set(n, "htmlText", CountText(have, need));
        }
        if (Host.Get(a[2], "slot") is { } slot and not Undefined) Host.Invoke(slot, "updateItemCount", Row.Exchange.Count * make);
        long meso = TotalMeso(make);
        SetOk(Money() >= meso && enough);
        SetOkLabel(NumberText.MesoText(meso.ToString(CultureInfo.InvariantCulture)));
    }

    string CountText(int have, int need) =>
        Fmt(have >= need ? "s_itemslot_exchange_count_enable" : "s_itemslot_exchange_count_disable", have, need);

    void SetOk(bool enable)
    {
        OkEnabled = enable;
        if (Host?.Child("m_ok") is { } ok) Host.Set(ok, "enabled", enable);
    }

    void SetOkLabel(string s)
    {
        OkLabel = s;
        if (Host?.Child("m_ok") is { } ok) Host.Set(ok, "label", s);
    }

    // ---- the slots --------------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_140f514c0 (@0x140f514c0): flag 1 skips a count of 0; the item made from the ref's id and rank (none: nothing),
    /// counted 0 with flag 0x10, else count times <paramref name="mul"/>; flag 2 shows it with flags 0x800; flag 1 writes the
    /// held over the need as its name with itemRequireCount and itemCurrentCount, else the count text and the coloured name
    /// (the target's enchant level copied onto it); flag 8 binds an ItemExchangeSlot "{type}_drag_{n}" on the scroll with the
    /// target, else an ItemInfoSlot "{type}_info_{n}"; flag 4 writes level (s_itemslot_exchange_level of the levelLimit).
    /// </summary>
    void WriteRefSlot(ExchangeItemRef r, string key, List<(string, object)> obj, int flags, int mul, Item cur)
    {
        if ((flags & 1) != 0 && r.Count == 0) return;
        var item = Item.Create(Model.Tables.Items, r.Id, r.Rank);
        if (item == null) return;
        item.SetCountClamped((flags & 0x10) != 0 ? 0 : r.Count * mul);
        var slot = new List<(string, object)>();
        string text, countText = "";
        if ((flags & 1) != 0)
        {
            int have = CountById(r.Id);
            text = CountText(have, mul * r.Count);
            slot.Add(("itemRequireCount", r.Count));
            slot.Add(("itemCurrentCount", have));
        }
        else
        {
            countText = (mul * r.Count).ToString(CultureInfo.InvariantCulture);
            text = ColoredName(item);
            ItemExchangeScroll.TakeTargetStatus(item, cur, Tip.MadeRecord, ItemOptionReader.IsDamaged(cur?.Record, Model));
        }
        string bind;
        if ((flags & 8) != 0)
        {
            bind = $"{TypeName}_drag_{dragOrder.Count}";
            dragKeys[bind] = (ScrollUid, cur);
            dragOrder.Add(bind);
        }
        else bind = AddInfoSlot(item, (flags & 2) != 0 ? ShownFlags : 0, IconType, countText);
        if ((flags & 4) != 0 && item.Data != null) slot.Add(("level", Fmt("s_itemslot_exchange_level", (uint)item.Data.LevelLimit)));
        slot.Add(("binding", bind));
        slot.Add(("name", text));
        obj.Add((key, Host.Obj(slot.ToArray())));
    }

    /// <summary>
    /// WriteIngredientSlot (@0x140f51e90): the item made from GetItemId and its GetItemRank (none: nothing); flag 1 writes the
    /// held (by tag, else by id) over the need as its name, icon type 0x405, with itemRequireCount and itemCurrentCount, else the
    /// count text and the coloured name; always an ItemInfoSlot.
    /// </summary>
    void WriteIngredientSlot(MasteryRecipeTable.Ingredient ing, string key, List<(string, object)> obj, int flags, int mul)
    {
        int id = ing.ItemId != 0 ? ing.ItemId : Model.Tables.Items.TagItemId(ing.Tag);
        var item = Item.Create(Model.Tables.Items, id, ItemTooltip.ItemRank(Model.Tables.Items, id));
        if (item == null) return;
        var slot = new List<(string, object)>();
        string text, countText = "";
        int icon = IconType;
        if ((flags & 1) != 0)
        {
            int have = ing.Tag != 0 ? CountByTag(ing.Tag) : CountById(id);
            text = CountText(have, mul * ing.Count);
            icon = CountedIconType;
            slot.Add(("itemRequireCount", ing.Count));
            slot.Add(("itemCurrentCount", have));
        }
        else
        {
            countText = (ing.Count * mul).ToString(CultureInfo.InvariantCulture);
            text = ColoredName(item);
            item.SetCountClamped(ing.Count * mul);
        }
        string bind = AddInfoSlot(item, (flags & 2) != 0 ? ShownFlags : 0, icon, countText);
        slot.Add(("binding", bind));
        slot.Add(("name", text));
        obj.Add((key, Host.Obj(slot.ToArray())));
    }

    /// <summary>CreateItemInfoSlot (FUN_141415560) under "{type}_info_{n}", kept in m_infoKeys.</summary>
    string AddInfoSlot(Item item, int flags, int icon, string countText)
    {
        string bind = $"{TypeName}_info_{infoKeys.Count}";
        Model.ItemSlots[bind] = new ItemInfoSlot(bind, item, 0, icon, flags) { CountText = countText };
        infoKeys.Add(bind);
        return bind;
    }

    /// <summary>CItem::FUN_140528160: the item's name in its rarity's colour.</summary>
    string ColoredName(Item item) => $"<FONT color='#{Model.Tables.Items.TextColor(item.Rarity):x}'>{Tip.Name(item)}</FONT>";

    /// <summary>The drag slot names in their order (m_dragKeys).</summary>
    public IReadOnlyList<string> DragSlots => dragOrder;
    /// <summary>The info slot names in their order (m_infoKeys).</summary>
    public IReadOnlyList<string> InfoSlots => infoKeys;

    // ---- the debug buttons ------------------------------------------------------------------------------------------

    /// <summary>
    /// BindDebugButtons (@0x140f55d10): only in debug mode, with the row and its ingredients (the server's for an upgrade row,
    /// else the row's require): the status listener on; m_scroll's m_debugAddMax and m_debugAdd10 shown, their clicks the
    /// fills (FUN_140f55b90 count 0, FUN_140f55c50 count 10: ItemExchangeScroll u8 3 at build level 0x32 or more).
    /// </summary>
    void BindDebugButtons()
    {
        if (!DebugMode() || Row == null) return;
        if (Row.Type == ItemExchangeScroll.TypeUpgrade ? Ingredients is not { Count: > 0 } : Row.Require.Count == 0) return;
        StatusRegistered = true;
        if (Host?.Entity == null || ScrollClip is not { } scroll) return;
        BindDebug(scroll, "m_debugAddMax", 0);
        BindDebug(scroll, "m_debugAdd10", 10);
    }

    void BindDebug(object scroll, string name, int count)
    {
        if (Host.Child(name, scroll) is not { } b) return;
        Host.Set(b, "visible", true);
        Func<object[], object> f = _ => { Host.RT.Guard("exchange debug fill", () => DebugFill(count)); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
    }

    /// <summary>FUN_140f55b90 / FUN_140f55c50: the fill request at build level 0x32 or more.</summary>
    public void DebugFill(int count)
    {
        if (BuildLevel() < DebugLevel) return;
        Send(new ItemExchangeFillRequest(ScrollUid, TargetUid, count));
    }

    // ---- the drag slot (ItemExchangeSlot) -------------------------------------------------------------------------

    bool SlotUse(object[] args)
    {
        if (args.Length < 1 || args[0] is not string slot || !IsDragSlot(slot)) return false;
        int button = args.Length > 1 ? InventoryController.ArgInt(args[1]) : 0;
        if (button == 0) { if (!ShiftHeld()) Host.Push(slot); }
        else if (button == 1) ClearSlot(slot);
        return true;
    }

    /// <summary>ItemExchangeSlot::vfunc_14 / vfunc_17 (@0x140b6c970): the slot's item cleared, the window's setData again
    /// (FUN_140f52c80), the slot pushed.</summary>
    public void ClearSlot(string slot)
    {
        if (!dragKeys.TryGetValue(slot, out var s)) return;
        dragKeys[slot] = (s.Target, null);
        SetData();
        Host?.Push(slot);
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => Array.Empty<string>();

    /// <summary>ItemExchangeSlot::vfunc_8 (@0x140b6cce0): the slot of its item (ASSlot flags 1).</summary>
    public override object GetBinding(string name)
    {
        if (!dragKeys.TryGetValue(name, out var s)) return base.GetBinding(name);
        if (s.Item == null || Model == null || !Model.HasLocalPlayer) return null;
        var slot = new List<(string, object)>();
        return ItemSlot.Build(slot, s.Item, Model.HasLocalPlayer, SlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(slot.ToArray()) : null;
    }

    /// <summary>ItemExchangeSlot::vfunc_0 (@0x140b6cbc0): ASTooltip(pc, 0x20, 2) of its item.</summary>
    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (!dragKeys.TryGetValue(name, out var s)) return base.GetSlotTooltip(name);
        if (Model == null || !Model.HasLocalPlayer || s.Item == null) return new AsTooltip();
        var tip = new ItemTooltip(Model, TipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(s.Item) ? tip.Data : new AsTooltip();
    }

    public bool IsDragSlot(string name) => name != null && dragKeys.ContainsKey(name);
    public void RefreshSlot(string name) { if (IsDragSlot(name)) Host?.Push(name); }
    public void SlotDragStarted(string name) { }
    public bool ScrollSlotDroppedOnBag(string source)
    {
        if (!IsDragSlot(source)) return false;
        ClearSlot(source);
        return true;
    }

    public void SlotDropUnresolved(string name) => RefreshSlot(name);

    /// <summary>ItemExchangeSlot::vfunc_18 (@0x140b6c9e0): an inventory slot's held item sends ItemExchangeScroll u8 0 with the
    /// slot's scroll and the item; the source pushed.</summary>
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        if (dragKeys.TryGetValue(name, out var s) && sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid
            && FindItem(uid) is { } item)
            Send(new ItemExchangeTargetRequest(s.Target, item.Uid));
        sourceOwner?.RefreshSlot(source);
    }
}
