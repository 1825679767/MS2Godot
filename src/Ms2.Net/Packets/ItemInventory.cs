// Layouts from the restored client's CSceneStateGame::OnItemInventory (scenestategame.cpp:2806, 0x141713fb0) and FUN_141715860 (mode 8),
// checked against the server fork's ItemInventoryPacket writers (Maple2.Server.Game/Packets/ItemInventoryPacket.cs).
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>Inbound 0x21: the item inventory (g_143ab2a90) commands, by the mode byte.</summary>
public abstract record ItemMessage {
    public sealed record Add(EquipItem Item) : ItemMessage;                                   // mode 0
    public sealed record Remove(long Uid) : ItemMessage;                                      // 1
    public sealed record Amount(long Uid, int Count) : ItemMessage;                           // 2
    public sealed record Move(long UidA, short SlotA, long UidB, short SlotB) : ItemMessage;  // 3: an uid of 0 is an empty slot
    public sealed record Load(IReadOnlyList<EquipItem> Items) : ItemMessage;                  // 6
    public sealed record NotifyNew(long Uid, int Arg, string Name) : ItemMessage;             // 7
    public sealed record LoadTab(int Tab, IReadOnlyList<EquipItem> Items) : ItemMessage;      // 8
    public sealed record ExpandComplete : ItemMessage;                                        // 10
    public sealed record Reset(int Tab) : ItemMessage;                                        // 11 (0xb): RemoveItemsInCategory
    public sealed record ExpandCount(int Tab, int Count) : ItemMessage;                       // 12 (0xc): SetExtraSlots
    public sealed record Error(int Code, int ItemId, int Value) : ItemMessage;                // 13 (0xd); ItemId/Value only for codes 0x28 and 0x29
    public sealed record Update(long Uid, EquipItem Item) : ItemMessage;                      // 14 (0xe): the item body re-read; Item is null when the uid is unknown
    public sealed record Other(int Mode) : ItemMessage;

    /// <summary>Reads one message. <paramref name="find"/> tells the item of an uid (mode 0xe needs its id for the body layout).</summary>
    public static ItemMessage Read(ByteReader r, Func<long, EquipItem> find) => Read(r, find, ProtocolProfile.Kms2525);

    /// <summary>
    /// The GMS2 tabs of LoadTab, Reset and ExpandCount are the wire's numbers mapped to the client's (<see cref="Gms2InventoryTab"/>).
    /// The GMS2 command numbers (upstream ItemInventoryPacket.Command) are mapped to the KMS2 mode each one stands for:
    /// 7 Load (6), 8 NotifyNew (7), 10 LoadTab (8), 12 ExpandComplete (10), 13 Reset (11), 14 ExpandCount (12), 15 Error (13),
    /// 16 UpdateItem (14); 0 to 3 are the same. Item bodies read through the GMS2 item layout, and Add carries a unicode
    /// equip slot after the rarity. Any other GMS2 command is <see cref="Other"/>.
    /// </summary>
    /// <summary>A KMS2 wire tab as the client's 15 categories take it: GetItemsInCategory (inventory.cpp:987) and SetExtraSlots
    /// do nothing for one outside 0-14, so it is -1 here (the book's tab 15 is the GMS2 survival tab).</summary>
    static int KmsTab(int tab) => (uint) tab < 15 ? tab : -1;

