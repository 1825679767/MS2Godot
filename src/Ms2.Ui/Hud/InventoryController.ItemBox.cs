using Ms2.Quest;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The item box use handlers of RegisterItemUseFuncs (unit_140d1ae30_itemfunctiondispatch.cpp): OpenItemBox @0x140d259d0,
/// its confirm and currency-capacity boxes (UseItemCheckCapacity @0x140d1c550, OpenItemBoxSingle @0x140d1d060, 7-day
/// "do not ask again" timers m_n10Time / m_n18Time), OpenItemBoxContents, BlueprintImport @0x140d1f6d0, and SelectItemBox
/// @0x140d22430. Nothing is sent or used up here before the server answers: the plain use goes through
/// <see cref="RequestUseItem"/>, the multi open to the window of <see cref="OpenMultiBox"/>.
/// The shut down drop box list (CGameEventValueManager::ShutdownDropBox) only gates the drop table's box lists, not this use path:
/// it is the note of <see cref="Ms2.Ui.Items.IndividualDropTable"/> (itemdroptable.cpp:1094, :1174, :1214, :1247, :1298, :1431 and :1664 are its only readers).
/// </summary>
public sealed partial class InventoryController
{
    /// <summary>The tags of the three confirm boxes (their callbacks are OnOpenItemBoxConfirm / Capacity / Multi).</summary>
    public const string OpenBoxKey = "s_msg_item_open_item_box", OpenBoxMultiKey = "s_msg_item_open_item_box_multi",
        OpenBoxMultiNoCountKey = "s_msg_item_open_item_box_multi_no_having_count", OpenBoxMultiOpenMsgKey = "s_msg_item_open_item_box_multiopen_msg",
        OpenBoxMultiOpenTitleKey = "s_msg_item_open_item_box_multiopen_title", OpenBoxMultiOpenOkKey = "s_msg_item_open_item_box_multiopen_ok",
        CancelWordKey = "s_word_cancel",
        GenderWarningSound = "system_notice_error_warningGender",   // s_warningGender (inventory.cpp:224)
        ClassWarningSound = "system_notice_error_warningClass",     // s_warningClass (inventory.cpp:223)
        LevelWarningSound = "system_notice_error_warningLevel",     // s_warningLevel (inventory.cpp:225)
        BagWarningSound = "system_notice_error_warningBag";         // s_warningBag (inventory.cpp:219, invenslot.cpp:1182)

    /// <summary>CContentShutdown content 0x6e (<see cref="OpenBoxShutdownContent"/>) is shut down: OpenItemBoxContents sends the plain use
    /// without the count box (itemfunctiondispatch.cpp:694-698). Default: not shut down.</summary>
    public Func<bool> OpenBoxShutdown = () => false;
    public const int OpenBoxShutdownContent = 0x6e;

    /// <summary>FUN_140c3f9d0 (the multi open window): item id, rarity (the request's slot), the arguments, the count.</summary>
    public Action<int, int, string, int> OpenMultiBox;
    /// <summary>SelectItemBox's GetItemUseDialog / open (0x4eff): the item whose box is picked from.</summary>
    public Action<Item> OpenSelectBox;
    /// <summary>The select dialog is already open (SelectItemBox returns 1 without opening).</summary>
    public Func<bool> SelectBoxOpen = () => false;
    public event Action<string> WarningSound;

    /// <summary>Bag count of an item id (FUN_140a5f180(id, 0), <see cref="InventoryCount.ById(InventoryView, ItemDataTable, int, int)"/>):
    /// the items the character cannot use (PC::CanUseItem: expired, bound to another character) do not count.</summary>
    public int BagCountOf(int itemId) => BagCountOf(View, Model?.Tables.Items, itemId);

    // The bag reads below also have static forms over a bag view: the client reads its one Unk_Inventory, which a dialog
    // reaches whether the inventory window was opened or not (the HUD's bag accessor passes the session's bag).

    /// <summary><see cref="BagCountOf(int)"/> over a bag view; 0 without one, or for an id without data.</summary>
    public static int BagCountOf(InventoryView view, ItemDataTable table, int itemId) => InventoryCount.ById(view, table, itemId, 0);

    /// <summary>Unk_Inventory::FindItemByUid over a bag view: the bag item of the uid, null for none or without a bag or item table.</summary>
    public static Item FindItem(InventoryView view, ItemDataTable table, long uid) =>
        view?.FindByUid(uid) is { } e && table != null ? ToItem(e, table) : null;

