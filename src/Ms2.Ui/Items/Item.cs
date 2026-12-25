namespace Ms2.Ui.Items;

/// <summary>
/// CItem (ms2/commonfiles/item.cpp), as far as a slot shows it. A new item (<see cref="Create"/>) has the constructor's
/// values (:715): slot -1, count 1, no lock; its status (FUN_140523c40) has a level 0 enchant. The parts of owned items (UGC, gem and music
/// data, enchant, lock) are fields the owner fills.
/// </summary>
public sealed class Item
{
    public readonly ItemData Data;
    public int Rarity;                 // m_64 (GetRarity :266)
    public uint Count = 1;             // m_6c
    public int Slot = -1;              // m_5c (GetSlot :245)
    public int LockState;              // m_a4 (GetLockState :385)
    public long UnlockTime;            // m_a8 (GetUnlockTime :399), server time
    public int EnchantLevel;           // CItemStatus enchant: CItemEnchantInfo::GetLevel
    public int UnlimitedEnchantLevel;  // CItemStatus UnlimitedEnchantInfo::GetLevel
    public long Uid;                   // GetItemUid
    public bool IsNew;                 // m_2c (IsNew :126)
    public bool IsEvent;               // m_30 (IsEvent :140)
    public long ExpiryTime;            // m_80 (IsExpired :1303), server time
    /// <summary>The record the item was read from (CItem::ReadFromStream's blocks); null for a made item.</summary>
    public Ms2.Net.Packets.EquipItem Record;
    /// <summary>CItem::SetTransferCount on a made item (item.cpp:1512, CItemTransfer::SetCount): the trade count its transfer block shows
    /// instead of InitFromItem's; null leaves InitFromItem's. An item with a record keeps the count in its record.</summary>
    public uint? MadeTransferCount;
    /// <summary>Rule bits a made item's transfer block has besides those of its transfer type (<see cref="LimitTrades"/>).</summary>
    public int MadeTransferRule;
    /// <summary>CItem::BindToCharacter on a made item (item.cpp:2203, CItemTransfer::SetBinding itemsocketsystemutil.cpp:2830):
    /// the character its transfer block is bound to; null leaves InitFromItem's unbound block. An item with a record keeps the
    /// binding in its record.</summary>
    public (long Id, string Name)? MadeBinding;
    /// <summary>The 3rd argument of CItem::FUN_14052b130 (item.cpp:2607) forwarded as nSeed to CItemStatus::GenerateOptions
    /// (itemsocketsystemutil.cpp:2031); 0 for client UI previews.</summary>
    public int MadeSeed;
    /// <summary>CItem::SetGachaId on a made item (@0x140529660, item.cpp:511; m_dc): the gacha it came from, 0 when none. An item
    /// with a record keeps the id in its record.</summary>
    public int MadeGachaId;
    /// <summary>m_dc (CItem::FUN_140529640, item.cpp:504): the gacha whose coin breaking the item gives.</summary>
    public int GachaDismantleId => Record?.GachaDismantleId ?? MadeGachaId;

    /// <summary>m_cc (CItem::GetPetLevel @0x140528c20, item.cpp:504): the level of a pet item, 1 from the constructor (@0x140523983) until a
    /// record is read.</summary>
    public ushort PetLevel => Record == null ? (ushort)1 : (ushort)Record.PetLevel;

    /// <summary>m_flags (HasFlags, item.cpp:1336): bit 2 is the lapenshard panels' "selected" mark (UILapenshardSystemDialog).</summary>
    public int Flags;
    /// <summary>A worn item (the slot's itemEquip mark, LapenshardSlot::vfunc_8 lapenshardslot.cpp:348): set on items the
    /// owner builds from the worn lapenshards, not on bag items.</summary>
    public bool IsEquipped;
    /// <summary>m_strName (CItem::SetName @0x140529fd0, item.cpp:969; "" from the constructor :709): the path
    /// <see cref="GetIconPath(GameTables)"/> returns first. An item with a record keeps it on the record
    /// (<see cref="Ms2.Net.Packets.EquipItem.IconName"/>, the client's one CItem per bag item), so every view of that item sees it; a
    /// made item or a <see cref="Clone"/> keeps its own. Its only writers are the UGC design dialogs: their result box sets the
    /// upload's icon capture file (UGC_ICON_CAPTURE_FILE_FULL_PATH) on the made item and its button sets "" again
    /// (uiugcitemeditdialog.cpp:2002, :2117; uiitemblueprintcreatedialog.cpp:5315, :5447).</summary>
    public string IconName
    {
        get => ownIconName ?? Record?.IconName ?? "";
        set { if (ownIconName == null && Record != null) Record.IconName = value ?? ""; else ownIconName = value ?? ""; }
    }
    string ownIconName;