    public static ItemMessage Read(ByteReader r, Func<long, EquipItem> find, ProtocolProfile profile) {
        int mode = r.ReadByte();
        bool gms2 = profile.IsGms2, ext = profile.ExtendedValues;
        if (gms2) mode = mode switch { 7 => 6, 8 => 7, 10 => 8, 12 => 10, 13 => 11, 14 => 12, 15 => 13, 16 => 14, <= 3 => mode, _ => 100 + mode };
        switch (mode) {
            case 0: return new Add(ItemReader.ReadInventory(r, profile, true));
            case 1: return new Remove(r.ReadLong());
            case 2: return new Amount(r.ReadLong(), r.ReadInt());
            case 3: return new Move(r.ReadLong(), r.ReadShort(), r.ReadLong(), r.ReadShort());
            case 6: return new Load(ItemList(r, profile));
            case 7: { long uid = r.ReadLong(); int arg = r.ReadInt(); return new NotifyNew(uid, arg, r.ReadUnicodeString()); }
            case 8: { int tab = r.ReadInt(); if (tab < 0) { r.ReadShort(); return new LoadTab(tab, new List<EquipItem>()); } var l = ItemList(r, profile); return new LoadTab(gms2 ? Gms2InventoryTab.FromWire(tab, ext) : tab, l); } // FUN_141715860 returns on a negative tab without reading records
            case 10: return new ExpandComplete();
            case 11: { int tab = r.ReadInt(); return new Reset(gms2 ? Gms2InventoryTab.FromWire(tab, ext) : KmsTab(tab)); }
            case 12: { int tab = r.ReadByte(); int n = r.ReadInt(); return new ExpandCount(gms2 ? Gms2InventoryTab.FromWire(tab, ext) : KmsTab(tab), n); }
            case 13: {
                int code = r.ReadInt();
                // GMS2: upstream ItemInventoryPacket.Error writes the code alone; no recorded error carries 40/41
                if (!profile.IsGms2 && code is 0x28 or 0x29) { int id = r.ReadInt(); return new Error(code, id, (ushort) r.ReadShort()); }
                return new Error(code, 0, 0);
            }
            case 14: {
                long uid = r.ReadLong();
                if (uid == 0) return new Update(0, null);
                var it = find(uid);
                if (it == null) return new Update(uid, null);       // the client skips an unknown uid; the rest of the packet is unread
                return new Update(uid, ItemReader.ReadBodyCopy(r, it, profile));   // the body read into the bag's item
            }
            default: return new Other(gms2 && mode >= 100 ? mode - 100 : mode);
        }
    }

    static List<EquipItem> ItemList(ByteReader r, ProtocolProfile profile) {
        int n = (ushort) r.ReadShort();
        var l = new List<EquipItem>(n);
        bool unlisted = false;
        for (int i = 0; i < n; i++) {
            try {
                // the client stops at an item id without data (its create fails) and never shows the rest; ours reads on
                var it = ItemReader.ReadInventory(r, profile, false);
                l.Add(it);
                unlisted |= ItemReader.Unlisted(it.Id);
            }
            catch (Exception) when (unlisted) { break; }   // a body the id's range did not tell right: what was read before is kept
        }
        return l;
    }
}

/// <summary>What OnItemInventory (scenestategame.cpp:2973-3027) shows for an answer.</summary>
public enum ItemAnswerKind {
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): a box of the common string.</summary>
    Box,
    /// <summary>ShowMessageBox(GetStringCommonByKey(key), 0, 0, ""): a box of the keyed common string.</summary>
    BoxKey,
    /// <summary>ShowMessageBox(FUN_14028dee0(id, the item's name, the count)): a box of the common string formatted.</summary>
    BoxItem,
    /// <summary>ShowMessageBox(BlockFormat(id, the code)): a box of the common string formatted with the code.</summary>
    BoxCode,
    /// <summary>FUN_141275260(id, 1, 1): the system notice of the common string.</summary>
    Notice,
    /// <summary>Unk_SSGFormatMsg(id, 1, 1, the item's name, the count): the system notice of the common string formatted.</summary>
    NoticeItem,
    /// <summary>CUIService::FUN_141add1f0: the client's own meret purchase dialog (no string).</summary>
    Service,
}

/// <summary>
/// The text an ItemInventory answer shows: mode 0xd's error codes (scenestategame.cpp:2973) and mode 0xa (:3026). The item name is
/// CStringTable::FUN_141811980(1, id); the count is the u16 the packet carries. <see cref="Sound"/> is the system sound played after
/// the notice (code 0xd: PlaySystemSound(DAT_143ae7978), the bag-full warning).
/// </summary>
public readonly record struct ItemInventoryAnswer(ItemAnswerKind Kind, int StringId, string Key = null, int ItemId = 0, int Number = 0, string Sound = null) {
    /// <summary>Mode 0xa: FUN_140d73bc0(0x2a2).</summary>
    public static readonly ItemInventoryAnswer ExpandDone = new(ItemAnswerKind.Box, 0x2a2);
    /// <summary>s_strWarningBag (DAT_143ae7978).</summary>
    public const string WarningBagSound = "system_notice_error_warningBag";

    /// <summary>Mode 0xd: the answer of an error code, as the client's switch has it; any other code is BlockFormat(0xcd, code).</summary>
    public static ItemInventoryAnswer Error(int code, int itemId, int value) => code switch {
        0xc => new(ItemAnswerKind.Box, 0xeb),
        0xd => new(ItemAnswerKind.Notice, 0x43, Sound: WarningBagSound),
        0x1f => new(ItemAnswerKind.Box, 0x72),
        0x22 => new(ItemAnswerKind.Service, 0),
        0x23 => new(ItemAnswerKind.Box, 0xfd),
        0x24 => new(ItemAnswerKind.Box, 0xfe),
        0x25 => new(ItemAnswerKind.BoxKey, 0, "s_item_err_Invalid_slot_codi"),
        0x26 => new(ItemAnswerKind.BoxKey, 0, "s_item_err_not_active_tab"),
        0x28 => new(ItemAnswerKind.BoxItem, 0x941, ItemId: itemId, Number: value),
        0x29 => new(ItemAnswerKind.NoticeItem, 0x942, ItemId: itemId, Number: value),
        0x2a => new(ItemAnswerKind.Box, 0xd7),
        _ => new(ItemAnswerKind.BoxCode, 0xcd, Number: code),
    };
}

