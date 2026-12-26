// The build palette's model: the furnishing storage and stock, the cubes a list shows, its filter, sort orders and the
// selection (ugccubepalette.cpp, cubemapinformationservice_2.cpp CubeHolderManager, warehouseitem.cpp, ugcmapitem.cpp,
// uicommon.cpp FUN_141901d20 / FUN_141901f70).
using System;
using System.Collections.Generic;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The two cube containers the palette lists. The storage (CWarehouseItemTable DAT_143ab2e20, a CRBMap by unsigned item uid,
/// warehouseitem.h:50) holds the stacks OnFurnishingStorage (0x23, scenestategame.cpp:2734-2815) adds; the stock
/// (Unk_CubeStock DAT_143ab2e50, ugcmapitem.h:46, by uid) holds the cubes OnFurnishingInventory (0x24, scenestategame.cpp:9373-9416)
/// adds. Both walk in ascending unsigned uid order.
/// </summary>
public sealed class FurnishingStock
{
    public sealed class Stored
    {
        public int ItemId; public long Uid; public byte Rarity; public int Slot;
        public EquipItem Item;
        /// <summary>CItem::GetCount, the stack's amount.</summary>
        public int Count => Item?.Amount ?? 0;
        /// <summary>CItem::GetUgcLook: the item's uploaded look, null without one.</summary>
        public UgcLook Look => Item is { HasUgc: true } ? Item.Ugc : null;
    }

    public sealed class Stocked
    {
        public int ItemId; public long Uid;
        /// <summary>CUGCMapItem's count (the i64 of mode 1), what UGCCube takes as its count.</summary>
        public long Count;
        public UgcLook Look;
        /// <summary>CUGCMapItem m_n18 (FUN_140dfc350, ugcmapitem.cpp), the amount the count helpers add up; mode 3 sets it.</summary>
        public int Amount = 1;
        /// <summary>CUGCMapItem::GetLookId: the look's uid (m_n18), 0 without a look.</summary>
        public long LookId => Look?.Uid ?? 0;
    }

    sealed class UidOrder : IComparer<long>
    {
        public static readonly UidOrder Instance = new();
        public int Compare(long a, long b) => ((ulong)a).CompareTo((ulong)b);
    }

    readonly SortedDictionary<long, Stored> storage = new(UidOrder.Instance);
    readonly SortedDictionary<long, Stocked> stock = new(UidOrder.Instance);

    /// <summary>The item hub's vfunc_13 (scenestategame.cpp:2759), a listener's slot 14: a stack was added (mode 3).</summary>
    public event Action<Stored> Added;
    /// <summary>The item hub's vfunc_14 (:2769), a listener's slot 15: a stack was removed (mode 4).</summary>
    public event Action<long> Removed;
    /// <summary>The item hub's vfunc_15 (:2794), a listener's slot 16: a stack's amount changed (mode 7).</summary>
    public event Action<long> Changed;
    /// <summary>The item hub's vfunc_16 (:2783), a listener's slot 17: the obtained notice of a stored stack (mode 5) with
    /// the count the packet gives (UIMessengerBrowser::vfunc_17 writes its chat line, <see cref="MessengerBrowser.WatchFurnishing"/>).</summary>
    public event Action<Stored, int> Notice;
    /// <summary>MyPC m_n15e4 (<see cref="CubeNoticeHold"/>): while held, mode 5 raises no <see cref="Notice"/> (:2777-2783).
    /// Null = never held.</summary>
    public CubeNoticeHold Hold { get; set; }

    public IEnumerable<Stored> StorageItems => storage.Values;
    public IEnumerable<Stocked> StockItems => stock.Values;
    public int StorageCount => storage.Count;
    public int StockCount => stock.Count;
    /// <summary>Counts every change of the two lists, for a reader that keeps a sum of them (<see cref="FurnishingRoom"/>).</summary>
    public long Revision { get; private set; }

    /// <summary>Clears both furnishing storage and stocked UGC items (used on disconnect / return to login / ServerEnter).</summary>
    public void Clear() { Revision++; storage.Clear(); stock.Clear(); }

    /// <summary>OnFurnishingStorage (scenestategame.cpp:2734-2815): 1 clears, 3 adds a stack whose item the data knows (an
    /// unknown id reads no body and is skipped, :2749), 4 removes, 5 is the obtained notice, 7 sets an amount.</summary>
    public void Apply(FurnishingStorage m)
    {
        Revision++;
        switch (m.Mode)
        {
            case 1: storage.Clear(); break;
            case 3:
                if (m.Item == null) return;
                var s = new Stored { ItemId = m.ItemId, Uid = m.Uid, Rarity = m.Rarity, Slot = m.Slot, Item = m.Item };
                storage[m.Uid] = s;
                Added?.Invoke(s);
                break;
            case 4:
                if (storage.Remove(m.Uid)) Removed?.Invoke(m.Uid);
                break;
            case 5:
                // :2771-2785: only for a stack the storage holds (FindItemByUid), and not while MyPC m_n15e4 holds the notices
                if (storage.TryGetValue(m.Uid, out var got) && Hold?.Held != true) Notice?.Invoke(got, m.Amount);
                break;
            case 7:
                if (storage.TryGetValue(m.Uid, out var st) && st.Item != null) { st.Item.Amount = m.Amount; Changed?.Invoke(m.Uid); }
                break;
        }
    }

    /// <summary>OnFurnishingInventory (scenestategame.cpp:9373-9416): 0 clears, 1 adds (item id, uid, count, look), 2 removes,
    /// 3 sets the amount; 4 has no case.</summary>
    public void Apply(FurnishingInventory m)
    {
        Revision++;
        switch (m.Mode)
        {
            case 0: stock.Clear(); break;
            case 1: stock[m.Uid] = new Stocked { ItemId = m.ItemId, Uid = m.Uid, Count = m.ExpireOrCount, Look = m.HasLook ? m.Look : null }; break;
            case 2: stock.Remove(m.Uid); break;
            case 3: if (stock.TryGetValue(m.Uid, out var s)) s.Amount = m.Amount; break;
        }
    }

    /// <summary>CWarehouseItemTable::FindItemById (warehouseitem.cpp:114-123): the first stack of the id.</summary>
    public Stored FindStoredById(int itemId)
    {
        foreach (var s in storage.Values) if (s.ItemId == itemId) return s;
        return null;
    }

    /// <summary>CWarehouseItemTable::FindItemByUid (@0x1408fbf90).</summary>
    public Stored FindStored(long uid) => storage.TryGetValue(uid, out var s) ? s : null;

    /// <summary>CUgcManager::OnItemLookChanged mode 0xe (@0x14188e5b0, ugcmanager_4.cpp:3655-3662): the stack of the uid
    /// (FindItemByUid), null without one; CItem::SetUgcLook (@0x140528300, item.cpp:1990-1998) writes the look only into an
    /// item that has its ugc part. No event: the client's set notifies nothing. STILL-OPEN: SetUgcLook's
    /// HasCubeTextureMesh / FUN_140526010 gate (an item with neither keeps its look).</summary>
    public EquipItem SetUgcLook(long uid, UgcLook look)
    {
        if (FindStored(uid) is not { Item: { } item }) return null;
        if (look != null && item.HasUgc) item.Ugc = look;
        return item;
    }

    /// <summary>Unk_CubeStock::FUN_140dfc800 (@0x140dfc800, ugcmapitem.cpp:165): the first stock entry of the id.</summary>
    public Stocked FindStockById(int itemId)
    {
        foreach (var s in stock.Values) if (s.ItemId == itemId) return s;
        return null;
    }

    /// <summary>Unk_CubeStock::FUN_140dfc8f0 (@0x140dfc8f0, ugcmapitem.cpp:177): the entry of the uid.</summary>
    public Stocked FindStock(long uid) => stock.TryGetValue(uid, out var s) ? s : null;

    /// <summary>CWarehouseItemTable::FUN_1408fc1b0 (warehouseitem.cpp): the counts of the id's stacks added up.</summary>
    public int StoredCount(int itemId)
    {
        int n = 0;
        foreach (var s in storage.Values) if (s.ItemId == itemId) n += s.Count;
        return n;
    }

    /// <summary>CWarehouseItemTable::FUN_1408fc2f0 (warehouseitem.cpp): the same, of the stacks with that UGC uid.</summary>
    public int StoredCount(int itemId, long ugcUid)
    {
        int n = 0;
        foreach (var s in storage.Values) if (s.ItemId == itemId && (s.Look?.Uid ?? 0) == ugcUid) n += s.Count;
        return n;
    }

    /// <summary>Unk_CubeStock::FUN_140dfcb00 (ugcmapitem.cpp): the amounts of the id's entries added up.</summary>
    public int StockAmount(int itemId)
    {
        int n = 0;
        foreach (var s in stock.Values) if (s.ItemId == itemId) n += s.Amount;
        return n;
    }

    /// <summary>Unk_CubeStock::FUN_140dfcbf0 (ugcmapitem.cpp): the same, of the entries with that look id.</summary>
    public int StockAmount(int itemId, long lookId)
    {
        int n = 0;
        foreach (var s in stock.Values) if (s.ItemId == itemId && s.LookId == lookId) n += s.Amount;
        return n;
    }

    /// <summary>
    /// CubeMapInformationService::FUN_1410d4940 (@0x1410d4940, cubemapinformationservice_3.cpp:3564-3602): walks the cube
    /// stock (DAT_143ab2e50), counts entries per bonus housing category (UGCCubeCategoryTable::GetBonusInteriors), and sums
    /// the bonus points of every category whose entry count reaches its bonus threshold.
    /// </summary>
    public ulong BonusInteriorPoints(HousingTable housing, CubeInteriorTable interiors)
    {
        if (stock.Count == 0 || housing == null || interiors == null) return 0;
        Dictionary<int, int> counts = null;
        foreach (var s in stock.Values)
        {
            if (housing.Get(s.ItemId) is not { } row) continue;
            if (interiors.Bonus(row.CategoryIndex) == null) continue;
            counts ??= new Dictionary<int, int>();
            counts[row.CategoryIndex] = counts.TryGetValue(row.CategoryIndex, out int n) ? n + 1 : 1;
        }
        if (counts == null) return 0;
        ulong total = 0;
        foreach (var (cat, count) in counts)
            if (interiors.Bonus(cat) is { } b && (uint)count >= b.Count) total += b.Point;
        return total;
    }
}

/// <summary>
/// s_mapBoxes (@0x1400d6940, ugccubepalette.cpp:54, 678-753), one per session: a box id (a menu filter from 0x65 on) to its item ids, head first.
/// FUN_140df1e00 makes the recent box (0x65) at start; AddBoxById / AddBoxByName (@0x140df20a0, @0x140df2130) add a menu to the
/// category table and an empty box under its filter; RemoveBox (@0x140df2210) takes both away.
/// </summary>
public sealed class CubeBoxes
{
    readonly Dictionary<int, LinkedList<int>> boxes = new() { [CubePalette.RecentBox] = new LinkedList<int>() };

    public bool Has(int box) => boxes.ContainsKey(box);

    /// <summary>The box's ids in order, none for a box that is not there.</summary>
    public IReadOnlyCollection<int> Items(int box) => boxes.TryGetValue(box, out var l) ? l : Array.Empty<int>();

    /// <summary>FUN_140df1e90 (@0x140df1e90, :688-698): add the id at the head of the box, or move it there.</summary>
    public void AddHead(int box, int itemId)
    {
        if (!boxes.TryGetValue(box, out var l)) return;
        l.Remove(itemId);
        l.AddFirst(itemId);
    }

    /// <summary>FUN_140df1f40 (@0x140df1f40, :703-713): the same at the tail.</summary>
    public void AddTail(int box, int itemId)
    {
        if (!boxes.TryGetValue(box, out var l)) return;
        l.Remove(itemId);
        l.AddLast(itemId);
    }

    /// <summary>FUN_140df1e00 (@0x140df1e00) and vfunc_54's loop (uiugccubepalettedialog.cpp:773-782): the recent box is made when there
    /// is none yet, else kept, and each saved id goes to its tail, in their order.</summary>
    public void LoadRecent(IEnumerable<int> ids)
    {
        if (!Has(CubePalette.RecentBox)) boxes[CubePalette.RecentBox] = new LinkedList<int>();
        foreach (int id in ids) AddTail(CubePalette.RecentBox, id);
    }

    long recentOf;

    /// <summary>Ours: the recent box is of one character. The client keeps its boxes over a character change, so the next character's
    /// file would get the cubes of the one before.</summary>
    public void RecentOf(long characterId)
    {
        if (recentOf != characterId && boxes.TryGetValue(CubePalette.RecentBox, out var l)) l.Clear();
        recentOf = characterId;
    }

    /// <summary>AddBoxById (@0x140df20a0, :729-734): AddMenuById, then an empty box under the new filter.</summary>
    public int AddBoxById(CubeCategoryTable table, int nameId, int order) => NewBox(table.AddMenuById(nameId, order));

    /// <summary>AddBoxByName (@0x140df2130, :739-744): AddMenu, then an empty box under the new filter.</summary>
    public int AddBoxByName(CubeCategoryTable table, string name, int order) => NewBox(table.AddMenu(name, order));

    int NewBox(int box)
    {
        boxes[box] = new LinkedList<int>();
        return box;
    }

    /// <summary>RemoveBox (@0x140df2210, :749-753): RemoveMenu and the box goes.</summary>
    public void RemoveBox(CubeCategoryTable table, int box)
    {
        table?.RemoveMenu(box);
        boxes.Remove(box);
    }
}

/// <summary>What the palette asks the game while it builds a list; every member may stay null (the client's answer for no
/// player / no data).</summary>
public sealed class CubePaletteContext
{
    public GameTables Tables;
    /// <summary>s_mapBoxes: the session's boxes; a palette without a session keeps its own.</summary>
    public CubeBoxes Boxes = new();
    public FurnishingStock Stock = new();
    /// <summary>WorldService::GetLocalPlayer() != 0.</summary>
    public Func<bool> HasPc;
    /// <summary>PC::FUN_141663080, the player's VIP level.</summary>
    public Func<int> PcVip;
    /// <summary>MyPC::FUN_1415302e0 (ugccubepalette.cpp:179): the player's own lock on the item (<see cref="CubeCraftState.IsItemLocked"/>);
    /// null locks nothing.</summary>
    public Func<int, bool> CubeLocked;
    /// <summary>CGameRule::FUN_14047bc50(filter, priceCount, price) (ugccubepalette.cpp UGCCube::FUN_140def620): the sale price.
    /// The client walks its sale events (gamerule.cpp:1985-2003) and returns the row's price when none matches; null = the row's
    /// price, the same answer with no sale event.</summary>
    public Func<HousingTable.Row, long> SalePrice;
    /// <summary>CubeMapInformationService::FUN_1410c3650, the plot mode (1 or 3 counts the placed cubes).</summary>
    public Func<int> PlotMode;
    /// <summary>CubeMapInformationService::CountCubesByItemId.</summary>
    public Func<int, int> PlacedById;
    /// <summary>CubeMapInformationService::CountCubesByItemIdAndOwner (item id, look uid).</summary>
    public Func<int, long, int> PlacedByIdAndOwner;
    /// <summary>CubeMapInformationService::FUN_1410b9d80 (cubemapinformationservice_3.cpp): 1 when a placed cube has the uid.</summary>
    public Func<long, int> PlacedByUid;
    /// <summary>WorldService::GetFieldData(), null for none.</summary>
    public Func<FieldData> Field;
    /// <summary>CAchieveManager::IsGradeCleared(trophy id, grade).</summary>
    public Func<int, int, bool> GradeCleared;
    /// <summary>CAchieveManager::Find(id) exists and its GetData68 (the locking flag) is nonzero.</summary>
    public Func<int, bool> AchieveLocks;
    /// <summary>CFeatureManager::FUN_14036d710(0x61), the red merat payment.</summary>
    public Func<bool> RedMerat;
    /// <summary>Unk_PCCubeCraft::GetMode of the active craft, 0 without one.</summary>
    public Func<int> CraftMode;
    /// <summary>g_143ab2a90.FindItemByUid: an item of the player's bag by uid.</summary>
    public Func<long, Item> BagItemByUid;
    /// <summary>HousingState::FUN_140930c50: the player is in a house and it has an owner.</summary>
    public Func<bool> InOwnersHouse;

    public ItemData Data(int itemId) => itemId == 0 ? null : Tables?.Items?.Get(itemId);
    public HousingTable.Row Housing(int itemId) => Tables?.Housing?.Get(itemId);

    /// <summary>FUN_141901d20 (@0x141901d20, uicommon.cpp:1837-1863): a maid's stack count by uid (storage, else stock); a UGC mesh
    /// item's storage count plus stock amount of that look; else of the id.</summary>
    public int OwnedCount(int itemId, long uid, long ugcUid)
    {
        var d = Data(itemId);
        if (d == null) return 0;
        if (d.HasMaidId)
        {
            var s = Stock.FindStored(uid);
            if (s != null) return s.Count;
            return Stock.FindStock(uid)?.Amount ?? 0;
        }
        if (d.HasCubeTextureMesh) return Stock.StoredCount(itemId, ugcUid) + Stock.StockAmount(itemId, ugcUid);
        return Stock.StoredCount(itemId) + Stock.StockAmount(itemId);
    }

    /// <summary>FUN_141901f70 (@0x141901f70, uicommon.cpp:1866-1893): the stock's count, plus the placed ones in plot mode 1 or 3.</summary>
    public int StockAndPlacedCount(int itemId, long uid, long ugcUid)
    {
        var d = Data(itemId);
        if (d == null) return 0;
        int mode = PlotMode?.Invoke() ?? 0;
        bool placed = mode is 1 or 3;
        if (d.HasMaidId)
        {
            var s = Stock.FindStock(uid);
            if (s != null) return s.Amount;
            return placed ? PlacedByUid?.Invoke(uid) ?? 0 : 0;
        }
        if (d.HasCubeTextureMesh)
            return Stock.StockAmount(itemId, ugcUid) + (placed ? PlacedByIdAndOwner?.Invoke(itemId, ugcUid) ?? 0 : 0);
        return Stock.StockAmount(itemId) + (placed ? PlacedById?.Invoke(itemId) ?? 0 : 0);
    }

    /// <summary>GetIconName (@0x1402918a0, commonutil.cpp:1702-1737): a payment kind's icon.</summary>
    public static string IconName(int kind, int itemId) => kind switch
    {
        1 => "icon_0",
        2 => "icon_" + ((uint)itemId).ToString(System.Globalization.CultureInfo.InvariantCulture),
        3 => "icon_merat",
        4 => "icon_30000252",
        5 => "icon_30000193",
        6 => "export_common_icon_lu",
        7 => "export_common_icon_habi",
        9 => "icon_redmerat",
        10 => "icon_rbmerat",
        12 => "export_common_icon_reverse_coin",
        13 => "export_common_icon_mentor_token",
        14 => "export_common_icon_mentee_token",
        _ => "",
    };
}

/// <summary>UGCCube (ugccubepalette.cpp:145-340): one palette row, an item with its housing row and its CubeItemInfo.</summary>
public sealed class UgcCube
{
    readonly CubePaletteContext ctx;
    public readonly ItemData Data;
    public readonly HousingTable.Row Housing;
    public readonly CubeItemInfo Info;
    /// <summary>The 1-based row number the sorter gives (SetIndex).</summary>
    public int Index;

    /// <summary>UGCCube(int) (@0x140def070, :145): a table cube, instance 0, count 0, no look.</summary>
    public UgcCube(CubePaletteContext ctx, int itemId) : this(ctx, itemId, 0, 0, null) { }

    /// <summary>UGCCube(int, i64, i64, look) (@0x140def210).</summary>
    public UgcCube(CubePaletteContext ctx, int itemId, long uid, long count, UgcLook look)
    {
        this.ctx = ctx;
        Data = ctx.Data(itemId);
        Housing = ctx.Housing(itemId);
        Info = new CubeItemInfo { ItemId = itemId, InstanceId = uid, Count = count, Look = look };
    }

    public int ItemId => Data?.Id ?? 0;
    public long InstanceId => Info.InstanceId;
    /// <summary>GetUgcUid (@0x140defba0): the look's uid, 0 without one.</summary>
    public long UgcUid => Info.Look?.Uid ?? 0;
    /// <summary>GetCategoryIndex (@0x140defc30): 10000 without a housing row.</summary>
    public int CategoryIndex => Housing?.CategoryIndex ?? 10000;
    /// <summary>GetFilter (@0x140defc80): 100 without a housing row.</summary>
    public int Filter => Housing?.Filter ?? 100;
    /// <summary>GetPriceCount (@0x140defcd0): the payment kind, 1 without a housing row.</summary>
    public int PriceCount => Housing?.MoneyType ?? 1;

    /// <summary>IsLocked (@0x140def420, :166-179): no data or no player locks it; a VIP level above the player's locks it;
    /// else the player's own lock.</summary>
    public bool IsLocked
    {
        get
        {
            if (Data == null) return true;
            if (ctx.HasPc?.Invoke() != true) return true;
            if (Data.VipLevel > 0 && (ctx.PcVip?.Invoke() ?? 0) < Data.VipLevel) return true;
            return ctx.CubeLocked?.Invoke(Data.Id) ?? false;
        }
    }

    /// <summary>FUN_140def4f0 (@0x140def4f0, :181-189): buyable unless a maid already owned or a housing row without a price.</summary>
    public bool Buyable
    {
        get
        {
            if (Data == null) return false;
            if (Data.HasMaidId && OwnedCount > 0) return false;
            if (Housing != null && !Housing.HasPrice) return false;
            return true;
        }
    }

    /// <summary>FUN_140def620 (@0x140def620): the sale price (CGameRule::FUN_14047bc50), 0 without a housing row.</summary>
    public long SalePrice => Housing == null ? 0 : ctx.SalePrice?.Invoke(Housing) ?? Housing.Price;
    /// <summary>FUN_140def6c0 (@0x140def6c0): the row's own price.</summary>
    public long OriginPrice => Housing?.Price ?? 0;

    /// <summary>GetName (@0x140def710): the look's title when set, else the item's name.</summary>
    public string Name
    {
        get
        {
            var t = Info.Look?.ItemName;
            if (!string.IsNullOrEmpty(t)) return t;
            return Data != null ? ctx.Tables?.ItemName(Data.Id) ?? "" : "";
        }
    }

    /// <summary>GetIconPath (@0x140def880): the item's icon. STILL-OPEN: the look's local file (GetLocalPath) and an owned maid's
    /// npc portrait come first in the client; neither is recovered here.</summary>
    public string IconPath => Data?.IconPath ?? "";

    /// <summary>GetPaymentIcon (@0x140defd20): kind 3 shows the red merat icon (10) when feature 0x61 is on.</summary>
    public string PaymentIcon
    {
        get
        {
            int tier = PriceCount;
            if (tier == 3 && ctx.RedMerat?.Invoke() == true) return CubePaletteContext.IconName(10, ItemId);
            return CubePaletteContext.IconName(tier, ItemId);
        }
    }

    /// <summary>HasCategoryTag (@0x140defdd0).</summary>
    public bool HasCategoryTag(int id)
    {
        if (Housing == null) return false;
        foreach (var t in Housing.CategoryTags) if ((uint)t == (uint)id) return true;
        return false;
    }

    /// <summary>FUN_140defe70 (@0x140defe70): FUN_141901d20 of the cube.</summary>
    public int OwnedCount => ctx.OwnedCount(ItemId, InstanceId, UgcUid);
    /// <summary>FUN_140defed0 (@0x140defed0): FUN_141901f70 of the cube.</summary>
    public int StockAndPlacedCount => ctx.StockAndPlacedCount(ItemId, InstanceId, UgcUid);

    /// <summary>FUN_140deff30 (@0x140deff30): the player has a VIP level, the item asks one, and the player's reaches it.</summary>
    public bool VipOk
    {
        get
        {
            if (Data == null || ctx.HasPc?.Invoke() != true) return false;
            int vip = ctx.PcVip?.Invoke() ?? 0;
            return vip > 0 && Data.VipLevel > 0 && vip >= Data.VipLevel;
        }
    }
}

/// <summary>Unk_CubePaletteFilter (ugccubepalette.cpp:344-400).</summary>
public sealed class CubePaletteFilter
{
    /// <summary>The first flag (true): false drops cubes whose housing tags the category table knows (the ownership check box).</summary>
    public bool IncludeTagged = true;
    /// <summary>flag1: no table cubes (only what the player owns).</summary>
    public bool OwnedOnly;
    /// <summary>flag2: no locked cubes.</summary>
    public bool UsableOnly;
    public int Category = 1;
    public string Text = "";
    /// <summary>field10: a category tag the cube must have, 0 for any.</summary>
    public int Tag;
    /// <summary>field14: the sort type, 5 by default.</summary>
    public int SortType = 5;
    /// <summary>field18: the housing filter, or a box id from 101 on.</summary>
    public int Box = 100;

    /// <summary>FUN_140df00b0 / FUN_140df00f0: a box list.</summary>
    public bool IsBox => Box >= 101;
    /// <summary>FUN_140df0110: a box list keeps its order (0).</summary>
    public int EffectiveSort => IsBox ? 0 : SortType;

    public void Reset()
    {
        IncludeTagged = true; OwnedOnly = false; UsableOnly = false; Category = 1; Text = ""; Tag = 0; SortType = 5; Box = 100;
    }

    public CubePaletteFilter Clone() => (CubePaletteFilter)MemberwiseClone();
}

/// <summary>UGCCubePalette (ugccubepalette.cpp:620-930): the table items that can be installed, the box lists, and the list a
/// filter gives.</summary>
public sealed class CubePalette
{
    /// <summary>The recent box FUN_140df1e00 makes at start (0x65).</summary>
    public const int RecentBox = 0x65;

    readonly CubePaletteContext ctx;
    List<int> mapItems;
    /// <summary>s_mapBoxes, the session's (<see cref="CubePaletteContext.Boxes"/>).</summary>
    CubeBoxes boxes => ctx.Boxes;

    public CubePalette(CubePaletteContext ctx) => this.ctx = ctx;

    /// <summary>FUN_140df2250 (@0x140df2250, :758-772): the item-name ids whose data is an install item with a housing row.
    /// The client's hash map walks in bucket order; the list is sorted after, so the name-id order is kept here.</summary>
    IReadOnlyList<int> MapItems
    {
        get
        {
            if (mapItems != null) return mapItems;
            mapItems = new List<int>();
            if (ctx.Tables == null) return mapItems;
            foreach (int id in ctx.Tables.ItemNameIds())
            {
                var d = ctx.Data(id);
                if (d == null || !d.IsInstallItem || ctx.Housing(id) == null) continue;
                mapItems.Add(id);
            }
            return mapItems;
        }
    }

    bool InMapItems(int id)
    {
        foreach (int x in MapItems) if (x == id) return true;
        return false;
    }

    /// <summary>FUN_140df1e90: <see cref="CubeBoxes.AddHead"/>.</summary>
    public void AddHead(int box, int itemId) => boxes.AddHead(box, itemId);

    /// <summary>FUN_140df1f40: <see cref="CubeBoxes.AddTail"/>.</summary>
    public void AddTail(int box, int itemId) => boxes.AddTail(box, itemId);

    public IReadOnlyCollection<int> BoxItems(int box) => boxes.Items(box);

    /// <summary><see cref="CubeBoxes.LoadRecent"/>.</summary>
    public void LoadRecent(IEnumerable<int> ids) => boxes.LoadRecent(ids);

    /// <summary>FUN_140df1a40 (@0x140df1a40, :636-684): the box or normal list, less the tagged (when IncludeTagged is off),
    /// the locked (UsableOnly), the ones whose name misses the text and the ones without the tag; then sorted and numbered.</summary>
    public List<UgcCube> Load(CubePaletteFilter filter)
    {
        var cubes = new List<UgcCube>();
        if (filter.IsBox) LoadBox(cubes, filter); else LoadNormal(cubes, filter);
        var outList = new List<UgcCube>(cubes.Count);
        var cat = ctx.Tables?.CubeCategories;
        foreach (var c in cubes)
        {
            if (!filter.IncludeTagged && InMapItems(c.ItemId))
            {
                var row = ctx.Housing(c.ItemId);
                if (row != null && cat != null && cat.HasAnyField(row.CategoryTags)) continue;
            }
            if (filter.UsableOnly && c.IsLocked) continue;
            if (!string.IsNullOrEmpty(filter.Text) && !TextMatches(filter.Text, c.Name)) continue;
            if (filter.Tag != 0 && !c.HasCategoryTag(filter.Tag)) continue;
            outList.Add(c);
        }
        Sort(outList, filter.EffectiveSort);
        return outList;
    }

    /// <summary>FUN_140df23f0 (@0x140df23f0, :776-838): the storage stacks, the stock, then (unless OwnedOnly) the table items,
    /// each once (Unk_CubeUsage).</summary>
    void LoadNormal(List<UgcCube> outList, CubePaletteFilter filter)
    {
        var field = ctx.Field?.Invoke();
        if (field == null) return;
        var usage = new Usage(ctx);
        foreach (var s in ctx.Stock.StorageItems)
        {
            var d = ctx.Data(s.ItemId);
            if (d == null || Skip(field, d, filter)) continue;
            if (usage.Take(s.ItemId, s.Uid, s.Look?.Uid ?? 0, filter))
                outList.Add(new UgcCube(ctx, s.ItemId, s.Uid, s.Count, s.Look));
        }
        foreach (var s in ctx.Stock.StockItems)
        {
            var d = ctx.Data(s.ItemId);
            if (d == null || Skip(field, d, filter)) continue;
            if (usage.Take(s.ItemId, s.Uid, s.LookId, filter))
                outList.Add(new UgcCube(ctx, s.ItemId, s.Uid, s.Count, s.Look));
        }
        if (filter.OwnedOnly) return;
        foreach (int id in MapItems)
        {
            var d = ctx.Data(id);
            if (d == null || Skip(field, d, filter)) continue;
            if (usage.TableOk(id)) outList.Add(new UgcCube(ctx, id));
        }
    }

    /// <summary>FUN_140df2bc0 (@0x140df2bc0, :842-875): the box's ids in order, each as its storage stack, its stock entry, or
    /// (unless OwnedOnly) a table cube.</summary>
    void LoadBox(List<UgcCube> outList, CubePaletteFilter filter)
    {
        var field = ctx.Field?.Invoke();
        if (field == null) return;
        if (!boxes.Has(filter.Box)) return;
        foreach (int id in boxes.Items(filter.Box))
        {
            var d = ctx.Data(id);
            if (d == null || Skip(field, d, filter)) continue;
            var s = ctx.Stock.FindStoredById(id);
            if (s != null) { outList.Add(new UgcCube(ctx, id, s.Uid, s.Count, s.Look)); continue; }
            var k = ctx.Stock.FindStockById(id);
            if (k != null) { outList.Add(new UgcCube(ctx, id, k.Uid, k.Count, k.Look)); continue; }
            if (!filter.OwnedOnly) outList.Add(new UgcCube(ctx, id));
        }
    }

    /// <summary>FUN_140df3100 (@0x140df3100, :878-907): skip an item the field's space does not take (outdoor needs space bit 1,
    /// indoor bits 2 or 4), one of another housing filter (a box list keeps it), and one whose trophy grade is not cleared on a
    /// locking achieve.</summary>
    bool Skip(FieldData field, ItemData d, CubePaletteFilter filter)
    {
        if (!field.IsIndoor && (d.InstallSpace & 1) == 0) return true;
        if (field.IsIndoor && (d.InstallSpace & 6) == 0) return true;
        var row = ctx.Housing(d.Id);
        if (row == null) return false;
        if (filter.Box != row.Filter) return !filter.IsBox;
        if (ctx.GradeCleared?.Invoke((int)row.TrophyId, (int)row.TrophyLevel) != true
            && ctx.AchieveLocks?.Invoke((int)row.TrophyId) == true)
            return true;
        return false;
    }

    /// <summary>FUN_140df3350 (@0x140df3350, :910-930): a quoted text matches as typed against the name (the client finds the
    /// lowered key in the name as it is); else the lowered text without spaces in the lowered name without spaces.</summary>
    public static bool TextMatches(string filter, string name)
    {
        string key = filter.Trim('"').ToLowerInvariant();
        if (key.Length < filter.Length) return name.IndexOf(key, StringComparison.Ordinal) != -1;
        key = key.Replace(" ", "");
        string target = name.ToLowerInvariant().Replace(" ", "");
        return target.IndexOf(key, StringComparison.Ordinal) != -1;
    }

    /// <summary>Unk_CubeSorter (@0x140df01c0, :528-555): sort types 1-5 order the list (0 keeps it), then the rows are numbered
    /// from 1. The client's predicates are not strict (std::sort); the port orders by them with a stable sort.</summary>
    public static void Sort(List<UgcCube> cubes, int type)
    {
        if (type is >= 1 and <= 5 && cubes.Count > 1)
        {
            var keyed = new List<(UgcCube c, int i)>(cubes.Count);
            for (int i = 0; i < cubes.Count; i++) keyed.Add((cubes[i], i));
            keyed.Sort((x, y) =>
            {
                bool xy = Before(type, x.c, y.c), yx = Before(type, y.c, x.c);
                if (xy && !yx) return -1;
                if (yx && !xy) return 1;
                return x.i.CompareTo(y.i);
            });
            for (int i = 0; i < cubes.Count; i++) cubes[i] = keyed[i].c;
        }
        for (int i = 0; i < cubes.Count; i++) cubes[i].Index = i + 1;
    }

    /// <summary>The sort predicates FUN_140df04d0 (1: price high first), FUN_140df0710 (2: price low first), FUN_140df0950
    /// (3: name A-Z), FUN_140df0cf0 (4: name Z-A), FUN_140df1090 (5: VIP, then category index) (:402-525). All put unlocked
    /// first and end on the unsigned item id with the filter-0x5b owned-after-table rule.</summary>
    public static bool Before(int type, UgcCube a, UgcCube b)
    {
        if (type == 5)
        {
            if (a.VipOk) return true;
            if (b.VipOk) return false;
        }
        bool la = a.IsLocked, lb = b.IsLocked;
        if (la && !lb) return false;
        if (!la && lb) return true;
        switch (type)
        {
            case 1:
                if (a.PriceCount < b.PriceCount) return false;
                if (a.PriceCount > b.PriceCount) return true;
                if (a.SalePrice < b.SalePrice) return false;
                if (a.SalePrice > b.SalePrice) return true;
                break;
            case 2:
                if (a.PriceCount > b.PriceCount) return false;
                if (a.PriceCount < b.PriceCount) return true;
                if (a.SalePrice > b.SalePrice) return false;
                if (a.SalePrice < b.SalePrice) return true;
                break;
            case 3:
            case 4:
            {
                int n = string.CompareOrdinal(a.Name, b.Name);
                if (type == 3 ? n > 0 : n < 0) return false;
                if (type == 3 ? n < 0 : n > 0) return true;
                if (a.PriceCount > b.PriceCount) return false;
                if (a.PriceCount < b.PriceCount) return true;
                if (a.SalePrice > b.SalePrice) return false;
                if (a.SalePrice < b.SalePrice) return true;
                break;
            }
            case 5:
                if (a.CategoryIndex > b.CategoryIndex) return false;
                if (a.CategoryIndex < b.CategoryIndex) return true;
                if (a.PriceCount > b.PriceCount) return false;
                if (a.PriceCount < b.PriceCount) return true;
                if (a.SalePrice > b.SalePrice) return false;
                if (a.SalePrice < b.SalePrice) return true;
                break;
        }
        if ((uint)a.ItemId > (uint)b.ItemId) return false;
        if (a.Filter == 0x5b && b.Filter == 0x5b && a.ItemId == b.ItemId && (ulong)a.InstanceId > 0 && b.InstanceId == 0)
            return false;
        return true;
    }

    /// <summary>Unk_CubeUsage (ugccubepalette.cpp:557-617): the ids, instances and UGC looks a list already took.</summary>
    sealed class Usage
    {
        readonly CubePaletteContext ctx;
        readonly List<int> ids = new();
        readonly List<long> instances = new();
        readonly List<(int id, long ugc)> ugc = new();

        public Usage(CubePaletteContext ctx) => this.ctx = ctx;

        /// <summary>FUN_140df13e0 (@0x140df13e0, :559-575): a table item is listed unless priceless, a UGC mesh, already taken or
        /// in the storage; a maid always.</summary>
        public bool TableOk(int itemId)
        {
            var d = ctx.Data(itemId);
            if (d == null) return false;
            var row = ctx.Housing(itemId);
            if (row != null && !row.HasPrice) return false;
            if (d.HasCubeTextureMesh) return false;
            if (d.HasMaidId) return true;
            if (ids.Contains(itemId)) return false;
            if (ctx.Stock.FindStoredById(itemId) != null) return false;
            return true;
        }

        /// <summary>FUN_140df1720 (@0x140df1720, :589-617): a box list drops maids; an instance is taken once; a second of the
        /// id is kept only for a maid or for a UGC mesh item with a new look.</summary>
        public bool Take(int itemId, long instance, long ugcUid, CubePaletteFilter filter)
        {
            var d = ctx.Data(itemId);
            if (d == null) return false;
            if (filter.IsBox && d.HasMaidId) return false;
            if (instances.Contains(instance)) return false;
            if (ids.Contains(itemId))
            {
                if (d.HasMaidId) return true;
                if (d.HasCubeTextureMesh)
                {
                    if (ugc.Contains((itemId, ugcUid))) return false;
                    ugc.Add((itemId, ugcUid));
                    return true;
                }
                return false;
            }
            ids.Add(itemId);
            if ((ulong)instance > 0) instances.Add(instance);
            if (d.HasCubeTextureMesh) ugc.Add((itemId, ugcUid));
            return true;
        }
    }
}

/// <summary>CubeHolderManager (cubemapinformationservice_2.cpp:59-260): the palette's current list and its selection.</summary>
public sealed class CubeHolder
{
    readonly CubePaletteContext ctx;
    public readonly CubePalette Palette;
    readonly List<UgcCube> cubes = new();
    UgcCube selected;
    public UgcCube Selected
    {
        get => selected;
        private set { selected = value; SelectionChanged?.Invoke(value?.Info.ItemId ?? 0); }
    }
    /// <summary>Told each selection's item id (0 for none), as <see cref="SelectedItemId"/> reads it; set by
    /// <see cref="CubeSelection"/>.</summary>
    public Action<int> SelectionChanged;
    /// <summary>SelectPaletteRow (@0x1410b6340): the dialog's FUN_140eef560 for a row.</summary>
    public Action<int> SelectRow;

    public CubeHolder(CubePaletteContext ctx) { this.ctx = ctx; Palette = new CubePalette(ctx); }

    public IReadOnlyList<UgcCube> Cubes => cubes;

    /// <summary>LoadCubes (@0x1410b4f60, :59-64).</summary>
    public void LoadCubes(CubePaletteFilter filter)
    {
        cubes.Clear();
        cubes.AddRange(Palette.Load(filter));
    }

    /// <summary>FUN_1410b50d0 (@0x1410b50d0, :72-88): clears the selection, loads the default list when empty, and selects the
    /// first cube the space allows.</summary>
    public CubeItemInfo SelectFirstAllowed()
    {
        Selected = null;
        if (cubes.Count == 0) LoadCubes(new CubePaletteFilter());
        foreach (var c in cubes)
            if (IsItemAllowedInCurrentSpace(c.ItemId)) { Selected = c; return c.Info; }
        return null;
    }

    /// <summary>SelectCube (@0x1410b5280): by instance id, else the first with the info's item id and instance id.</summary>
    public void SelectCube(CubeItemInfo info)
    {
        if (info == null) return;
        Selected = FindByInstanceId(info.InstanceId);
        if (Selected != null) return;
        foreach (var c in cubes)
            if (c.ItemId == info.ItemId && c.InstanceId == info.InstanceId) { Selected = c; break; }
    }

    public void SelectByItemId(int itemId) => Selected = FindByItemId(itemId);
    public void SelectByInstanceId(long uid) => Selected = FindByInstanceId(uid);
    public void SelectByIndex(int index) => Selected = FindByIndex(index);
    public CubeItemInfo SelectedInfo => Selected?.Info;
    public CubeItemInfo InfoByIndex(int index) => FindByIndex(index)?.Info;
    public int SelectedItemId => Selected?.Info.ItemId ?? 0;
    public int SelectedIndex => Selected?.Index ?? 0;
    public int ItemIdByIndex(int index) => FindByIndex(index)?.ItemId ?? 0;

    /// <summary>FindByIndex (@0x1410b57f0): 0 finds nothing.</summary>
    public UgcCube FindByIndex(int index)
    {
        if (index == 0) return null;
        foreach (var c in cubes) if (c.Index == index) return c;
        return null;
    }

    /// <summary>FindByItemId (@0x1410b5930).</summary>
    public UgcCube FindByItemId(int itemId)
    {
        if (itemId == 0) return null;
        foreach (var c in cubes) if (c.ItemId == itemId) return c;
        return null;
    }

    /// <summary>FindByInstanceId (@0x1410b5a70).</summary>
    public UgcCube FindByInstanceId(long uid)
    {
        if (uid == 0) return null;
        foreach (var c in cubes) if (c.InstanceId == uid) return c;
        return null;
    }

    /// <summary>GetSelectedPage (@0x1410b5ce0): the page of 10 the selection is on, at most the last.</summary>
    public int SelectedPage
    {
        get
        {
            uint index = (uint)SelectedIndex;
            if (index == 0) return 0;
            uint page = (index - 1) / 10;
            uint last = (uint)((cubes.Count - 1) / 10);
            return (int)Math.Min(last, page);
        }
    }

    /// <summary>GoToPrevPage (@0x1410b6210).</summary>
    public void GoToPrevPage()
    {
        int page = SelectedPage;
        if (page > 0) SelectRow?.Invoke((page - 1) * 10 + 1);
    }

    /// <summary>GoToNextPage (@0x1410b6260).</summary>
    public void GoToNextPage()
    {
        int page = SelectedPage;
        int last = (cubes.Count - 1) / 10;
        if (page < last) SelectRow?.Invoke((page + 1) * 10 + 1);
    }

    /// <summary>SelectNext (@0x1410b62d0): the next row, the first after the last.</summary>
    public void SelectNext()
    {
        int next = SelectedIndex + 1;
        SelectRow?.Invoke(next > cubes.Count ? 1 : next);
    }

    /// <summary>FindItemByInstanceId (@0x1410b5dc0): the bag's item of the uid, else the storage's.</summary>
    public Item FindItemByInstanceId(long uid)
    {
        var bag = ctx.BagItemByUid?.Invoke(uid);
        if (bag != null) return bag;
        var e = ctx.Stock.FindStored(uid)?.Item;
        if (e == null) return null;
        if (ctx.Tables == null) return null;
        var it = Item.Create(ctx.Tables.Items, e.Id, e.Rarity);
        if (it == null) return null;
        it.Uid = e.Uid;
        it.Record = e;
        it.SetCountClamped(e.Amount);
        return it;
    }

    /// <summary>IsItemAllowedInCurrentSpace (@0x1410b5f10, :221-229): not while holding a lift (craft mode 2); the item's
    /// install space must cover the field's indoor mask.</summary>
    public bool IsItemAllowedInCurrentSpace(int itemId)
    {
        if ((ctx.CraftMode?.Invoke() ?? 0) == 2) return false;
        var field = ctx.Field?.Invoke();
        if (field == null) return false;
        var d = ctx.Data(itemId);
        if (d == null) return false;
        return (d.InstallSpace & field.IndoorMask) == field.IndoorMask;
    }

    /// <summary>FUN_1410b6060 (@0x1410b6060, :232-245): a row's state: 1 for row 0 or a row at or past the count (the client's
    /// test is count &lt;= index), 2 for no info or data, 3 when the space refuses it, else 0.</summary>
    public int RowState(int index)
    {
        if (index == 0) return 1;
        if ((uint)cubes.Count <= (uint)index) return 1;
        var info = InfoByIndex(index);
        if (info == null) return 2;
        var d = ctx.Data(info.ItemId);
        if (d == null) return 2;
        var field = ctx.Field?.Invoke();
        if (field != null && (d.InstallSpace & field.IndoorMask) != field.IndoorMask) return 3;
        return 0;
    }
}

/// <summary>
/// The client's one CubeHolderManager (made at start-up, ms2.cpp:1918, dropped at exit, :2171) as the guide reads it:
/// GetUGCCubePalette()->GetSelectedItemId() (cubemapinformationservice_2.cpp:169-172), 0 until a cube is selected. The port
/// keeps the build entry's holder and a new holder for each opened palette; both report their selections here, so a palette's
/// open (its new holder selects nothing until its first refresh) leaves the answer as it was, and its close (a lift, the build
/// mode's end) keeps the last selection, as the client's close leaves the manager's (uiugccubepalettedialog.cpp:802-810).
/// </summary>
public sealed class CubeSelection
{
    readonly Func<CubeHolder> entry;
    CubeHolder palette;

    /// <param name="entry">The build entry's holder (made on first use).</param>
    public CubeSelection(Func<CubeHolder> entry) => this.entry = entry;

    /// <summary>The selected cube's item id, 0 for none.</summary>
    public int ItemId { get; private set; }

    /// <summary>Whether an opened palette's holder is attached.</summary>
    public bool PaletteAttached => palette != null;

    /// <summary>Reports a holder's selections (the build entry's holder, when made); returns it.</summary>
    public CubeHolder Track(CubeHolder holder)
    {
        holder.SelectionChanged = Note;
        return holder;
    }

    /// <summary>An opened palette's holder: its selections report here until <see cref="Detach"/>.</summary>
    public void Attach(CubeHolder holder)
    {
        Detach();
        palette = holder;
        holder.SelectionChanged = Note;
    }

    /// <summary>The palette's close: its holder stops reporting, the selection stays.</summary>
    public void Detach()
    {
        if (palette != null) palette.SelectionChanged = null;
        palette = null;
    }

    /// <summary>Detaches any palette holder and clears the selected cube id (used on disconnect / return to login).</summary>
    public void Reset()
    {
        Detach();
        ItemId = 0;
    }

    /// <summary>Unk_PCCubeCraft::SetCurrentItem (cubecraft_2.cpp:720-722) selects the local craft's new item in the manager:
    /// an open palette does it in its own holder (<see cref="UgcCubePaletteDialogController"/>'s OnCraftItemSelected), without
    /// one the build entry's holder takes it.</summary>
    public void CraftItemSelected(CubeItemInfo info)
    {
        if (palette == null) entry()?.SelectCube(info);
    }

    void Note(int itemId) => ItemId = itemId;
}