    /// <summary>Unk_Inventory::FUN_140a5e2e0(id): the bag's first item of the id the character can use (PC::CanUseItem), null when
    /// it holds none.</summary>
    public Item FindFirstById(int itemId) => FindFirstById(View, Model?.Tables.Items, itemId);

    /// <summary><see cref="FindFirstById(int)"/> over a bag view.</summary>
    public static Item FindFirstById(InventoryView view, ItemDataTable table, int itemId) =>
        InventoryCount.FirstById(view, table, itemId) is { } e ? ToItem(e, table) : null;

    /// <summary>Unk_Inventory::GetItemUidsInCategory (@0x140a609a0, inventory.cpp:998) then FindItemByUid: the items of the
    /// category's slots in slot order; none for a category outside 0..14 (and the extended dialect's
    /// instrument and score tabs, <see cref="ItemBook.IsCategory"/>).</summary>
    public IEnumerable<Item> CategoryItems(int category) => CategoryItems(View, Model?.Tables.Items, category);

    /// <summary><see cref="CategoryItems(int)"/> over a bag view (the client's one Unk_Inventory, the window open or not).</summary>
    public static IEnumerable<Item> CategoryItems(InventoryView view, ItemDataTable table, int category)
    {
        if (!ItemBook.IsCategory(category) || view == null || table == null) yield break;
        foreach (var c in view.Cells(category))
            if (!c.Empty && view.FindByUid(c.Uid) is { } e && ToItem(e, table) is { } item) yield return item;
    }

    /// <summary>Unk_Inventory::FUN_140a5f7b0(tag, 0) (inventory.cpp:835, GetItemCountByTag): the count of every bag item whose data
    /// has the string tag and that the character can use (PC::CanUseItem); 0 for tag 0.</summary>
    public int BagCountOfTag(int tag) => BagCountOfTag(View, Model?.Tables.Items, tag);

    /// <summary><see cref="BagCountOfTag(int)"/> over a bag view.</summary>
    public static int BagCountOfTag(InventoryView view, ItemDataTable table, int tag) => InventoryCount.ByTag(view, table, tag, 0);

    /// <summary>Unk_Inventory::FindItemByTag (@0x140a5e040, inventory.cpp:630): the bag items whose data has the tag and that the
    /// character can use (PC::CanUseItem), sorted by FUN_140a5c650 (an item with an expiry time before one without, then the
    /// earlier expiry), the first; null for tag 0 or none (<see cref="InventoryCount.FirstByTag(InventoryView, ItemDataTable, int)"/>).</summary>
    public Item FindFirstByTag(int tag) => FindFirstByTag(View, Model?.Tables.Items, tag);

    /// <summary><see cref="FindFirstByTag(int)"/> over a bag view.</summary>
    public static Item FindFirstByTag(InventoryView view, ItemDataTable table, int tag) =>
        InventoryCount.FirstByTag(view, table, tag) is { } e ? ToItem(e, table) : null;

    int BagCount(int itemId) => BagCountOf(itemId);

    int BagCountSameRarity(Item item) => BagCountSameRarity(View, Model?.Tables.Items, item);

    /// <summary>FUN_140a5f410 (@0x140a5f410, inventory.cpp:806): the count of the same id and rarity as the reference item; 0 when the
    /// reference fails PC::CanUseItem (:823, checked on the reference, not on each bag item). A bag item of the id and rarity counts only
    /// when its FUN_140529640 (CItem m_dc, the gacha dismantle id) equals the reference's (:824), and each match adds the reference's own
    /// count (vfunc_4, item.cpp:789), not the bag item's.</summary>
    public static int BagCountSameRarity(InventoryView view, ItemDataTable table, Item item)
    {
        if (view == null || item == null) return 0;
        if (item.Record != null && !InventoryCount.CanUse(view, item.Record, table)) return 0;
        int gacha = item.Record?.GachaDismantleId ?? 0, perMatch = (int)item.Count, n = 0;
        foreach (var c in view.Cells(view.TabOfItem(item.ItemId)))
            if (!c.Empty && c.ItemId == item.ItemId && view.FindByUid(c.Uid) is { } o && o.Rarity == item.Rarity && o.GachaDismantleId == gacha) n += perMatch;
        return n;
    }