    /// <summary>CItem +0x19c, which FUN_14052b130 (<see cref="Create(ItemDataTable, int, int)"/>) sets and the plain FUN_140523c40
    /// (<see cref="CreatePlain(ItemDataTable, int, int)"/>) leaves off: a preview of an item by its id. Reading a server record leaves it as it
    /// is, and an item of a record is a plain one; the owner sets it on a made item it gives a record of its own. The GMS2 client shows
    /// such an item as not tradable when wearing it would take a trade (<see cref="ItemTooltip"/>'s trade line).</summary>
    public bool MadeFromId { get => madeFromId ?? Record == null; set => madeFromId = value; }
    bool? madeFromId;

    Item(ItemData data) { Data = data; }

    /// <summary>The item's copy (CItem::Clone, item.cpp:2709): every field, the record shared, but not m_strName: the copy's
    /// <see cref="IconName"/> starts "" and stays its own.</summary>
    public Item Clone()
    {
        var c = (Item)MemberwiseClone();
        c.ownIconName = "";
        return c;
    }

    /// <summary>A reward's trade count on a made item (the field rewards window): the count rule (0x10) with the larger of the count and
    /// the type's own; an item that trades freely (rule 4) and a count of 0 change nothing.</summary>
    public void LimitTrades(int count)
    {
        if (count <= 0 || Data.TransferType == 0) return;
        MadeTransferRule = 0x10;
        MadeTransferCount = (uint)Math.Max(count, Data.TransferType is 3 or 5 ? 1 : 0);
    }

    public bool HasFlags(int mask) => (Flags & mask) == mask;

    /// <summary>
    /// FUN_14052b130 (:2607) through FUN_140523c40 (:2760): null for an unknown item; the rarity is the data's rank, or
    /// <paramref name="rarity"/> when the rank is 0.
    /// </summary>
    public static Item Create(ItemDataTable table, int itemId, int rarity)
    {
        var data = table.Get(itemId);
        if (data == null) return null;
        return Create(data, rarity);
    }

    /// <summary>FUN_140523c40 (:2760) alone, null for an unknown item: the same item without the preview mark
    /// (<see cref="MadeFromId"/>).</summary>
    public static Item CreatePlain(ItemDataTable table, int itemId, int rarity) =>
        table.Get(itemId) is { } data ? CreatePlain(data, rarity) : null;

    /// <inheritdoc cref="CreatePlain(ItemDataTable, int, int)"/>
    public static Item CreatePlain(ItemData data, int rarity)
    {
        var item = Create(data, rarity);
        item.madeFromId = false;
        return item;
    }

    /// <summary>The item of loaded data, as <see cref="Create(ItemDataTable, int, int)"/> makes it.</summary>
    public static Item Create(ItemData data, int rarity) => new(data) { Rarity = data.Rank == 0 ? rarity : data.Rank };

    /// <summary>CItem +0x188 (FUN_14052b8c0): how long the item of a shop product lasts once bought; null for any other item.</summary>
    public Ms2.Net.Packets.ShopItemLife? ShopLife;

    public int ItemId => Data.Id;

    /// <summary>SetCountClamped (:1171): at most the slot maximum.</summary>
    public void SetCountClamped(int count) => Count = (uint)count < Data.SlotMax ? (uint)count : Data.SlotMax;

    /// <summary>
    /// The item data's icon path (CItemData::GetIconPath). Use <see cref="GetIconPath(GameTables)"/> when resolving a slot
    /// or tooltip icon so gems that override CItem::GetIconPath (CGemPetSkin) resolve their icon from game tables.
    /// </summary>
    public string IconPath => Data.IconPath;

