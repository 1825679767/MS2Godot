using System.Globalization;
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// GemStoneSwapPage (client/ms2/unit_140c47c80_gemstoneswappage.cpp, tab 4): the gems of one item move to an item of the same
/// kind and socket shape whose slots are empty. The client takes each gem off the source (ItemSocketSystem mode 10) and, on the
/// server's op 11 for the source, puts the gem it got back into the same slot of the target (mode 8); the target's gems show
/// after the server's op 9 for it. Nothing moves on the client's own say.
/// </summary>
public sealed class GemStoneSwapPage : ItemSocketSystemPage
{
    public const string SourceName = "GemStoneSwapPage_slots0", TargetName = "GemStoneSwapPage_slots1";
    public const string SourceGemPrefix = "GemStoneSwapPage_source_gemstone", DestGemPrefix = "GemStoneSwapPage_dest_gemstone";
    public const string SelectSourceCall = Slot0Call, SelectTargetCall = Slot1Call;
    const int GemSlotCount = 4;

    readonly List<Item> sourceItems = new();
    readonly List<Item> targetItems = new();
    /// <summary>The gem slots shown for the source and the target (GemStoneSlot records by slot name).</summary>
    readonly Dictionary<string, GemStoneManagePage.SocketRecord> gemSlots = new();
    /// <summary>ItemSlotBinder (itemslotbinder.cpp) owned by the page: "{owner}_{n}" info slots (0x11, 0x800).</summary>
    readonly HashSet<string> bound = new();
    int bindCounter;
    long sourceUid, targetUid;
    bool refresh;

    public long SourceUid => sourceUid;
    public long TargetUid => targetUid;
    public IReadOnlyList<Item> SourceItems => sourceItems;
    public IReadOnlyList<Item> TargetItems => targetItems;
    public GemStoneManagePage.SocketRecord GemSlot(string name) => gemSlots.TryGetValue(name, out var r) ? r : null;

    /// <summary>vfunc_7: m_gemStoneSwapPage, the source items and both bags, initData {bagId0, bagId1}.</summary>
    protected override void Init(object dialogRoot)
    {
        Root ??= Host.Child("m_gemStoneSwapPage", dialogRoot);
        if (Root == null) return;
        base.Init(dialogRoot);
        RefreshSourceItems();
        Invoke("initData", Host.Obj(("bagId0", SourceName), ("bagId1", TargetName)));
    }

    /// <summary>vfunc_1 and vfunc_2: the base, then FUN_140c49110.</summary>
    public override void Hide() { base.Hide(); Reset(); }
    public override void Close() { base.Close(); Reset(); }

    /// <summary>FUN_140c49110: both bags, the binder's slots and the 4 + 4 gem slots dropped, no selection.</summary>
    void Reset()
    {
        DestroyItemSlotBag(SourceName);
        DestroyItemSlotBag(TargetName);
        ClearBinder();
        sourceItems.Clear(); targetItems.Clear();
        sourceUid = targetUid = 0;
        DestroyGemSlots(SourceGemPrefix);
        DestroyGemSlots(DestGemPrefix);
        refresh = false;
    }

    /// <summary>ItemSlotBinder::BindItem: a new info slot "{owner}_{n}" (0x11, 0x800) for the item; no item → "".</summary>
    string BindItem(Item item)
    {
        if (item == null) return "";
        string name = SourceName + "_" + (++bindCounter).ToString(CultureInfo.InvariantCulture);
        CreateItemInfoSlot(name, item, 0x11, 0x800);
        bound.Add(name);
        return name;
    }

    /// <summary>FUN_140d43990: every slot the binder made dropped.</summary>
    void ClearBinder()
    {
        foreach (var name in bound) DestroyItemInfoSlot(name);
        bound.Clear();
    }

    void DestroyGemSlots(string prefix)
    {
        for (int i = 0; i < GemSlotCount; i++)
        {
            string name = prefix + i.ToString(CultureInfo.InvariantCulture);
            if (gemSlots.Remove(name)) Model?.UnregisterBinding(name);
            DestroyItemInfoSlot(name);
        }
    }

