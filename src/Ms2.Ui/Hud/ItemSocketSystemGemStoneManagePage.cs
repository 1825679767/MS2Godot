using System.Globalization;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// ItemSocketSystemPageGemStoneManage (client/ms2/uiitemsocketsystemdialog.cpp, tab 1, the gem put on / off page): the socketed
/// equipment, the gems that fit the selected one, the selected item and its socket slots. onIndexChangeSlot0 selects an item,
/// onIndexChangeSlot1 asks to put a gem into the first empty slot (ItemSocketSystem mode 8, the server answers op 9) and
/// onClickSocketDel asks to take a slot's gem off (mode 10, op 11). The socket slots change only on the server's answer.
/// </summary>
public sealed class GemStoneManagePage : ItemSocketSystemPage
{
    public const string EquipmentName = "GemStoneManagePage_slots0", GemsName = "GemStoneManagePage_slots1",
        SelectedName = "GemStoneManagePage_selectedSlot", SocketName = "GemStoneManagePage_socketGemStone";
    public const string SelectEquipmentCall = Slot0Call, SelectGemCall = Slot1Call;
    /// <summary>s_strManageSound.</summary>
    public const string ManageSound = "System_Gemstone_button_01";

    /// <summary>CGemStoneItem: a socket slot's record, the gem in it (null: empty) and whether the slot is still locked.</summary>
    public sealed class SocketRecord
    {
        public Item Gem;
        public bool Locked;
    }

    readonly List<Item> equipment = new();
    readonly List<Item> gems = new();
    /// <summary>m_gemsByUid: every gemstone in the gem category (a CAtlMap; kept in the bag's order here).</summary>
    readonly List<Item> gemsByUid = new();
    readonly List<SocketRecord> sockets = new();
    readonly List<Item> socketItems = new();
    Item selected;
    object equipmentControl, gemControl;
    int selectedType;

    /// <summary>m_state: 0 nothing selected, 1 an item selected.</summary>
    public int State { get; private set; }
    public Item Selected => selected;
    public IReadOnlyList<Item> Equipment => equipment;
    public IReadOnlyList<Item> Gems => gems;
    public IReadOnlyList<SocketRecord> Sockets => sockets;

    GemstoneUpgradeTable Table => Model.Tables.GemstoneUpgrades;

    /// <summary>vfunc_7: m_gemStoneManagePage, the equipment (FUN_140f70770) and the gems (FUN_140f70ad0), the two bags, the
    /// debug button hidden (no debug mode here), the equipment bag (0x415, 0x20, slot callback FUN_140f72e60), the gem bag
    /// (0x15, 0x20) and the selected slot (0x405, 0x20), initData {bagId0, bagId1, selectedSlotId}, state 0, the item events,
    /// both selections cleared.</summary>
    protected override void Init(object dialogRoot)
    {
        Root ??= Host.Child("m_gemStoneManagePage", dialogRoot);
        if (Root == null) return;
        base.Init(dialogRoot);
        BuildEquipment();
        BuildGems();
        equipmentControl = Host.Child("m_slots0", Root) is { } s0 ? Host.Child("m_itemBag", s0) : null;
        gemControl = Host.Child("m_slots1", Root) is { } s1 ? Host.Child("m_itemBag", s1) : null;
        if (Host.Child("m_debugBtnFillIngredient", Root) is { } b) Host.SetVisible(b, false);
        CreateItemSlotBag(EquipmentName, equipment, 0x415, 0x20);
        CreateItemSlotBag(GemsName, gems, 0x15, 0x20);
        CreateItemInfoSlot(SelectedName, selected, 0x405, 0x20);
        Invoke("initData", Host.Obj(("bagId0", EquipmentName), ("bagId1", GemsName), ("selectedSlotId", SelectedName)));
        State = 0;
        ClearListSelection(equipmentControl);
        ClearListSelection(gemControl);
    }

    /// <summary>vfunc_1 and vfunc_2: the base, then ResetState.</summary>
    public override void Hide() { base.Hide(); Reset(); }
    public override void Close() { base.Close(); Reset(); }

    /// <summary>ResetState: the bags, the info slot and the socket bag dropped, nothing selected, the lists cleared.</summary>
    void Reset()
    {
        DestroyItemSlotBag(EquipmentName);
        DestroyItemSlotBag(GemsName);
        DestroyItemInfoSlot(SelectedName);
        DestroyItemSlotBag(SocketName);
        selected = null;
        equipment.Clear(); gems.Clear(); gemsByUid.Clear(); sockets.Clear(); socketItems.Clear();
        equipmentControl = gemControl = null;
        State = 0;
        selectedType = 0;
    }