/// <summary>
/// The bag tab numbers of the GMS2 wire. The KMS2 client numbers its 15 tabs 0-14 without gaps (Unk_Inventory's categories, the tab
/// CItemData::FUN_14053e530 gives an item); GMS2 numbers them as the upstream server's InventoryType, 0-16 with 8 (pet equipment)
/// and 14 unused: life skill 9, pet 10, consumable 11, currency 12, badge 13, lapenshard 15, fragment 16. The recorded GMS2
/// Reset and ExpandCount packets run over every number 0-16 (695 logins each); the KMS2 ones over 0-14.
/// </summary>
public static class Gms2InventoryTab {
    /// <summary>The client tab of a GMS2 wire tab: survival (14) is the book's <see cref="ItemBook.SurvivalTab"/>; -1 for pet
    /// equipment (8) and any number outside 0-16. The GMS2 client keeps a category 8 (its base slot count @0x140333bb0 reads
    /// bagSlotTabPetEquipCount) but no item reaches it on the GMS2 data (no item file has type 17, the type the tab rule
    /// @0x140344be0 files there) and its tab list (@0x140d87010) has no button for it, so here SetExtraSlots and
    /// RemoveItemsInCategory ignore it. With <paramref name="extended"/> (the extended server dialect, whose client adds the
    /// instrument and score tabs as 17 and 18) those two are the book's <see cref="ItemBook.InstrumentTab"/> and
    /// <see cref="ItemBook.ScoreTab"/>; on the stock dialect they stay -1.</summary>
    public static int FromWire(int tab, bool extended = false) => tab switch {
        >= 0 and <= 7 => tab,
        >= 9 and <= 13 => tab - 1,
        14 => ItemBook.SurvivalTab,
        15 or 16 => tab - 2,
        17 when extended => ItemBook.InstrumentTab,
        18 when extended => ItemBook.ScoreTab,
        _ => -1,
    };

    /// <summary>The GMS2 wire tab of a client tab 0-17; a number outside them goes as it is. The instrument and score tabs only
    /// exist on the extended dialect, so a stock session never asks for 17 or 18.</summary>
    public static int ToWire(int tab) => tab switch {
        >= 8 and <= 12 => tab + 1,
        13 or 14 => tab + 2,
        ItemBook.SurvivalTab => 14,
        ItemBook.InstrumentTab => 17,
        ItemBook.ScoreTab => 18,
        _ => tab,
    };
}

/// <summary>
/// The item inventory a live session builds from the item packets (the client's g_143ab2a90 as far as the HUD needs it).
/// Items are kept by uid; <see cref="TabOf"/> (item id to client tab) lets a Reset drop one tab, without it Reset only reports.
/// </summary>
public sealed class ItemBook {
    readonly Dictionary<long, EquipItem> items = new();
    public IReadOnlyCollection<EquipItem> All => items.Values;
    /// <summary>The same items as <see cref="All"/> with the concrete collection type: a foreach over it uses the struct enumerator
    /// (0 B), where one over <see cref="All"/> passed as an IEnumerable boxes the enumerator (40 B per call).</summary>
    public Dictionary<long, EquipItem>.ValueCollection Values => items.Values;
    /// <summary>Clears every cached bag item and tab expansion count (full session reset on return to login).</summary>
    public void Clear() { items.Clear(); extra.Clear(); toldTabs.Clear(); guessed.Clear(); filling = -1; }

    public EquipItem Get(long uid) => items.TryGetValue(uid, out var i) ? i : null;