    /// <summary>FUN_140222ce0: the item kind (skin 8, weapon 1, armor 2, accessory 4, else 0xf; no data 0).</summary>
    public static int ItemKind(ItemData d, ItemModelTable models)
    {
        if (d == null) return 0;
        if (d.HasSkinType) return 8;
        if (WornEquipment.IsWeapon(d, models)) return 1;                                       // FUN_14053d2f0
        if (d.EquipSubtype is (>= 0xd and <= 0x11) or 0x16) return 2;                         // FUN_14053d600
        if (d.EquipSubtype is 0xc or (>= 0x12 and <= 0x15)) return 4;                         // FUN_14053d5c0
        return 0xf;
    }

    static bool HasAnyGem(ItemSocket s) => s.Gems.Any(g => g != null && g.GemId != 0);

    /// <summary>The source test: usable sockets, slots, an open one and a gem in one.</summary>
    public bool CanBeSource(Item item) =>
        item?.Data != null && item.Record?.Socket is { MaxSlot: > 0 } s && ItemSocketScroll.CanUseSocket(item, Owner.Feature)
        && s.Gems.Count > 0 && HasAnyGem(s);

    /// <summary>FUN_140c4a760: the same kind, both with sockets of the same size and open count, the target without a gem.</summary>
    public bool Matches(Item source, Item target)
    {
        if (source?.Data == null || target?.Data == null) return false;
        if (ItemKind(source.Data, Model.Tables.ItemModels) != ItemKind(target.Data, Model.Tables.ItemModels)) return false;
        if (source.Record?.Socket is not { } a || target.Record?.Socket is not { } b) return false;
        return a.MaxSlot == b.MaxSlot && a.Gems.Count == b.Gems.Count && !HasAnyGem(b);
    }

    /// <summary>FUN_140c4a9a0: the inventory's categories 0 and 1 and the worn layers 0 and 1.</summary>
    IEnumerable<Item> Candidates()
    {
        foreach (int cat in new[] { 0, 1 })
            foreach (var it in Owner.InventoryItems(cat)) if (it != null) yield return it;
        foreach (int layer in new[] { 0, 1 })
            foreach (var it in Owner.WornItems(layer)) if (it != null) yield return it;
    }

    /// <summary>RefreshSourceItems: both lists cleared, the sources, both bags (0x415, 0x20).</summary>
    void RefreshSourceItems()
    {
        sourceItems.Clear();
        targetItems.Clear();
        foreach (var it in Candidates()) if (CanBeSource(it)) sourceItems.Add(it);
        CreateItemSlotBag(SourceName, sourceItems, 0x415, 0x20);
        CreateItemSlotBag(TargetName, targetItems, 0x415, 0x20);
    }

    /// <summary>FUN_140c4a2b0: the items with a socket that match the source; the target bag made again.</summary>
    void RefreshTargetItems(Item source)
    {
        targetItems.Clear();
        foreach (var it in Candidates())
            if (it.Record?.Socket != null && it.Uid != source.Uid && Matches(source, it)) targetItems.Add(it);
        CreateItemSlotBag(TargetName, targetItems, 0x415, 0x20);
    }

    /// <summary>UpdateItemSlot (both bags' slot callback): itemEquip for a worn item, itemSeal without an open slot.</summary>
    protected override void SlotExtras(string name, Item item, List<(string, object)> slot)
    {
        var socket = item.Record?.Socket;
        bool seal = socket != null && socket.Gems.Count == 0;
        if (!Owner.InInventory(item.Uid)) slot.Add(("itemEquip", 1));
        slot.Add(("itemSeal", seal));
    }

