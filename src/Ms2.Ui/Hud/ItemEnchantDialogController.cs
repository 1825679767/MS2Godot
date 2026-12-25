using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The item enchant window, UIItemEnchantDialog (client/ms2/uiitemenchantdialog.cpp, UI id 0x4e92, type name
/// "ItemEnchantDialog", movie uiitemenchantdialog). The state is <see cref="ItemEnchantBook"/>; this controller binds the two
/// item bags, writes the movie's setEnchantInfo / setEnchantResult objects from it, handles the movie's callbacks and runs the
/// confirm box chain (refund, enchanted ingredient, binding, protector, payback).
/// The debug buttons are shown and answered only in debug mode at admin level 0x32 and up; onForceEnchant is answered at 0x32.
/// </summary>
public sealed class ItemEnchantDialogController : UiController, IDragSlotOwner
{
    public override string Movie => "uiitemenchantdialog";
    /// <summary>The CommonDepth layer of the movie: its base UIItemModifyDialogBase's ctor sets m_2c to 0x1b (uiitemenchantdialog.cpp:332).</summary>
    public override int LoadLayer => CommonDepth.CinematicDialog;
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemEnchantDialog";
    /// <summary>vfunc_13 @0x1419bfc40 (uiitemenchantdialog.cpp:550) returns 0 without UIDialog's: Esc passes the dialog, and only
    /// the field Esc's CloseAllDialogs closes it.</summary>
    public override bool EscapeKey() => !IsClosed && Native?.StepBack() == true;
    /// <summary>UIItemEnchantDialog's ctor (@0x1419befc0, uiitemenchantdialog.cpp:431) and UIItemModifyDialogBase's (uiitemenchantdialog.cpp:329, @0x1419be860) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4e92;
    public const string Bag = "ItemEnchantDialog", EquipBag = "ItemEnchantDialog.equip";
    public const string SelectedSlot = "ItemEnchantDialog.selectedItem", ResultSlot = "ItemEnchantDialog.resultItem",
        EquipIngredientSlot = "ItemEnchantDialog.equip_ingredient", IngredientPrefix = "ItemEnchantDialog.ingredient.";
    /// <summary>BindItemSlot's ItemInfoSlot icon type (0x405, uiitemenchantdialog.cpp:1703) and tooltip flags (0x20).</summary>
    public const int SlotFlags = 0x405;
    /// <summary>ItemEnchantSlotBag::vfunc_16 (client/ms2/itemcustomizecontroller_2.cpp:170, @0x141414fd0): bag slot icon
    /// type (0x535, includes bit 0x100 for itemGUID required by EnchantAni::onSelectItem).</summary>
    public const int BagSlotFlags = 0x535;
    public const int ProtectorBoxType = 0x1a;
    /// <summary>The ingredient fee per missing unit of a tag 0x60 ingredient (s_itemenchant_fee).</summary>
    public const int FeePerUnit = 1000;

    public ItemEnchantBook Book;
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    public event Action<string> NoticeText;
    /// <summary>FUN_140d73ff0: the refund's OK box (mode 9, scenestategame.cpp:6180).</summary>
    public event Action<string> BoxText;
    public event Action Closed;
    /// <summary>The server time (the lock test of the equip bag).</summary>
    public Func<long> Now = () => 0;
    /// <summary>The items of an inventory category (0 = equip tab bag, 3), then the worn equips.</summary>
    public Func<int, IEnumerable<Item>> BagItems = _ => Array.Empty<Item>();
    public Func<IEnumerable<Item>> WornItems = () => Array.Empty<Item>();
    /// <summary>Unk_Inventory::GetItemCountByTag (inventory.cpp:835): the usable items whose stringTag is the tag; the ingredient rows count by it.</summary>
    public Func<int, int> CountByTag = _ => 0;
    /// <summary>The limit test of GetEnchantableItemUids (CItemEnchantLimitTable::FUN_14058e230, ItemOptionTables.InEnchantLimit);
    /// default: the book's CanEnchantItem. The lock and plus-level tests are the controller's.</summary>
    public Func<Item, bool> Enchantable;
    /// <summary>The feature value the movie's initData gets (feature 0x86).</summary>
    public Func<int> Feature86 = () => 0;
    /// <summary>The account's admin level (DAT_143ab2914, set by the account session state); the debug sends need 0x32.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>Whether the GMS2 region table is used in <see cref="ItemEnchantBook.ExpDivisor"/> (CItemEnchantUtil::GetEnchantRate, itemenchantutil.cpp:40).</summary>
    public bool IsGms2;
    /// <summary>The exp divisor (CItem::FUN_140528f90, item.cpp:2363) of the peachy gauge; null uses <see cref="ItemEnchantBook.ExpDivisor"/>.</summary>
    public Func<Item, int> ExpDivisor;
    /// <summary>The fail stack limit (Client::Constants EnchantFailStackUsingMaxCount, uiitemenchantdialog.cpp:1676); null reads the table (default 10).</summary>
    public Func<int> FailStackLimit;
    /// <summary>m_2b4: CGameRule::GetSaleEnchantRate() / 10000f + CEquipment::GetAbilityRate(0x41) (uiitemenchantdialog.cpp:992, :1819).</summary>
    public Func<float> SaleRate = () => 0f;
    /// <summary>CGameRule::FUN_14047e370(enchantLevel + 1) (uiitemenchantdialog.cpp:1918): the active EnchantRate event bonus percent for the target level.</summary>
    public Func<int, uint> EventRateBonus = _ => 0u;
    /// <summary>UpdateTalkState (@0x1419c19d0, uiitemenchantdialog.cpp:857-866): the dialog's result (1 success, 2 failure, 0
    /// none) for the own pc's StateTalk, after an ophelia enchant was asked and after its result was taken.</summary>
    public event Action<int> TalkBranch;
    /// <summary>PlaySystemSound(key, ""): Enchant_ItemChoice, Enchant_Progress, Enchant_SuccessEffect, Enchant_FailEffect.</summary>
    public event Action<string> PlaySystemSound;
    /// <summary>FindTalkCinematic(0x4e40): the NPC talk dialog the reward page, firework and vfunc_43 layout read; null when none.</summary>
    public Func<TalkCinematicController> Talk = () => null;
    /// <summary>Optional overrides for FindTalkCinematic(0x4e40)->GetLowerCutGlobalY and GetIllustGlobalX (defaults to <see cref="Talk"/>).</summary>
    public Func<int> LowerCutGlobalY;
    public Func<int> IllustGlobalX;

    /// <summary>The unit's sound keys (uiitemenchantdialog.cpp:81-84).</summary>
    public const string ItemChoiceSound = "Enchant_ItemChoice", ProgressSound = "Enchant_Progress",
        SuccessSound = "Enchant_SuccessEffect", FailSound = "Enchant_FailEffect";
    /// <summary>The reward page's title (GetStringCommon(0x956), uiitemenchantdialog.cpp:1954).</summary>
    public const int RewardTitleCommon = 0x956;

    bool closing;
    readonly HashSet<string> bound = new(StringComparer.Ordinal);
    /// <summary>The names of the two bags in the order they were filled: the movie lists the items in this order.</summary>
    readonly List<string> bagSlots = new(), equipBagSlots = new();
    readonly List<string> ingredientSlots = new();
    object bagChild, equipBagChild, ani;
    /// <summary>m_enchantAni: the clip that holds the bags, the debug buttons and the fill methods.</summary>
    object Ani => ani ??= Host.Child("m_enchantAni");

    /// <summary>The window drawn without its movie, null when the movie is the window.</summary>
    public IEnchantWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    public static string BagName(long uid) => Bag + "." + uid.ToString(CultureInfo.InvariantCulture);
    public static string EquipName(long uid) => EquipBag + "." + uid.ToString(CultureInfo.InvariantCulture);

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>UIItemModifyDialogBase::vfunc_43 (@0x1419be8e0, uiitemenchantdialog.cpp:336-352): placed above the talk
    /// window's lower cut at its illustration x - 0x50 (<see cref="TalkCinematicController.PlaceBesideTalk"/>); align 1
    /// (top centre) without the talk window.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (CoversStage) { Host.Align(Host.Entity, 5, 0, 0); return; }
        TalkCinematicController.PlaceBesideTalk(Host,
            LowerCutGlobalY?.Invoke() ?? Talk()?.GetLowerCutGlobalY() ?? -1,
            IllustGlobalX?.Invoke() ?? Talk()?.GetIllustGlobalX() ?? -1);
    }

    /// <summary>OnLoadComplete (@0x1419bf410): initData, the hidden debug buttons, mode 0, the enchantable bag, state 0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Book == null || Host?.Entity == null) return;
        Book.IsOpen = true;
        Book.Applied += OnApplied;
        Book.CloseRequested += OnCloseRequested;
        Book.Notice += OnNotice;
        Book.SlotReset += OnSlotReset;
        Book.Result += OnResult;
        Book.Reward += OnReward;
        if (Native != null) Native.Start(Book.Mode);
        else
        {
            Host.Invoke("initData", Book.Mode, Feature86());
            foreach (var n in new[] { "m_forceEnchant", "m_compareEnchant", "m_debugEnchantCount" })
                if (Host.Child(n, Ani) is { } c) Host.Set(c, "visible", false);
        }
        if (TakesOver) { TakeOver(); return; }
        Book.Load();
        BindEnchantable();
        PickFirst();
    }

    /// <summary>The window opens in the place of one that was drawn another way. The talk and what is asked, put in and paid go on: it
    /// shows what the book holds, and asks the server nothing.</summary>
    public bool TakesOver { get; init; }

    bool handsOver;

    /// <summary>Before the close, for the window that takes over: the book stays open, with a result nobody has seen to its end.</summary>
    public void HandOver() => handsOver = true;

    void TakeOver()
    {
        BindEnchantable();
        picked = Book.AskedFor;
        if (Selected is { } item && Book.Ready)
        {
            // after a result nothing is staged any more: the item is chosen once more, as the window's button would
            if (Book.Ended) { if (FirstItem == 0) FirstItem = item.Uid; }
            else
            {
                UpdateEnchantInfo();
                if (Native == null) ChooseShown(Host, Ani);
                BindIngredients();
                if (Book.State != 0) OnResult(Book.State == 1, item.Uid, item.EnchantLevel, Book.Shown?.Enchant?.Level ?? item.EnchantLevel);
            }
        }
        PickFirst();
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    void PickFirst()
    {
        if (FirstItem == 0 || Book == null || Host?.Entity == null || closing) return;
        long uid = FirstItem;
        FirstItem = 0;
        picked = uid;
        Step(Book.Select(uid));
    }

    long picked;    // the item given from outside, until its info is there

    /// <summary>The movie's part of a click in its list, for an item that came from outside and stands in the slot now: its tile alone is
    /// marked and the button is at "try". Without it the first press of the button only chooses the item once more. Also for the
    /// attribute window, which is the same movie.</summary>
    internal static void ChooseShown(UiHost host, object ani)
    {
        host.Invoke(ani, "resetBag");
        host.Invoke(ani, "setSelectSlot", host.Get(ani, "m_lastGUID"));
        host.Invoke(ani, "setStep", host.Get(ani, "step_try"));
    }

    public override void Close()
    {
        if (closing) return;
        closing = true;
        LeaveBook();
        ClearSlots();
        base.Close();
        bagChild = equipBagChild = ani = null;
        Closed?.Invoke();
    }

    bool leftBook;

    /// <summary>The window hears no more of the book, and none of its questions stays: at the close, or when its movie goes without one
    /// (another look takes over, the scene ends).</summary>
    void LeaveBook()
    {
        if (leftBook) return;
        leftBook = closing = true;
        if (Book != null)
        {
            Book.Applied -= OnApplied;
            Book.CloseRequested -= OnCloseRequested;
            Book.Notice -= OnNotice;
            Book.SlotReset -= OnSlotReset;
            Book.Result -= OnResult;
            Book.Reward -= OnReward;
            if (!handsOver)
            {
                Book.Restore();
                Book.IsOpen = false;
            }
        }
        CloseAskedBoxes();             // vfunc_67 (:490)
    }

    /// <summary>The movie is gone, by a close or without one: what the window follows is let go here.</summary>
    public event Action Gone;

    protected internal override void OnUnload()
    {
        LeaveBook();
        Gone?.Invoke();
    }

    void OnCloseRequested() => Close();

    void OnNotice(int id, int arg)
    {
        string text = NoticeOf(Model?.Tables, id, arg);
        if (text.Length > 0) (id == 0 ? BoxText : NoticeText)?.Invoke(text);
    }

    /// <summary>The text of a book notice: id 0 is the refund's box (FUN_140d73ff0), the others a system notice.</summary>
    public static string NoticeOf(GameTables tables, int id, int arg)
    {
        string text = (id == 0 ? tables?.Common(ItemEnchantBook.RefundOkKey) : tables?.Common(id)) ?? "";
        return id != 0 && arg != 0 && text.Length > 0 ? ClientFormat.Format(text, arg) : text;
    }

    void OnSlotReset()
    {
        filming = false;
        if (Host?.Entity == null) return;
        if (Native != null) Native.Reset(); else Host.Invoke(Ani, "initEnchantSlot");
        ClearFill();
    }

    // ---- the bags ----------------------------------------------------------------------------------------------------

    /// <summary>The worn items of a layer (0 without one) as UI items (CEquipment::CollectShownItemsInLayer(list, 0), uiitemenchantdialog.cpp:887):
    /// the worn list put in the slots as ApplyEquipItem does (<see cref="EquipmentSlots.Of(IEnumerable{EquipItem}, IEnumerable{EquipItem}, ItemDataTable, ItemModelTable)"/>),
    /// then the slots shown at the layer in slot order (m_bShown, equipment.cpp:873). The layers are 0 (gear) and 1 (outfits): the second
    /// outfit set is layer 2 and no caller's list holds it.</summary>
    public static IEnumerable<Item> WornLayerItems(IEnumerable<EquipItem> worn, ItemDataTable table, ItemModelTable models, int layer = 0) =>
        worn == null ? Array.Empty<Item>() : EquipmentSlots.Of(worn, null, table, models).ShownInLayer(layer);

    /// <summary>FUN_1419be700 (the dialog's FindItemByUid, @0x1419bef70): the inventory's item of the uid, else the worn one.</summary>
    public static Item FindHeld(long uid, Func<long, EquipItem> inventory, IEnumerable<EquipItem> worn, ItemDataTable table)
    {
        var e = inventory(uid) ?? (worn ?? Array.Empty<EquipItem>()).FirstOrDefault(w => w != null && w.Uid == uid);
        return e == null ? null : InventoryController.ToItem(e, table);
    }

    /// <summary>GetEnchantableItemUids @0x1419c1a40 (uiitemenchantdialog.cpp:869): the category 0 items, then the worn ones, each
    /// skipped when locked (CItem::FUN_140525c60, 0 &lt; m_80) or with a plus level (GetPlusLevel), else kept when the limit test
    /// passes. The enchant level is not asked: an item at +N stays in the list.</summary>
    public List<Item> EnchantableItems()
    {
        var test = Enchantable ?? Book.CanEnchantItem;
        var list = new List<Item>();
        bool Take(Item i) => i.ExpiryTime <= 0 && i.UnlimitedEnchantLevel <= 0 && test(i);
        foreach (var i in BagItems(0)) if (Take(i)) list.Add(i);
        foreach (var i in WornItems()) if (Take(i)) list.Add(i);
        return list;
    }

    /// <summary>FUN_1419bfd70: the bag named by the type name holds the enchantable items.</summary>
    public void BindEnchantable()
    {
        if (Host?.Entity == null || closing) return;
        DropBag(bagSlots);
        foreach (var i in EnchantableItems()) BindTo(bagSlots, BagName(i.Uid), i);
        if (Native != null) { Native.SetItems(bagSlots); return; }
        bagChild ??= Host.Child("m_itemBag", Ani);
        if (bagChild != null) Host.Set(bagChild, "bagId", Bag);
    }

    /// <summary>FUN_1419bff60: the equip bag holds the items of categories 0 and 3 that can be an ingredient (only when Ready).</summary>
    void BindIngredients()
    {
        if (Host?.Entity == null || closing) return;
        DropBag(equipBagSlots);
        if (!Book.Ready) { Native?.SetIngredients(equipBagSlots); return; }
        long now = Now();
        foreach (int cat in new[] { 0, 3 })
            foreach (var i in BagItems(cat))
                if (Book.IsIngredientCandidate(i, now)) BindTo(equipBagSlots, EquipName(i.Uid), i);
        if (Native != null) { Native.SetIngredients(equipBagSlots); return; }
        equipBagChild ??= Host.Child("m_ingredientBag", Ani);
        if (equipBagChild != null) Host.Set(equipBagChild, "bagId", EquipBag);
    }

    /// <summary>ItemInfoSlot::SetCountText (itemcustomizecontroller_2.cpp:434): the slot's count text, pushed to the movie.</summary>
    void SetSlotCountText(string name, string text)
    {
        if (!Model.ItemSlots.TryGetValue(name, out var slot)) return;
        slot.CountText = text;
        PushSlot(name);
    }

    void PushSlot(string name) { if (Native != null) Native.SlotChanged(name); else Host.Push(name); }

    static int StringTagOf(Item item) => ItemTags.ByName(item.Data?.StringTag);

    void Bind(string name, Item item, int flags)
    {
        Model.ItemSlots[name] = new ItemInfoSlot(name, item, 0, flags, 0);
        bound.Add(name);
    }

    void BindTo(List<string> bag, string name, Item item)
    {
        Bind(name, item, BagSlotFlags);
        bag.Add(name);
    }

    void DropBag(List<string> bag)
    {
        foreach (var n in bag) { bound.Remove(n); Model.UnregisterItemSlot(n); }
        bag.Clear();
    }

    /// <summary>The film of a result runs: the item's new level and what was spent stay unseen until it ends.</summary>
    bool filming;
    bool bagMoved;

    /// <summary>Something in the inventory changed. Ours: the client keeps the lists of the moment the item was chosen, so its window goes on
    /// showing equipment that is sold and counts that are spent.</summary>
    public void BagChanged()
    {
        if (Book == null || Host?.Entity == null || closing) return;
        bagMoved = true;
        if (!filming && Book.Waits != EnchantWait.Enchant) TakeBag();
    }

    /// <summary>The answer came or will not come: what changed in the bag while it was awaited is shown now.</summary>
    public void WaitEnded()
    {
        if (bagMoved && Book != null && Host?.Entity != null && !closing) BagChanged();
    }

    void TakeBag()
    {
        bagMoved = false;
        if (!SameItems()) BindEnchantable();
        if (Book.SelectedUid != 0 && Selected == null)
        {
            // sold, moved to the storage or gone: a button that names it would do nothing
            CloseAskedBoxes();
            Book.Drop();
            OnSlotReset();
            BindIngredients();
            return;
        }
        if (Book.Ready && !SameIngredients()) BindIngredients();
        if (Native != null)
        {
            if (ingredientSlots.Count == 0) return;
            var m = new EnchantInfo();
            AddIngredients(m);
            Native.Update(m);
            return;
        }
        for (int i = 0; i < Book.Ingredients.Count; i++)
        {
            string name = IngredientPrefix + i.ToString(CultureInfo.InvariantCulture);
            if (!Model.ItemSlots.TryGetValue(name, out var slot) || !bound.Contains(name)) continue;
            string text = IngredientCountText(CountByTag(ItemTags.FromWire(Book.Ingredients[i].Tag, IsGms2)), Book.Ingredients[i].Count);
            if (slot.CountText != text) SetSlotCountText(name, text);
        }
    }

    bool SameItems() => Same(bagSlots, EnchantableItems().ConvertAll(i => i.Uid), BagName);

    bool SameIngredients()
    {
        long now = Now();
        var uids = new List<long>();
        foreach (int cat in new[] { 0, 3 })
            foreach (var i in BagItems(cat)) if (Book.IsIngredientCandidate(i, now)) uids.Add(i.Uid);
        return Same(equipBagSlots, uids, EquipName);
    }

    static bool Same(List<string> names, List<long> uids, Func<long, string> nameOf)
    {
        if (names.Count != uids.Count) return false;
        for (int i = 0; i < names.Count; i++) if (names[i] != nameOf(uids[i])) return false;
        return true;
    }

    /// <summary>FUN_1419c77a0: the fill slots (selected, ingredients, equip ingredient, result) are destroyed.</summary>
    void ClearFill()
    {
        foreach (var n in ingredientSlots) { bound.Remove(n); Model.UnregisterItemSlot(n); }
        ingredientSlots.Clear();
        foreach (var n in new[] { SelectedSlot, ResultSlot, EquipIngredientSlot })
            if (bound.Remove(n)) Model.UnregisterItemSlot(n);
    }

    void ClearSlots()
    {
        if (Model == null) return;
        foreach (var n in bound) Model.UnregisterItemSlot(n);
        bound.Clear();
        bagSlots.Clear();
        equipBagSlots.Clear();
        ingredientSlots.Clear();
    }

    /// <summary>DragSlotBag::GetBagSlotBindings walks its map of slots by index: the order FUN_141414d60 filled the bag in.</summary>
    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == Bag ? new List<string>(bagSlots) : bag == EquipBag ? new List<string>(equipBagSlots) : Array.Empty<string>();

    public override object GetBinding(string name)
    {
        if (name != null && Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && bound.Contains(name))
            return slot.Value(Host, Model, Model.ItemSlotSources);
        return base.GetBinding(name);
    }

    /// <summary>The members of a slot's object for a window the engine draws; false for an empty slot.</summary>
    public bool SlotMembers(string name, List<(string, object)> members) =>
        name != null && Model != null && bound.Contains(name) && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);

    /// <summary>The uid of the item in a slot, 0 for none.</summary>
    public long ItemIn(string name) =>
        name != null && Model != null && bound.Contains(name) && Model.ItemSlots.TryGetValue(name, out var slot) ? slot.Item?.Uid ?? 0 : 0;

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (name != null && Model != null && bound.Contains(name) && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item != null)
        {
            var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(slot.Item) ? tip.Data : new AsTooltip();
        }
        return base.GetSlotTooltip(name);
    }

    // ---- the fill ----------------------------------------------------------------------------------------------------

    void OnApplied(ItemEnchantMessage m)
    {
        if (Host?.Entity == null || closing) return;
        switch (m)
        {
            case ItemEnchantMessage.Info:
                filming = false;
                // the info packet's handler (uiitemenchantdialog.cpp:1003-1005): UpdateEnchantInfo, FUN_1419bff60, the sound
                UpdateEnchantInfo();
                if (Native == null && picked != 0 && picked == Book.SelectedUid) ChooseShown(Host, Ani);
                picked = 0;
                BindIngredients();
                PlaySystemSound?.Invoke(ItemChoiceSound);
                if (Native == null) BindDebugButtons();
                break;
            case ItemEnchantMessage.ChargeChanged:
                ModifiedExp();
                BindEnchantable();
                BindIngredients();
                break;
            case ItemEnchantMessage.FailStackInfo:
            case ItemEnchantMessage.FailStackList:
                UpdateIngredient();
                break;
            case ItemEnchantMessage.IngredientCounts:
                UpdateIngredientCounts();
                break;
            case ItemEnchantMessage.ItemUpdate:
                BindEnchantable();
                break;
        }
        if (bagMoved && !filming && Book.Waits != EnchantWait.Enchant) TakeBag();
    }

    Item Selected => Book.Find(Book.SelectedUid);

    /// <summary>CInputKeyHandler::IsDebugMode: the four debug buttons are shown and answered only in it.</summary>
    public Func<bool> DebugMode = () => InputKeyHandler.DebugMode;

    /// <summary>The tail of the info packet's handler (uiitemenchantdialog.cpp:1007-1039): in the movie clip enchantListSelected
    /// each of m_debugBtnFillIngredientUnit, m_debugBtnFillIngredient, m_debugBtnFillFailStack and m_debugBtnUseAllFailStack gets
    /// vfunc_3(IsDebugMode), and its click handler only in debug mode. SendRequestItemEnchantMode19 (@0x1419c03d0) has no caller
    /// in the client (no button, no movie callback), so it is not wired.</summary>
    readonly HashSet<object> debugBound = new();

    void BindDebugButtons()
    {
        if (Host.Child("enchantListSelected", Ani) is not { } list) return;
        bool debug = DebugMode();
        foreach (var (name, mode, extra) in new[] {
            ("m_debugBtnFillIngredientUnit", (byte)0x10, 10),   // FUN_1419c6270: mode 16, uid, i32 10
            ("m_debugBtnFillIngredient", (byte)0x10, 0),        // FUN_1419c6160: mode 16, uid, i32 0
            ("m_debugBtnFillFailStack", (byte)0x11, 0),         // SendRequestItemEnchantMode17 (@0x1419c5f60)
            ("m_debugBtnUseAllFailStack", (byte)0x12, 0) })     // SendRequestItemEnchantMode18 (@0x1419c6060)
        {
            if (Host.Child(name, list) is not { } button) continue;
            Host.SetVisible(button, debug);
            // Deliberate deviation: the client adds one click handler per info packet with no check (:1006-1039), so a click on
            // retail sends once for every info packet received; here each button gets one handler, however often the info arrives.
            if (!debug || !debugBound.Add(button)) continue;
            byte m = mode; int x = extra;
            Func<object[], object> click = _ => { SendDebugUid(m, x); return null; };
            Host.Invoke(button, "addEventListener", "buttonClick", click, false, 0, false);   // ASButton::AddClickHandler
        }
    }

    /// <summary>The four handlers' shared guards (uiitemenchantdialog.cpp:1434-1437 and the three like it): an open movie, admin
    /// level 0x32 and up, and the uid in the movie's own m_lastGUID (TryGetString, FUN_140718350) that is not 0.</summary>
    void SendDebugUid(byte mode, int extra)
    {
        if (Ani == null || GmLevel() < 0x32) return;
        if (!ulong.TryParse(Rt.ToString(Host.Get(Ani, "m_lastGUID")), out ulong uid) || uid == 0) return;
        Book.Send?.Invoke(new ItemEnchantDebugUidRequest(mode, (long)uid, extra));
    }

    string Colored(int itemId, int rank) =>
        $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{Model.Tables.ItemName(itemId)}</FONT>";

    /// <summary>GetIngredientCountText (@0x1419021b0, uicommon.cpp:1900): have / need, the lack variant under.</summary>
    public string IngredientCountText(int have, int need) =>
        Fmt(have < need ? "s_common_cur_max_ingredient_lack" : "s_common_cur_max_ingredient", have, need);

    /// <summary>GetIngredientCountTextWithOverflow (@0x141902320, uicommon.cpp:1912): the lack variant under, the plain one at
    /// the need, the overflow variant over it.</summary>
    public string EquipIngredientCountText(int cur, int max) =>
        Fmt(cur < max ? "s_common_cur_max_ingredient_lack" : cur == max ? "s_common_cur_max_ingredient" : "s_common_cur_max_ingredient_overflow", cur, max);

    /// <summary>The fee text of a tag 0x60 ingredient that is short.</summary>
    public string FeeText(int have, int need) => Fmt("s_itemenchant_fee", AchieveTexts.Group((long)(need - have) * FeePerUnit));   // FUN_1409404f0: grouped

    /// <summary>The base chance after any active EnchantRate event bonus (FormatEnchantRateText @0x1419c8ce0, uiitemenchantdialog.cpp:1913).</summary>
    float EffectiveBaseChance(Item item, out bool hasEventBonus)
    {
        uint ev = item != null ? EventRateBonus(item.EnchantLevel + 1) : 0u;
        if (ev != 0)
        {
            hasEventBonus = true;
            float c = (float)(Book.Rates.Base * (1.0 + 0.009999999776482582 * ev));
            return c > 100.0f ? 100.0f : c;
        }
        hasEventBonus = false;
        return Book.Rates.Base;
    }

    /// <summary>The chance the rate text shows: effective base plus the two bonus rates (m_23c = chance + m_234 + m_238).</summary>
    public float Chance => EffectiveBaseChance(Selected, out _) + Book.Rates.RateFourth + Book.Rates.RateFifth;

    /// <summary>FormatEnchantRateText (@0x1419c8ce0, uiitemenchantdialog.cpp:1913): ophelia mode only, with event bonus line when active.</summary>
    public string RateText()
    {
        if (Book.ExpMode != ItemEnchantBook.ExpOphelia) return "";
        float chance = EffectiveBaseChance(Selected, out bool bonus);
        float total = chance + Book.Rates.RateFourth + Book.Rates.RateFifth;
        string t = Fmt("s_itemenchant_option_prop", total);
        if (MathF.Abs(Book.Rates.RateFourth) >= 1e-6f || MathF.Abs(Book.Rates.RateFifth) >= 1e-6f)
            t += Fmt("s_itemenchant_prop_detail", chance, Book.Rates.RateFourth, Book.Rates.RateFifth);
        if (bonus)
            t += "\n" + Fmt("s_itemenchant_option_prop_event", Book.Rates.Base, chance);
        return t;
    }

    int BaseStat(Item item, int stat)
    {
        if (item?.Record == null) return 0;
        int v = ItemOptionReader.Stat(item.Record.Options, ItemOptionReader.Constant, stat)?.Value ?? 0;
        // GMS2 UIItemEnchantDialog::WriteEnchantOptions (GMS2_64 @0x140d9d6e2..0x140d9d717): sums group 0 (Constant) and group 1 (Static).
        if (IsGms2) v += ItemOptionReader.Stat(item.Record.Options, ItemOptionReader.Static, stat)?.Value ?? 0;
        return v;
    }

    /// <summary>statName (WriteEnchantOptions @:1566, FormatEnchantStatText @:1544): the stat's value text formatted with the value
    /// before the enchant; a zero value is formatted as 0 (the tooltip's near-zero sentence is not used here).</summary>
    string StatValueText(int stat, long value) =>
        ClientFormat.Format(Model.Tables.ItemOptions.StatValueText(stat), (int)value);

    /// <summary>afterStat: the value after the enchant as a plain number (StringFormat("{0}", after)).</summary>
    static string AfterNumber(long after) => after.ToString(CultureInfo.InvariantCulture);

    /// <summary>CItemStatus::GetEnchantRatio (itemsocketsystemutil.cpp:1982): the item's enchant rate of a ratio stat, else 0.
    /// On GMS2 (GMS2_64 @0x140d9d73a): the item's Enchant.OptionRates float directly.</summary>
    float EnchantRatio(Item item, int stat)
    {
        if (item?.Record == null) return 0f;
        var enchant = ItemOptionReader.Enchant(item.Record, stat);
        return IsGms2 ? enchant.Rate : ItemTooltip.IsRatioStat(stat) ? enchant.Value / 1000f : 0f;
    }

    /// <summary>The setEnchantInfo object (UpdateEnchantInfo @0x1419c81a0).</summary>
    public object BuildInfo() => Info().ToAs(Host);

    /// <summary>What the window shows of the chosen item; nothing without one.</summary>
    public EnchantInfo Info()
    {
        var item = Selected;
        var m = new EnchantInfo();
        if (item == null) return m;
        m.Id = (uint)item.ItemId;
        m.ItemName = Colored(item.ItemId, item.Rarity);
        m.Prop = RateText();
        m.Desc = BreaksItems ? $"$s_enchant_fail_desc{Book.InfoFlags}" : "";   // FUN_1419c8020
        m.Uid = item.Uid;
        m.Frame = Frame();
        // UpdateEnchantInfo (@0x1419c81a0, uiitemenchantdialog.cpp:1819-1823): saleDesc when m_2b4 > 0
        float sale = SaleRate();
        if (sale > 0.0f)
        {
            uint salePct = (uint)((sale + 1e-06f) * 100.0f);
            m.SaleDesc = Fmt("s_itemenchant_sale", salePct);
        }
        var options = m.Options = new List<EnchantOptionLine>();
        foreach (var kv in Book.Options)
        {
            int b = BaseStat(item, kv.Key);
            float extra = EnchantRatio(item, kv.Key);
            if (IsGms2)
            {
                // GMS2 UIItemEnchantDialog::WriteEnchantOptions (GMS2_64 @0x140d9d600): uses BasicOption.Rate directly,
                // sets statName (value text with "{0}" stripped), prevStat, and afterStat (s_word_item_stat_zero when 0 with non-zero rate).
                float rate = Book.OptionRates.TryGetValue(kv.Key, out var dr) ? dr : 0f;
                if (kv.Value == 0 && MathF.Abs(rate) < 1e-6f) continue;
                long before = (long)((float)b * extra);
                long after = (long)((float)b * (extra + rate));
                string zero = T("s_word_item_stat_zero");
                string prevText = before == 0 && MathF.Abs(extra) >= 1e-6f && zero.Length > 0 ? zero : AfterNumber(before);
                string afterText = after == 0 && zero.Length > 0 ? zero : AfterNumber(after);
                string statName = Model.Tables.ItemOptions.StatValueText(kv.Key).Replace("{0}", "", StringComparison.Ordinal);
                options.Add(new(statName, prevText, afterText));
            }
            else
            {
                // WriteEnchantOptions (:1566): before = ScaleValue(base, extra), after = ScaleValue(base, extra + rate)
                options.Add(new(StatValueText(kv.Key, ItemTooltip.ScaleValue(b, extra)), null,
                    AfterNumber(ItemTooltip.ScaleValue(b, extra + kv.Value / 1000f))));
            }
        }
        Bind(SelectedSlot, item, SlotFlags);
        m.EnchantItem = SelectedSlot;
        AddIngredients(m);
        if (Book.ExpMode == ItemEnchantBook.ExpPeachy) AddExp(m, item);
        else AddFailStack(m);
        return m;
    }

    string Frame()
    {
        if (Book.ExpMode == ItemEnchantBook.ExpPeachy) return EnchantInfo.GaugeFrame;
        return Book.Mode == 3 && Book.FailStackMode != 0 ? EnchantInfo.FailStackFrame : EnchantInfo.PlainFrame;
    }

    void AddIngredients(EnchantInfo m)
    {
        foreach (var n in ingredientSlots) { bound.Remove(n); Model.UnregisterItemSlot(n); }
        ingredientSlots.Clear();
        var list = m.Ingredients = new List<EnchantSlotLine>();
        long fee = 0;
        for (int i = 0; i < Book.Ingredients.Count; i++)
        {
            var g = Book.Ingredients[i];
            int tag = ItemTags.FromWire(g.Tag, IsGms2);
            int itemId = g.ItemId != 0 ? g.ItemId : Model.Tables.Items.TagItemId(tag);   // CIngredientInfo::GetItemId (@0x14026b500): the id, else the tag's item (:143)
            var it = Item.Create(Model.Tables.Items, itemId, Model.Tables.Items.Get(itemId)?.Rank ?? 0);   // GetItemRank(itemId)
            string name = IngredientPrefix + i.ToString(CultureInfo.InvariantCulture);
            if (it == null) continue;   // FUN_1419c6cd0 keeps the have, the list entry and the fee under InitWithCount (uiitemenchantdialog.cpp:1610)
            it.SetCountClamped(g.Count); Bind(name, it, SlotFlags); ingredientSlots.Add(name);
            int have = CountByTag(tag);   // GetItemCountByTag(ing->m_b, 0): by tag, not by the item the slot shows
            if (!IsGms2 && tag == 0x60 && g.Count > have) fee = (long)(g.Count - have) * FeePerUnit;   // assigned, not summed: the last short row wins (:1618)
            list.Add(new(name, IngredientCountText(have, g.Count)));
        }
        m.Fee = fee > 0 ? Fmt("s_itemenchant_fee", AchieveTexts.Group(fee)) : "";
        AddEquipIngredient(m);
    }

    /// <summary>WriteEquipIngredient (@0x1419c7140, uiitemenchantdialog.cpp:1627): the catalyst slot's count is the selected
    /// weight the server sent (m_2bc, modes 7/8) over the result count, not the bag's count; equipList is the selected uids
    /// (m_failStackUids), which EnchantReformationAni.updateEquipList marks selected in the equip bag.</summary>
    void AddEquipIngredient(EnchantInfo m)
    {
        if (!Book.Ready) return;   // FUN_1419c1d60 (:1629): neither equipIngredient nor equipList before a result is set
        var res = Item.Create(Model.Tables.Items, Book.ResultItemId, Book.ResultRank);
        if (res != null)
        {
            res.SetCountClamped(Book.ResultCount); Bind(EquipIngredientSlot, res, SlotFlags);
            m.EquipIngredient = new(EquipIngredientSlot, EquipIngredientCountText(Book.FailStackCount, Book.ResultCount));
        }
        m.EquipList = Book.FailStackUids;
    }

    /// <summary>SetFailStackInfo (@0x1419c7610, uiitemenchantdialog.cpp:1665): maximum = min(item.FailStack, EnchantFailStackUsingMaxCount).</summary>
    void AddFailStack(EnchantInfo m)
    {
        if (Book.Mode != 3 || Book.FailStackMode == 0) return;
        var item = Selected;
        if (item?.Record?.Enchant is not { } info) return;
        int limit = FailStackLimit != null ? FailStackLimit() : (Model?.Tables.EnchantFailStackUsingMaxCount ?? 10);
        int cur = info.FailStack;
        int maxStack = limit > 0 ? Math.Min(cur, limit) : cur;
        m.FailStack = (Book.FailStack, maxStack);
    }

    /// <summary>SetExpInfo (@0x1419c74e0, uiitemenchantdialog.cpp:1647): expPercent = charge * 100 / 10000;
    /// maxExp = (int)(10000f / divisor + 0.5f), curExp = charge / divisor when divisor &gt; 0.</summary>
    void AddExp(EnchantInfo m, Item item)
    {
        int charge = item.Record?.Enchant?.Charge ?? 0;
        int percent = charge * 100 / 10000;
        int divisor = ExpDivisor != null ? ExpDivisor(item) : ItemEnchantBook.ExpDivisor(item, !IsGms2);
        int curExp = 0, maxExp = 0;
        if (divisor > 0)
        {
            maxExp = (int)(10000.0f / divisor + 0.5f);
            curExp = charge / divisor;
        }
        m.ExpPercent = percent;
        m.ExpText = curExp.ToString(CultureInfo.InvariantCulture) + " / " + maxExp.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Takes back one box of this window.</summary>
    public Action<MessageBoxData> CloseBox = MessageBoxQueue.Withdraw;
    /// <summary>The boxes this window asked since they were last taken back.</summary>
    readonly List<MessageBoxData> asked = new();

    /// <summary>One of this window's boxes waits for its answer. It names the item, the chance and the protection of the moment it was
    /// asked: a second click on the enchant button asks nothing more, and choosing another item, catalyst or charge takes the box back.</summary>
    bool Asking => asked.Exists(MessageBoxQueue.Contains);

    void Ask(MessageBoxData box)
    {
        asked.RemoveAll(b => !MessageBoxQueue.Contains(b));      // answered ones
        asked.Add(box);
        ShowData(box);
    }

    /// <summary>The window's boxes close, asked or waiting. The client's FUN_14151f460(1) closes every message box, also another
    /// window's or an invitation's, which would then go unanswered.</summary>
    void CloseAskedBoxes()
    {
        foreach (var box in asked) CloseBox(box);
        asked.Clear();
    }

    /// <summary>OnEnchantRateEventChanged (@0x1419c6380, uiitemenchantdialog.cpp:1501-1512): a rate event that started or ended draws the
    /// item's chances again and closes the boxes, which name the old ones.</summary>
    public void OnGameEventChanged(string eventName, int change)
    {
        if (closing || Host?.Entity == null || eventName != "EnchantRate" || change is not (0 or 1)) return;
        UpdateEnchantInfo();
        CloseAskedBoxes();
    }

    void UpdateEnchantInfo()
    {
        // an item that is not found leaves the movie's info as it is
        if (Native != null) { Native.Show(Selected != null ? Info() : null); return; }
        if (Selected != null)
            Host.Invoke(Ani, "setEnchantInfo", BuildInfo());
        Host.Invoke(Ani, "playEnchant");
    }

    /// <summary>UpdateEnchantIngredient (@0x1419c8070, uiitemenchantdialog.cpp:1787): prop, fail stack and equip ingredient.
    /// Modes 7/8 call only this (:1122, :1144): the equip bag is not rebound, so the selection the movie draws stays.</summary>
    void UpdateIngredient()
    {
        var m = new EnchantInfo { Prop = RateText() };
        AddFailStack(m);
        AddEquipIngredient(m);
        if (Native != null) Native.Update(m); else Host.Invoke(Ani, "updateEnchantIngredient", m.ToAs(Host));
    }

    /// <summary>The charge packet's handler (FUN_1419c3950, uiitemenchantdialog.cpp:1109-1116): the book has cleared the selected
    /// uids and weight; onModifiedExp(obj, bUp) gets the ingredient list, exp info and WriteEquipIngredient (AddIngredients ends
    /// with it), so the catalyst count goes back to 0 / N.</summary>
    void ModifiedExp()
    {
        var item = Selected;
        var m = new EnchantInfo();
        AddIngredients(m);
        if (item != null) AddExp(m, item);
        bool up = (item?.Record?.Enchant?.Charge ?? 0) > Book.PrevCharge;
        if (Native != null) Native.Charge(m, up); else Host.Invoke(Ani, "onModifiedExp", m.ToAs(Host), up);
    }

    /// <summary>UpdateIngredientCounts (@0x1419c41b0, uiitemenchantdialog.cpp:1189): each bound fill slot's count text from
    /// GetItemCountByTag of its item's string tag, then FUN_1419bff60 rebinds the equip bag. No updateEnchantIngredient: the
    /// movie keeps its equipList.</summary>
    void UpdateIngredientCounts()
    {
        if (GmLevel() < 0x32) return;   // :1192-1193: only for a GM account (the server sends mode 16 after the GM debug fill)
        var names = new List<string>(ingredientSlots);
        if (bound.Contains(EquipIngredientSlot)) names.Add(EquipIngredientSlot);
        foreach (var n in names)
            if (Model.ItemSlots.TryGetValue(n, out var slot) && slot.Item is { } it && it.Count != 0)
                SetSlotCountText(n, IngredientCountText(CountByTag(StringTagOf(it)), (int)it.Count));
        BindIngredients();
    }

    /// <summary>setEnchantResult: success flag, name, levels, the result slot, stats (success) or protect (failure).</summary>
    void OnResult(bool success, long uid, int prev, int cur)
    {
        if (Host?.Entity == null || closing) return;
        var item = Book.Shown != null ? Item.Create(Model.Tables.Items, Book.Shown.Id, Book.Shown.Rarity) : Selected;
        var m = new EnchantResult { Success = success, Diff = prev != cur };
        if (item != null)
        {
            if (Book.Shown != null) item.Record = Book.Shown;
            m.ItemName = Colored(item.ItemId, item.Rarity);
            Bind(ResultSlot, item, SlotFlags);
            m.Binding = ResultSlot;
        }
        int rank = item?.Rarity ?? 0;
        m.PrevLevel = Level(prev, rank);
        m.CurLevel = Level(cur, rank);
        if (success)
        {
            var sel = Selected;
            var parts = m.Stats = new List<string>();
            foreach (var kv in Book.Options)          // FormatEnchantStatText (:1544): ScaleValue(base, extra + rate)
            {
                if (IsGms2)
                {
                    // GMS2 FormatEnchantStatText (GMS2_64 @0x140d9d3d4): substitutes s_word_item_stat_zero (0x58f) when truncated to 0.
                    float rate = Book.OptionRates.TryGetValue(kv.Key, out var dr) ? dr : 0f;
                    if (kv.Value == 0 && MathF.Abs(rate) < 1e-6f) continue;
                    long after = (long)((float)BaseStat(sel, kv.Key) * (EnchantRatio(sel, kv.Key) + rate));
                    string zero = T("s_word_item_stat_zero");
                    parts.Add(after == 0 && zero.Length > 0
                        ? ClientFormat.Format(Model.Tables.ItemOptions.StatValueText(kv.Key), zero)
                        : StatValueText(kv.Key, after));
                }
                else parts.Add(StatValueText(kv.Key, ItemTooltip.ScaleValue(BaseStat(sel, kv.Key), EnchantRatio(sel, kv.Key) + kv.Value / 1000f)));
            }
        }
        else
        {
            m.FailDesc = FailStackText(item, Book.FailType);
            m.Protect = !(Book.ProtectorId0 == 0 && Book.ProtectorId1 == 0);   // :1056, m_208 / m_218
        }
        filming = true;
        if (Native != null) Native.Result(m); else Host.Invoke(Ani, "setEnchantResult", m.ToAs(Host));
        PlaySystemSound?.Invoke(ProgressSound);   // both results, :1058 and :1077
    }

    /// <summary>
    /// FUN_1419c90b0 (@0x1419c90b0, uiitemenchantdialog.cpp:1943-1956), after a failure's result: the reward item (its id at its
    /// own rank, GetItemRank, count clamped) when the count is above 0, and the merat amount; with either, the talk dialog's reward
    /// page titled common 0x956 with no meso and no exp.
    /// </summary>
    void OnReward(int itemId, int count, long merat)
    {
        if (closing) return;
        var items = new List<Item>();
        if (count > 0 && Model?.Tables.Items is { } table && table.Get(itemId) is { } data)
        {
            var item = Item.CreatePlain(data, 1);
            item.SetCountClamped(count);
            items.Add(item);
        }
        if (items.Count == 0 && merat == 0) return;
        string title = Model?.Tables.Common(RewardTitleCommon) ?? "";
        Talk()?.ShowRewardPage(items, title, 0, 0, merat);
        if (Native == null) return;
        var given = items.ConvertAll(i => Model.Tables.ItemName(i.ItemId) + " x " + i.Count.ToString(CultureInfo.InvariantCulture));
        Native.Reward((title + " " + string.Join(", ", given)).Trim(), Math.Max(0, merat));
    }

    /// <summary>The global client without feature 0xe1: a failed enchant damages the item unless a protector goes for it.</summary>
    bool BreaksItems => IsGms2 && !Model.IsFeatureEnabled(ItemOptionReader.EnchantReformation);

    /// <summary>FormatFailStackText (@0x1419c7f50, uiitemenchantdialog.cpp:1771): empty without an item or a positive count. The global
    /// client without the feature that ended the damage names what the failure did instead: the item broke, or its protector went.</summary>
    public string FailStackText(Item item, int count)
    {
        if (item == null) return "";
        if (ItemOptionReader.IsDamaged(item.Record, Model)) return T("s_itemenchant_fail_break");
        if (BreaksItems)
            return Book.ProtectorId0 == 0 ? "" : Fmt("s_itemenchant_fail_protect", Model.Tables.ItemName(Book.ProtectorId0));
        return count <= 0 ? "" : Fmt("s_itemenchant_fail_get_fail_stack_count", count);
    }

    /// <summary>FormatLevelText: the level in the item's rank colour.</summary>
    string Level(int n, int rank) => $"<font color='#{Model.Tables.Items.TextColor(rank):x}'>+{n}</font>";

    // ---- callbacks ---------------------------------------------------------------------------------------------------

    static long Uid(object a)
    {
        string s = a?.ToString() ?? "";
        int dot = s.LastIndexOf('.');
        return BlackMarketDialogController.ParseInt64(dot >= 0 ? s[(dot + 1)..] : s);
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (Book == null) return false;
        switch (name.ToLowerInvariant())
        {
            case "onselectitem":
                if (args.Length == 0) return false;
                picked = 0;         // the movie marks what is chosen in it by itself
                CloseAskedBoxes();
                Step(Book.Select(Uid(args[0])));
                return true;
            case "onenchant":
            {
                // OnEnchant (@0x1419c0440, uiitemenchantdialog.cpp:648-705): the talk state last, also behind the protector's
                // and the payback's box; not in the peachy mode, without the item or with a refund to ask
                if (Asking) return true;
                var step = Book.Enchant();
                Step(step);
                if (Book.ExpMode != ItemEnchantBook.ExpPeachy && step is not (EnchantStep.NoItem or EnchantStep.AskRefund or EnchantStep.Waiting)) TalkBranch?.Invoke(Book.State);
                return true;
            }
            case "onretry":
                Book.Retry();
                ClearFill();
                return true;
            case "oncomplete":
            {
                // OnComplete (@0x1419c10e0, uiitemenchantdialog.cpp:764-776): step 3 and RestoreItem, the list again, the
                // success sound and the talk dialog's firework or the failure sound, the talk state last (UpdateTalkState)
                int state = Book.Complete();
                filming = false;
                BindEnchantable();
                if (bagMoved) TakeBag();
                if (state == 1) { PlaySystemSound?.Invoke(SuccessSound); Talk()?.PlayFireworkEffect(); }
                else if (state == 2) PlaySystemSound?.Invoke(FailSound);
                TalkBranch?.Invoke(state);
                return true;
            }
            case "onselectequipingredient":
                if (args.Length == 0) return false;
                CloseAskedBoxes();
                Step(Book.SelectIngredient(Uid(args[0]), args.Length > 1 && Rt.ToBoolean(args[1]) ? (byte)1 : (byte)0));
                return true;
            case "onclickfailstackup":
                CloseAskedBoxes();
                Book.ChangeFailStack(1);
                return true;
            case "onclickfailstackdown":
                CloseAskedBoxes();
                Book.ChangeFailStack(-1);
                return true;
            case "onforceenchant":
                // SendRequestItemEnchantMode15 (@0x1419c0360): u8 0x0f, only at admin level 0x32 and up; always answered.
                if (args.Length > 0 && GmLevel() >= 0x32) Book.Send?.Invoke(new ItemEnchantDebugRequest(0x0f));
                return true;
        }
        return false;
    }

    /// <summary>Maps a step the book refused or deferred to its box.</summary>
    public void Step(EnchantStep step)
    {
        switch (step)
        {
            case EnchantStep.AskRefund: AskRefund(); break;
            case EnchantStep.AskOverEnchantedIngredient: Confirm("s_itemenchant_over_enchanted_item", () => Step(Book.ConfirmOverEnchantedIngredient())); break;
            case EnchantStep.AskEnchantedIngredient: Confirm("s_itemenchant_enchanted_item", Book.ConfirmEnchantedIngredient); break;
            case EnchantStep.AskBindingCharacter: Confirm("s_itemenchant_binding_character", Book.ConfirmBinding, Model?.Player?.Name ?? ""); break;
            case EnchantStep.AskProtector: AskProtector(); break;
            case EnchantStep.AskPayback: AskPayback(); break;
        }
    }

    /// <summary>A confirm box; its yes does nothing once the dialog is closed. Enter does not answer it (FUN_141a024a0(0),
    /// uiitemenchantdialog.cpp:670, 801, 843, 1727 and uicommon.cpp:2020).</summary>
    void Confirm(string key, Action yes, params object[] args)
    {
        var box = MessageBoxQueue.CreateWithCallback(Fmt(key, args), 1, (b, _) => { if (b == 0 && !closing) yes(); return true; });
        box.EnterAllowed = false;
        Ask(box);
    }

    void AskRefund() => Confirm("s_itemenchant_enchant_exp_refund", Book.ConfirmRefund);

    void AskPayback() => Confirm("s_itemenchant_exp_payback", Book.ConfirmPayback);

    /// <summary>The protector text (Common 0x95f): the level after, the success and failure chance and the protection rate,
    /// each cast to int as OnEnchant does ((int)m_23c, 100 - (int)m_23c, (int)m_230; uiitemenchantdialog.cpp:681-686).</summary>
    string ProtectorText(Item item)
    {
        int chance = (int)Chance;
        return ClientFormat.Format(Model.Tables.Common(0x95f), item.EnchantLevel + 1, chance, 100 - chance, (int)Book.Rates.Protect);
    }

    /// <summary>GetProtectorRank (@0x1419c86b0, uiitemenchantdialog.cpp:1844) of an item id.</summary>
    public int ProtectorRank(int itemId) => EnchantScrollTable.ProtectorRank(Model?.Tables.Items.Get(itemId), Model?.Tables.EnchantScrolls);

    /// <summary>GetProtectorCount (@0x1419c8830, uiitemenchantdialog.cpp:1861) of an item id.</summary>
    public int ProtectorCount(int itemId) => EnchantScrollTable.ProtectorCount(Model?.Tables.Items.Get(itemId), Model?.Tables.EnchantScrolls);

    bool HasItemData(int itemId) => itemId != 0 && Model?.Tables.Items.Get(itemId) != null;

    /// <summary>A yes/no box whose yes (button 0) sends mode 4 with protector choice v (FUN_1419c5d20 -> FUN_1419c7a30); the
    /// yes does nothing once the dialog is closed. Enter does not answer it (FUN_141a024a0(0), uiitemenchantdialog.cpp:1249,
    /// 1273, 1317, 1329, 1360).</summary>
    void AskThenEnchant(string text, int v)
    {
        var box = MessageBoxQueue.CreateWithCallback(text, 1, (b, _) => { if (b == 0 && !closing) Step(Book.ConfirmProtector(v)); return true; });
        box.EnterAllowed = false;
        Ask(box);
    }

    /// <summary>A protector item box (type 0x1a: the item, button preset 1, checkbox Common 0x961) with the text; its yes gets
    /// the checkbox state. Enter does not answer it (FUN_141a024a0(0), uiitemenchantdialog.cpp:693, 1235).</summary>
    MessageBoxData ProtectorBox(string text, Item protector, Action<bool> answered)
    {
        var box = MessageBoxQueue.Create(ProtectorBoxType, text, null, "");
        box.SetItemEntry(protector, Colored(protector.ItemId, protector.Rarity), 0, 1, -1, -1, 1, Model.Tables.Items.TextColor);
        box.SetButtonPreset(1);
        box.SetCheckbox0(Model.Tables.Common(0x961), false);
        box.EnterAllowed = false;
        box.Callback = (b, bx) => { if (b == 0 && !closing) answered(bx.Check0Selected); return true; };
        return box;
    }

    /// <summary>
    /// OnEnchant with a protection rate (@0x1419c0440, uiitemenchantdialog.cpp:678-699): the super protector (m_220) first when
    /// the inventory holds it, else <see cref="AskNormalProtector"/>. Its box's yes (FUN_1419c5890, :1338): the item must still
    /// exist; checked, the super protector's data (m_218) and item must exist, then s_itemenchant_super_protector_use_warn(name)
    /// and v 2; unchecked, the normal protector's box.
    /// </summary>
    void AskProtector()
    {
        if (Selected is not { } item) return;
        if (Book.FindProtector(Book.Protector1) is not { } super) { AskNormalProtector(item.Uid); return; }
        long uid = item.Uid;
        Ask(ProtectorBox(ProtectorText(item), super, use =>
        {
            if (Book.Find(uid) == null) return;
            if (!use) { AskNormalProtector(uid); return; }
            if (!HasItemData(Book.ProtectorId1)) return;
            if (Book.FindProtector(Book.Protector1) is not { } sup) return;
            AskThenEnchant(Fmt("s_itemenchant_super_protector_use_warn", Colored(sup.ItemId, sup.Rarity)), 2);
        }));
    }

    /// <summary>
    /// FUN_1419c4360 (@0x1419c4360, :1217): with the protector (m_210) in the inventory its box, else a plain box with the
    /// same text whose yes enchants with none (v 0). The box's yes (FUN_1419c4e00, :1281): unchecked,
    /// s_itemenchant_protector_dont_use_warn then v 0; checked, the item and the protector's data (m_208) and item must exist,
    /// then a protector rank (GetProtectorRank) above the item's rarity asks s_itemenchant_protector_rank_warn(the item's rank,
    /// the protector's rank, the protector's name) with button preset 1, whose yes is <see cref="AskUseWarn"/>; otherwise
    /// s_itemenchant_protector_use_warn(name, GetProtectorCount(m_208)) then v 1.
    /// </summary>
    void AskNormalProtector(long uid)
    {
        if (Book.Find(uid) is not { } item) return;
        string text = ProtectorText(item);
        if (Book.FindProtector(Book.Protector0) is not { } prot) { AskThenEnchant(text, 0); return; }
        Ask(ProtectorBox(text, prot, use =>
        {
            if (!use) { AskThenEnchant(T("s_itemenchant_protector_dont_use_warn"), 0); return; }
            if (Book.Find(uid) is not { } it || !HasItemData(Book.ProtectorId0)) return;
            if (Book.FindProtector(Book.Protector0) is not { } p) return;
            int rank = it.Rarity, need = ProtectorRank(Book.ProtectorId0);
            if (need > rank)
            {
                var warn = MessageBoxQueue.CreateWithCallback(Fmt("s_itemenchant_protector_rank_warn", ColoredRank(rank), ColoredRank(need),
                    Colored(p.ItemId, p.Rarity)), 1, (b, _) => { if (b == 0 && !closing) AskUseWarn(); return true; });
                warn.SetButtonPreset(1);
                warn.EnterAllowed = false;   // FUN_141a024a0(0), uiitemenchantdialog.cpp:1306
                Ask(warn);
            }
            else AskThenEnchant(UseWarn(p, ProtectorCount(Book.ProtectorId0)), 1);
        }));
    }

    /// <summary>FUN_1419c4a50 (:1257): the protector must still be in the inventory and have data; the count is its own item id's.</summary>
    void AskUseWarn()
    {
        if (Book.FindProtector(Book.Protector0) is not { } p || !HasItemData(p.ItemId)) return;
        AskThenEnchant(UseWarn(p, ProtectorCount(p.ItemId)), 1);
    }

    string UseWarn(Item p, int count) => Fmt("s_itemenchant_protector_use_warn", Colored(p.ItemId, p.Rarity), count);

    /// <summary>The rank name (CStringTable::GetRankName @0x141813150: Common 0x4f9 for 0, else s_word_rank_{n:00}) in the
    /// rank's text colour (FUN_14183e930).</summary>
    string ColoredRank(int rank)
    {
        string name = rank == 0 ? Model.Tables.Common(0x4f9) : T("s_word_rank_" + rank.ToString("00", CultureInfo.InvariantCulture));
        return $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";
    }

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => name != null && bound.Contains(name);
    public void RefreshSlot(string name) { if (IsDragSlot(name)) PushSlot(name); }
    public void SlotDragStarted(string name) { }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner) => sourceOwner?.RefreshSlot(source);
}