    /// <summary>CItem::SetUgcLook for g_143ab2a90.FindItemByUid (ugcmanager_4.cpp:3661, :3690): the bag item's new look; null when
    /// the uid is not in the bag.</summary>
    public EquipItem SetUgcLook(long uid, UgcLook look)
    {
        if (look == null || !items.TryGetValue(uid, out var it)) return null;
        it.HasUgc = true;
        it.Ugc = look;
        Changed?.Invoke(uid);
        return it;
    }
    /// <summary>Ours: <see cref="Changed"/> for a bag item whose client-only state changed (the icon name of
    /// <see cref="EquipItem.IconName"/>), so the bag redraws it; nothing when the uid is not in the bag.</summary>
    public void NotifyChanged(long uid)
    {
        if (items.ContainsKey(uid)) Changed?.Invoke(uid);
    }
    /// <summary>The summed amount of the items with <paramref name="id"/> and <paramref name="rarity"/> across every tab (the
    /// reactor item condition, CReactor::CanUse). 0 B.</summary>
    public int CountOf(int id, int rarity) {
        int n = 0;
        foreach (var it in items.Values) if (it.Id == id && it.Rarity == rarity) n += it.Amount;
        return n;
    }
    /// <summary>Unk_Inventory::FUN_140a5f180 (inventory.cpp:782-803), what HasItemCount (:731) compares: the summed count
    /// of the items with <paramref name="id"/> in the item's tab, of any rarity when <paramref name="rarity"/> is 0, skipping
    /// items the player cannot use (<see cref="CanUseItem"/>, PC::CanUseItem :798). An item lives only in its own tab here, so
    /// every tab is walked. 0 B.</summary>
    public int CountById(int id, int rarity) {
        if (id == 0) return 0;
        int n = 0;
        var canUse = CanUseItem;
        foreach (var it in items.Values)
            if (it.Id == id && (rarity == 0 || it.Rarity == rarity) && (canUse == null || canUse(it))) n += it.Amount;
        return n;
    }
    /// <summary>Unk_Inventory::FUN_140a60c20 (inventory.cpp:1023-1034), CGuideConditionCountItem's count: the items (not their
    /// amounts) of the data type <paramref name="type"/> (0 any) that are not expired (CItem::FUN_140528980) at <paramref name="now"/>.</summary>
    public int CountOfType(int type, Func<int, int> typeOf, long now) {
        int n = 0;
        foreach (var it in items.Values) {
            if (type != 0 && typeOf(it.Id) != type) continue;
            if (Expired(it, now)) continue;
            ++n;
        }
        return n;
    }
    /// <summary>Unk_Inventory::HasItemOfType (@0x140a60ad0, inventory.cpp:1010-1020), CGuideConditionExistItem's type
    /// check (unit_1413a8370.cpp:402): any item of data type <paramref name="type"/> that is not expired
    /// (CItem::FUN_140528980) at <paramref name="now"/>. 0 B.</summary>
    public bool HasItemOfType(int type, Func<int, int> typeOf, long now) {
        foreach (var it in items.Values) {
            if (typeOf(it.Id) != type) continue;
            if (Expired(it, now)) continue;
            return true;
        }
        return false;
    }
    /// <summary>Unk_Inventory::HasItemWithIconCode (@0x140a60d70, inventory.cpp:1037-1047), CGuideConditionExistItem's
    /// icon code check (unit_1413a8370.cpp:404): any item with icon code <paramref name="iconCode"/> that is not expired
    /// (CItem::FUN_140528980) at <paramref name="now"/>. 0 B.</summary>
    public bool HasItemWithIconCode(int iconCode, Func<int, int> iconCodeOf, long now) {
        foreach (var it in items.Values) {
            if (iconCodeOf(it.Id) != iconCode) continue;
            if (Expired(it, now)) continue;
            return true;
        }
        return false;
    }
    /// <summary>CGuideConditionDesignItem::vfunc_3 (unit_1413a8370.cpp:332): an item that is not expired, has a cube texture
    /// mesh, has no UGC id and is of the data type <paramref name="type"/> (0 any).</summary>
    public bool HasDesignItem(int type, Func<int, int> typeOf, Func<int, bool> hasCubeTextureMesh, long now) {
        foreach (var it in items.Values) {
            if (Expired(it, now)) continue;
            if (!hasCubeTextureMesh(it.Id)) continue;
            if (it is { HasUgc: true, Ugc.Uid: not 0 }) continue;
            if (type != 0 && typeOf(it.Id) != type) continue;
            return true;
        }
        return false;
    }
    /// <summary>Mode 3's uid 0 entry: Unk_Inventory::GetItemAt(tab, slot) (inventory.cpp:929, categories 0-14 only) of the dialog's
    /// tab; <paramref name="gone"/> is the item the first entry took out of the bag (RemoveItem) before this lookup. The extended
    /// dialect's client hooks the GMS2 lookup (its GetItemBySlot replacement reads its own slot list for wire tabs 17 and 18 and
    /// passes every other tab on), so the instrument and score tabs answer too; a stock session never selects either tab.</summary>
    void RaiseMovedFrom(short slot, EquipItem gone) {
        if (Removed == null || TabOf == null || SelectedTab?.Invoke() is not int tab || !IsCategory(tab)) return;
        foreach (var i in items.Values)
            if (i != gone && i.InventorySlot == slot && TabOf(i.Id) == tab) { Removed(i, true); return; }
    }
    /// <summary>The negation of CItem::FUN_140528980: an expiry time that has passed.</summary>
    static bool Expired(EquipItem it, long now) => it.ExpiryTime > 0 && it.ExpiryTime <= now;