    /// <summary>
    /// CItem::GetIconPath (@0x140528590, item.cpp:2319): a set <see cref="IconName"/> first (:2321). Then, when the item carries a gem whose vfunc_9 is non-zero
    /// (CItemGem::FUN_1405a7c60, itemgem.cpp:1053) — among all 12 CGemBase subclasses in itemgem.h, only CGemPetSkin
    /// (type 11, @0x1405a9b20, itemgem.h:323) overrides it — returns CGemPetSkin::vfunc_10 (@0x1405a6c10,
    /// itemgem.cpp:895-905): CPetDataTable::Find(m_nPetId) -> GetItemId(1) -> CItemData::GetIconPath(), or "" when
    /// the pet or its item data is missing; otherwise returns Data.IconPath.
    /// Before the gem, a UGC look whose m_n30 is set (CItemUgc::FUN_1406320e0, itemsocketsystemutil.cpp:1695) answers
    /// (item.cpp:2323-2328): the item data's icon when CUgcItemLook::FUN_1408934f0 (ugcdef.cpp:1570: uid 1 or state 1), else
    /// the look's local icon path, CUgcItemLook::GetLocalPath (@0x140892ec0, <see cref="UgcProductIcons.LocalPath"/>): the
    /// "./Custom/Download/Icon/" file of the design's itemicon PNG (or the blueprint icon).
    /// STILL-OPEN: GetMusicIconPath (score instrument icon) is not ported here.
    /// </summary>
    public string GetIconPath(GameTables tables) => IconName is { Length: > 0 } name ? name : RecordIconPath(Record, Data, tables);

    /// <summary>
    /// Ours: whether the downloaded icon of a UGC look is on disk; the game's answer also queues the download when it is not
    /// (CUgcManager::DownloadItemIcon, ugcmanager_4.cpp:1973). The client returns the local path while the file is still on its
    /// way and draws an empty slot; with this set, the slot shows the item data's icon until the file is in, and the changed
    /// path makes the slot load the design icon on the icon-ready refresh. Null (tests, no service): the client's path as is.
    /// </summary>
    public static Func<Ms2.Net.Packets.UgcLook, bool> UgcIconOnDisk;

    /// <inheritdoc cref="GetIconPath(GameTables)"/>
    public static string GetIconPath(Ms2.Net.Packets.EquipItem record, ItemData data, GameTables tables) =>
        record is { IconName.Length: > 0 } ? record.IconName : RecordIconPath(record, data, tables);

    /// <summary>GetIconPath after m_strName (item.cpp:2322-2330): the pet skin gem's or the UGC look's icon, else the data's.</summary>
    static string RecordIconPath(Ms2.Net.Packets.EquipItem record, ItemData data, GameTables tables)
    {
        if (record is { HasUgc: true, Ugc: { Flag30: not 0 } look })
        {
            if (look.Uid == 1 || look.State == 1) return data?.IconPath ?? "";
            string local = UgcProductIcons.LocalPath(look);
            if (local.Length > 0 && UgcIconOnDisk is { } onDisk && !onDisk(look)) return data?.IconPath ?? "";
            return local;
        }
        if (record is { GemType: 11 })
        {
            if (tables?.Pets.Find((uint)record.GemPetId) is not { } pet) return "";
            return tables.Items.Get((int)pet.GetItemId())?.IconPath ?? "";
        }
        return data?.IconPath ?? "";
    }

    /// <summary>CItem::FUN_140528540 (item.cpp:2052): the UGC block's blueprint uid (CItemUgc::FUN_1406320c0, the blueprint's m_n18,
    /// itemsocketsystemutil.cpp:1688); 0 without the block.</summary>
    public long BlueprintUid => Record is { HasUgc: true, Blueprint: { } b } ? b.Uid : 0;

    /// <summary>GetUgcTag (:2065): with a UGC look whose m_n30 is set (CItemUgc::FUN_1406320e0), FUN_14088de00 of the data: 1 for an
    /// equipment item (type 1), 2 for an install item (type 6) or a UGC type (0x16), 3 for a ride item (type 9); else 0.</summary>
    public int UgcTag => Record is { HasUgc: true, Ugc.Flag30: not 0 }
        ? (Data.Type == 1 ? 1 : Data.IsInstallItem || Data.IsUgcType ? 2 : Data.IsRideItem ? 3 : 0)
        : 0;
}
