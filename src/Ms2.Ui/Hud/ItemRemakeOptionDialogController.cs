using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Change Attributes window, UIItemRemakeOptionDialog (unnamed/unit_14129cfa0_itemremakeoptiondialog.cpp, UI id 0x4eeb, type
/// name "ItemRemakeOptionDialog", movie uiitemenchantdialog through vfunc_7's "ItemEnchantDialog"), remake mode 2 (the random
/// options). The item bag holds the items that can be remade; a pick sends mode 4, the server's kind 4 fills the selected item, its
/// ingredients and options; a remake sends mode 0 (with an option to lock), kind 1 shows the old and the new options; the apply
/// sends mode 2 (the new) or 3 (keep the old).
/// <para>STILL-OPEN: the debug buttons and the kind 8 resend (onClickForceRemake,
/// onClickCompareEnchant, m_debugBtnFillIngredient*); what the type argument of FUN_1412752d0 changes.</para>
/// </summary>
public sealed class ItemRemakeOptionDialogController : UiController, IDragSlotOwner
{
    public override string Movie => "uiitemenchantdialog";
    /// <summary>The CommonDepth layer of the movie: its base UIItemModifyDialogBase's ctor sets m_2c to 0x1b (uiitemenchantdialog.cpp:332).</summary>
    public override int LoadLayer => CommonDepth.CinematicDialog;
    protected override string EntityMethod => "alignment";
    public override string TypeName => "ItemRemakeOptionDialog";
    /// <summary>UIItemModifyDialogBase's ctor has no SetTweenEnabled (uiitemenchantdialog.cpp:329): the close unloads at once.</summary>
    protected override bool TweenEnabled => false;

    public const int UiId = 0x4eeb;

    /// <summary>UIDialog m_164 = 1: registers in s_openDialogs.</summary>

    public override int ListedType => UiId;
    public const string Bag = "ItemRemakeOptionDialog";
    public const string SelectedSlot = Bag + ".selectedItem", ResultSlot = Bag + ".resultItem", IngredientPrefix = Bag + ".ingredient.";
    /// <summary>m_remakeMode: 2, the random options (the ctor and vfunc_67).</summary>
    public const int RemakeMode = 2;
    /// <summary>BindItemToSlot's CreateItemInfoSlot icon type (0x405) and tooltip flags (0x2020).</summary>
    public const int SlotFlags = 0x405, TipFlags = 0x2020;
    /// <summary>ItemEnchantSlotBag::vfunc_16 (client/ms2/itemcustomizecontroller_2.cpp:170, @0x141414fd0; called by
    /// UIItemRemakeOptionDialog::FUN_14129dd50, unit_14129cfa0_itemremakeoptiondialog.cpp:402): bag slot icon type (0x535,
    /// includes bit 0x100 for itemGUID required by RemakeOptionAni::onSelectItem).</summary>
    public const int BagSlotFlags = 0x535;
    /// <summary>The fee per missing unit of a tag 0x60 ingredient (s_itemenchant_fee).</summary>
    public const int FeePerUnit = 1000;
    /// <summary>The meso tag (CItem::FUN_140526320: a stringTag of 0x60).</summary>
    public const int MesoTag = 0x60;

    /// <summary>The states (m_state): 0 loaded, 1 the open answer came, 2 an item is picked, 3 a remake is out or its result is
    /// shown, 4 applied.</summary>
    public int State { get; private set; }
    /// <summary>m_cur: the picked item; m_new: the remade copy.</summary>
    public Item Cur { get; private set; }
    public Item New { get; private set; }
    /// <summary>m_optionCount: the rows of the picked item's options.</summary>
    public int OptionCount { get; private set; }

    public Action<IOutPacket> Send = _ => { };
    /// <summary>The GMS2 client's dialog: its open (see <see cref="OnLoadComplete"/>).</summary>
    public bool Gms2;
    /// <summary>FindItemByUid / FUN_1419be700: the inventory's item of the uid, else the worn one.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>GetItemsInCategory(0) and CollectShownItemsInLayer(list, 0).</summary>
    public Func<int, IEnumerable<Item>> BagItems = _ => Array.Empty<Item>();
    public Func<IEnumerable<Item>> WornItems = () => Array.Empty<Item>();
    /// <summary>Unk_Inventory::FUN_140a5f7b0(tag, rarity): the items of a tag (and rarity, 0 any).</summary>
    public Func<int, int, int> CountByTag = (_, _) => 0;
    /// <summary>DAT_143ab2898: the meso.</summary>
    public Func<long> Meso = () => 0;
    /// <summary>The equipment's GetAbilityRate(0xa9); 0 without the HUD.</summary>
    public Func<float> AbilityRate = () => 0f;
    /// <summary>CGameRule::FUN_140478cd0: the "SaleRemake" game event rate of the item's class (<see cref="GameRuleSales.RemakeRateOf"/>).</summary>
    public Func<ItemData, uint> SaleRate = _ => 0;
    /// <summary>FUN_1412a1650: the item goes back into the inventory (ReplaceItem) or onto the worn slot.</summary>
    public Action<Item> Store = _ => { };
    public Action<MessageBoxData> ShowData = d => MessageBoxQueue.Show(d);
    /// <summary>Takes back one box of this window.</summary>
    public Action<MessageBoxData> CloseBox = MessageBoxQueue.Withdraw;
    /// <summary>The boxes this window showed that may still be open.</summary>
    readonly List<MessageBoxData> asked = new();
    /// <summary>The load closes the pet window (UIPetSystemDialog 0x4f38) when it is shown (unit_14129cfa0_itemremakeoptiondialog.cpp:246-250).</summary>
    public Action ClosePetWindow = () => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public event Action<string> NoticeText;
    /// <summary>FUN_1412751b0(text, type): a chat line.</summary>
    public event Action<string, int> ChatLine;
    public event Action<string> PlaySound;
    /// <summary>Ends the talk the window belongs to, and the window with it: a window with a close button of its own asks for it.</summary>
    public Action Leave;
    /// <summary>vfunc_85(type): NpcTalkModifyRequest of the type (100 picked, 0x66 the remake animation ended, 0x67 applied).</summary>
    public event Action<int> TalkModify;

    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY and GetIllustGlobalX (UIItemModifyDialogBase::vfunc_43): -1 without the talk window.</summary>
    public Func<int> LowerCutGlobalY = () => -1, IllustGlobalX = () => -1;

    /// <summary>UIItemRemakeOptionDialog does not override vfunc_43, so it keeps UIItemModifyDialogBase's placement (@0x1419be8e0,
    /// uiitemenchantdialog.cpp:336-352): above the talk window's lower cut at its illustration x - 0x50
    /// (<see cref="TalkCinematicController.PlaceBesideTalk"/>); align 1 (top centre) without the talk window.</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (CoversStage) { Host.Align(Host.Entity, 5, 0, 0); return; }
        TalkCinematicController.PlaceBesideTalk(Host, LowerCutGlobalY(), IllustGlobalX());
    }

    /// <summary>KMS kind 8 (FUN_1412a3460) / GMS2 kind 6 (@0x1409eacb5): GM debug resend trigger.</summary>
    public event Action DebugResend;
    public event Action Closed;

    bool closing;
    readonly List<string> names198 = new(), names1b8 = new();
    readonly HashSet<string> bagSlots = new(StringComparer.Ordinal);
    /// <summary>The bag's slots in their order.</summary>
    readonly List<string> bagNames = new();
    object ani;
    /// <summary>m_enchantAni.</summary>
    object Ani => ani ??= Host?.Child("m_enchantAni");

    /// <summary>The window the engine draws instead of the movie, null for the movie.</summary>
    public IRemakeWindow Native { get; set; }

    public override AsObject FindEntity() => Native != null ? Native.Open(Host) : base.FindEntity();

    public override bool CoversStage => Native is { CoversStage: true };

    /// <summary>There is a window to show things on: the engine's, or the movie with its panel.</summary>
    bool Shown => Native != null || Ani != null;

    /// <summary>Takes the chosen item out of the panel.</summary>
    void InitSlot() { if (Native != null) Native.Reset(); else if (Ani != null) Host.Invoke(Ani, "initEnchantSlot"); }

    /// <summary>Milliseconds after which a choice of an item that got no answer no longer holds the window.</summary>
    public const int AnswerMs = 1000;
    public Func<long> Clock { get; set; } = () => Environment.TickCount64;
    bool locked, selecting;
    long selectedAt;

    /// <summary>The answer a drawn window waits for. The remake's own is waited for without an end, as the client's input stays off.</summary>
    public RemakeWait Waits
    {
        get
        {
            if (locked) return State == 3 ? RemakeWait.Remake : RemakeWait.Open;
            if (selecting && Clock() - selectedAt >= AnswerMs) selecting = false;
            return selecting ? RemakeWait.Select : RemakeWait.None;
        }
    }

    /// <summary>The box that asks before a remake; a second press waits for its answer, another item takes it back.</summary>
    MessageBoxData confirming;
    bool Confirming => confirming != null && MessageBoxQueue.Contains(confirming);

    public static string BagName(long uid) => Bag + "." + uid.ToString(CultureInfo.InvariantCulture);

    string T(string key) => Model?.Tables.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(T(key), a);
    ItemTooltip Tip => new(Model, 0);
    void Notice(string key) => NoticeText?.Invoke(T(key));

    /// <summary>The NOTICE box of the file (:194): ShowMessageBoxWithCallback(text, 0, FUN_140b240b0()).</summary>
    void NoticeBox(string text) => Ask(MessageBoxQueue.CreateWithCallback(text, 0, (_, _) => true));

    void Ask(MessageBoxData box)
    {
        asked.RemoveAll(b => !MessageBoxQueue.Contains(b));      // answered ones
        asked.Add(box);
        ShowData(box);
    }

    // ---- load / close -----------------------------------------------------------------------------------------------

    /// <summary>
    /// OnLoadComplete (@0x14129d2c0, :238). UIItemModifyDialogBase::OnLoadComplete (@0x1419bea10, uiitemenchantdialog.cpp:356)
    /// first: initData with the mode (2) and feature 0x86, then without m_enchantAni the window closes (and the rest still runs),
    /// else the debug children are hidden (m_forceEnchant shows only in debug mode). Then state 0, the bag, input off and mode 6
    /// [1] tells the server the window opened. Between the bag and the input an open pet window closes.
    /// <para>GMS2 (the GMS2 client's OnLoadComplete @0x1409ea4e0): the state is 1 at once (m_state +0x1f0 = 1 @0x1409ea4f7),
    /// with no open send and input left on. Its input goes off only after the remake send (@0x1409ef1f3, after the mode 0
    /// writer @0x140391d80) and comes back on with the 0xca answer (vfunc_79 @0x1409eab51).</para>
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        if (Native != null) Native.Start();
        else
        {
            Host.Invoke("initData", RemakeMode, Model.IsFeatureEnabled(0x86));              // vfunc_84
            if (Ani == null) Close();
            else
                foreach (var n in new[] { "m_forceEnchant", "m_compareEnchant", "m_debugEnchantCount" })
                    if (Host.Child(n, Ani) is { } c) Host.Set(c, "visible", false);
        }
        State = Gms2 ? 1 : 0;
        FillBag();
        ClosePetWindow();
        if (TakeOver is { } paid) { FirstItem = 0; Resume(paid); return; }
        if (Gms2) { PickFirst(); return; }
        SetInputEnabled(false);
        Send(ChangeAttributesRequest.Opened());
    }

    /// <summary>A change that is paid for: its item, the new attributes once they are here, and what it took.</summary>
    public sealed record Paid(Item Cur, Item New, List<EnchantIngredient> Ingredients);

    /// <summary>The paid change whose attributes are not chosen yet; null for none.</summary>
    public Paid Unanswered => State == 3 && Cur != null ? new Paid(Cur, New, lastIngredients) : null;

    /// <summary>What the window goes on with when it is opened once more in another look: nothing is asked or paid again.</summary>
    public Paid TakeOver { get; init; }

    void Resume(Paid paid)
    {
        if (paid.New == null)
        {
            ShowSelectedItem(paid.Cur, paid.Ingredients);
            SetInputEnabled(false);
            State = 3;
            return;
        }
        (State, Cur, New) = (3, paid.Cur, paid.New);
        if (Native == null) Host.Invoke(Ani, "setLastItemGUID", Host.Obj(("lastItemGUID", Cur.Uid.ToString(CultureInfo.InvariantCulture))));
        ShowRemakeResult(Cur, New);
    }

    /// <summary>The item the window is opened for from the phone bag: it is picked as soon as the window can take one, as a click on it
    /// in the window's own list would. 0 for none.</summary>
    public long FirstItem;

    /// <summary>Picks an item from outside the window, now or when it is ready for one.</summary>
    public void Pick(long uid) { FirstItem = uid; PickFirst(); }

    void PickFirst()
    {
        // before the open answer, and while a remake is out, the window takes none
        if (FirstItem == 0 || State is 0 or 3 || Host?.Entity == null || closing) return;
        long uid = FirstItem;
        FirstItem = 0;
        picked = uid;
        SendChangeAttributesMode4(uid);
    }

    long picked;    // the item given from outside, until it stands in the slot

    /// <summary>vfunc_67 (@0x14129d870, :302): the message boxes close, the bag and the slot keys go, the state is reset. Only
    /// this window's boxes: the client's FUN_14151f460(1) closes every one, also another window's or an invitation's, which
    /// would then go unanswered.</summary>
    public override void Close()
    {
        if (closing) return;
        LeaveBoxes();
        lastIngredients = null;
        selecting = bagMoved = false;
        DropBag();
        ReleaseSlotKeys();
        State = 0;
        OptionCount = 0;
        Cur = New = null;
        base.Close();
        ani = null;
        Closed?.Invoke();
    }

    void LeaveBoxes()
    {
        closing = true;
        foreach (var box in asked) CloseBox(box);
        asked.Clear();
        confirming = null;
    }

    /// <summary>The movie is gone, by a close or without one (the scene ends): what the window follows is let go here, and none of its
    /// questions stays.</summary>
    public event Action Gone;

    protected internal override void OnUnload()
    {
        LeaveBoxes();
        Gone?.Invoke();
    }

    /// <summary>FUN_1412761e0(m_30, enabled): the root's mouseChildren and mouseEnabled.</summary>
    void SetInputEnabled(bool enable)
    {
        locked = !enable;
        if (Native != null) return;
        var root = Host?.Entity;
        if (root == null) return;
        Host.Set(root, "mouseChildren", enable);
        Host.Set(root, "mouseEnabled", enable);
    }

    /// <summary>The movie takes no input (FUN_1412761e0(m_30, 0)) until an answer comes.</summary>
    public bool InputLocked => Native != null ? locked : Host?.Entity is { } r && !Rt.ToBoolean(Host.Get(r, "mouseChildren"));

    /// <summary>vfunc_13 (@0x14129dbe0, :345): with a remake out (state 3) the action key 0x493e2 and Escape are swallowed.</summary>
    public bool SwallowsKeys => Shown && State == 3;

    /// <summary>The key walk's Escape (vfunc_13, :345): it closes the dialog, except while a remake is out (state 3 with the
    /// animation), when the key is swallowed. vfunc_13 also swallows the action key 0x493e2 then, but its 1 only ends the UI key
    /// pass (UISwfEntityManager::FUN_1422d1c20, uiswfentitymanager.cpp:321) for the dialogs after it; GFxService::OnTick
    /// (gfxservice.cpp:198) drops the result and the field's action key does not read it.</summary>
    public override bool EscapeKey() => !IsClosed && (Native?.StepBack() == true || SwallowsKeys || base.EscapeKey());

    // ---- the bag and the slots ---------------------------------------------------------------------------------------

    /// <summary>FUN_14129dd50 (:367): the category 0 items, then the shown worn items of layer 0, that CanRemakeOption(2) passes,
    /// fill the bag named by the type name. Only the load (:242) and the apply (:555) fill it: the window registers as an item
    /// event listener (OnLoadComplete :243, FUN_1419cae20) but its listener vftable (0x142ed6b28) keeps every base slot
    /// (the empty stubs 0x140be53b0-0x140be95e0), so an item added while it is open joins the bag only at the next fill.</summary>
    public void FillBag()
    {
        if (Host?.Entity == null || closing || !Shown) return;
        bagMoved = false;
        var uids = Remakeable();
        DropBag();                                                                // FUN_141414e50
        foreach (var i in uids)                                                   // FUN_141414d60
        {
            string n = BagName(i.Uid);
            Model.ItemSlots[n] = new ItemInfoSlot(n, i, 0, BagSlotFlags, 0);
            if (bagSlots.Add(n)) bagNames.Add(n);
        }
        if (Native != null) Native.SetItems(bagNames);
        else if (Host.Child("m_itemBag", Ani) is { } bag) Host.Set(bag, "bagId", Bag);
    }

    List<Item> Remakeable()
    {
        var items = new List<Item>();
        foreach (var i in BagItems(0)) if (i != null && ItemTooltip.CanRemakeOption(i, RemakeMode)) items.Add(i);
        foreach (var i in WornItems()) if (i != null && ItemTooltip.CanRemakeOption(i, RemakeMode)) items.Add(i);
        return items;
    }

    bool bagMoved;
    List<EnchantIngredient> lastIngredients;

    /// <summary>The bag has changed while the window is open: the list and what is held of the materials follow it, but not while a
    /// remake is out or its two results are shown. The client's window keeps its first list until the next apply.</summary>
    public void BagChanged()
    {
        if (Host?.Entity == null || closing || !Shown) return;
        bagMoved = true;
        if (State is not (0 or 3)) TakeBag();
    }

    void TakeBag()
    {
        bagMoved = false;
        var items = Remakeable();
        bool same = items.Count == bagNames.Count;
        for (int i = 0; same && i < items.Count; i++) same = bagNames[i] == BagName(items[i].Uid);
        if (!same) FillBag();
        if (State != 2 || Cur == null) return;
        if (FindItem(Cur.Uid) == null)
        {
            ResetSelection();
            ReleaseSlotKeys();
            InitSlot();
            State = 1;
            return;
        }
        if (Native == null) return;
        foreach (var n in names1b8) Model.UnregisterItemSlot(n);
        names1b8.Clear();
        var m = new RemakeInfo { Uid = Cur.Uid };
        AddIngredients(m, Cur, lastIngredients);
        Native.Update(m);
    }

    void DropBag()
    {
        if (Model != null) foreach (var n in bagSlots) Model.UnregisterItemSlot(n);
        bagSlots.Clear();
        bagNames.Clear();
    }

    /// <summary>BindItemToSlot (@0x1412a0720, :743): the slot of the key is made again for the item and the key kept in the list.</summary>
    string BindItemToSlot(Item item, string key, List<string> names)
    {
        Model.UnregisterItemSlot(key);
        Model.ItemSlots[key] = new ItemInfoSlot(key, item, 0, SlotFlags, TipFlags);
        names.Add(key);
        return key;
    }

    /// <summary>ReleaseSlotKeys (@0x1412a0800, :753): the slots of both lists are destroyed.</summary>
    void ReleaseSlotKeys()
    {
        if (Model != null)
        {
            foreach (var n in names198) Model.UnregisterItemSlot(n);
            foreach (var n in names1b8) Model.UnregisterItemSlot(n);
        }
        names198.Clear();
        names1b8.Clear();
    }

    bool IsOwnSlot(string name) => name != null && (bagSlots.Contains(name) || names198.Contains(name) || names1b8.Contains(name));

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == Bag ? new List<string>(bagNames) : Array.Empty<string>();

    public override object GetBinding(string name)
    {
        if (IsOwnSlot(name) && Model.ItemSlots.TryGetValue(name, out var slot)) return slot.Value(Host, Model, Model.ItemSlotSources);
        return base.GetBinding(name);
    }

    /// <summary>The members of a slot's object for a window the engine draws; false for an empty slot.</summary>
    public bool SlotMembers(string name, List<(string, object)> members) =>
        IsOwnSlot(name) && Model != null && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Members(members, Model, Model.ItemSlotSources);

    /// <summary>The uid of the item in a slot, 0 for none.</summary>
    public long ItemIn(string name) =>
        IsOwnSlot(name) && Model != null && Model.ItemSlots.TryGetValue(name, out var slot) ? slot.Item?.Uid ?? 0 : 0;

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (IsOwnSlot(name) && Model.ItemSlots.TryGetValue(name, out var slot) && slot.Item != null)
        {
            var tip = new ItemTooltip(Model, 0x20) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
            return tip.Fill(slot.Item) ? tip.Data : new AsTooltip();
        }
        return base.GetSlotTooltip(name);
    }

    // ---- the statics (commonfiles/itemremakescrolldata.cpp) ----------------------------------------------------------

    /// <summary>FUN_140616b60 (@0x140616b60, :361): the bigger of the game rule's sale and <paramref name="rate"/>; 0 none, 1 the
    /// game rule's, 2 the rate's.</summary>
    public static int Sale(uint sale, uint rate, out uint discount)
    {
        discount = sale > rate ? sale : rate;
        if (discount == 0) return 0;
        return discount == sale ? 1 : 2;
    }

    /// <summary>GetDiscountedIngredientCount (@0x140616d40, :397): the discount capped by IngredientFeeReduceLimit
    /// (FUN_1406198a0(10000, limit)), the count scaled by FUN_140482050 (gamerule.cpp:360), at least 1.</summary>
    public static int DiscountedIngredientCount(int count, uint discount, float limit)
    {
        uint cap = (uint)(int)(10000 * (double)limit + 1e-06);
        if (discount >= cap) discount = cap;
        uint r = (uint)((uint)count * (1.0 - discount / 10000.0) + 1e-06);
        return r < 1 ? 1 : (int)r;
    }

    static bool IsArmor(ItemData d) => d.EquipSubtype is (>= 0xd and <= 0x11) or 0x16;                // CItemData::FUN_14053d600
    static bool IsAccessory(ItemData d) => d.EquipSubtype is 0xc or (>= 0x12 and <= 0x15);           // CItemData::FUN_14053d5c0

    /// <summary>GetLockItemId (@0x140616dd0, :407): the lock tag of the item's kind (armour 0x66, weapon 0x65, accessory 0x67,
    /// pet 0x68), 0 when the kind has none.</summary>
    public static int LockItemId(Item item, ItemModelTable models)
    {
        var d = item?.Data;
        if (d == null) return 0;
        if (IsArmor(d)) return 0x66;
        if (WornEquipment.IsWeapon(d, models)) return 0x65;                     // FUN_14053d2f0
        if (IsAccessory(d)) return 0x67;
        if (d.IsPetItem) return 0x68;
        return 0;
    }

    /// <summary>GetLockItemLevel (@0x140616f10, :426): with feature 0xa5 the item's rarity, a pet's 0.</summary>
    public static int LockItemLevel(Item item, Func<int, bool> feature)
    {
        if (item == null || !feature(0xa5)) return 0;
        if (item.Data.IsPetItem) return 0;
        return item.Rarity;
    }

    /// <summary>CanLockOptions (@0x140616fd0, :437): the feature of the item's kind (armour 0x8a, weapon 0x89, accessory 0x8b,
    /// pet 0x9b).</summary>
    public static bool CanLockOptions(Item item, ItemModelTable models, Func<int, bool> feature)
    {
        var d = item?.Data;
        if (d == null) return false;
        if (IsArmor(d)) return feature(0x8a);
        if (WornEquipment.IsWeapon(d, models)) return feature(0x89);
        if (IsAccessory(d)) return feature(0x8b);
        if (d.IsPetItem) return feature(0x9b);
        return false;
    }

    /// <summary>FUN_140619760 (@0x140619760, :918): the lock item's name (the tag's item, FUN_141811980(1, id)) in the colour of
    /// the level, or of the item's own rank (GetItemRank) for 0; "" for no lock.</summary>
    public string LockItemText(int lockId, int level)
    {
        if (lockId == 0) return "";
        int id = Model.Tables.Items.TagItemId(lockId);
        int rank = level != 0 ? level : ItemTooltip.ItemRank(Model.Tables.Items, id);
        return Colored(Model.Tables.ItemName(id), rank);
    }

    string Colored(string name, int rank) => $"<FONT color='#{Model.Tables.Items.TextColor(rank):x}'>{name}</FONT>";

    /// <summary>CItem::FUN_140528160 (item.cpp:2313): the item's name (FUN_140527b10) in its rarity's colour (FUN_14183e9c0).</summary>
    string ColoredName(Item item) => Colored(Tip.Name(item), item.Rarity);

    int LockId(Item item) => LockItemId(item, Model.Tables.ItemModels);
    int LockLevel(Item item) => LockItemLevel(item, Model.IsFeatureEnabled);

    /// <summary>FUN_1412a1c80 (:932): the have-count of an item's own stringTag (FUN_140a5f7b0(tag, 0)); 0 without a tag.</summary>
    int HaveOf(Item item)
    {
        if (item?.Data == null) return 0;
        int tag = ItemTags.ByName(item.Data.StringTag);
        return tag != 0 ? CountByTag(tag, 0) : 0;
    }

    /// <summary>The rate of the equipment's ability 0xa9 as the sale's second rate: (uint)(rate * 10000).</summary>
    uint AbilitySale() => (uint)(long)(AbilityRate() * 10000.0f);

    // ---- the price -------------------------------------------------------------------------------------------------

    /// <summary>
    /// CanPayRemakePrice (@0x1412a0940, :775): each ingredient slot's item (its count, discounted when there is a sale) against its
    /// tag's have-count; a short meso row (tag 0x60) sets the fee (assigned, not summed), any other short row fails with
    /// s_itemremake_error_server_lack_price; then the meso against the fee.
    /// </summary>
    public bool CanPayRemakePrice(Item item)
    {
        if (item == null) return false;
        int sale = Sale(SaleRate(item.Data), AbilitySale(), out uint discount);
        long fee = 0;
        foreach (var n in names1b8)
        {
            if (!Model.ItemSlots.TryGetValue(n, out var slot)) continue;                // FUN_1412a0900
            var si = slot.Item;
            if (si?.Data == null) continue;
            int need = (int)si.Count;
            int price = sale != 0 ? DiscountedIngredientCount(need, discount, Model.Tables.IngredientFeeReduceLimit) : need;
            int have = HaveOf(si);
            if (have < price)
            {
                if (ItemTags.ByName(si.Data.StringTag) == MesoTag)
                {
                    fee = (long)(price - have) * FeePerUnit;
                    continue;
                }
                Notice("s_itemremake_error_server_lack_price");                        // FUN_1412752d0(key, 1)
                return false;
            }
        }
        if (Meso() < fee)
        {
            Notice("s_itemremake_error_server_lack_price");
            return false;
        }
        return true;
    }

    /// <summary>GetIngredientCountText: have / need, the lack variant under.</summary>
    public string IngredientCountText(int have, int need) =>
        have < need ? Fmt("s_common_cur_max_ingredient_lack", have, need) : Fmt("s_common_cur_max_ingredient", have, need);

    /// <summary>
    /// FUN_1412a0e30 (:823): one entry per ingredient (its id, else the tag's item, at GetItemRank, InitWithCount with the
    /// undiscounted count): its slot "{type}.ingredient.{i}" and the have / need text; a short tag 0x60 row sets the fee. Then
    /// saleDesc (s_itemremake_sale_desc for the game rule's sale, s_itemremake_sa_sale_desc for the ability's, in percent) and,
    /// with a fee, remakeFee.
    /// </summary>
    void AddIngredients(RemakeInfo m, Item item, List<EnchantIngredient> ingredients)
    {
        if (item?.Data == null) return;
        int sale = Sale(SaleRate(item.Data), AbilitySale(), out uint discount);
        long fee = 0;
        for (int i = 0; i < (ingredients?.Count ?? 0); i++)
        {
            var g = ingredients[i];
            if (g.ItemId == 0 && g.Tag == 0) continue;                                // CIngredientInfo::IsEmpty
            int itemId = g.ItemId != 0 ? g.ItemId : Model.Tables.Items.TagItemId(g.Tag);
            var it = Item.Create(Model.Tables.Items, itemId, ItemTooltip.ItemRank(Model.Tables.Items, itemId));
            if (it == null) continue;                                                 // InitWithCount fails
            it.Count = (uint)g.Count;                                                 // InitWithCount: m_6c as given, no slot cap
            int have = HaveOf(it);
            string key = IngredientPrefix + i.ToString(CultureInfo.InvariantCulture);
            m.Ingredients.Add(new(BindItemToSlot(it, key, names1b8), IngredientCountText(have, g.Count)));
            if (g.Tag == MesoTag && g.Count > have) fee = (long)(g.Count - have) * FeePerUnit;
        }
        m.SaleDesc = sale == 1 ? Fmt("s_itemremake_sale_desc", discount * 0.01f)
            : sale == 2 ? Fmt("s_itemremake_sa_sale_desc", discount * 0.01f) : "";
        if (fee > 0) m.Fee = Fmt("s_itemenchant_fee", AchieveTexts.Group(fee));
    }

    // ---- the callbacks -----------------------------------------------------------------------------------------------

    /// <summary>FUN_140718350: the movie's uid string as the client parses it (_wcstoui64).</summary>
    static long ParseUid(object a) => unchecked((long)Ms2.Formats.World.ReservedWords.ParseUInt64(a?.ToString() ?? ""));

    /// <summary>vfunc_28 (@0x14129d4d0, :259). onClickForceRemake and onClickCompareEnchant are the debug buttons (not ported).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onselectitem":
                picked = 0;         // the movie marks what is chosen in it by itself
                if (args.Length > 0) SendChangeAttributesMode4(ParseUid(args[0]));
                return true;
            case "onclickremake":
                if (args.Length > 0) OnClickRemake(ParseUid(args[0]), args.Length > 1 ? Rt.ToInt32(args[1]) : 0);
                return true;
            case "onendremakeani":
                if (Shown) TalkModify?.Invoke(0x66);                          // OnEndRemakeAni (@0x14129f6f0)
                return true;
            case "onclickapply":
                if (args.Length > 0) OnClickApply(Rt.ToInt32(args[0]));
                return true;
            case "getenablelockoption":
                if (args.Length > 0) GetEnableLockOption(args[0]);
                return false;
        }
        return false;
    }

    /// <summary>
    /// GMS2 local ingredient formula: calcGetItemRemakeIngredientNew(equipSubtype, remakeCount, rarity, limitLevel) in
    /// GMS2 Precompiled.m2d (luapack64.o, NA locale), called by GMS2 UIItemRemakeOptionDialog::onSelectItem (@0x1409ec180).
    /// </summary>
    public static List<EnchantIngredient> Gms2RemakeIngredients(Item item)
    {
        var d = item?.Data;
        if (d == null) return new();
        int sub = d.EquipSubtype;
        int slotScore = sub is 22 or 30 or 32 or 33 or (>= 50 and <= 56) ? 2 : 1;
        string crystalTag = sub is (>= 30 and <= 34) or 40 or 41 or (>= 50 and <= 56) ? "RedCrystal"
            : sub is 12 or (>= 18 and <= 21) ? "GreenCrystal"
            : "BlueCrystal";
        int baseCrystal = crystalTag == "GreenCrystal" ? 5 : 1;
        int levelLimit = Math.Min(50, d.LevelLimit);
        int c1 = (int)Math.Floor(baseCrystal * (1.0 + (levelLimit - 50) / 10.0)) * slotScore;
        int cnt = Math.Min(item.Record?.RemakeCount ?? 0, 14);
        double rate = cnt < 10 ? 1.25 : 1.24;
        int c2 = item.Rarity <= 4 ? (int)Math.Floor(200.0 * Math.Pow(rate, cnt)) * slotScore
            : item.Rarity == 5 ? 400 * (cnt + 1) * slotScore
            : 600 * (cnt + 1) * slotScore;
        int c3 = (11 + cnt + Math.Max(0, levelLimit - 50)) * slotScore;
        if (item.Rarity >= 5)
        {
            c3 *= 15;
            c1 *= 5;
        }
        return new List<EnchantIngredient>
        {
            new(0, ItemTags.ByName(crystalTag), Math.Max(1, c1)),
            new(0, ItemTags.ByName("CrystalPiece"), Math.Max(1, c2)),
            new(0, ItemTags.ByName("MetaCell"), Math.Max(1, c3)),
        };
    }

    /// <summary>SendChangeAttributesMode4 (@0x14129f740, :602): before the open answer nothing; an item that is gone or can not
    /// be remade gives its notice (the latter also clears the slot); else mode 4 with the uid on KMS, or local ingredient
    /// calculation via calcGetItemRemakeIngredientNew on GMS2 (@0x1409ec180).</summary>
    public void SendChangeAttributesMode4(long uid)
    {
        if (State == 0) return;
        if (Confirming) { CloseBox(confirming); confirming = null; }      // it asks about the item chosen before
        var item = FindItem(uid);
        if (item == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        if (!ItemTooltip.CanRemakeOption(item, RemakeMode))
        {
            Notice("s_itemremake_error_server_impossible");
            ReleaseSlotKeys();
            InitSlot();
            return;
        }
        if (Gms2)
        {
            ShowSelectedItem(item, Gms2RemakeIngredients(item));
            return;
        }
        selecting = true;
        selectedAt = Clock();
        Send(ChangeAttributesRequest.Select(item.Uid));
    }

    /// <summary>
    /// OnClickRemake (@0x14129e950, :487): no option to lock starts the remake (StartRemake with the price test). With one, the
    /// item must be held, the price paid and the kind have a lock item; then s_itemremake_ask_lock_item_option asks, and a yes
    /// (OnLockOptionConfirm @0x1412a2a50) sends without the price test.
    /// </summary>
    public void OnClickRemake(long uid, int option)
    {
        if (State == 3 || Confirming || Native != null && Waits != RemakeWait.None) return;      // 3: one is paid and not chosen yet
        if (option < 0) { StartRemake(uid, option, true); return; }
        var item = FindItem(uid);
        if (item?.Data == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        if (!CanPayRemakePrice(item)) return;
        int lockId = LockId(item);
        if (lockId == 0) { Notice("s_itemremake_error_server_impossible"); return; }
        string ask = Fmt("s_itemremake_ask_lock_item_option", LockItemText(lockId, LockLevel(item)));
        var box = MessageBoxQueue.CreateWithCallback(ask, 1, (b, _) =>                   // ShowYesNoMessageBox
        {
            if (b == 0 && !closing) SendRemakeRequest(uid, option, false);
            return true;
        });
        box.Append(uid);
        box.Append(option);
        Ask(confirming = box);
    }

    /// <summary>
    /// StartRemake (@0x1412a1d40, :944): the item must be held and remakeable, and with <paramref name="confirm"/> the price paid. An
    /// item of rarity 5 or more with a high roll (FUN_1409e4950) asks first in box 0x11 with the item, its high-roll rows and
    /// s_itemremake_ask_high_sa_item_option (buttons 0x475 / 0x476); a yes sends (FUN_1412a0650 @0x1412a0650), a no clears the
    /// pick. Else it sends at once.
    /// </summary>
    public void StartRemake(long uid, int option, bool confirm)
    {
        var item = FindItem(uid);
        if (item?.Data == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        if (!ItemTooltip.CanRemakeOption(item, RemakeMode)) { Notice("s_itemremake_error_server_impossible"); return; }
        if (confirm && !CanPayRemakePrice(item)) return;
        string highSa = Tip.RemakeHighRollText(item, out bool best);
        if (item.Rarity >= 5 && best)
        {
            var box = MessageBoxQueue.Create(0x11, highSa + "\n" + T("s_itemremake_ask_high_sa_item_option"), null, "");
            box.Callback = (b, _) =>
            {
                if (closing) return true;
                if (b == 0) SendRemakeRequest(uid, option, confirm);
                else
                {
                    ResetSelection();
                    ReleaseSlotKeys();
                    InitSlot();
                }
                return true;
            };
            box.ItemUid = item.Uid;
            box.SetItemEntry(item, Tip.Name(item), 1, 0, -1, -1, 1, Model.Tables.Items.TextColor);
            box.SetButtonLabelIds(0x475, 0x476, 0);
            box.Append(uid);
            box.Append(option);                                                        // FUN_140f73320(box, bConfirm): the closure
            Ask(confirming = box);
            return;
        }
        SendRemakeRequest(uid, option, confirm);
    }

    /// <summary>A change without a lock would be sent at once: <see cref="StartRemake"/> asks only for a rare item with a high roll.</summary>
    internal bool SendsUnasked(long uid)
    {
        if (State == 3 || Confirming || Waits != RemakeWait.None || FindItem(uid) is not { Data: not null } item) return false;
        Tip.RemakeHighRollText(item, out bool best);
        return item.Rarity < 5 || !best;
    }

    /// <summary>
    /// SendRemakeRequest (@0x1412a2380, :988): the item checks of StartRemake again; with an option to lock, more than one row, a
    /// lock item kind and one held (FUN_140a5f7b0(lock, level) &gt; 0) are needed, and the option's stat or special
    /// (Unk_RemakeStat::FUN_140619290) is locked. Then mode 0, input off, state 3.
    /// </summary>
    public void SendRemakeRequest(long uid, int option, bool confirm)
    {
        var item = FindItem(uid);
        if (item?.Data == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        if (!ItemTooltip.CanRemakeOption(item, RemakeMode)) { Notice("s_itemremake_error_server_impossible"); return; }
        if (confirm && !CanPayRemakePrice(item)) return;
        var locks = new List<RemakeLock>();
        if (option >= 0)
        {
            if (OptionCount <= 1) { NoticeBox(T("s_itemremake_notice_disable_lock_item_option_error_count")); return; }
            int lockId = LockId(item);
            if (lockId == 0) { Notice("s_itemremake_error_server_impossible"); return; }
            int level = LockLevel(item);
            if (CountByTag(lockId, level) <= 0)
            {
                NoticeBox(Fmt("s_itemremake_notice_disable_lock_item_option_when_click_remake", LockItemText(lockId, level)));
                return;
            }
            if (Tip.RemakeOptionLock(item, RemakeMode, option, out int index, out int value))
                locks.Add(new RemakeLock((byte)index, (short)value));
        }
        Send(ChangeAttributesRequest.Remake(uid, locks.ToArray()));
        SetInputEnabled(false);
        State = 3;
    }

    /// <summary>
    /// OnClickApply (@0x14129ed90, :520): state 4; select -1 fails with its notice. The new item sends mode 2 with its uid, the old
    /// one mode 3 [1]; the movie's selectComplete gets the picked item's options and slot, and the client stores the picked item
    /// at once (FUN_1412a1650, before the server's kind 2), fills the bag again, talks 0x67 and keeps the pick only after mode 2.
    /// A null pick crashes the client (picked-&gt;GetItemUid); here it does nothing.
    /// </summary>
    public void OnClickApply(int select)
    {
        if (!Shown || Native != null && (State == 4 || New == null)) return;      // a second press keeps nothing twice
        State = 4;
        if (select == -1) { Notice("s_itemremake_error_server_fail_apply_option"); return; }
        var picked = select == 0 ? Cur : New;
        if (picked == null) return;
        bool applied = false;
        if (ReferenceEquals(picked, New))
        {
            Send(ChangeAttributesRequest.Apply(picked.Uid));
            applied = true;
        }
        else if (!Gms2) Send(ChangeAttributesRequest.Keep());
        string final = Tip.RemakeOptionText("s_itemremake_final_random_option", picked, RemakeMode, true, out int rows);
        var kept = new RemakeFinal { Text = final, OptionCount = (uint)rows, Binding = BindItemToSlot(picked, ResultSlot, names198) };
        if (Native != null) Native.Applied(kept); else Host.Invoke(Ani, "selectComplete", kept.ToAs(Host));
        Store(picked);
        FillBag();
        TalkModify?.Invoke(0x67);
        PlaySound?.Invoke("Enchant_SuccessEffect");
        if (!applied) New = Cur = null;
    }

    /// <summary>GetEnableLockOption (@0x14129f360, :566): the movie's object gets value: the lock can be used (more than one row, a
    /// lock item kind and one held); else a notice box says why.</summary>
    void GetEnableLockOption(object result)
    {
        if (!Shown || result == null || result is Undefined) return;
        if (LockAllowed() is { } enable) Host.Set(result, "value", enable);
    }

    /// <summary>Whether one attribute of the picked item can be kept, with the box that says why not; null without a picked item.</summary>
    bool? LockAllowed()
    {
        if (Cur == null) return null;
        bool enable = false;
        if (OptionCount <= 1) NoticeBox(T("s_itemremake_notice_disable_lock_item_option_error_count"));
        else
        {
            int lockId = LockId(Cur);
            if (lockId != 0)
            {
                int level = LockLevel(Cur);
                if (CountByTag(lockId, level) > 0) enable = true;
                else NoticeBox(Fmt("s_itemremake_notice_disable_lock_item_option", LockItemText(lockId, level)));
            }
        }
        return enable;
    }

    /// <summary>The lock test of the movie's lock button, as the movie asks it (GetEnableLockOption's value).</summary>
    public bool LockEnabled() => Shown && LockAllowed() == true;

    /// <summary>OnGameEventChanged (@0x14129dc60, :355): a SaleRemake change with an item picked (state 2) asks for it again.</summary>
    public void OnGameEventChanged(string eventName)
    {
        if (!Shown || State != 2 || Cur == null) return;
        if (eventName == "SaleRemake") SendChangeAttributesMode4(Cur.Uid);
    }

    /// <summary>ResetSelection (@0x1412a2ac0, :1050).</summary>
    void ResetSelection()
    {
        Cur = New = null;
        OptionCount = 0;
    }

    // ---- the answers -------------------------------------------------------------------------------------------------

    /// <summary>
    /// vfunc_79 (KMS @0x14129daa0, :322; GMS2 @0x1409eaaf0): without the movie nothing; else input on and the kind's handler.
    /// <paramref name="readBody"/> reads the item body that follows (CItem::ReadFromStream into a copy of the given record).
    /// GMS2 handles kinds 1 (remake result), 2 (applied), 4 (OnRemakeError) and 6 (GM debug resend).
    /// </summary>
    public void OnPacket(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (Host?.Entity == null || closing || !Shown) return;
        // an item chosen just before the remake was sent: its answer comes first and must not take the place of the item remade
        if (!Gms2 && !p.IsGms2 && p.Kind == 4 && State == 3 && (locked || New != null)) return;
        SetInputEnabled(true);
        selecting = false;
        Answer(p, readBody);
        if (bagMoved && State is not (0 or 3) && !closing) TakeBag();
    }

    void Answer(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (Gms2 || p.IsGms2)
        {
            switch (p.Kind)
            {
                case 1: OnRemakeResult(p, readBody); break;
                case 2: OnApplied(p, readBody); break;
                case 4: OnRemakeError(p); break;
                case 6: DebugResend?.Invoke(); break;
            }
            return;
        }
        switch (p.Kind)
        {
            case 6: OnLastResult(p, readBody); break;
            case 4: OnItemAccepted(p); break;
            case 1: OnRemakeResult(p, readBody); break;
            case 2: OnApplied(p, readBody); break;
            case 5: OnRemakeError(p); break;
            case 8: DebugResend?.Invoke(); break;
        }
    }

    /// <summary>A copy of <paramref name="item"/> (CItem::Clone) with the body read over its record.</summary>
    static Item Remade(Item item, Func<EquipItem, EquipItem> readBody)
    {
        var n = item.Clone();
        if (readBody != null && item.Record != null) n.Record = readBody(item.Record);
        return n;
    }

    /// <summary>FUN_1412a2c50 (:1069): the remake left from before the window opened. 0: none; 2, or the item gone: its notice; an
    /// item that can not be remade: impossible; else the item is picked, the movie told its uid and the old result shown.</summary>
    void OnLastResult(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (p.Result == 0) { State = 1; PickFirst(); return; }
        if (p.Result == 2) { ShowPrevOptionItemNotExist(p.ItemId); State = 1; PickFirst(); return; }
        FirstItem = 0;      // the old result is to be answered first
        var item = FindItem(p.Uid);
        if (item == null) { ShowPrevOptionItemNotExist(p.ItemId); State = 1; return; }
        if (!ItemTooltip.CanRemakeOption(item, 2))
        {
            Notice("s_itemremake_error_server_impossible");
            State = 1;
            return;
        }
        State = 3;
        Cur = item;
        if (Native == null) Host.Invoke(Ani, "setLastItemGUID", Host.Obj(("lastItemGUID", item.Uid.ToString(CultureInfo.InvariantCulture))));
        New = Remade(Cur, readBody);
        SetRemakeCount(Cur, New);
        ShowRemakeResult(Cur, New);
    }

    /// <summary>CItem::SetRemakeCount(next's): the held item's count follows the remade copy, on the held item itself (m_cur is the
    /// bag's CItem), after the server's answer.</summary>
    static void SetRemakeCount(Item cur, Item next)
    {
        if (cur.Record == null || next.Record == null || ReferenceEquals(cur.Record, next.Record)) return;
        cur.Record.RemakeCount = next.Record.RemakeCount;
    }

    /// <summary>ShowPrevOptionItemNotExist (@0x1412a2b40, :1060): a type 0 box and a chat line (0x14) naming the item.</summary>
    void ShowPrevOptionItemNotExist(int itemId)
    {
        string text = Fmt("s_itemremake_error_prev_option_item_not_exist", Model.Tables.ItemName(itemId));
        Ask(MessageBoxQueue.Create(0, text, null, ""));
        ChatLine?.Invoke(text, 0x14);
    }

    /// <summary>
    /// FUN_14129f940 (:626): the server accepted the pick. The pick resets and state is 2; an item that is gone or can not be
    /// remade gives its notice; else it is picked and playEnchant gets its name, remake count, slot, ingredients, options and the
    /// lock flag; then talk 100 and the choice sound. The debug buttons stay hidden (not debug mode).
    /// </summary>
    void OnItemAccepted(ChangeAttributesPacket p)
    {
        ResetSelection();
        State = 2;
        var item = FindItem(p.Uid);
        if (item == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        if (!ItemTooltip.CanRemakeOption(item, RemakeMode))
        {
            Notice("s_itemremake_error_server_impossible");
            ReleaseSlotKeys();
            InitSlot();
            return;
        }
        ShowSelectedItem(item, p.Ingredients);
    }

    void ShowSelectedItem(Item item, List<EnchantIngredient> ingredients)
    {
        ResetSelection();
        State = 2;
        ReleaseSlotKeys();
        Cur = item;
        lastIngredients = ingredients;
        var m = new RemakeInfo
        {
            ItemName = ColoredName(item), Uid = item.Uid,
            Count = Fmt("s_itemremake_remake_count", item.Record?.RemakeCount ?? 0),
            EnchantItem = BindItemToSlot(item, SelectedSlot, names198),               // FUN_1412a0cd0
        };
        AddIngredients(m, item, ingredients);
        m.Option = Tip.RemakeOptionText("s_itemremake_cur_random_option", item, RemakeMode, true, out int count);
        m.EnableLock = CanLockOptions(item, Model.Tables.ItemModels, Model.IsFeatureEnabled);
        OptionCount = count;
        m.OptionCount = (uint)count;
        if (Native != null) Native.Show(m);
        else
        {
            Host.Invoke(Ani, "playEnchant", m.ToAs(Host));
            if (picked == item.Uid) ItemEnchantDialogController.ChooseShown(Host, Ani);
        }
        picked = 0;
        TalkModify?.Invoke(100);
        PlaySound?.Invoke("Enchant_ItemChoice");
        if (Native == null && Host.Child("remakeOptionInfo", Ani) is { } info)
            foreach (var n in new[] { "m_debugBtnFillIngredientUnit", "m_debugBtnFillIngredient" })
                if (Host.Child(n, info) is { } b) Host.Set(b, "visible", false);
    }

    /// <summary>FUN_1412a30f0 (:1110): the remade copy of the picked item; with the item still held the old and new options are
    /// shown. No pick crashes the client (m_cur-&gt;Clone); here it does nothing.</summary>
    void OnRemakeResult(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (Cur == null) return;
        New = Remade(Cur, readBody);
        SetRemakeCount(Cur, New);
        if (FindItem(p.ApplyUid) == null) { Notice("s_itemremake_error_server_not_in_inven"); return; }
        ShowRemakeResult(Cur, New);
    }

    /// <summary>FUN_1412a3330 (:1131): the applied item, read over the new copy; when its uid is the new one's it is stored and the
    /// pick ends.</summary>
    void OnApplied(ChangeAttributesPacket p, Func<EquipItem, EquipItem> readBody)
    {
        if (New == null) return;
        var applied = Remade(New, readBody);
        New = applied;
        if (p.ApplyUid != New.Uid) return;
        Store(New);
        New = Cur = null;
    }

    /// <summary>ShowRemakeResult (@0x1412a1790, :897): the name, count, result slot and the old and new options (index 0
    /// selected), then the progress sound.</summary>
    void ShowRemakeResult(Item cur, Item next)
    {
        string stat0 = Tip.RemakeOptionText("s_itemremake_cur_random_option", cur, RemakeMode, true, out int count0);
        string stat1 = Tip.RemakeOptionText("s_itemremake_new_random_option", next, RemakeMode, true, out int count1);
        var m = new RemakeResult
        {
            ItemName = ColoredName(cur), Uid = cur.Uid, Before = stat0, After = stat1, BeforeCount = (uint)count0, AfterCount = (uint)count1,
            Count = Fmt("s_itemremake_remake_count", cur.Record?.RemakeCount ?? 0),
            Binding = BindItemToSlot(cur, ResultSlot, names198),
        };
        if (Native != null) Native.Result(m); else Host.Invoke(Ani, "setEnchantResult", m.ToAs(Host));
        PlaySound?.Invoke("Enchant_Progress");
    }

    /// <summary>OnRemakeError (@0x1412a34f0, :1152): a remake out (state 3) with flag 0 goes back to the pick (2); the code's
    /// notice is formatted with the flag and the code.</summary>
    void OnRemakeError(ChangeAttributesPacket p)
    {
        if (State == 3 && p.Flag == 0) State = 2;
        if (State == 4 && Cur != null && New != null)
        {
            // the new attributes were taken at once, and the server has not kept them: the item has its old ones again. The client
            // goes on showing the new ones until the next login.
            Store(Cur);
            ResetSelection();
            ReleaseSlotKeys();
            InitSlot();
            FillBag();
        }
        string key = p.Code switch
        {
            1 => "s_itemremake_error_server_not_in_inven",
            2 => "s_itemremake_error_server_impossible",
            3 or 4 => "s_itemremake_error_server_null_status",
            5 => "s_itemremake_error_server_lack_price",
            6 or 7 => "s_itemremake_error_server_fail_apply_option",
            9 => "s_itemremake_error_server_fail_lack_lock_consume_item",
            10 => "s_content_shutdown_notice",
            _ => "s_itemremake_error_server_default",
        };
        NoticeText?.Invoke(Fmt(key, (int)p.Flag, p.Code));
    }

    // ---- IDragSlotOwner ----------------------------------------------------------------------------------------------

    public bool IsDragSlot(string name) => IsOwnSlot(name);
    public void RefreshSlot(string name) { if (!IsDragSlot(name)) return; if (Native != null) Native.SlotChanged(name); else Host.Push(name); }
    public void SlotDragStarted(string name) { }
    public void SlotDropUnresolved(string name) => RefreshSlot(name);
    public void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner) => sourceOwner?.RefreshSlot(source);
}