    /// <summary>Unk_Inventory::FUN_140a616e0 (@0x140a616e0, inventory.cpp:1131-1140): bag items whose IsNew mark is set.</summary>
    public int NewCount() {
        int n = 0;
        foreach (var i in items.Values) if (i.IsNew) n++;
        return n;
    }

    public IReadOnlyDictionary<int, int> ExtraSlots => extra;
    readonly Dictionary<int, int> extra = new();
    /// <summary>The tab of an item id: the tab the server filed an item without data under (<see cref="TellTab"/>), else the item
    /// data's rule as set here.</summary>
    public Func<int, int> TabOf {
        get => tabOf;
        set => tabOf = value == null ? null : id => toldTabs.TryGetValue(id, out int told) ? told : value(id);
    }
    Func<int, int> tabOf;
    /// <summary>Ours: whether the item data has no row for an id (<see cref="ItemReader.Unlisted"/>). Null = every id has one.</summary>
    public Func<int, bool> Unlisted { get; set; }
    /// <summary>The tab of each item id without data, as the server filed it.</summary>
    readonly Dictionary<int, int> toldTabs = new();
    /// <summary>The tab the server is filling: it sends Reset and ExpandCount of a tab, then the tab's items (Load, which names no
    /// tab). -1 outside of that.</summary>
    int filling = -1;

    /// <summary>
    /// Ours: takes an item without data into the tab the server has it in; its id says nothing about it. A list
    /// (<paramref name="listed"/>) is the server's word: the item is taken out first, so it moves to the tab when it stood in a wrong
    /// one. For a single new item no tab is said: it goes where its id already is, else to the likely tab, else to the first tab whose
    /// cell of its slot is free, so it is never hidden behind another item (and <see cref="GiveWay"/> keeps it from hiding one).
    /// </summary>
    void TellTab(EquipItem it, int tab, bool listed) {
        if (Unlisted == null || tabOf == null || !Unlisted(it.Id)) return;
        if (listed) {
            if ((uint) tab >= Tabs) return;
            items.Remove(it.Uid);
            toldTabs[it.Id] = tab;
            guessed.Remove(it.Id);
            return;
        }
        if (it.InventorySlot < 0 || items.ContainsKey(it.Uid) || toldTabs.ContainsKey(it.Id) && !guessed.Contains(it.Id)) return;
        guessed.Add(it.Id);
        if (!CellFree(tabOf(it.Id), it.InventorySlot)) Refile(it);
    }

    /// <summary>The ids of <see cref="toldTabs"/> or of the likely tab that no list of the server has confirmed yet.</summary>
    readonly HashSet<int> guessed = new();

    void Refile(EquipItem it) {
        for (int t = 0; t < SurvivalTab; t++)
            if (CellFree(t, it.InventorySlot)) { toldTabs[it.Id] = t; return; }
    }

    /// <summary>An item without data that stands in a tab by guess leaves the cell to <paramref name="it"/>, which the server put there.</summary>
    void GiveWay(EquipItem it) {
        if (guessed.Count == 0 || tabOf == null || guessed.Contains(it.Id)) return;
        int tab = tabOf(it.Id);
        foreach (var o in items.Values)
            if (o != it && o.InventorySlot == it.InventorySlot && guessed.Contains(o.Id) && tabOf(o.Id) == tab) { Refile(o); return; }
    }

    bool CellFree(int tab, int slot) {
        if (BaseSlots != null && slot >= BaseSlots(tab) + (extra.TryGetValue(tab, out int more) ? more : 0)) return false;
        foreach (var o in items.Values) if (o.InventorySlot == slot && tabOf(o.Id) == tab) return false;
        return true;
    }