    /// <summary>FUN_140f70770: the inventory's categories 0 and 1 items with a usable socket that has slots, then the worn
    /// layers 0 and 1 items with a socket that has slots.</summary>
    void BuildEquipment()
    {
        equipment.Clear();
        foreach (int cat in new[] { 0, 1 })
            foreach (var it in Owner.InventoryItems(cat))
                if (it?.Record?.Socket is { MaxSlot: > 0 } && ItemSocketScroll.CanUseSocket(it, Owner.Feature)) equipment.Add(it);
        foreach (int layer in new[] { 0, 1 })
            foreach (var w in Owner.WornItems(layer))
                if (w?.Record?.Socket is { MaxSlot: > 0 }) equipment.Add(w);
    }

    /// <summary>FUN_140f70ad0: m_gemsByUid, the gem category's gemstones.</summary>
    void BuildGems()
    {
        gemsByUid.Clear();
        foreach (var it in Owner.InventoryItems(GemCategory))
            if (it?.Data is { IsGemstone: true }) gemsByUid.Add(it);
    }

    /// <summary>FUN_140222ce0: the gem mask an item's gems need: 8 a skin, 1 a hand or two-handed item (FUN_14053d2f0), 2 the
    /// armour subtypes (FUN_14053d600), 4 the accessory subtypes (FUN_14053d5c0), else 0xf; 0 without data.</summary>
    public static int GemMaskOf(ItemData d, Func<ItemData, bool> isHandOrTwoHanded)
    {
        if (d == null) return 0;
        if (d.HasSkinType) return 8;
        if (isHandOrTwoHanded(d)) return 1;
        if (d.EquipSubtype is 0xd or 0xe or 0xf or 0x10 or 0x11 or 0x16) return 2;
        if (d.EquipSubtype is 0xc or 0x12 or 0x13 or 0x14 or 0x15) return 4;
        return 0xf;
    }

    int GemMask(ItemData d)
    {
        var slots = new BeautyItemSlots(Model.Tables.Items.Get, Model.Tables.ItemModels.Get);
        return GemMaskOf(d, slots.IsHandOrTwoHanded);
    }

