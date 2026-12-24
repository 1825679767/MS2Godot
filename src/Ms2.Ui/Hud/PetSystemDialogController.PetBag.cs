using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>A drag slot owner whose slots hold pet bag items (PetSlot, AsPetSlot @0x140dbc0d0).</summary>
public interface IPetSlotOwner : IDragSlotOwner
{
    /// <summary>PetSlot::GetPetItemUid (@0x140dbb060): the slot's pet bag item uid (0 for an empty slot); null for a name that
    /// is not one of the pet bag's slots.</summary>
    long? PetSlotUid(string name);
}

/// <summary>
/// The pet bag on the petInfo page: the slot bag (PetSlotBag, petslot.cpp 0x140dbc370-0x140dbc9f0) of
/// PetInfoInventory::vfunc_4 and the moves of CPetInventory (petmanager.cpp:476-590) that its slots and the inventory's
/// slots start.
/// </summary>
public partial class PetSystemDialogController : IPetSlotOwner
{
    /// <summary>The bag's name (PetInfoInventory m_strBag); its slots are "&lt;bag&gt;.&lt;i&gt;" (DragSlotBag::vfunc_15).</summary>
    public const string PetBagName = "PetInfoInventory";
    /// <summary>PetSlot::vfunc_8 (@0x140dbbda0): ASSlot(2) with the flags 0x1c01f.</summary>
    public const int PetBagSlotFlags = 0x1c01f;
    /// <summary>PetSlot::vfunc_0 (@0x140dbb860): ASTooltip(the player, 0x80, 2).</summary>
    public const int PetBagTipFlags = 0x80;

    /// <summary>CPetManager::GetInventory: the summoned pet's bag; null without the HUD.</summary>
    public Func<PetInventory> PetBag = () => null;
    /// <summary>FUN_140a661e0 of an item id (<see cref="Ms2.Ui.Items.SurvivalItemRule"/>): refused, its notice shown.</summary>
    public Func<int, bool> SurvivalRefused = _ => false;
    /// <summary>FUN_140c8dab0(GetInstrumentManager()): the score item being played, 0 when none.</summary>
    public Func<long> PlayingScoreUid = () => 0;
    /// <summary>g_143ab2a90, the inventory (TabOfItem FUN_140a617f0, SlotForIncoming FUN_140a612b0).</summary>
    public Func<InventoryView> InventoryBag = () => null;
    /// <summary>PlayItemSoundByUid (invenslot.cpp:433): the inventory's item of the uid plays its sound (none for a uid the
    /// inventory does not hold, which is every pet bag item).</summary>
    public Action<long> ItemSoundByUid = _ => { };
    /// <summary>The Shift key (the double click is not a use with it, NotifyDragSlot::SlotUse).</summary>
    public Func<bool> ShiftHeld = () => false;
    /// <summary>CInputKeyHandler::IsActionKeyDown(0x49406, 0, 0) (MS2DragSlot::vfunc_19, PetSlot::SetEnabled(true), petslot.cpp:139).</summary>
    public Func<int, bool> ActionKeyDown = _ => false;
    /// <summary>ItemPreviewMgr::IsHudOn (ms2dragslot.cpp:53).</summary>
    public Func<bool> IsPreviewHudOn = () => true;
    /// <summary>ItemPreviewMgr::OpenPreview(item, 0) (MS2DragSlot::vfunc_16 @0x140a7bbd0, ms2dragslot.cpp:46-56).</summary>
    public Action<Item> PreviewItem;
    /// <summary>MyPC::FUN_14152e2f0: the worn item a bag item is compared with; null when none.</summary>
    public Func<Item, Item> WornFor = _ => null;
    /// <summary><see cref="InventoryController.PlayDaggerSwap"/>: the bag item and the worn item its tooltip compares.</summary>
    public Action<Item, Item> DaggerSwap = (_, _) => { };

    long[] petSlots;                                   // each PetSlot's m_nPetItemUid; null while the bag is not made
    PetInventory petBagEvents;                         // the model the bag listens to (the item hub, FUN_1419cae20)