    /// <summary>Unk_BreakDialog&lt;UIInventoryDialog&gt;(0x4e2d) then GetSelectedTab (m_194, uiinventorydialog.cpp:1094): the inventory
    /// dialog's tab, null without the dialog. Mode 3 reads it for an entry with uid 0.</summary>
    public Func<int?> SelectedTab { get; set; }
    /// <summary>The item's max stack (CItemData property slotMax, CItem::GetSlotMax). Without it an Amount is stored as sent.</summary>
    public Func<int, uint> MaxStackOf { get; set; }
    /// <summary>CItemData::HasCubeTextureMesh (itemdata.cpp:987) for <see cref="InventoryView.StackRoom"/> (inventory.cpp:915).</summary>
    public Func<int, bool> HasCubeTextureMesh { get; set; }
    /// <summary>PC::CanUseItem (pc.cpp:4683) for <see cref="CountById"/> (inventory.cpp:798); null counts all matching items.</summary>
    public Func<EquipItem, bool> CanUseItem { get; set; }
    /// <summary>The base slot count of a tab (FUN_140a66510). Without it the slot range and the shrink of SetExtraSlots are not enforced.</summary>
    public Func<int, int> BaseSlots { get; set; }
    /// <summary>The tabs: the KMS2 client's 15 categories (0-14), the GMS2 survival tab (<see cref="SurvivalTab"/>) and the extended
    /// dialect's instrument and score tabs (<see cref="InstrumentTab"/>, <see cref="ScoreTab"/>), empty on every other server.</summary>
    public const int Tabs = 18;
    /// <summary>The GMS2 survival tab (wire 14, the tab rule's property@survival items, @0x140344be0); the KMS2 client has no
    /// such category, and no KMS2 item is filed there.</summary>
    public const int SurvivalTab = 15;
    /// <summary>A tab the client's per-category lookups answer (the KMS2 client's 0-14: empty slot counts, GetItemAt,
    /// GetItemUidsInCategory): the 15 categories, and on the extended dialect the instrument and score tabs, which its client's
    /// hooks of the GMS2 lookups answer for wire 17 and 18 (CheckSlotRange, GetItemBySlot, CountEmptySlots, GetUidsInTab).
    /// Survival stays out. A stock session never files an item in the instrument or score tab, so there it is 0-14.</summary>
    public static bool IsCategory(int tab) => (uint) tab < SurvivalTab || tab is InstrumentTab or ScoreTab;
    /// <summary>The extended dialect's instrument tab (wire 17): its client files a type 10, subtype 20 item of property@category
    /// "instrument" there (<see cref="Gms2InventoryTab.FromWire"/>).</summary>
    public const int InstrumentTab = 16;
    /// <summary>The extended dialect's music score tab (wire 18): its client files every type 12 item there.</summary>
    public const int ScoreTab = 17;
    /// <summary>After a message that changed the book: the item uid, or 0 when many changed.</summary>
    public event Action<long> Changed;
    public event Action<int, int, int> ErrorReceived;   // code, item id, value
    public event Action<long, int> NotifiedNew;
    /// <summary>The item event hub's vfunc_1 (UIItemEventListener vfunc_2) after an item came into the bag: mode 0 Add
    /// (scenestategame.cpp:2833), each item of mode 6 (:2880) and of mode 8 (FUN_141715860, :3060), whether or not AddItem took it.
    /// On mode 0 the client raises it only while MyPC's m_n15e4 is 0 (<see cref="Hold"/>, :2828-2833).
    /// STILL-OPEN: mode 0 raises it only for an item whose data loads (inside FUN_140523c40); here every read item raises it.
    /// STILL-OPEN: mode 1 (:2884) also raises the hub's vfunc_21 (put off) for a removed item that is worn (FUN_140526b90() >= 0);
    /// here put off is raised only by the equip packet. Its listener (the highlight menu's vfunc_22) sets the gem bit only while
    /// the socket bit is set, and while that is set the menu checks every tick anyway, so nothing shown differs. The game
    /// menu's vfunc_21 (UpdateQuestMenu) would be the other listener; the server writes -1 for that int32, so it never runs.</summary>
    public event Action<EquipItem> Added;
    /// <summary>The item event hub's vfunc_2 (@0x1419cafe0, UIItemEventListener vfunc_3) for an item that left the bag, raised after it
    /// left: mode 1 Remove (scenestategame.cpp:2893) and each item a smaller SetExtraSlots drops (inventory.cpp:453), both with false.
    /// Mode 3 (:2913-2927) raises it with true, inside the move, for each entry with uid 0: the item at that slot of the inventory
    /// dialog's selected tab (<see cref="SelectedTab"/>), which is the moved item before it takes its new slot.</summary>
    public event Action<EquipItem, bool> Removed;
    /// <summary>The item event hub's vfunc_3/4 (UIItemEventListener vfunc_4/5, guideentity_1b.cpp:1022-1042) for an
    /// existing item whose amount, slot, data, or new-flag changed (Amount, Move, Update, NotifyNew; not Add or Remove).</summary>
    public event Action<EquipItem> Updated;
    /// <summary>MyPC m_n15e4 (<see cref="CubeNoticeHold"/>): while held, mode 0 skips <see cref="Added"/> (:2830), mode 2 skips
    /// <see cref="Updated"/> (vfunc_3, :2906) and mode 7 skips <see cref="NotifiedNew"/> and <see cref="Updated"/> (vfunc_4, :2851);
    /// the book itself changes as always. Null = never held.</summary>
    public CubeNoticeHold Hold { get; set; }
    bool Held => Hold?.Held == true;
    /// <summary>Mode 0xa: the expand done (OnItemInventory's FUN_140d73bc0(0x2a2), <see cref="ItemInventoryAnswer.ExpandDone"/>).</summary>
    public event Action ExpandCompleted;
    /// <summary>Mode 0xc after SetExtraSlots, with the client tab: the open inventory dialog plays its expand effect.</summary>
    public event Action<int> ExtraSlotsSet;