    /// <summary>FUN_140f70c70: the gems whose table row fits the selected item's mask (once per mask).</summary>
    void FilterGems()
    {
        if (gemsByUid.Count == 0 || selected?.Data == null) return;
        int type = GemMask(selected.Data);
        if (type == selectedType) return;
        gems.Clear();
        foreach (var it in gemsByUid)
        {
            if (it?.Data == null) continue;
            if (Table.Find(it.ItemId) is not { } row) continue;
            if ((row.Mask & (uint)type) == 0) continue;
            gems.Add(it);
        }
        RefreshBag(GemsName);
        if (gemControl != null) Host.Invoke(gemControl, "update");
        selectedType = type;
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, SelectEquipmentCall))
        {
            int i = IntArg(args, 0);
            if (i >= 0 && i < equipment.Count) SelectEquipment(equipment[i]);
            return true;
        }
        if (Is(name, SelectGemCall))
        {
            int i = IntArg(args, 0);
            if (i >= 0 && i < gems.Count) AskPutOn(gems[i]);
            return true;
        }
        if (Is(name, SocketDelCall))
        {
            AskPutOff((int)(uint)IntArg(args, 0));
            return true;
        }
        return false;
    }

    /// <summary>vfunc_5: the input on, then op 9 (a gem put on), 11 (a gem taken off) and 18 (the error).</summary>
    public override void OnPacket(ItemSocketSystemPacket p)
    {
        if (Root == null) return;
        SetInput(true);
        switch (p.Op)
        {
            case ItemSocketSystemOp.EquipGemResult: OnSocketChanged(p, true); break;
            case ItemSocketSystemOp.UnequipGemResult: OnSocketChanged(p, false); break;
            case ItemSocketSystemOp.Error: OnError(p); break;
        }
    }

    /// <summary>SelectEquipment (@0x140f70f90): the item found again, the sound, the selected slot, the socket bag
    /// (FUN_140f71ea0), playSelect {itemName, openCount, socketBagId, desc}, state 1; with open slots the gems that fit.</summary>
    public void SelectEquipment(Item item)
    {
        if (Root == null || item?.Record?.Socket == null) return;
        if (Owner.FindItem(item.Uid) == null) { Error("s_itemsocketsystem_error_invalid_target"); return; }
        Owner.Sound(ManageSound);
        selected = item;
        SetInfoSlotItem(SelectedName, selected);
        int open = item.Record.Socket.Gems.Count;
        var data = new List<(string, object)> { ("itemName", ColoredName(selected)), ("openCount", (uint)open) };
        BuildSockets(data);
        Invoke("playSelect", Host.Obj(data.ToArray()));
        State = 1;
        if (open > 0)
        {
            FilterGems();
            ClearListSelection(gemControl);
        }
    }

    /// <summary>FUN_140f71ea0: a record per open slot (its gem, CreateGemStoneItem not bound), then a locked record per locked
    /// slot, the socket bag (0x415, 0x20); without an open slot the "socket_lock_all" desc.</summary>
    void BuildSockets(List<(string, object)> data)
    {
        DestroyItemSlotBag(SocketName);
        sockets.Clear();
        socketItems.Clear();
        var socket = selected?.Record?.Socket;
        if (socket == null) return;
        int open = socket.Gems.Count;
        for (int i = 0; i < open; i++)
        {
            var info = socket.Gems[i];
            sockets.Add(new SocketRecord { Gem = info != null && info.GemId != 0 ? CreateGemStoneItem(info, 0, false) : null });
        }
        int locked = ItemSocketScroll.LockedSlotCount(socket);
        for (int i = 0; i < locked; i++) sockets.Add(new SocketRecord { Locked = true });
        foreach (var r in sockets) socketItems.Add(r.Gem);
        CreateItemSlotBag(SocketName, socketItems, 0x415, 0x20);
        data.Add(("socketBagId", SocketName));
        if (open == 0) data.Add(("desc", "$s_itemsocketsystem_gemstonemanage_msg_socket_lock_all"));
    }

    /// <summary>FUN_1406284f0(rate, skinType): the fee tag (always 0x60) and its count: 0 for a skin; region 3 rate² × 100 + 100
    /// up to rate 7, else rate² × 200 − 4800 rounded to the thousand (CLua::Round(x, -3)); every other region rate × 2 + 8.</summary>
    public static int FeeCount(int rate, int skinType, int region)
    {
        if (skinType > 0) return 0;
        if (region != 3) return rate * 2 + 8;
        if (rate <= 7) return rate * rate * 100 + 100;
        return (int)(Math.Round((rate * rate * 200 - 0x12c0) / 1000.0, MidpointRounding.AwayFromZero) * 1000);
    }

    int FeeCountOf(int gemId) => FeeCount(Table.Level(gemId), selected.Data.SkinType, Owner.Region);

    /// <summary>FUN_140f71330: the sound, then the put-on ask; refused → the gem selection cleared.</summary>
    void AskPutOn(Item gem)
    {
        if (Root == null || gem == null) return;
        Owner.Sound(ManageSound);
        if (!AskGemPutOn(selected, -1, gem)) ClearListSelection(gemControl);
    }

    /// <summary>FUN_14062a3d0(item, slot, gem, cb) (itemsocketsystemutil.cpp): the target slot (-1: the first empty open one),
    /// refused with socket_lock_all / socket_lock / socket_used; the fee ask "put_on" (slot+1, the fee tag's item name, count)
    /// or "put_on_free" (slot+1), a yes/no box whose yes sends mode 8 (FUN_140f72bc0 → SendItemSocketSystem) and whose no clears
    /// the gem selection.</summary>
    bool AskGemPutOn(Item item, int slot, Item gem)
    {
        if (item?.Data == null || gem == null) return false;
        var socket = item.Record?.Socket;
        if (socket == null || socket.MaxSlot == 0) return false;
        int open = socket.Gems.Count;
        if (open == 0) { Error("s_itemsocketsystem_error_socket_lock_all"); return false; }
        if (slot >= open) { Error("s_itemsocketsystem_error_socket_lock"); return false; }
        int target = -1;
        if (slot == -1)
        {
            for (int i = 0; i < open; i++)
                if ((socket.Gems[i]?.GemId ?? 0) == 0) { target = i; break; }
        }
        else
        {
            if (!IsSlotEmpty(socket, slot)) { Error("s_itemsocketsystem_error_socket_used"); return false; }
            target = slot;
        }
        if (target == -1) { Error("s_itemsocketsystem_error_socket_used"); return false; }
        int count = FeeCount(Table.Level(gem.ItemId), item.Data.SkinType, Owner.Region);
        int feeItem = Model.Tables.Items.TagItemId(MesoTag);
        string msg = count > 0
            ? ClientFormat.Format(Owner.T("s_itemsocketsystem_msg_ask_gemstone_put_on"), target + 1, Model.Tables.ItemName(feeItem), count)
            : ClientFormat.Format(Owner.T("s_itemsocketsystem_msg_ask_gemstone_put_on_free"), target + 1);
        long gemUid = gem.Uid;
        var box = MessageBoxQueue.CreateWithCallback(msg, 1, (button, _) => OnPutOnAnswer(button, gemUid, target));
        box.Args.Add(gemUid.ToString(CultureInfo.InvariantCulture));
        box.Args.Add(target.ToString(CultureInfo.InvariantCulture));
        box.EnterAllowed = false;   // FUN_141a024a0(0), itemsocketsystemutil.cpp:1186
        Owner.ShowBox(box);
        return true;
    }

    /// <summary>FUN_140f72bc0: yes → SendItemSocketSystem (@0x14062abb0: the item found again, else invalid_target; mode 8
    /// {item, gem, slot}); no → the gem selection cleared.</summary>
    bool OnPutOnAnswer(int button, long gemUid, int slot)
    {
        if (selected == null) return true;
        if (button == 0)
        {
            if (Owner.FindItem(selected.Uid) == null) { Error("s_itemsocketsystem_error_invalid_target"); return true; }
            Owner.Send(new ItemSocketEquipGemRequest(selected.Uid, gemUid, (byte)slot));
        }
        else if (button == 1) ClearListSelection(gemControl);
        return true;
    }

    static bool IsSlotEmpty(ItemSocket socket, int slot) =>
        slot < 0 || slot >= socket.Gems.Count || (socket.Gems[slot]?.GemId ?? 0) == 0;

    /// <summary>FUN_140f71530(slot): an empty slot → socket_empty; the fee (FUN_1406284f0) in the tag 0x60 item: the count
    /// box (type 0x1a, the fee item, title s_itemsocketsystem_text_item_count(_lack) have / need, yes/no) with the missing
    /// units at 1000 meso each as s_itemenchant_fee, lacking when the meso does not cover it; no fee → "put_off_free" (type 1).
    /// The answer goes to FUN_140f72c80 with the slot and the lack.</summary>
    void AskPutOff(int slot)
    {
        if (selected?.Data == null) return;
        var socket = selected.Record?.Socket;
        if (socket == null || socket.MaxSlot == 0) return;
        if (socket.Gems.Count == 0) return;
        if (IsSlotEmpty(socket, slot)) { Error("s_itemsocketsystem_error_socket_empty"); return; }
        int count = FeeCountOf(socket.Gems[slot].GemId);
        int itemId = Model.Tables.Items.TagItemId(MesoTag);
        bool lack = false;
        long fee = 0;
        MessageBoxData box;
        if (count > 0)
        {
            int grade = ItemTooltip.ItemRank(Model.Tables.Items, itemId);
            int have = Owner.CountByTag(MesoTag);                  // GetItemCountByTag(0x60, grade)
            if (have < count)
            {
                fee = (long)(count - have) * FeePerUnit;
                if (Owner.Meso() < fee) lack = true;
            }
            string msg = ClientFormat.Format(Owner.T("s_itemsocketsystem_msg_ask_gemstone_put_off"), slot + 1, count);
            if (fee != 0) msg += "\n" + ClientFormat.Format(Owner.T("s_itemenchant_fee"), AchieveTexts.Group(fee));
            box = MessageBoxQueue.CreateWithCallback(msg, 0x1a, null);
            if (Item.Create(Model.Tables.Items, itemId, grade) is { } feeItem)
                box.SetItemEntry(feeItem, Model.Tables.ItemName(itemId), 0, 0, 0, 0, 0, Model.Tables.Items.TextColor);
            box.Title = ClientFormat.Format(Owner.T(lack ? "s_itemsocketsystem_text_item_count_lack" : "s_itemsocketsystem_text_item_count"), have, count);
            box.SetButtonPreset(1);
        }
        else
        {
            box = MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Owner.T("s_itemsocketsystem_msg_ask_gemstone_put_off_free"), slot + 1), 1, null);
        }
        bool lacking = lack;
        box.Callback = (button, _) => OnPutOffAnswer(button, slot, lacking);
        box.Args.Add(slot.ToString(CultureInfo.InvariantCulture));
        box.Args.Add(lack ? "1" : "0");
        box.EnterAllowed = false;   // FUN_141a024a0(0) for both box types, itemsocketsystempagesbase.cpp:1234
        Owner.ShowBox(box);
    }

    /// <summary>FUN_140f72c80: yes → the item found again (else invalid_target), lacking → lack_price, else mode 10
    /// {item, slot} (FUN_140628b70, no gem uid).</summary>
    bool OnPutOffAnswer(int button, int slot, bool lack)
    {
        if (button != 0 || selected == null) return true;
        if (Owner.FindItem(selected.Uid) == null) { Error("s_itemsocketsystem_error_invalid_target"); return true; }
        if (lack) { Error("s_itemsocketsystem_error_lack_price"); return true; }
        Owner.Send(new ItemSocketUnequipGemRequest(selected.Uid, (byte)slot, 0));
        return true;
    }

    /// <summary>FUN_140f72460 (op 9) and FUN_140f727e0 (op 11): the item found again with a socket, the gem selection
    /// cleared, the slot's record gets the server's gem (op 9) or none (op 11) and its slot is drawn again; a worn item marks
    /// the restore. The item's own socket is the inventory update's.</summary>
    void OnSocketChanged(ItemSocketSystemPacket p, bool equip)
    {
        var item = Owner.FindItem(p.Uid);
        if (item?.Record?.Socket == null) return;
        if (equip && p.Gem == null) return;
        int slot = p.Slot;
        ClearListSelection(gemControl);
        if (slot < 0 || slot >= sockets.Count) return;
        var record = sockets[slot];
        record.Gem = equip ? CreateGemStoneItem(p.Gem, 0, false) : null;
        socketItems[slot] = record.Gem;
        Host.Push(Idx(SocketName, slot));
        if (!Owner.InInventory(p.Uid)) SetRestoreInventory();
    }

    // ---- the item events (gemstones only) ------------------------------------------------------------------------------

    /// <summary>vfunc_4: the gem's slot drawn again.</summary>
    public override void ItemUpdated(Item item)
    {
        if (item?.Data is not { IsGemstone: true }) return;
        var found = FindItemByUid(item.Uid, gems, out int index);
        if (found == null) return;
        gems[index] = item;
        Host?.Push(Idx(GemsName, index));
    }

    /// <summary>vfunc_2: a new gem goes into the bag and m_gemsByUid.</summary>
    public override void ItemAdded(Item item)
    {
        if (item?.Data is not { IsGemstone: true } || Root == null) return;
        if (FindItemByUid(item.Uid, gems, out _) != null) return;
        gems.Add(item);
        RefreshBag(GemsName);
        if (FindItemByUid(item.Uid, gemsByUid, out _) == null) gemsByUid.Add(item);
    }

    /// <summary>vfunc_3: a gem gone (not an update) leaves the bag and m_gemsByUid.</summary>
    public override void ItemRemoved(Item item, bool updating)
    {
        if (item?.Data is not { IsGemstone: true } || Root == null || gems.Count == 0 || updating) return;
        if (FindItemByUid(item.Uid, gems, out int index) != null)
        {
            gems.RemoveAt(index);
            RefreshBag(GemsName);
            Host.Push(Idx(GemsName, gems.Count));
        }
        if (FindItemByUid(item.Uid, gemsByUid, out int j) != null) gemsByUid.RemoveAt(j);
    }

    // ---- the slots -------------------------------------------------------------------------------------------------------

    /// <summary>FUN_140f72e60, the equipment bag's slot callback: a worn item is itemEquip; a socket without an open slot is
    /// itemSeal.</summary>
    protected override void SlotExtras(string name, Item item, List<(string, object)> slot)
    {
        if (item == null || !name.StartsWith(EquipmentName + ".", StringComparison.Ordinal)) return;
        var socket = item.Record?.Socket;
        bool seal = socket != null && socket.Gems.Count == 0;
        if (!Owner.InInventory(item.Uid)) slot.Add(("itemEquip", 1));
        slot.Add(("itemSeal", seal));
    }

    /// <summary>GemStoneSlot (client/ms2/gemstoneslot.cpp): a gem's item slot, else {lock}; then "text", the gem's first option
    /// text, else the lock or empty line.</summary>
    public override object GetBinding(string name)
    {
        if (Model == null || name == null || !name.StartsWith(SocketName + ".", StringComparison.Ordinal)) return base.GetBinding(name);
        if (!int.TryParse(name.AsSpan(SocketName.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int i)
            || i < 0 || i >= sockets.Count) return null;
        var record = sockets[i];
        var slot = new List<(string, object)>();
        if (record.Gem != null)
        {
            if (!ItemSlot.Build(slot, record.Gem, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources)) return null;
            var tip = new ItemTooltip(Model, 0x20);
            slot.Add(("text", tip.GemOptionText(record.Gem.Data)));
        }
        else
        {
            slot.Add(("lock", record.Locked));
            slot.Add(("text", record.Locked ? "$s_itemsocketsystem_gemstonemanage_msg_socket_lock" : "$s_itemsocketsystem_gemstonemanage_msg_socket_empty"));
        }
        return Host.Obj(slot.ToArray());
    }
}
