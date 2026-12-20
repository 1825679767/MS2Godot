using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UILapenshardEquipTab's equip slots panel (LapenshardEquipSlotPanel, uilapenshardsystemdialog.cpp): the six worn slots
/// m_equipSlot1..6 of the page's movie. vfunc_3 (@0x140c5d680) binds the bag "LapenshardEquipSlotBag" and gives every slot
/// setData{bindID "<bag>.<slot-1>", slotIndex, isEquip}; SetEquipEffect (@0x140c5d9c0) lights m_equipEffect of the slots
/// whose kind is the selected one. OnUnmountEquipSlot (UILapenshardEquipTab::vfunc_6 @0x140c5e140) takes the worn lapenshard
/// off (mode 2) behind the use check FUN_140c62520. Inbound modes 0 to 2 rebuild the panel (events 2, 0, 1).
/// <para>Inventory changes: the dialog's UIItemEventListener overrides only slot 3, which UIItemEventDispatcher::vfunc_2
/// (@0x1419cafe0, uiitemenchantdialog.cpp:2115) sends for a removed item (Unk_Inventory::SetExtraSlots, inventory.cpp:456);
/// UILapenshardSystemDialog::vfunc_3 (@0x140c61f60, uilapenshardsystemdialog.cpp:803) rebuilds the page (event 2) for a
/// lapenshard, LapenshardSystemController.OnItemEvent fed by the bag's Removed event. An added or recounted item sends
/// nothing to the dialog (slots 2 and 4 keep the base no-ops).</para>
/// </summary>
public sealed class LapenshardEquipTabPage : LapenshardTabPage
{
    public const string Bag = "LapenshardEquipSlotBag";
    public const int Slots = 6;
    /// <summary>LapenshardSlot::vfunc_8 (lapenshardslot.cpp:348): a bag item (slot 0) of kind 1, which LapenshardItemSlotBagPanel::vfunc_3
    /// binds (uilapenshardsystemdialog.cpp:373), is 0x49 | 0x24, less the 0x20 that only acts on equipment (a lapenshard never passes
    /// FUN_14053cbc0); kind 0 would add 0x400. The tooltip's flags are 0x20 (vfunc_0).</summary>
    public const int BagSlotFlags = 0x4d, TooltipFlags = 0x20;
    /// <summary>A worn slot's flags (slot != 0): 0x49, 0x400 when the slot's equip mask is not 1, and 0x2000.</summary>
    public const int WornSlotFlags = 0x49, WornSlotNotRedFlags = 0x400, WornSlotShadowFlags = 0x2000;

    public override string Name => "equip";
    /// <summary>UILapenshardEquipTab::vfunc_8 (uilapenshardsystemdialog.cpp:634).</summary>
    public override int TabSubIndex => 1;
    public override string LabelKey => "s_lapenshard_tabname_equip";

    UiHost host;
    object root;
    /// <summary>The page's movie root (the body frame's first child).</summary>
    public object Root => root;

    /// <summary>The kind (1 red, 2 blue, 4 green) a slot (1..6) takes: InitEquipParts.</summary>
    public static int KindOfSlot(int slot) => slot is 1 or 2 ? 1 : slot is 3 or 4 ? 2 : 4;

    public static string SlotName(int index) => $"{Bag}.{index}";

    /// <summary>vfunc_3 of the item bag panel: the tile list's bag (LapenshardSlotBag in item mode, "%s.%d" slot names).</summary>
    public const string ItemBag = "LapenshardItemSlotBag";
    /// <summary>The bag's item list (FUN_140c60920 with bCheckUse, bWithBound, no worn, no table filter, kind 0).</summary>
    readonly List<Item> bagItems = new();
    public IReadOnlyList<Item> BagItems => bagItems;

    public static string ItemSlotName(int index) => $"{ItemBag}.{index}";