    public void Apply(ItemMessage m) {
        filling = m switch {
            ItemMessage.Reset x => x.Tab,
            ItemMessage.ExpandCount x => x.Tab,
            ItemMessage.Load => filling,
            _ => -1,
        };
        switch (m) {
            case ItemMessage.Add x: if (x.Item != null) { TellTab(x.Item, -1, false); bool added = TryAdd(x.Item) == 0; if (added) Changed?.Invoke(x.Item.Uid); if (!Held) Added?.Invoke(x.Item); } break;
            case ItemMessage.Load x: foreach (var i in x.Items) { TellTab(i, filling, true); TryAdd(i); Added?.Invoke(i); } Changed?.Invoke(0); break;
            case ItemMessage.LoadTab x: foreach (var i in x.Items) { TellTab(i, x.Tab, true); TryAdd(i); Added?.Invoke(i); } Changed?.Invoke(0); break;
            case ItemMessage.Remove x: if (items.Remove(x.Uid, out var gone)) { Changed?.Invoke(x.Uid); Removed?.Invoke(gone, false); } break;
            case ItemMessage.Amount x: if (items.TryGetValue(x.Uid, out var a)) { a.Amount = Clamp(a.Id, x.Count); Changed?.Invoke(x.Uid); if (!Held) Updated?.Invoke(a); } break;
            case ItemMessage.Move x: {
                // scenestategame.cpp:2913-2935: entry by entry, an uid of 0 raises Removed(true) for the item at that slot of the
                // inventory dialog's tab, else the item leaves the bag and takes its new slot; then both come back
                var a1 = x.UidA != 0 ? Get(x.UidA) : null;
                if (x.UidA == 0) RaiseMovedFrom(x.SlotA, null); else if (a1 != null) a1.InventorySlot = x.SlotA;
                var b1 = x.UidB != 0 ? Get(x.UidB) : null;
                if (x.UidB == 0) RaiseMovedFrom(x.SlotB, a1); else if (b1 != null) b1.InventorySlot = x.SlotB;
                if (a1 != null) GiveWay(a1);
                if (b1 != null) GiveWay(b1);
                Changed?.Invoke(0);
                if (a1 != null) Updated?.Invoke(a1);
                if (b1 != null) Updated?.Invoke(b1);
                break;
            }
            case ItemMessage.Update x: if (x.Item != null) { items[x.Item.Uid] = x.Item; Changed?.Invoke(x.Uid); Updated?.Invoke(x.Item); } break;
            case ItemMessage.Reset x:
                // RemoveItemsInCategory: GetItemsInCategory (inventory.cpp:987) finds nothing for a tab outside the categories
                if (TabOf != null && (uint) x.Tab < Tabs) foreach (var i in items.Values.Where(i => TabOf(i.Id) == x.Tab).ToList()) items.Remove(i.Uid);
                Changed?.Invoke(0); break;
            case ItemMessage.ExpandCount x: SetExtraSlots(x.Tab, x.Count); Changed?.Invoke(0); ExtraSlotsSet?.Invoke(x.Tab); break;
            case ItemMessage.ExpandComplete: ExpandCompleted?.Invoke(); break;
            case ItemMessage.NotifyNew x: if (items.TryGetValue(x.Uid, out var nw)) { nw.IsNew = true; if (!string.IsNullOrEmpty(x.Name)) nw.NotifiedName = x.Name; bool held = Held; if (!held) NotifiedNew?.Invoke(x.Uid, x.Arg); Changed?.Invoke(x.Uid); if (!held) Updated?.Invoke(nw); } break;
            case ItemMessage.Error x: ErrorReceived?.Invoke(x.Code, x.ItemId, x.Value); break;
        }
    }