    string ItemName(Item item) => new ItemTooltip(Model, 0).Name(item);

    /// <summary>
    /// OpenItemBox(spItem, pc) @0x140d259d0: a gender the item does not allow plays s_warningGender with box 0x2d
    /// (FUN_140d73bc0, a message box of the common string), nothing
    /// sent; nCount is arg 4 (default 1) only past 4 arguments; more than the bag holds shows
    /// s_msg_item_open_item_box_multi_no_having_count (have, count); else <see cref="OpenItemBoxAsk"/>.
    /// </summary>
    internal bool OpenItemBox(Item item)
    {
        var d = item.Data;
        var record = Wearer?.Invoke();
        if (record != null && !d.IsGenderAllowed(record.Gender))
        {
            WarningSound?.Invoke(GenderWarningSound);
            ShowBox(MessageBoxQueue.Create(0, Model.Tables.Common(0x2d), null, ""));
            return false;
        }
        int nCount = d.FunctionArgs.Count > 4 ? d.FunctionArgInt(4, 1) : 1;
        int have = BagCount(item.ItemId);
        if (nCount > have)
        {
            ShowBox(MessageBoxQueue.Create(0, ClientFormat.Format(Model.Tables.Common(OpenBoxMultiNoCountKey) ?? "", have, nCount), null, ""));
            return false;
        }
        OpenItemBoxAsk(item, nCount);
        return true;
    }

    /// <summary>The character option "etc" 7-day "do not ask again" timestamps: m_n10Time (open box confirm,
    /// itemfunctiondispatch.cpp:635, :742) and m_n18Time (currency overflow confirm, :672, :758). Null/0 always asks.</summary>
    public Func<long> DontAskOpenBoxTime = () => 0;
    public Action<long> SaveDontAskOpenBoxTime;
    public Func<long> DontAskCurrencyOverflowTime = () => 0;
    public Action<long> SaveDontAskCurrencyOverflowTime;

    /// <summary>UIItemBlueprintCreateDialog UI class id (0x4f7b, itemfunctiondispatch.cpp:999).</summary>
    public const int BlueprintCreateDialogId = 0x4f7b;
    /// <summary>BlueprintImport @0x140d1f6d0 (itemfunctiondispatch.cpp:999): opens UIItemBlueprintCreateDialog(0x4f7b)->OpenForItem(uid)
    /// when a blueprint has ugc uid 0 and is not in the rename state (FUN_1406321d0 == 0).</summary>
    public Action<long> OpenBlueprintCreate;

    /// <summary>IsBoxNotAgainChecked (@0x140d1c470, itemfunctiondispatch.cpp:544): splits ClickedTag ("&lt;button&gt;,&lt;checked&gt;")
    /// on ',' and parses the second field as a boolean ("true" / "1").</summary>
    public static bool IsBoxNotAgainChecked(MessageBoxData box)
    {
        if (string.IsNullOrEmpty(box?.ClickedTag)) return false;
        int comma = box.ClickedTag.IndexOf(',');
        if (comma < 0) return false;
        string second = box.ClickedTag[(comma + 1)..].Trim();
        return second.Equals("true", StringComparison.OrdinalIgnoreCase) || second == "1";
    }

    /// <summary>IsOlderThanDays (@0x14086bcf0, timeutil.cpp:541): time + days * 86400 &lt; now. A never-set timestamp (0)
    /// always counts as older (matches real Unix server times where 0 + 7*86400 &lt; now).</summary>
    public static bool IsOlderThanDays(long lastTime, long now, int days) =>
        lastTime <= 0 || lastTime + days * 86400L < now;