    public int BagUsed => Own ? PetBag()?.UsedSlotCount ?? 0 : 0;
    public int BagSlots => Own ? PetBag()?.SlotCount ?? 0 : (int)(PetRow?.SlotNum ?? 0);

    /// <summary>The pet bag is made (CreatePetSlotBag ran, FUN_140dbc420 not yet).</summary>
    public bool HasPetBagSlots => petSlots != null;
    public static string PetBagSlot(int index) => PetBagName + "." + index.ToString(CultureInfo.InvariantCulture);

    /// <summary>The slot index of a pet bag binding name, -1 for any other name or while the bag is not made.</summary>
    public int PetBagIndex(string name)
    {
        if (petSlots == null || name == null || !name.StartsWith(PetBagName + ".", StringComparison.Ordinal)) return -1;
        return int.TryParse(name.AsSpan(PetBagName.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int i)
               && i < petSlots.Length ? i : -1;
    }

    public long? PetSlotUid(string name) => PetBagIndex(name) is int i and >= 0 ? petSlots[i] : null;

    /// <summary>CreatePetSlotBag (@0x140dbc370) of <paramref name="count"/> slots: each slot's uid is GetItemUidByIndex
    /// (@0x140dbc8b0, the bag item whose slot is that index, else 0); the bag listens to the item events (the ctor's
    /// FUN_1419cae20). A bag already made is released first.</summary>
    public void CreatePetBagSlots(int count)
    {
        ReleasePetBagSlots();
        var model = PetBag();
        petSlots = new long[Math.Max(0, count)];
        for (int i = 0; i < petSlots.Length; i++) petSlots[i] = model?.ItemBySlot(i)?.Uid ?? 0;
        if (model == null) return;
        petBagEvents = model;
        model.ItemAdded += OnPetBagAdded;
        model.ItemRemoved += OnPetBagRemoved;
        model.ItemChanged += OnPetBagChanged;
    }

    /// <summary>FUN_140dbc420: the bag's slots cleared and the binding dropped; the dtor leaves the item events
    /// (FUN_1419caeb0).</summary>
    public void ReleasePetBagSlots()
    {
        if (petBagEvents != null)
        {
            petBagEvents.ItemAdded -= OnPetBagAdded;
            petBagEvents.ItemRemoved -= OnPetBagRemoved;
            petBagEvents.ItemChanged -= OnPetBagChanged;
            petBagEvents = null;
        }
        petSlots = null;
    }

    /// <summary>vfunc_il1 (@0x140dbc5c0): the events reach the bag while the window is open and not closing.</summary>
    bool PetBagListens => !closing && !IsClosed;

    /// <summary>vfunc_il6 (@0x140dbc610): the item's slot gets its uid and is pushed; then the window's event 3.</summary>
    void OnPetBagAdded(EquipItem it)
    {
        if (!PetBagListens) return;
        SetPetSlot(it.InventorySlot, it.Uid);
        NotifyPage(3);
    }

    /// <summary>vfunc_il7 (@0x140dbc6b0): the item's slot cleared (PetSlot::vfunc_11, @0x140dbb1d0: the uid 0, then
    /// DragSlot's clear pushes it); then the window's event 4.</summary>
    void OnPetBagRemoved(EquipItem it)
    {
        if (!PetBagListens) return;
        SetPetSlot(it.InventorySlot, 0);
        NotifyPage(4);
    }

    /// <summary>vfunc_il8 (@0x140dbc730): as vfunc_il6, then the window's event 5.</summary>
    void OnPetBagChanged(EquipItem it)
    {
        if (!PetBagListens) return;
        SetPetSlot(it.InventorySlot, it.Uid);
        NotifyPage(5);
    }

    void SetPetSlot(int index, long uid)
    {
        if (petSlots == null || (uint)index >= (uint)petSlots.Length) return;
        petSlots[index] = uid;
        Host?.Push(PetBagSlot(index));
    }

    EquipItem PetSlotItem(int index) =>
        petSlots != null && (uint)index < (uint)petSlots.Length && petSlots[index] != 0 ? PetBag()?.ItemByUid(petSlots[index]) : null;

    Item AsItem(EquipItem e) => e != null && Model != null ? InventoryController.ToItem(e, Model.Tables.Items) : null;

    /// <summary>PetSlot's UIQuestEventListener slots 1, 2 and 5 (vfunc_o178_1/2/5 @0x140dbbf80-bfe0, petslot.cpp:372-393) call
    /// RefreshIfUsedByQuest (:395): a slot whose item a quest uses is refreshed (vfunc_10), the pet bag's and the card and
    /// consume bags' alike.</summary>
    public void OnQuestChanged()
    {
        if (Host?.Entity == null || Model == null) return;
        if (petSlots != null)
            for (int i = 0; i < petSlots.Length; i++)
                if (PetSlotItem(i) is { } pe && Model.MayBeUsedByQuest(pe.Id) && Model.IsItemUsedByQuest(AsItem(pe))) Host.Push(PetBagSlot(i));
        foreach (var b in bags.Values)
            for (int i = 0; i < b.Slots; i++)
                if (b.TryEntry(i, out var e) && Model.IsItemUsedByQuest(FindItem(e.Uid))) Host.Push(b.SlotName(i));
    }

    /// <summary>The player state the bag slots' cooldowns are read with; null shows none.</summary>
    public Func<Skills.SlotWorld> SlotWorld;

    /// <summary>Each pet bag slot's own AS object (DragSlot's m_value18), which the cooldown events call.</summary>
    readonly Dictionary<int, object> petSlotObjects = new();

    public override void OnBindData(string name, object data)
    {
        base.OnBindData(name, data);
        if (PetBagIndex(name) is int i and >= 0) petSlotObjects[i] = data;
    }

    protected internal override void OnUnload()
    {
        base.OnUnload();
        petSlotObjects.Clear();
    }

    /// <summary>PetSlot::vfunc_23 (@0x140dbbee0, petslot.cpp:360): NotifyCooldownStart with the slot item's skill
    /// (GetPetItemType) runs the slot's onCooldownStart(remain, total).</summary>
    public void OnCooldownStarted(ulong key) => EachCoolingSlot((w, id, slot) =>
    {
        if (Skills.SkillSlotState.NotifyCooldownStart(w, id, key, out float remain, out float total))
            Host.Invoke(slot, "onCooldownStart", (double)remain, (double)total);
    });

    /// <summary>PetSlot::vfunc_24 (@0x140dbbf30, petslot.cpp:366): the same for a cooldown that ended.</summary>
    public void OnCooldownEnded(ulong key) => EachCoolingSlot((w, id, slot) =>
    {
        if (Skills.SkillSlotState.NotifyCooldownEnd(w, id, key)) Host.Invoke(slot, "onCooldownEnd");
    });

    void EachCoolingSlot(Action<Skills.SlotWorld, uint, object> notify)
    {
        if (petSlots == null || SlotWorld == null || Model == null || Host == null || closing || IsClosed) return;
        Skills.SlotWorld w = null;
        for (int i = 0; i < petSlots.Length; i++)
        {
            if (!petSlotObjects.TryGetValue(i, out var slot) || slot == null || PetSlotItem(i) is not { } e) continue;
            int skill = Model.Tables.Items.Get(e.Id)?.SkillId ?? 0;
            if (skill > 0) notify(w ??= SlotWorld(), (uint)skill, slot);
        }
    }

    IEnumerable<string> PetBagBindings()
    {
        if (petSlots == null) yield break;
        for (int i = 0; i < petSlots.Length; i++) yield return PetBagSlot(i);
    }

    /// <summary>PetSlot::vfunc_8 (@0x140dbbda0): with the local player, ASSlot(2) of the slot's bag item with the flags
    /// 0x1c01f; none for an empty slot.</summary>
    object PetBagBinding(int index)
    {
        if (Model == null || !Model.HasLocalPlayer || AsItem(PetSlotItem(index)) is not { } item) return null;
        var s = new List<(string, object)>();
        return ItemSlot.Build(s, item, true, PetBagSlotFlags, Model, Model.ItemSlotSources) ? Host.Obj(s.ToArray()) : null;
    }

    /// <summary>PetSlot::vfunc_0 (@0x140dbb860): with the local player and the slot's item, the worn item it is compared with
    /// (MyPC::FUN_14152e2f0; none when that is the item itself), ASTooltip(the player, 0x80, 2).FUN_1409e13a0(worn, item),
    /// SetEnablePutonBoth("", vfunc_22: DragSlot's empty name), the dagger swap sound (:326-333, <see cref="DaggerSwap"/>), and
    /// the slot being enabled, SetEnablePreviewBoth(none, item).</summary>
    IDictionary<string, object> PetBagTooltip(int index)
    {
        if (Model == null || !Model.HasLocalPlayer || AsItem(PetSlotItem(index)) is not { } item) return new AsTooltip();
        var tip = new ItemTooltip(Model, PetBagTipFlags) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (tip.FillSkillBook(item)) return tip.Data;      // GMS2: a skill book beside the skill it teaches (petslot.cpp:327)
        var worn = WornFor(item);
        if (worn != null && worn.Uid == item.Uid) return new AsTooltip();
        if (!tip.FillCompare(worn, item)) return new AsTooltip();
        tip.SetEnablePutonBoth("", "");
        DaggerSwap(item, worn);
        tip.SetEnablePreviewBoth(null, item);
        return tip.Data;
    }

    /// <summary>
    /// NotifyDragSlot::SlotUse (notifydragslot.cpp:33) on a pet bag slot: button 0 without Shift is PetSlot::vfunc_13; button 1
    /// with action 0x49406 held is MS2DragSlot::vfunc_16 (@0x140a7bbd0, ms2dragslot.cpp:46-56; PetSlot calls SetEnabled(true) at
    /// petslot.cpp:139), else PetSlot::vfunc_14 (<see cref="PetSlotRightClick"/>).
    /// </summary>
    bool PetBagSlotUse(int index, object[] args)
    {
        int button = args.Length < 2 ? 0 : InventoryController.ArgInt(args[1]);
        if (button == 0) return !ShiftHeld() && PetSlotDoubleClick(index);
        if (button != 1) return false;
        if (ActionKeyDown(0x49406))
        {
            if (PreviewItem != null && AsItem(PetSlotItem(index)) is { } pv && IsPreviewHudOn())
                PreviewItem(pv);
            return true;
        }
        return PetSlotRightClick(index);
    }

    /// <summary>PetSlot::vfunc_13 (@0x140dbb240): an item of a use type (FUN_14053d150) opens box 0xc14 (it is used from the
    /// inventory, not the pet bag); 1. Anything else 0.</summary>
    public bool PetSlotDoubleClick(int index)
    {
        if (AsItem(PetSlotItem(index)) is not { } item || !item.Data.IsUseType) return false;
        ShowBox(MessageBoxQueue.Create(0, Id(0xc14), null, ""));
        return true;
    }

    /// <summary>PetSlot::vfunc_14 (@0x140dbb340): the slot's item back into the inventory: its tab (FUN_140a617f0) and the
    /// slot for its whole count (FUN_140a612b0), MoveItemFromPetInventory. 0 for an empty slot. With the auto item use
    /// dialog (0x4ef4) open the item goes in its rows instead (FUN_140f4fc40).</summary>
    public bool PetSlotRightClick(int index)
    {
        if (PetSlotItem(index) is not { } e) return false;
        if (AutoItemUseOpen())
        {
            if (AsItem(e) is { } item) AutoItemUseAdd(item);
            return true;
        }
        var inv = InventoryBag();
        int slot = -1;
        if (inv != null) slot = inv.SlotForIncoming(inv.TabOfItem(e.Id), e, e.Amount);
        MoveFromPetInventory(e, slot);
        return true;
    }

    /// <summary>
    /// PetSlot::vfunc_18 (@0x140dbb5c0), a slot dropped on pet bag slot <paramref name="to"/>: with the local player and the
    /// summoned pet's inventory item, another pet bag slot sends the move (mode 3) of its uid; an inventory slot moves its
    /// item in (MoveItemToPetInventory with this slot); both play PlayItemSoundByUid of the uid. The source slot is pushed
    /// again in every case.
    /// </summary>
    void PetBagDroppedOn(int to, string source, IDragSlotOwner sourceOwner)
    {
        if (Model != null && Model.HasLocalPlayer && FindItem(SummonUid()) != null)
        {
            if (sourceOwner is IPetSlotOwner pets && pets.PetSlotUid(source) is long from)
            {
                SendPetBagMove(from, to);
                ItemSoundByUid(from);
            }
            else if (sourceOwner is IInvenSlotOwner inv && inv.InvenSlotUid(source) is long uid)
            {
                if (inv.FindItem(uid) is { } item) MoveToPetInventory(item, to);
                ItemSoundByUid(uid);
            }
        }
        sourceOwner?.RefreshSlot(source);
    }

    /// <summary>InvenSlot::vfunc_18 (invenslot.cpp:1261-1269) with a pet bag slot dropped on inventory slot
    /// <paramref name="slot"/>: the pet bag item of the uid, MoveItemFromPetInventory to that slot and PlayItemSoundByUid.</summary>
    public void PetSlotDroppedOnInventory(long uid, int slot)
    {
        if (PetBag()?.ItemByUid(uid) is not { } e) return;
        MoveFromPetInventory(e, slot);
        ItemSoundByUid(uid);
    }

    /// <summary>InvenSlot::vfunc_14 case 14 (invenslot.cpp:1056-1066), the right click with the pet window open and a bag: no
    /// empty pet bag slot (FindEmptySlot) for an item of slotMax 1 or less is notice 0xf2 and 0; else MoveItemToPetInventory
    /// with slot 0 (the send then finds the slot when it is held).</summary>
    public bool PutFromInventory(Item item)
    {
        if (item == null) return false;
        if ((PetBag()?.FindEmptySlot() ?? -1) == -1 && item.Data.SlotMax <= 1)
        {
            NoticeText(Id(0xf2));
            return false;
        }
        MoveToPetInventory(item, 0);
        return true;
    }

    /// <summary>
    /// CPetInventory::MoveItemToPetInventory (@0x140c887b0): with the local player; a pet item is box 0xc16; an expired pet
    /// item of the player (FUN_1416769f0, the summoned uid) is box 0xc15; an item that asks no count (FUN_140526850) sends
    /// its whole count (mode 0); else the count box (type 5, common 0xc0f) with the slot, the uid and an input of the count
    /// (as many digits as slotMax), answered by <see cref="OnMoveToPetCountResult"/>. Unk_Inventory::FUN_140a661e0 is
    /// <see cref="SurvivalRefused"/>, asked after the pet item box.
    /// </summary>
    public void MoveToPetInventory(Item item, int slot)
    {
        if (item == null || Model == null || !Model.HasLocalPlayer) return;
        if (item.Data.IsPetItem)
        {
            ShowBox(MessageBoxQueue.Create(0, Id(0xc16), null, ""));
            return;
        }
        if (SurvivalRefused(item.Data.Id)) return;
        if (FindItem(SummonUid()) is { } pet && Expired(pet))
        {
            ShowBox(MessageBoxQueue.Create(0, Id(0xc15), null, ""));
            return;
        }
        if (!ItemTradeRules.AsksCount(item, ServerTime())) SendPetBagPut(item.Uid, slot, (int)item.Count);
        else ShowBox(CountBox(0xc0f, item, slot, OnMoveToPetCountResult));
    }

    /// <summary>CPetInventory::MoveItemFromPetInventory (@0x140c88c30): with the local player; an item that asks no count
    /// sends its whole count (mode 1); else the count box (type 5, common 0xc10), answered by
    /// <see cref="OnMoveFromPetCountResult"/>.</summary>
    public void MoveFromPetInventory(EquipItem e, int slot)
    {
        if (AsItem(e) is not { } item || !Model.HasLocalPlayer) return;
        if (SurvivalRefused(item.Data.Id)) return;
        if (!ItemTradeRules.AsksCount(item, ServerTime())) SendPetBagTake(item.Uid, slot, (int)item.Count);
        else ShowBox(CountBox(0xc10, item, slot, OnMoveFromPetCountResult));
    }

    MessageBoxData CountBox(int text, Item item, int slot, Func<int, MessageBoxData, bool> answer)
    {
        var box = MessageBoxQueue.CreateWithCallback(Id(text), 5, answer);
        box.InventorySlot = slot;
        box.ItemUid = item.Uid;
        box.SetInput(1, item.Count.ToString(CultureInfo.InvariantCulture), InventoryController.DigitCount((int)Math.Min(item.Data.SlotMax, int.MaxValue)), 0, 0);
        return box;
    }

    /// <summary>OnMoveToPetCountResult (@0x140c88650): the yes sends mode 0 of the box's uid and slot with the input's count
    /// (_wtoi of the text trimmed of ','); true.</summary>
    public bool OnMoveToPetCountResult(int button, MessageBoxData box)
    {
        if (button == 0) SendPetBagPut(box.ItemUid, box.InventorySlot, Wtoi((InputText(box) ?? "").Trim(',')));
        return true;
    }

    /// <summary>OnMoveFromPetCountResult (@0x140c88700): the same with mode 1.</summary>
    public bool OnMoveFromPetCountResult(int button, MessageBoxData box)
    {
        if (button == 0) SendPetBagTake(box.ItemUid, box.InventorySlot, Wtoi((InputText(box) ?? "").Trim(',')));
        return true;
    }

    /// <summary>
    /// SendRequestPetInventoryMode0 (@0x140c88200): a count below 1 or the summoned pet's uid sends nothing; the inventory
    /// item must be there; a pet item is box 0xc16; the score being played is the common box
    /// s_item_err_binditem_by_playing_score; slot -1 takes FindSlotForItem (-1: notice 0xf2); the summoned pet's inventory
    /// item must be there and not expired. Then RequestPetInventory 0.
    /// </summary>
    public void SendPetBagPut(long uid, int slot, int count)
    {
        if (count < 1 || SummonUid() == uid || FindItem(uid) is not { } item) return;
        if (item.Data.IsPetItem)
        {
            ShowBox(MessageBoxQueue.Create(0, Id(0xc16), null, ""));
            return;
        }
        if (item.Data.IsScoreItem && PlayingScoreUid() == item.Uid)
        {
            ShowBox(MessageBoxQueue.Create(0, T("s_item_err_binditem_by_playing_score"), null, ""));
            return;
        }
        if (slot == -1)
        {
            slot = PetBag()?.FindSlotForItem(item.Record, count) ?? -1;
            if (slot == -1)
            {
                NoticeText(Id(0xf2));
                return;
            }
        }
        if (FindItem(SummonUid()) is not { } pet || Expired(pet)) return;
        Send(new PetInventoryPutRequest(uid, (short)slot, count));
    }

    /// <summary>SendRequestPetInventoryMode1 (@0x140c88590): nothing for a count below 1 or the summoned pet's uid, else
    /// RequestPetInventory 1.</summary>
    public void SendPetBagTake(long uid, int slot, int count)
    {
        if (count < 1 || SummonUid() == uid) return;
        Send(new PetInventoryTakeRequest(uid, (short)slot, count));
    }

    /// <summary>SendRequestPetInventoryMode3 (@0x140c88160): nothing for the summoned pet's uid, else RequestPetInventory 3.</summary>
    public void SendPetBagMove(long uid, int slot)
    {
        if (SummonUid() == uid) return;
        Send(new PetInventoryMoveRequest(uid, (short)slot));
    }

    /// <summary>CItem::IsExpired (item.cpp:1303): an expiry above 0 the server time has reached.</summary>
    bool Expired(Item item) => item.ExpiryTime > 0 && item.ExpiryTime <= ServerTime();

    /// <summary>_wtoi: leading white space, a sign, then the digits up to the first other character; 0 without digits; the
    /// CRT clamps an overflow to the int range.</summary>
    public static int Wtoi(string s)
    {
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || (s[i] >= '\t' && s[i] <= '\r'))) i++;
        bool neg = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) neg = s[i++] == '-';
        long v = 0;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++)
        {
            v = v * 10 + (s[i] - '0');
            if (v > (long)int.MaxValue + 1) break;
        }
        if (neg) v = -v;
        return (int)Math.Clamp(v, int.MinValue, int.MaxValue);
    }
}