    /// <summary>vfunc_3: the base, then onIndexChangeSlot0, onIndexChangeSlot1, onGemstoneSwap and onRetry.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, SelectSourceCall)) { SelectSourceItem(IntArg(args, 0)); return true; }
        if (Is(name, SelectTargetCall)) { SelectTargetItem(IntArg(args, 0)); return true; }
        if (Is(name, SwapCall)) { AskSwap(); return true; }
        if (Is(name, RetryCall)) { OnRetry(); return true; }
        return false;
    }

    /// <summary>vfunc_5: op 9 for the target marks the refresh; op 11 for the source puts the gem it returned into the same
    /// slot of the target (FUN_140628840). No input toggle and no error handling here (as the exe).</summary>
    public override void OnPacket(ItemSocketSystemPacket p)
    {
        if (Root == null) return;
        switch (p.Op)
        {
            case ItemSocketSystemOp.EquipGemResult:
                if (p.Uid == targetUid && targetUid != 0) { refresh = true; Update(); }
                break;
            case ItemSocketSystemOp.UnequipGemResult:
                if (p.Uid == sourceUid && sourceUid != 0 && targetUid != 0 && Owner.InInventory(p.ItemUid))
                    Owner.Send(new ItemSocketEquipGemRequest(targetUid, p.ItemUid, (byte)p.Slot));
                break;
        }
    }

    /// <summary>vfunc_6 (the page tick, run here when the server's op 9 lands): the binder cleared, update {source, dest}
    /// each with its binding, name and gem slots.</summary>
    public void Update()
    {
        if (!refresh) return;
        refresh = false;
        ClearBinder();
        var data = new List<(string, object)>
        {
            ("source", SideData(Owner.FindItem(sourceUid), SourceGemPrefix)),
            ("dest", SideData(Owner.FindItem(targetUid), DestGemPrefix)),
        };
        Invoke("update", Host.Obj(data.ToArray()));
    }

    object SideData(Item item, string prefix) =>
        Host.Obj(("binding", BindItem(item)), ("itemName", item != null ? Model.Tables.ItemName(item.ItemId) : ""),
            ("gemstones", BuildGemSlots(item, prefix)));

    /// <summary>SelectSourceItem: the item, no target, the binder cleared, the targets, select(true, {binding, itemName,
    /// gemstones}).</summary>
    public void SelectSourceItem(int index)
    {
        if (index < 0 || index >= sourceItems.Count) return;
        var item = sourceItems[index];
        sourceUid = item.Uid;
        targetUid = 0;
        ClearBinder();
        RefreshTargetItems(item);
        DestroyGemSlots(DestGemPrefix);
        Invoke("select", true, SideData(item, SourceGemPrefix));
    }

    /// <summary>SelectTargetItem: the same for the target, select(false, ...).</summary>
    public void SelectTargetItem(int index)
    {
        if (index < 0 || index >= targetItems.Count) return;
        var item = targetItems[index];
        targetUid = item.Uid;
        Invoke("select", false, SideData(item, DestGemPrefix));
    }

    /// <summary>OnRetry: the sources again, the binder cleared, no selection, the gem slots dropped, retry.</summary>
    void OnRetry()
    {
        RefreshSourceItems();
        ClearBinder();
        sourceUid = targetUid = 0;
        DestroyGemSlots(SourceGemPrefix);
        DestroyGemSlots(DestGemPrefix);
        Invoke("retry");
    }

    /// <summary>FUN_140c49990: a GemStoneSlot per open slot (its gem, not bound) and per locked slot, named prefix + index
    /// (0x415, 0x20); the names.</summary>
    List<object> BuildGemSlots(Item item, string prefix)
    {
        DestroyGemSlots(prefix);
        var names = new List<object>();
        if (item?.Record?.Socket is not { } socket) return names;
        int open = socket.Gems.Count;
        for (int i = 0; i < open && i < GemSlotCount; i++)
        {
            var info = socket.Gems[i];
            var gem = info != null && info.GemId != 0 ? CreateGemStoneItem(info, 0, false) : null;
            names.Add(AddGemSlot(prefix + i.ToString(CultureInfo.InvariantCulture), new GemStoneManagePage.SocketRecord { Gem = gem }));
        }
        int locked = ItemSocketScroll.LockedSlotCount(socket);
        for (int j = 0; j < locked && open + j < GemSlotCount; j++)
            names.Add(AddGemSlot(prefix + (open + j).ToString(CultureInfo.InvariantCulture), new GemStoneManagePage.SocketRecord { Locked = true }));
        return names;
    }

    string AddGemSlot(string name, GemStoneManagePage.SocketRecord record)
    {
        gemSlots[name] = record;
        CreateItemInfoSlot(name, record.Gem, 0x415, 0x20);
        return name;
    }

    /// <summary>onGemstoneSwap: the source found; the price covered → the yes/no ask (yes: FUN_140c48df0), else the
    /// lack_price box with the missing cost.</summary>
    void AskSwap()
    {
        var source = Owner.FindItem(sourceUid);
        if (source == null) return;
        if (GetSwapPriceText(source, out string text))
        {
            var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) =>
            {
                if (button == 0) DoSwap();
                return true;
            });
            Owner.ShowBox(box);
        }
        else Owner.ShowBox(MessageBoxQueue.CreateWithCallback(ClientFormat.Format(Owner.T("s_itemsocketsystem_error_swap_lack_price"), text), 0, null));
    }

    /// <summary>FUN_140c48df0: both found and matched, every open slot with a gem taken off the source (FUN_140628b70).</summary>
    void DoSwap()
    {
        var source = Owner.FindItem(sourceUid);
        var target = Owner.FindItem(targetUid);
        if (source == null || target == null || !Matches(source, target)) return;
        var gems = source.Record.Socket.Gems;
        for (int i = 0; i < gems.Count; i++)
            if (gems[i] != null && gems[i].GemId != 0) Owner.Send(new ItemSocketUnequipGemRequest(source.Uid, (byte)i, 0));
    }

    /// <summary>GetSwapPriceText: the take-off fee (FUN_1406284f0 by gem level) of every gem, summed by tag. A short cost
    /// gives the missing line and false; else the confirm text (the exe keeps only the last cost line), with the meso fee
    /// line when meso stands in for missing fee items, or the free text.</summary>
    public bool GetSwapPriceText(Item item, out string text)
    {
        text = "";
        if (item?.Data == null || item.Record?.Socket is not { MaxSlot: > 0 } socket || socket.Gems.Count == 0) return false;
        var costs = new SortedDictionary<int, int>();
        foreach (var info in socket.Gems)
        {
            if (info == null || info.GemId == 0) continue;
            int count = GemStoneManagePage.FeeCount(Model.Tables.GemstoneUpgrades.Level(info.GemId), item.Data.SkinType, Owner.Region);
            if (count > 0) costs[MesoTag] = (costs.TryGetValue(MesoTag, out int c) ? c : 0) + count;
        }
        long fee = 0;
        string list = "";
        foreach (var (tag, need) in costs)
        {
            int itemId = Model.Tables.Items.TagItemId(tag);
            int have = Owner.CountByTag(tag);
            if (have < need)
            {
                if (tag != MesoTag)
                {
                    text = ClientFormat.Format(Owner.T("s_itemsocketsystem_socket_swap_price"), Model.Tables.ItemName(itemId), need - have);
                    return false;
                }
                fee += (long)(need - have) * FeePerUnit;
                if (Owner.Meso() < fee)
                {
                    text = ClientFormat.Format(Owner.T("s_itemsocketsystem_socket_swap_price"), Model.Tables.ItemName(itemId), need - have);
                    return false;
                }
            }
            if (list.Length > 0) list += ", ";
            list = ClientFormat.Format(Owner.T("s_itemsocketsystem_socket_swap_price"), Model.Tables.ItemName(itemId), need);   // the exe overwrites
        }
        if (costs.Count > 0)
        {
            text = ClientFormat.Format(Owner.T("s_itemsocketsystem_socket_swap_confirm"), list);
            if (fee != 0) text += "\n" + ClientFormat.Format(Owner.T("s_itemenchant_fee"), AchieveTexts.Group(fee));
        }
        else text = Owner.T("s_itemsocketsystem_socket_swap_confirm_free");
        return true;
    }

    /// <summary>GemStoneSlot (gemstoneslot.cpp) for the gem slots; every other name the base.</summary>
    public override object GetBinding(string name)
    {
        if (Model == null || name == null || !gemSlots.TryGetValue(name, out var record)) return base.GetBinding(name);
        var slot = new List<(string, object)>();
        if (record.Gem != null)
        {
            if (!ItemSlot.Build(slot, record.Gem, Model.HasLocalPlayer, 0x415, Model, Model.ItemSlotSources)) return null;
            slot.Add(("text", new ItemTooltip(Model, 0x20).GemOptionText(record.Gem.Data)));
        }
        else
        {
            slot.Add(("lock", record.Locked));
            slot.Add(("text", record.Locked ? "$s_itemsocketsystem_gemstonemanage_msg_socket_lock" : "$s_itemsocketsystem_gemstonemanage_msg_socket_empty"));
        }
        return Host.Obj(slot.ToArray());
    }
}