    /// <summary>CItem::SetCountClamped (0x140526c70): an unsigned compare with the max stack, so a negative count becomes the max.</summary>
    int Clamp(int itemId, int count) {
        if (MaxStackOf?.Invoke(itemId) is not uint max) return count;
        return (uint) count < max ? count : (int) max;
    }

    /// <summary>Unk_Inventory::AddItem (0x140a5d120): 0 added; 17 duplicate uid or occupied slot; 29 slot out of range. The old item stays on a refusal.</summary>
    public int TryAdd(EquipItem it) {
        if (items.ContainsKey(it.Uid)) return 17;
        GiveWay(it);
        // a tab outside the book's (no client tab, Gms2InventoryTab.FromWire) has no cells to check: the item is only kept
        if (TabOf != null && it.InventorySlot != -1 && (uint) TabOf(it.Id) < Tabs) {
            int tab = TabOf(it.Id);
            if (BaseSlots != null && (it.InventorySlot < 0 || it.InventorySlot >= BaseSlots(tab) + (extra.TryGetValue(tab, out var e) ? e : 0))) return 29;
            foreach (var o in items.Values) if (o.InventorySlot == it.InventorySlot && TabOf(o.Id) == tab) return 17;
        }
        items[it.Uid] = it;
        return 0;
    }

    /// <summary>Unk_Inventory::SetExtraSlots (0x140a5cb80): tabs outside the categories are ignored; a smaller capacity removes the items
    /// past it, and each removed item is raised as <see cref="Removed"/> once the new count is set.</summary>
    void SetExtraSlots(int tab, int count) {
        if (tab < 0 || tab >= Tabs) return;
        if (BaseSlots != null && TabOf != null) {
            int cap = BaseSlots(tab) + count;
            var gone = items.Values.Where(i => TabOf(i.Id) == tab && (uint) i.InventorySlot >= (uint) cap).ToList();
            foreach (var i in gone) items.Remove(i.Uid);
            extra[tab] = count;
            foreach (var i in gone) Removed?.Invoke(i, false);     // after the slots are set (inventory.cpp:453)
            return;
        }
        extra[tab] = count;
    }
}

/// <summary>
/// Inbound 0x20, CSceneStateGame::OnItemPutOnOrOff (scenestategame.cpp:2575, 0x141712fb0). Modes 2 and 3 only make the client send its own
/// equip (Unk_Inventory::FUN_140a621c0) or unequip (RequestUnequipItem) request for the uid; mode 5 moves a worn item (CEquipment::FUN_1411e4150).
/// The client ignores trailing bytes and any other mode.
/// </summary>
public abstract record ItemPutOnOrOff {
    public sealed record Equip(long Uid) : ItemPutOnOrOff;                                  // mode 2
    public sealed record Unequip(long Uid) : ItemPutOnOrOff;                                // 3
    /// <summary>Mode 5: the player (object id) moves a worn item to <paramref name="Slot"/>; <paramref name="Type"/> is the layer byte FUN_140222f60 maps.</summary>
    public sealed record MoveWorn(int ObjectId, long Uid, byte Slot, byte Type) : ItemPutOnOrOff;
    public sealed record Other(int Mode) : ItemPutOnOrOff;

    public static ItemPutOnOrOff Read(ByteReader r) => Read(r, ProtocolProfile.Kms2525);

    /// <summary>The packet for a profile. In mode 5 the GMS2 client (@0x140c0feb0) reads the slot as its name ("LH"), an unknown name is no slot.</summary>
    public static ItemPutOnOrOff Read(ByteReader r, ProtocolProfile profile) {
        int mode = r.ReadByte();
        return mode switch {
            2 => new Equip(r.ReadLong()),
            3 => new Unequip(r.ReadLong()),
            5 => new MoveWorn(r.ReadInt(), r.ReadLong(), profile?.IsGms2 == true ? (byte) ItemReader.ParseSlotName(r.ReadUnicodeString()) : r.ReadByte(), r.ReadByte()),
            _ => new Other(mode),
        };
    }
}
