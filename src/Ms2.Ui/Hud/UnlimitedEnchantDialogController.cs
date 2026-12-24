using System.Globalization;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Quest;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Items;
using Ms2.Ui.Shop;

namespace Ms2.Ui.Hud;

/// <summary>
/// The unlimited enchant window, UIUnlimitedEnchantDialog (uiunlimitedenchantdialog.cpp, UI id 0x4f97, type name
/// "UnlimitedEnchantDialog"). The item bag holds the items that can take an unlimited enchant (<see cref="CheckItem"/>); a pick
/// ("OnSelect", or "OnRetry") asks the server for the preview (LimitBreak mode 0), which shows the item as it would be, its
/// ingredients and the fee; "OnEnchant" sends mode 1, and the answer reads the new item into the held one and refreshes the bag.
/// </summary>
public sealed class UnlimitedEnchantDialogController : UiController
{
    public override string Movie => "uiunlimitedenchantdialog";
    protected override bool TweenEnabled => true;   // UIUnlimitedEnchantDialog ctor: SetTweenEnabled(1) (uiunlimitedenchantdialog.cpp:120)
    /// <summary>The ctor's m_2c = 0x1b.</summary>
    public override int LoadLayer => CommonDepth.CinematicDialog;
    protected override string EntityMethod => "alignment";
    public override string TypeName => Name;
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiunlimitedenchantdialog.cpp:119)

    /// <summary>GetTypeName (@0x140fb5de0).</summary>
    public const string Name = "UnlimitedEnchantDialog";
    public const int UiId = 0x4f97;
    /// <summary>CreateItemSlotBag's bag name (the type name).</summary>
    public const string Bag = Name;
    /// <summary>The bag's icon type and flags (CreateItemSlotBag 0x535, 8); the binder drops 0x10 from the icon type.</summary>
    public const int IconType = 0x535, Flags = 8, BinderIconType = IconType & ~0x10;
    /// <summary>The fee per missing unit of a tag 0x60 ingredient (FUN_140fb6310).</summary>
    public const int FeePerUnit = 1000, MesoTag = 0x60;

    /// <summary>CheckItem's answers (Unk_UnlimitedEnchantError): 0 fine, 1 not an item that takes it, 5 at the max grade; the
    /// server's errors 2 (ingredients), 3 (mesos) and 4 (system) share the notice switch.</summary>
    public const int Ok = 0, InvalidItem = 1, LackIngredient = 2, LackMeso = 3, SystemError = 4, MaxGrade = 5;

    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY and GetIllustGlobalX (vfunc_43): -1 without the talk window.</summary>
    public Func<int> LowerCutGlobalY = () => -1, IllustGlobalX = () => -1;
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_1419be700: the inventory's item of the uid, else the worn one.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>GetItemUidsInCategory(0) and CollectShownItemsInLayer(list, 0).</summary>
    public Func<int, IEnumerable<Item>> BagItems = _ => Array.Empty<Item>();
    public Func<IEnumerable<Item>> WornItems = () => Array.Empty<Item>();
    /// <summary>GetItemCountByTag(tag, 0).</summary>
    public Func<int, int> CountByTag = _ => 0;
    /// <summary>The server's protocol, for the item bodies.</summary>
    public ProtocolProfile Profile = ProtocolProfile.Kms2525;
    /// <summary>The client reads the result into the shared CItem; here the held item's record is replaced.</summary>
    public Action<Item> Store = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public event Action<string> NoticeText;
    /// <summary>The inventory's AddFlags(7) (the inventory dialog 0x4e2d redraws).</summary>
    public event Action InventoryRefresh;
    /// <summary>vfunc_67's UITalkManager::SendNpcTalkMode0 (the talk the open began ends).</summary>
    public event Action TalkEnd;

    readonly List<Item> items = new();                 // m_items
    readonly List<string> bagSlots = new();
    ItemSlotBinder binder;                             // m_binder
    bool closing;

    /// <summary>The last preview: the target, the made item, and the fee.</summary>
    public Item Target { get; private set; }
    public Item Preview { get; private set; }
    public long Fee { get; private set; }
    /// <summary>The items of the bag (m_items).</summary>
    public IReadOnlyList<Item> Items => items;

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    static long ParseUid(object a) => unchecked((long)Ms2.Formats.World.ReservedWords.ParseUInt64(a?.ToString() ?? ""));
    object ItemBag => Host?.Entity == null ? null : Host.Child("m_itemBag");

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>OnLoadComplete (@0x140fb5ee0): UIDialog's, then the bag.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        binder = new ItemSlotBinder(Model, Name) { IconType = BinderIconType, Flags = Flags };
        FillItemBag();
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    void PickFirst()
    {
        if (FirstItem == 0 || Host?.Entity == null || closing) return;
        long uid = FirstItem;
        FirstItem = 0;
        // a row that gets selected asks by itself ("OnSelect")
        if (items.Exists(i => i?.Uid == uid)) Reselect(uid); else SendLimitBreak(0, uid);
    }

    /// <summary>vfunc_67 (@0x140fb5e50): the bag destroyed, UIDialog's close, then SendNpcTalkMode0.</summary>
    public override void Close()
    {
        if (closing) return;
        closing = true;
        DestroyBag();
        binder?.Clear();
        items.Clear();
        Target = Preview = null;
        base.Close();
        TalkEnd?.Invoke();
    }

    // ---- the bag ----------------------------------------------------------------------------------------------------

    /// <summary>FillItemBag (@0x140fb6ed0): the category 0 items, then the shown worn items of layer 0, that
    /// <see cref="CheckItem"/> passes, as the bag (CreateItemSlotBag 0x535, 8); the list unselected, cleaned up, given the bag id
    /// and redrawn.</summary>
    public void FillItemBag()
    {
        if (Model == null || closing) return;
        items.Clear();
        foreach (var i in BagItems(0)) if (i != null && CheckItem(i) == Ok) items.Add(i);
        if (Profile?.IsGms2 != true)   // the GMS2 window (@0x1408a0640) lists the inventory only
            foreach (var i in WornItems()) if (i != null && CheckItem(i) == Ok) items.Add(i);
        DestroyBag();
        for (int i = 0; i < items.Count; i++)
        {
            string name = Bag + "." + i.ToString(CultureInfo.InvariantCulture);
            Model.ItemSlots[name] = new ItemInfoSlot(name, items[i], i, IconType, Flags);
            bagSlots.Add(name);
        }
        if (ItemBag is not { } bag) return;
        Host.Set(bag, "selectedIndex", -1);
        if (Host.Get(bag, "dataProvider") is { } dp && !Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");   // FUN_1422dd1d0
        Host.Set(bag, "bagId", Bag);
        Host.Invoke(bag, "invalidate");                                                                  // vfunc_24(true)
        Host.Invoke(bag, "validateNow");
    }

    void DestroyBag()
    {
        if (Model != null) foreach (var n in bagSlots) Model.UnregisterItemSlot(n);
        bagSlots.Clear();
    }

    /// <summary>FUN_140fb7690: the bag's "update", unselected and redrawn, then the row of <paramref name="uid"/> selected.</summary>
    void Reselect(long uid)
    {
        int selected = -1;
        for (int i = 0; i < items.Count; i++) if (items[i] != null && items[i].Uid == uid) selected = i;
        if (ItemBag is not { } bag) return;
        Host.Invoke(bag, "update");
        Host.Set(bag, "selectedIndex", -1);
        Host.Invoke(bag, "invalidate");
        Host.Invoke(bag, "validateNow");
        if (selected >= 0) Host.Set(bag, "selectedIndex", selected);
    }

    /// <summary>The bag slot of row <paramref name="index"/> holds the held item; a result read into it shows there too.</summary>
    void Rebind(Item item)
    {
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i]?.Uid != item.Uid) continue;
            items[i] = item;
            string name = Bag + "." + i.ToString(CultureInfo.InvariantCulture);
            if (Model.ItemSlots.ContainsKey(name)) Model.ItemSlots[name] = new ItemInfoSlot(name, item, i, IconType, Flags);
        }
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == Bag ? new List<string>(bagSlots) : Array.Empty<string>();

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item != null
            && (bagSlots.Contains(name) || name.StartsWith(Name + "_", StringComparison.Ordinal)))
        {
            var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(slot.Item) ? tip.Data : new AsTooltip();
        }
        return base.GetSlotTooltip(name);
    }

    // ---- checks and sends -------------------------------------------------------------------------------------------

    /// <summary>CheckItem (@0x140fb7870): no data or an UnlimitedEnchantMaxGrade of 0 is invalid; a plus level of 0 needs the
    /// enchant level at its slot's max grade (CItemEnchantLimitTable::IsMaxGrade); a plus level at the max grade is 5.</summary>
    public int CheckItem(Item item)
    {
        var d = item?.Data;
        if (d == null || d.UnlimitedEnchantMaxGrade == 0) return InvalidItem;
        int level = item.UnlimitedEnchantLevel;                                  // GetPlusLevel
        if (level == 0 && !Model.Tables.ItemOptions.IsMaxGrade(item)) return InvalidItem;
        if (level == d.UnlimitedEnchantMaxGrade) return MaxGrade;
        return Ok;
    }

    /// <summary>SendLimitBreakMode0 (@0x140fb7450) / SendLimitBreakMode1 (@0x140fb7570): a missing item does nothing, a failed
    /// check shows its notice, else LimitBreak of the mode and the item's uid.</summary>
    public void SendLimitBreak(byte mode, long uid)
    {
        var item = FindItem(uid);
        if (item == null) return;
        int error = CheckItem(item);
        if (error != Ok) { ShowError(error); return; }
        Send(new LimitBreakRequest(mode, item.Uid));
    }

    /// <summary>vfunc_28 (@0x140fb5f10): UIDialog's first, then "OnEnchant" (mode 1), "OnSelect" and "OnRetry" (mode 0), each
    /// with the uid text of its first argument.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (args.Length == 0) return false;
        switch (name.ToLowerInvariant())
        {
            case "onenchant": SendLimitBreak(1, ParseUid(args[0])); return true;
            case "onselect":
            case "onretry": SendLimitBreak(0, ParseUid(args[0])); return true;
        }
        return false;
    }

    /// <summary>FUN_140fb6c30: the error's system notice; 4 formats the code; others show nothing.</summary>
    public void ShowError(int error)
    {
        string text = error switch
        {
            InvalidItem => T("s_unlimited_enchant_err_invalid_item"),
            LackIngredient => T("s_unlimited_enchant_err_lack_ingredient"),
            LackMeso => T("s_unlimited_enchant_err_lack_meso"),
            MaxGrade => T("s_unlimited_enchant_err_max_unlimited_grade"),
            SystemError => Fmt("s_unlimited_enchant_err_system", error),
            _ => null,
        };
        if (text != null) NoticeText?.Invoke(text);
    }

    // ---- the answers ------------------------------------------------------------------------------------------------

    /// <summary>OnLimitBreak's modes (@0x14173f1a0): 0 the preview, 1 the result, 2 the error. <paramref name="r"/> sits on the item
    /// body of modes 0 and 1.</summary>
    public void OnPacket(LimitBreakPacket p, ByteReader r)
    {
        if (Host?.Entity == null || closing) return;
        switch (p.Mode)
        {
            case LimitBreakPacket.Preview: OnPreview(p, r); break;
            case LimitBreakPacket.Result: OnEnchantResult(p, r); break;
            case LimitBreakPacket.Error: ShowError(p.Code); break;
        }
    }

    /// <summary>
    /// FUN_140fb6310: the held target (none: nothing); a new item of its id and rarity read from the stream (unknown: nothing);
    /// the binder cleared; setData with both bindings and names, the ingredients (each a new item of its id, else its tag's item, at its rank and count
    /// with the have/need text of its tag) and the fee (the missing meso-tag units times 1000, s_itemenchant_fee; on GMS2 the packet's
    /// own price, s_unlimited_enchant_fee, @0x14089fce0).
    /// </summary>
    void OnPreview(LimitBreakPacket p, ByteReader r)
    {
        var target = FindItem(p.Uid);
        if (target == null) return;
        var table = Model.Tables.Items;
        if (Item.Create(table, target.ItemId, target.Rarity) == null) return;
        var result = InventoryController.ToItem(ItemReader.ReadItem(r, target.ItemId, target.Rarity, Profile), table);
        if (result == null) return;
        binder.Clear();
        var tip = new ItemTooltip(Model, 0);
        long fee = p.Fee ?? 0;
        var list = new List<object>();
        bool isGms2 = Profile?.IsGms2 == true;
        foreach (var ing in p.Ingredients)
        {
            int tag = ItemTags.FromWire(ing.Tag, isGms2);
            int have = CountByTag(tag);
            int id = ing.ItemId != 0 ? ing.ItemId : table.TagItemId(tag);      // CIngredientInfo::GetItemId
            var item = Item.Create(table, id, ItemTooltip.ItemRank(table, id));
            if (item != null)
            {
                item.Count = (uint)ing.Count;                                      // InitWithCount: the count as given
                list.Add(Host.Obj(("binding", binder.BindItem(item)), ("countText", CountText(have, ing.Count))));
            }
            if (!isGms2 && tag == MesoTag && ing.Count > have) fee = (long)(ing.Count - have) * FeePerUnit;
        }
        Target = target;
        Preview = result;
        Fee = fee;
        var data = Host.Obj(
            ("targetBinding", binder.BindItem(target)),
            ("resultBinding", binder.BindItem(result)),
            ("targetItemName", tip.Name(target)),
            ("resultItemName", tip.Name(result)),
            ("ingredient", list),
            ("fee", Fmt(isGms2 ? "s_unlimited_enchant_fee" : "s_itemenchant_fee", fee.ToString("N0", CultureInfo.InvariantCulture))));   // FUN_1409404f0
        Host.Invoke("setData", data);
    }

    /// <summary>GetIngredientCountText(have, need): s_common_cur_max_ingredient, or its _lack form when short.</summary>
    string CountText(int have, int need) =>
        Fmt(have < need ? "s_common_cur_max_ingredient_lack" : "s_common_cur_max_ingredient", have, need);

    /// <summary>OnEnchantResult (@0x140fb6b00): the held item (none: nothing) reads the new body; the movie's "onEnchant", the
    /// inventory's AddFlags(7), then the bag reselects the item (FUN_140fb7690).</summary>
    void OnEnchantResult(LimitBreakPacket p, ByteReader r)
    {
        var held = FindItem(p.Uid);
        if (held == null) return;
        Item updated = held;
        if (held.Record != null)
            updated = InventoryController.ToItem(ItemReader.ReadBodyCopy(r, held.Record, Profile), Model.Tables.Items) ?? held;
        Store(updated);
        Rebind(updated);
        Host.Invoke("onEnchant");
        InventoryRefresh?.Invoke();
        Reselect(p.Uid);
    }

    /// <summary>vfunc_43 @0x140fb61e0 (uiunlimitedenchantdialog.cpp:202-219): placed above the talk window's lower cut, beside its illustration
    /// (<see cref="TalkCinematicController.PlaceBesideTalk"/>).</summary>
    public override void Layout(double stageW, double stageH) =>
        TalkCinematicController.PlaceBesideTalk(Host, LowerCutGlobalY(), IllustGlobalX());
}