    static bool ParseItemSlot(string name, out int index)
    {
        index = -1;
        var prefix = ItemBag + ".";
        return name != null && name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length), out index) && index >= 0;
    }

    /// <summary>FUN_140c60920: the lapenshards of inventory category 0xd the player can use (CanUseItem, job group, level).</summary>
    void CollectBagItems()
    {
        bagItems.Clear();
        var m = Owner.Model;
        if (m == null || !m.HasLocalPlayer) return;
        foreach (var it in Owner.InventoryItems(0xd))
        {
            if (it?.Data == null || !Owner.CanUseItem(it)) continue;
            if (!it.Data.IsJobAllowed(m.Player.JobGroup) || !it.Data.IsLevelAllowed(m.Player.Level)) continue;
            if (!it.Data.IsLapenshard) continue;
            bagItems.Add(it);
        }
    }

    /// <summary>The item bag panel's vfunc_3 (@0x140c5d2f0): m_itemBag of the page's current movie, looked up on every build
    /// (uilapenshardsystemdialog.cpp:367; the page's movie is made again after the other tab), then the list, the tile list's
    /// bagId and its slots.</summary>
    void BuildItemBag()
    {
        var itemBag = host?.Get(root, "m_itemBag");
        if (itemBag == null) return;
        CollectBagItems();
        host.Invoke(itemBag, "resetRenderer");
        host.Set(itemBag, "selectedIndex", -1);
        host.Set(itemBag, "bagId", ItemBag);
        for (int i = 0; i < bagItems.Count; i++) host.Push(ItemSlotName(i));
    }

    static bool ParseSlot(string name, out int index)
    {
        index = -1;
        var prefix = Bag + ".";
        return name != null && name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length), out index) && index is >= 0 and < Slots;
    }

    public override void Show(UiHost h, object r)
    {
        host = h;
        root = r;
        Build();
    }

    public override void Leave() { }

    public override void Destroy() { root = null; host = null; bagItems.Clear(); }

    /// <summary>LapenshardEquipSlotPanel::vfunc_3: a local player, then setData on every slot.</summary>
    void Build()
    {
        if (host == null || root == null || Owner?.Model == null || !Owner.Model.HasLocalPlayer) return;
        for (int i = 1; i <= Slots; i++)
        {
            var slot = host.Get(root, $"m_equipSlot{i}");
            if (slot == null) continue;
            host.Invoke(slot, "setData", host.Obj(("bindID", SlotName(i - 1)), ("slotIndex", i), ("isEquip", Owner.WornItemId(i) != 0)));
            host.Push(SlotName(i - 1));
        }
        BuildItemBag();
        SetEquipEffect(Owner.SelectedKind != 0);
    }

    /// <summary>SetEquipEffect (@0x140c5d9c0): m_equipEffect of the slots of the selected kind.</summary>
    void SetEquipEffect(bool on)
    {
        if (host == null || root == null) return;
        for (int i = 1; i <= Slots; i++)
        {
            if (host.Get(root, $"m_equipSlot{i}") is not { } slot) continue;
            if (host.Get(slot, "m_equipEffect") is not { } fx) continue;
            host.SetVisible(fx, on && KindOfSlot(i) == Owner.SelectedKind);
        }
    }

    public override void Notify(int ev)
    {
        switch (ev)
        {
            case 0 or 1 or 2: Build(); break;
            case 10: SetEquipEffect(true); break;
            case 11: SetEquipEffect(false); break;
        }
    }

    /// <summary>vfunc_9: worn list (mode 0) is event 2, equipped (1) is event 0, unequipped (2) is event 1.</summary>
    public override void OnPacket(LapenshardMessage m)
    {
        switch (m)
        {
            case LapenshardMessage.Worn: Notify(2); break;
            case LapenshardMessage.Equipped: Notify(0); break;
            case LapenshardMessage.Unequipped: Notify(1); break;
        }
    }

    /// <summary>OnUnmountEquipSlot: the use check, then mode 2 for a slot that has a lapenshard worn.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("notifySlotUse", StringComparison.OrdinalIgnoreCase) && args is { Length: > 1 } && args[0] is string sn
            && Rt.ToInt32(args[1]) == 1 && (ParseItemSlot(sn, out _) || ParseSlot(sn, out _)))
            return Owner != null && Owner.Model != null && Owner.Model.HasLocalPlayer && RightClickSlot(sn);   // no local player: vfunc_14 returns 0
        if (!Is(name, UnmountEquipSlotCall)) return false;
        if (Owner?.Model == null || !Owner.Model.HasLocalPlayer) return false;   // vfunc_6 returns 0 without a local player
        if (!Owner.CanUse()) return true;
        int slot = args is { Length: > 0 } ? (int)Rt.ToUint32(args[0]) : 0;
        if (Owner.WornItemId(slot) != 0) Owner.Send?.Invoke(new LapenshardUnequip(slot));
        return true;
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) =>
        bag == Bag ? Enumerable.Range(0, Slots).Select(SlotName)
        : bag == ItemBag ? Enumerable.Range(0, bagItems.Count).Select(ItemSlotName) : Array.Empty<string>();

    Item WornItem(int index) =>
        Owner.WornItemId(index + 1) is int id and not 0 ? Item.Create(Owner.Model.Tables.Items, id, 0) : null;

    Item ItemAtBag(int index) => index >= 0 && index < bagItems.Count ? bagItems[index] : null;

    public override object GetBinding(string name)
    {
        if (Owner?.Model == null) return null;
        Item item;
        int flags, worn = 0;
        if (ParseItemSlot(name, out int bi)) { item = ItemAtBag(bi); flags = BagSlotFlags; }
        else if (ParseSlot(name, out int i))
        {
            item = WornItem(i); worn = i + 1;
            flags = WornSlotFlags | WornSlotShadowFlags | (TargetKind(worn) != 1 ? WornSlotNotRedFlags : 0);
        }
        else return null;
        if (item == null) return null;
        var slot = new List<(string, object)>();
        var m = Owner.Model;
        if (!ItemSlot.Build(slot, item, m.HasLocalPlayer, flags, m, m.ItemSlotSources)) return null;
        if (worn == 0)
        {
            // vfunc_8: the count, disable, seal and equip marks of a bag item
            slot.RemoveAll(p => p.Item1 == "itemCount");
            slot.Add(("itemCount", item.Count));
            if (item.Count == 0) slot.Add(("disable", 1));
            if (item.HasFlags(2)) slot.Add(("itemSeal", 1));
            if (item.IsEquipped) slot.Add(("itemEquip", 1));
        }
        else
        {
            slot.RemoveAll(p => p.Item1 == "itemGrade");
            slot.Add(("itemGrade", 0));                                          // SetItemGrade(0)
        }
        return host?.Obj(slot.ToArray());
    }

    public override IDictionary<string, object> GetSlotTooltip(string name)
    {
        if (Owner?.Model == null) return null;
        Item item;
        if (ParseItemSlot(name, out int bi)) item = ItemAtBag(bi);
        else if (ParseSlot(name, out int i)) item = WornItem(i);
        else return null;
        var tip = new ItemTooltip(Owner.Model, TooltipFlags) { Localize = k => host?.Player.Translate?.Invoke(k) ?? k };
        if (item == null || !tip.Fill(item)) return new AsTooltip();
        tip.SetEnablePuton(PutonHint(name));
        return tip.Data;
    }

    /// <summary>LapenshardSlot::vfunc_22 (@0x140a6f570), the filled tooltip's SetEnablePuton: a bag slot GetStringCommon(0x751)
    /// s_msg_rclick_puton_equip; an equip slot whose FUN_140a6f880 is 1 (red) GetStringCommon(0x75a) s_msg_rclick_puton_qslot,
    /// any other equip slot an empty string. By key: the GMS2 table numbers its common strings differently.</summary>
    string PutonHint(string name)
    {
        if (ParseSlot(name, out int i))
            return TargetKind(i + 1) == 1 ? Owner.Model.Tables.Common("s_msg_rclick_puton_qslot") ?? "" : "";
        return Owner.Model.Tables.Common("s_msg_rclick_puton_equip") ?? "";
    }

    /// <summary>vfunc_25: the bag slot's item, or the worn slot's item made from its id (null for an empty slot).</summary>
    Item SlotItem(string name) =>
        ParseItemSlot(name, out int bi) ? ItemAtBag(bi) : ParseSlot(name, out int i) ? WornItem(i) : null;

    // ---- drag, drop and right-click (LapenshardSlot) ----------------------------------------------------------------------

    public override bool IsDragSlot(string name) => ParseSlot(name, out _) || ParseItemSlot(name, out _);

    public override void RefreshSlot(string name) { if (host != null && IsDragSlot(name)) host.Push(name); }

    /// <summary>LapenshardSlot::vfunc_20 (@0x140a6f1b0): the slot's item (bag or worn) plays its material sound, then a bag slot
    /// with a kind lights the equip slots of that kind (SelectSlot).</summary>
    public override void SlotDragStarted(string name)
    {
        Owner.PlayItemSound(SlotItem(name));
        if (ParseItemSlot(name, out int i) && ItemAtBag(i) is { } it && KindOf(it) is var kind and not 0) Owner.SelectSlot(kind);
    }

    /// <summary>LapenshardSlot::vfunc_21 (@0x140a6f390): the slot's item plays its material sound again, the highlight goes off.</summary>
    public override void SlotDragDone(string name)
    {
        if (!IsDragSlot(name)) return;
        Owner.PlayItemSound(SlotItem(name));
        Owner.ReleaseSlot();
    }

    /// <summary>GetEquipMask of the item (0 for an id without a row).</summary>
    /// <summary>FUN_140a6f880 of the target slot: the worn item's EquipMask when the slot holds one (a mask can have several bits),
    /// else the slot's own part (red 1, blue 2, green 4).</summary>
    int TargetKind(int slot) => Owner.WornItemId(slot) is not 0 and var w ? (int)(Owner.Model.Tables.Lapenshards.Mask(w) ?? 0) : KindOfSlot(slot);

    int KindOf(Item it) => (int)(Owner.Model.Tables.Lapenshards.Mask(it.ItemId) ?? 0);

    /// <summary>The same-group refusal both the drop and the right-click make before the send: a lapenshard of the group is
    /// worn and the slot's own is another group, no group, or this very item: the notice and no send.</summary>
    bool SameGroupRefused(int itemId, int currentSlot)
    {
        var t = Owner.Model.Tables.Lapenshards;
        if (!Owner.HasEquippedLapenshardOfSameGroup(itemId)) return false;
        int current = Owner.WornItemId(currentSlot);
        int curGroup = t.Group(current), grp = t.Group(itemId);
        if (curGroup != 0 && curGroup == grp && itemId != current) return false;
        Owner.ShowSystemNotice("s_msg_shortcutkey_invalid_already_same_lapenshard");
        return true;
    }

    /// <summary>LapenshardSlot::vfunc_18: a bag item dropped on an equip slot.</summary>
    public override void SlotDroppedOn(string name, string source, IDragSlotOwner sourceOwner)
    {
        try
        {
            if (Owner?.Model == null || !Owner.Model.HasLocalPlayer || sourceOwner is not LapenshardSystemController) return;
            if (!ParseSlot(name, out int di)) return;                   // a bag slot is no drop target
            if (!ParseItemSlot(source, out int si)) return;             // an equip slot as the source is refused
            if (ItemAtBag(si) is not { } item) return;
            int slot = di + 1;
            if (TargetKind(slot) != KindOf(item)) { Owner.ShowNoticeCode(0xd3); return; }
            if (!item.Data.IsLevelAllowed(Owner.Model.Player.Level)) return;
            if (SameGroupRefused(item.ItemId, slot)) return;
            Owner.SendLapenshard(slot, item.Uid);
            Owner.PlayItemSound(item);                                  // PlayItemSoundByUid, also when the use check refused the send
        }
        finally { Owner?.ReleaseSlot(); }
    }

    /// <summary>LapenshardSlot::vfunc_14 @0x140a6ee30 (lapenshardslot.cpp:166-209); the movie's right click arrives as
    /// notifySlotUse(binding, 1). The bag branch: the slot of the item's kind (FindLapenSlotForItem), the same-group check, then
    /// the equip request. The equip slot branch (<see cref="RightClickEquipSlot"/>) puts the worn lapenshard's skill on.</summary>
    bool RightClickSlot(string name)
    {
        if (ParseSlot(name, out int di)) return RightClickEquipSlot(di + 1);
        if (!ParseItemSlot(name, out int si) || ItemAtBag(si) is not { } item) return false;
        int slot = Owner.FindLapenSlotForItem(KindOf(item));
        if (slot == 0) return true;
        if (SameGroupRefused(item.ItemId, slot)) return true;
        Owner.SendLapenshard(slot, item.Uid);
        Owner.PlayItemSound(item);                                      // PlayItemSoundByUid of the bag item
        return true;
    }

    /// <summary>SkillSlot::vfunc_18's lapenshard branch (skillslot.cpp:612-640): a worn slot's item (vfunc_25) whose EquipMask
    /// (FUN_140a6f880) is 1, that is in the equipped table (MyPC::FUN_14152f860) and has a skill. Every other case breaks out without
    /// a notice (the right click's notice is vfunc_14's, :197).</summary>
    public override int QuickSlotSkillOf(string name)
    {
        if (Owner?.Model == null || !ParseSlot(name, out int i)) return 0;
        if (WornItem(i) is not { } item || TargetKind(i + 1) != 1 || !Owner.LapenshardEquipped(item.ItemId)) return 0;
        return Owner.Model.Tables.Items.Get(item.ItemId)?.SkillId ?? 0;
    }

    /// <summary>vfunc_14's equip slot branch (:195-206): the worn item (vfunc_25, made from GetLapenshardItemId; none or no item row
    /// is 0), FUN_140a6f880 (its EquipMask) must be 1 (red) else s_msg_shortcutkey_invalid_lapenshard, the id must be in the
    /// equipped table (MyPC::FUN_14152f860) else 0, then FUN_14092fac0 with the item's skill id alone on the key table's page. The
    /// closing PlayItemSoundByUid finds nothing: the made item's uid is 0 (Unk_Inventory::FindItemByUid, inventory.cpp:561).</summary>
    bool RightClickEquipSlot(int slot)
    {
        int itemId = Owner.WornItemId(slot);
        if (itemId == 0 || Owner.Model.Tables.Items.Get(itemId) is not { } data) return false;
        if (TargetKind(slot) != 1)
        {
            Owner.ShowSystemNotice("s_msg_shortcutkey_invalid_lapenshard");
            return false;
        }
        if (!Owner.LapenshardEquipped(itemId)) return false;
        Owner.RegisterShortcut?.Invoke(data.SkillId);
        return true;
    }
}