    /// <summary>
    /// UseItemCheckCapacity (@0x140d1c550, itemfunctiondispatch.cpp:554-598): resolves the box's drop items (OpenItemBox
    /// arg 0, OpenItemBoxWithKey arg 5) for the local player's gender and job, and checks whether any currency-tab drop
    /// (TokenCurrency.PayTypeOfItem != 0x11, in TokenCaps, != 0x10) would exceed its cap (max(min, max) + amount &gt; cap).
    /// Returns true with the overflowing currency item's name and overflow amount.
    /// </summary>
    public bool UseItemCheckCapacity(Item item, out string itemName, out long overflow)
    {
        itemName = "";
        overflow = 0;
        if (item?.Data == null || Model == null) return false;
        var d = item.Data;
        int boxId = d.FunctionName == "OpenItemBox" ? d.OpenItemBoxId
            : d.FunctionName == "OpenItemBoxWithKey" ? d.FunctionArgInt(5, 0) : 0;
        if (boxId == 0) return false;
        var record = Wearer?.Invoke();
        int gender = record?.Gender ?? 0;
        int job = record?.JobGroup ?? 0;
        var drops = new List<ItemDropEntry>();
        Model.Tables.IndividualDrops.GetBoxItems(Model.Tables.Items, boxId, job, gender, false, drops);
        for (int i = 0; i < drops.Count; i++)
        {
            var entry = drops[i];
            if (Model.Tables.Items.Get(entry.ItemId) == null) continue;
            int tab = TokenCurrency.PayTypeOfItem(entry.ItemId);
            if (tab == 0x11 || tab == 0x10) continue;
            if (!Model.Tables.TokenCaps.TryGetValue(tab, out long cap)) continue;
            Model.Player.Tokens.TryGetValue(tab, out long amount);
            long count = Math.Max(1, Math.Max(entry.Count, entry.MaxCount));
            if (count + amount > cap)
            {
                overflow = count + amount - cap;
                itemName = Model.Tables.ItemName(entry.ItemId);
                return true;
            }
        }
        return false;
    }

    /// <summary>OpenItemBox(item, count) @0x140d1cbd0 (itemfunctiondispatch.cpp:633-663): skips the confirm box when
    /// DontAskOpenBoxTime (m_n10Time) was set within 7 days, going straight to <see cref="OpenItemBoxSingle"/>; else shows
    /// confirm box 0x1a (item entry, button preset 1, checkbox 0x29e unchecked) whose button 0 is OnOpenItemBoxConfirm.</summary>
    void OpenItemBoxAsk(Item item, int count)
    {
        if (!IsOlderThanDays(DontAskOpenBoxTime(), View.ServerTime(), 7))
        {
            OpenItemBoxSingle(item);
            return;
        }
        int have = BagCount(item.ItemId);
        // :645: the xml function form may name its own common string (notifyBox), the default is s_msg_item_open_item_box
        string key = item.Data.HasFunctionXmlKey("notifyBox") ? item.Data.FunctionXmlString("notifyBox") : OpenBoxKey;
        string text = Model.Tables.Common(key) ?? "";
        if (count > 1) text = ClientFormat.Format(Model.Tables.Common(OpenBoxMultiKey) ?? "", have, count);
        var box = MessageBoxQueue.Create(0x1a, text, null, "");
        box.Callback = (button, b) => OnOpenItemBoxConfirm(button, b);
        box.ItemUid = item.Uid;
        box.SetItemEntry(item, ItemName(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonPreset(1);
        box.SetCheckbox0(MessageBoxData.Common(0x29e), false);
        ShowBox(box);
    }

    /// <summary>OpenItemBoxSingle (@0x140d1d060, itemfunctiondispatch.cpp:667-689): warns with common string 0x2a7 when
    /// <see cref="UseItemCheckCapacity"/> detects a currency cap overflow and DontAskCurrencyOverflowTime (m_n18Time) is
    /// older than 7 days; otherwise proceeds to <see cref="OpenItemBoxContents"/>.</summary>
    void OpenItemBoxSingle(Item item)
    {
        if (UseItemCheckCapacity(item, out string tabName, out _) && IsOlderThanDays(DontAskCurrencyOverflowTime(), View.ServerTime(), 7))
        {
            string text = ClientFormat.Format(Model.Tables.Common(0x2a7) ?? "", tabName);
            var box = MessageBoxQueue.Create(0x1a, text, null, "");
            box.Callback = (button, b) => OnOpenItemBoxCapacity(button, b);
            box.ItemUid = item.Uid;
            box.SetItemEntry(item, ItemName(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            box.SetButtonPreset(2);
            box.SetCheckbox0(MessageBoxData.Common(0x29e), false);
            ShowBox(box);
            return;
        }
        OpenItemBoxContents(item, "");
    }

    /// <summary>OnOpenItemBoxConfirm (@0x140d1da90, itemfunctiondispatch.cpp:738-749): button 0 saves m_n10Time if
    /// "do not ask again" is checked, then finds the item and calls <see cref="OpenItemBoxSingle"/>.</summary>
    bool OnOpenItemBoxConfirm(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        if (IsBoxNotAgainChecked(box)) SaveDontAskOpenBoxTime?.Invoke(View.ServerTime());
        if (FindItem(box.ItemUid) is { } item) OpenItemBoxSingle(item);
        return true;
    }

    /// <summary>OnOpenItemBoxCapacity (@0x140d1db60, itemfunctiondispatch.cpp:753-764): button 0 saves m_n18Time if
    /// "do not ask again" is checked, then finds the item and calls <see cref="OpenItemBoxContents"/>.</summary>
    bool OnOpenItemBoxCapacity(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        if (IsBoxNotAgainChecked(box)) SaveDontAskCurrencyOverflowTime?.Invoke(View.ServerTime());
        if (FindItem(box.ItemUid) is { } item) OpenItemBoxContents(item, "");
        return true;
    }

    /// <summary>OpenItemBoxContents @0x140d1d3f0: nMultiOpen = arg 4 (default 1); the count of the same id and rarity clamped
    /// to 0..<see cref="GameTables.ItemBoxMultiOpenLimitCount"/>; with nMultiOpen 1 and more than one, box 0x29 asks how many (OnOpenItemBoxMulti);
    /// else the plain use with the arguments. The GMS2 client counts every box of the id, whatever the rarity (FUN_140a5f180), and
    /// its box starts at one, not at all of them.</summary>
    public void OpenItemBoxContents(Item item, string strArgs)
    {
        if (OpenBoxShutdown()) { RequestUseItem(item, strArgs ?? ""); return; }   // :694: content 0x6e shut down: no count box
        int multi = item.Data.FunctionArgInt(4, 1);
        bool global = item.Data.Gms2 != null;
        int count = Math.Clamp(global ? BagCount(item.ItemId) : BagCountSameRarity(item), 0, Model.Tables.ItemBoxMultiOpenLimitCount);
        if (!global && (uint)(item.Record?.GachaDismantleId ?? 0) > 0) count = 1;   // unit_140d1ae30_itemfunctiondispatch.cpp:700: a dismantle gacha item opens one at a time
        if (multi == 1 && count > 1)
        {
            var box = MessageBoxQueue.Create(0x29, Model.Tables.Common(OpenBoxMultiOpenMsgKey) ?? "", null, "");
            box.Title = Model.Tables.Common(OpenBoxMultiOpenTitleKey) ?? "";
            box.SetButtonLabels(Model.Tables.Common(OpenBoxMultiOpenOkKey) ?? "", Model.Tables.Common(CancelWordKey) ?? "", "");
            box.SetItemEntry(item, ItemName(item), 1, global ? 1 : count, count, -1, 1, Model.Tables.Items.TextColor);
            box.Args.Add(strArgs ?? "");
            box.ItemUid = item.Uid;
            box.Callback = (button, b) => OnOpenItemBoxMulti(button, b);
            box.EnterAllowed = false;      // FUN_141a024a0(0)
            ShowBox(box);
            return;
        }
        RequestUseItem(item, strArgs ?? "");
    }

    /// <summary>OnOpenItemBoxMulti @0x140d1dc60: button 0; the box's strArgs is its argument 0; the clicked tag is split at ','
    /// (at least two fields) and the second is the count (not below 0, at most the limit). More than one opens the window of
    /// <see cref="OpenMultiBox"/> unless one is open; else the plain use.</summary>
    bool OnOpenItemBoxMulti(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        string strArgs = box.Args.Count > 0 ? box.Args[0] : "";
        var fields = box.ClickedTag.Split(',');
        if (fields.Length < 2) return true;
        int count = Math.Clamp(MessageBoxData.WToI(fields[1]), 0, Model.Tables.ItemBoxMultiOpenLimitCount);
        if (FindItem(box.ItemUid) is not { } item) return true;
        if (count > 1) OpenMultiBox?.Invoke(item.ItemId, item.Rarity, strArgs, count);
        else RequestUseItem(item, strArgs);
        return true;
    }

    /// <summary>The answer of the blueprint open box: UIUGCCubeBillDialog::FUN_140ee8000 (<see cref="CubeBill.OnBlueprintOpenBox"/>), (answer, the box's item uid).
    /// Null while no bill dialog is wired: BlueprintImport then stays with <see cref="OwnUseFunctions"/>.</summary>
    public Func<int, long, bool> BlueprintOpenAnswer;
    public const string UseFunctionItemTag = "use_function_item", OpenBlueprintKey = "s_msg_item_open_blueprint";

    /// <summary>pUgc->m_nUgcUid of GetUgcInfo() (the look's id, uimeratmarketdialog.cpp:1764); null for an item with no ugc block (the client's GetUgcInfo() == 0).</summary>
    static long? BlueprintUgcUid(Item item) => item.Record?.Ugc?.Uid;

    /// <summary>BlueprintImport @0x140d1f6d0 (unit_140d1ae30_itemfunctiondispatch.cpp:982-1022), the blueprint with a ugc uid: box 0x11 with
    /// s_msg_item_open_blueprint and the item's name, the item uid and entry, yes / no 0x477 / 0x478, answered by FUN_140ee8000.
    /// A blueprint with ugc uid 0 whose look's state is 2 (CItemUgc::FUN_1406321d0 → CUgcItemLook::FUN_140893520, m_n60 == 2,
    /// ugcdef.cpp:1578) opens the item rename box (FUN_141405440, <see cref="OpenItemRename"/>); any other ugc uid 0 blueprint
    /// opens UIItemBlueprintCreateDialog 0x4f7b (<see cref="OpenBlueprintCreate"/>, OpenForItem @0x140c36fe0).
    /// The GetItemUseDialog(0x4f29) test is the bill dialog existing, which always holds here.</summary>
    internal bool BlueprintImport(Item item)
    {
        string name = new ItemTooltip(Model, 0).Name(item);
        var box = MessageBoxQueue.Create(0x11, Ms2.Quest.ClientFormat.Format(Model.Tables.Common(OpenBlueprintKey) ?? "", name), null, UseFunctionItemTag);
        box.ItemUid = item.Uid;
        box.SetItemEntry(item, name, 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonLabelIds(0x477, 0x478, 0);
        box.EnterAllowed = false;   // FUN_141a024a0(0) (itemfunctiondispatch.cpp:1015): Enter does not answer
        box.Callback = (answer, b) => BlueprintOpenAnswer(answer, b.ItemUid);
        ShowBox(box);
        return true;
    }

    public const string ChatEmoticonUseKey = "s_msg_chat_emoticon_item_use_description",
        ChatEmoticonEndDateKey = "s_msg_chat_emoticon_item_use_description_enddate",
        ChatEmoticonDurationKey = "s_msg_chat_emoticon_item_use_description_duration",
        ChatEmoticonWarningKey = "s_msg_chat_emoticon_item_use_description_warning";

    /// <summary>
    /// ChatEmoticonAdd @0x140d1fba0 (unit_140d1ae30_itemfunctiondispatch.cpp:1027-1064), a sticker pack item: the common
    /// string s_msg_chat_emoticon_item_use_description with the item's name (FUN_14028dfa0, FUN_140527b10); with an endDate
    /// in the function's xml values, that date ("%04d-%02d-%02d-%02d-%02d-%02d", FUN_14028e280: a bad date ends the use
    /// with 0, no box) as year, month, day, hour and minute in ..._enddate; else with a durationSec, its span
    /// (FormatTimeSpan, every part) in ..._duration; then ..._warning. Box 0x11 with tag use_function_item, the item uid, an
    /// item entry of the item's id and rarity (CMsgBoxData::SetItemById @0x141a020b0, count 0) and the yes / no labels
    /// 0x477 / 0x478, shown; its yes is the message box layer's use_function_item (<see cref="ConfirmUseFunctionItem"/>).
    /// </summary>
    internal bool ChatEmoticonAdd(Item item)
    {
        var t = Model.Tables;
        var d = item.Data;
        string text = ClientFormat.Format(t.Common(ChatEmoticonUseKey) ?? "", new ItemTooltip(Model, 0).Name(item));
        if (d.HasFunctionXmlKey("endDate"))
        {
            if (ParseDate(d.FunctionXmlString("endDate")) is not { } end) return false;
            text += ClientFormat.Format(t.Common(ChatEmoticonEndDateKey) ?? "", end.Year, end.Month, end.Day, end.Hour, end.Minute);
        }
        else if (d.HasFunctionXmlKey("durationSec"))
        {
            long seconds = long.TryParse(d.FunctionXmlString("durationSec").Trim(), out long v) ? v : 0;
            text += ClientFormat.Format(t.Common(ChatEmoticonDurationKey) ?? "", BuffTooltip.FormatTimeSpan(t, seconds));
        }
        text += t.Common(ChatEmoticonWarningKey) ?? "";
        var box = MessageBoxQueue.Create(0x11, text, null, UseFunctionItemTag);
        box.ItemUid = item.Uid;
        if (Item.Create(t.Items, item.ItemId, item.Rarity) is { } shown)
            box.SetItemEntry(shown, new ItemTooltip(Model, 0).Name(shown), 1, 0, -1, -1, 1, t.Items.TextColor);
        box.SetButtonLabelIds(0x477, 0x478, 0);
        ShowBox(box);
        return true;
    }

    /// <summary>FUN_14028e280 @0x14028e280 (commonutil.cpp:922-938) with "%04d-%02d-%02d-%02d-%02d-%02d": sscanf's six fields
    /// (each at most that many digits after optional blanks and a sign; the dashes must match; a field not read stays 0);
    /// null unless year &gt;= 1900, month 1-12, day 1-31, hour 0-23, minute and second 0-59. CMsTime's mktime carries a day
    /// past the month's end into the next month.</summary>
    public static DateTime? ParseDate(string text)
    {
        var f = new int[6];
        int[] width = { 4, 2, 2, 2, 2, 2 };
        int pos = 0;
        for (int i = 0; i < 6; i++)
        {
            if (i > 0) { if (pos >= text.Length || text[pos] != '-') break; pos++; }
            while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
            int start = pos, sign = 1, n = 0, digits = 0;
            if (pos < text.Length && (text[pos] == '-' || text[pos] == '+')) { if (text[pos] == '-') sign = -1; pos++; }
            while (pos < text.Length && pos - start < width[i] && text[pos] is >= '0' and <= '9') { n = n * 10 + (text[pos] - '0'); pos++; digits++; }
            if (digits == 0) break;
            f[i] = sign * n;
        }
        if (f[0] < 1900 || f[1] < 1 || f[1] > 12 || f[2] < 1 || f[2] > 31 || f[3] < 0 || f[3] > 23 || f[4] < 0 || f[4] > 59
            || f[5] < 0 || f[5] > 59) return null;
        return new DateTime(f[0], f[1], 1, f[3], f[4], f[5]).AddDays(f[2] - 1);
    }

    /// <summary>UIMessageBox::FUN_1419fc810 @0x1419fc810 (uimessagebox.cpp:1527-1567), use_function_item's yes without the
    /// ask argument: FindItemByUid of the box's item uid, then FUN_140a63880(item, "") (<see cref="RequestUseItem"/>);
    /// nothing when the bag no longer has it.</summary>
    public void ConfirmUseFunctionItem(long uid)
    {
        if (Model == null || View?.FindByUid(uid) is not { } e) return;
        if (ToItem(e, Model.Tables.Items) is { } item) RequestUseItem(item, "");
    }

    /// <summary>UIMessageBox::FUN_1419fc810 @0x1419fc810 (uimessagebox.cpp:1536-1558): when a use_function_item box has
    /// arg 0 != 0, opens the type 0x1a currency overflow confirmation box (common string 0x2a7, tag "currency_overflow_ask",
    /// button preset 2, checkbox 0x29e unchecked).</summary>
    public void ShowCurrencyOverflowAsk(long uid, string currencyName)
    {
        if (Model == null || View?.FindByUid(uid) is not { } e) return;
        if (ToItem(e, Model.Tables.Items) is not { } item) return;
        string text = ClientFormat.Format(Model.Tables.Common(0x2a7) ?? "", currencyName ?? "");
        var box = MessageBoxQueue.Create(0x1a, text, null, MessageBoxController.CurrencyOverflowAskTag);
        box.ItemUid = item.Uid;
        box.SetItemEntry(item, ItemName(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonPreset(2);
        box.SetCheckbox0(MessageBoxData.Common(0x29e), false);
        ShowBox(box);
    }

    /// <summary>SelectItemBox @0x140d22430: the dialog of the item (nothing when it is open).</summary>
    internal bool SelectItemBox(Item item)
    {
        if (SelectBoxOpen()) return true;
        OpenSelectBox?.Invoke(item);
        return true;
    }
}
