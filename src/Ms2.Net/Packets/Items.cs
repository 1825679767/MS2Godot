// Layouts adapted from the Maple2 server (AGPL-3.0, github.com/MS2Community/Maple2) and checked against the restored client and recorded KMS2 traffic.
using System.Numerics;
using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

public enum EquipSlot : sbyte {
    SK = 0, HR = 1, FA = 2, FD = 3, LH = 4, RH = 5, CP = 6, MT = 7, CL = 8, PA = 9, GL = 10, SH = 11,
    FH = 12, EY = 13, EA = 14, PD = 15, RI = 16, BE = 17, ER = 18, OH = 19, Unknown = 20,
}

/// <summary>An item record as CItem::ReadFromStream (item.cpp:2655) fills it.</summary>
public sealed class EquipItem {
    public int Id; public long Uid; public EquipSlot Slot; public int Rarity;
    public int Amount; public long CreationTime, ExpiryTime;
    public EquipColor Color;
    /// <summary>CItem m_24 (GetVariant / SetVariant, item.cpp:112-122; -1 from the ctor, item.cpp:711): when set, the layer the
    /// item is worn on (FUN_14052a170, item.cpp:1629-1641): 2 for the second outfit tab (OnItemPutOn kind 2,
    /// scenestategame.cpp:3103; FieldAddUser's outfit list, :11263), 5 for the held item (pc.cpp:3443). -1: the item data's layer.</summary>
    public int Variant = -1;
    /// <summary>A copy of the record (CItem::Clone): the fields and the appearance floats are copied; the nested blocks (options, enchant, limit break, transfer, socket, ugc, stat and special data) are shared with the original, so they must not be edited through a copy. CItem::Clone (item.cpp:2709) leaves m_strName out: the copy's
    /// <see cref="IconName"/> is "".</summary>
    public EquipItem Clone() { var c = (EquipItem) MemberwiseClone(); c.Appearance = (float[]) (Appearance ?? Array.Empty<float>()).Clone(); c.IconName = ""; return c; }
    /// <summary>Hair: back length, back pos 1, 2 (x,y,z each), front length, front pos 1, 2. Decal: 4 floats. Cap: 4 vec3 + 1 float. Else empty.</summary>
    public float[] Appearance = Array.Empty<float>();
    /// <summary>Badge records only: the worn gem's slot (CItem m_5c, GetSlot): the record's first u8, as
    /// Unk_PayloadItemWire::FUN_1401fce90 writes it (unit_1401f9eb0_packetpayloadserializers.cpp:958) and OnBadgeEquip sets it
    /// (scenestategame.cpp:11007). The equip slot is meaningless then.</summary>
    public byte BadgeSlot;
    public bool IsBadge;
    /// <summary>The gem block's type (CItemGem::vfunc_4: the gem's CGemBase m_nType, what GetGem()->vfunc_1() returns); 0 without
    /// a gem.</summary>
    public byte GemType;
    /// <summary>The gem block's gem id (CGemBase m_nGemId, GetGemId); 0 without a gem.</summary>
    public int GemId;
    /// <summary>A pet skin gem's pet id (CGemPetSkin m_nPetId, the type 11 gem's i32); 0 for another gem or none.</summary>
    public int GemPetId;
    /// <summary>A transparency gem's ten hidden flags (CGemTransparency::m_aHidden, itemgem.cpp:260-290; PCGemEquip::IsSlotHidden
    /// reads one by slot index, 0 the cap); empty for another gem or none.</summary>
    public bool[] GemHidden = Array.Empty<bool>();
    /// <summary>Inventory records only: the bag slot (the record's i16 after the uid).</summary>
    public short InventorySlot;
    /// <summary>CItem m_60, m_88, m_9c, m_a0 (the stream's ints and longs after the times, item.cpp:2658-2664).
    /// RetrievableUntil: m_88 (CNetworkService::SendRetrieveFurnishingItem sends only while it is a future time).
    /// RemakeCount: m_9c (CItem::GetRemakeCount, item.cpp:357). HeaderInt60 has no named use yet.</summary>
    public int HeaderInt60, RemakeCount, RemainUses; public long RetrievableUntil;
    /// <summary>CItem m_a4 (GetLockState) and m_a8 (GetUnlockTime), item.cpp:2665-2666.</summary>
    public byte LockState; public long UnlockTime;
    /// <summary>CItem m_d8 (u16), m_d4 (bool), m_dc (item.cpp:2667-2669).</summary>
    public ushort GlamorForges; public bool HeaderFlagD4; public int GachaDismantleId;
    /// <summary>The UGC block was read: CItem has m_spUgc exactly when it reads it (both on HasCubeTextureMesh or
    /// FUN_140526010, item.cpp:2672 and :2774).</summary>
    public bool HasUgc;
    /// <summary>The UGC block's look (CItem::GetUgcLook); null without one.</summary>
    public UgcLook Ugc;
    /// <summary>The UGC block's blueprint (CItemUgc::m_blueprint, CItem::GetBlueprintData item.cpp:2045); null without the block.</summary>
    public UgcBlueprint Blueprint;
    /// <summary>CItem m_strName (CItem::SetName @0x140529fd0, item.cpp:969; "" from the constructor :709): client-only, never read
    /// or written on the wire (ReadFromStream leaves it). The icon path CItem::GetIconPath (:2321) answers first; the UGC design
    /// dialogs' result boxes set it on the bag item, so every view of the item draws the capture while the box is up.</summary>
    public string IconName = "";
    /// <summary>CItemStatus (itemsocketsystemutil.cpp:1868): the option sets, the enchant and the limit break.</summary>
    public ItemOptions Options = new();
    public ItemEnchant Enchant = new();
    public ItemLimitBreak LimitBreak = new();
    /// <summary>CItemTransfer::vfunc_2 (itemsocketsystemutil.cpp:2711).</summary>
    public ItemTransfer Transfer = new();
    /// <summary>CItemSocket::ReadFromStream (itemsocket.cpp:314).</summary>
    public ItemSocket Socket = new();
    /// <summary>CItemCoupleInfo::ReadFromStream (item.cpp:2847): the partner's id (0 = none), name and a flag.</summary>
    public long CoupleId; public string CoupleName = ""; public bool CoupleFlag;
    /// <summary>CItem m_spBinding, CItemBinding::FUN_140634700 (itemsocketsystemutil.cpp:2592): the character id and name.</summary>
    public long BindingId; public string BindingName = "";
    /// <summary>CItem::m_2c (IsNew 0x1405268f0, SetNew 0x1405268d0; ctor default 0). Set only by OnItemInventory mode 7 (scenestategame.cpp:2844); cleared by InvenSlot::vfunc_14 0x141406a60 / vfunc_20 0x141408cd0 and the tab clear FUN_14199be00.</summary>
    public bool IsNew;
    /// <summary>The custom music score block was read (CItem m_spMusic: a score item whose table/musicscore.xml row is a custom
    /// note, FUN_140525680), with its title (m_str28) and its m_str20 (GetMusicWriter; CItemCustomMusicScore::IsEmpty tests it).</summary>
    public bool HasMusic; public string MusicTitle = "", MusicWriter = "";
    /// <summary>The custom score's play time in milliseconds (m_n18, GetMusicDuration), its recommended instrument category (m_n1c)
    /// and its state byte (m_n38: 0 and 1 are playable, FUN_140528980).</summary>
    public int MusicDuration, MusicCategory; public byte MusicState;
    /// <summary>The account that wrote the score (CItemCustomMusicScore m_nNoteId), which alone can list it on the market.</summary>
    public long MusicOwnerId;
    /// <summary>A pet item's name (CItem m_strB8, the pet block's first string, item.cpp:2693); "" for other items.</summary>
    public string PetName = "";
    /// <summary>A pet item's evolution point (CItem m_c8, GetPetEvolutionPoint) and level (m_cc, GetPetLevel), item.cpp:2695-2696.</summary>
    public int PetEvolutionPoint, PetLevel;
    /// <summary>A pet item's experience (CItem m_c0, GetPetExp @0x140528b90), item.cpp:2694.</summary>
    public long PetExp;
    /// <summary>A pet item's m_d0 (FUN_140528c60, the u8 after the pet level, item.cpp:2697): the pet's bag holds items; the
    /// compose and evolution pools refuse such a pet.</summary>
    public bool PetHasItems;
    /// <summary>CItem m_strE0 (FUN_140529500): the name OnItemInventory mode 7 carries when it is not empty (scenestategame.cpp:2846).</summary>
    public string NotifiedName = "";
}

/// <summary>CItemOption::Deserialize (itemoptiondata_1.cpp:242): 5 groups of stat and special options (id -> BaseOption
/// m_nValue, the one int BaseOption::Read reads), then m_n2f0.</summary>
public sealed class ItemOptions {
    public readonly Dictionary<int, int>[] Stat = { new(), new(), new(), new(), new() };
    public readonly Dictionary<int, int>[] Special = { new(), new(), new(), new(), new() };
    /// <summary>GMS2 only (upstream ItemStats.WriteTo; BasicOption and SpecialOption are two 4-byte fields): 9 sets instead of 5.
    /// Stat holds BasicOption.Value, StatRate its Rate; Special holds SpecialOption.Value truncated to an int, SpecialRate its Rate.
    /// An option has a value or a rate, the rate a fraction (0.012 is the KMS record's 12); Ms2.Ui.Items.ItemOptionReader reads both.</summary>
    public Dictionary<int, float>[] StatRate = Array.Empty<Dictionary<int, float>>(), SpecialRate = Array.Empty<Dictionary<int, float>>();
    public ItemOptions() { }
    ItemOptions(int sets) {
        Stat = new Dictionary<int, int>[sets]; Special = new Dictionary<int, int>[sets];
        StatRate = new Dictionary<int, float>[sets]; SpecialRate = new Dictionary<int, float>[sets];
        for (int i = 0; i < sets; i++) { Stat[i] = new(); Special[i] = new(); StatRate[i] = new(); SpecialRate[i] = new(); }
    }
    public static ItemOptions ForGms2() => new(9) { MergeIds = new int[9] };
    /// <summary>m_n2f0 (CItemOption::GetMergeId, itemoptiondata_1.cpp:89). On GMS2 the first merge step's (group 4).</summary>
    public int MergeId;
    /// <summary>GMS2 only: each group ends in a merge id of its own (GMS2_64 CItemOption::GetMergeId takes the group); empty on KMS.</summary>
    public int[] MergeIds = Array.Empty<int>();
    /// <summary>GMS2 only: the block's first byte (m_bGroup3). CItemOption::GetStatOption counts the title group (3) into an item's
    /// stats only when it is set; the tooltip lists the group either way.</summary>
    public bool TitleActive;

    /// <summary>The merge id of a merge step's group: <see cref="MergeId"/> for the first step and on KMS, else the group's own.</summary>
    public int MergeIdOf(int group) => group > 4 && group < MergeIds.Length ? MergeIds[group] : MergeId;

    /// <summary>CItemStatus::CopyGroup4From (@0x1406308a0, itemsocketsystemutil.cpp:2060): every group 4 (merge) stat option of
    /// id below 0x23 and special option of id below 0xcf the other has is set here, and the merge id taken when this one has
    /// none; true when one was copied. The set is CItemOption::TrySetStatOption / TrySetSpecialOption (itemoptiondata_1.cpp:65-75),
    /// which refuse an option without a value (HasValue, itemoptiondata_2.cpp:271): an entry with no value and no rate is skipped.
    /// A GMS2 source's rates come along even when this one was made without rate sets.</summary>
    public bool CopyGroup4From(ItemOptions other)
    {
        if (other == null || other.Stat.Length <= 4 || Stat.Length <= 4) return false;
        bool changed = false;
        foreach (var (id, v) in other.Stat[4])
        {
            if ((uint)id >= 0x23) continue;
            float r = other.StatRate.Length > 4 && other.StatRate[4].TryGetValue(id, out float rv) ? rv : 0f;
            if (v == 0 && r == 0f) continue;
            Stat[4][id] = v;
            if (r != 0f) EnsureRates(ref StatRate, Stat.Length)[4][id] = r;
            if (MergeId == 0) MergeId = other.MergeId;
            changed = true;
        }
        foreach (var (id, v) in other.Special[4])
        {
            if ((uint)id >= 0xcf) continue;
            float r = other.SpecialRate.Length > 4 && other.SpecialRate[4].TryGetValue(id, out float rv) ? rv : 0f;
            if (v == 0 && r == 0f) continue;
            Special[4][id] = v;
            if (r != 0f) EnsureRates(ref SpecialRate, Special.Length)[4][id] = r;
            if (MergeId == 0) MergeId = other.MergeId;
            changed = true;
        }
        return changed;
    }

    static Dictionary<int, float>[] EnsureRates(ref Dictionary<int, float>[] rates, int len)
    {
        if (rates.Length > 4) return rates;
        var grown = new Dictionary<int, float>[len];
        for (int i = 0; i < len; i++) grown[i] = i < rates.Length ? rates[i] : new();
        return rates = grown;
    }
}

/// <summary>CItemEnchantInfo::Read (itemenchantinfo.cpp:194): level, charge, version, the history (Unk_EnchantHistory::Read
/// :28), then the options (int id -> value).</summary>
public sealed class ItemEnchant {
    public int Level, Charge; public byte Version;
    /// <summary>HistoryEnabled: the history ctor sets enabled to true (itemenchantinfo.cpp:18); a read replaces it.</summary>
    public long HistoryItemId; public int Attempts, Failures; public bool HistoryEnabled = true; public int FailStack;
    public readonly Dictionary<int, int> Options = new();
    /// <summary>GMS2 only: each enchant option's BasicOption.Rate (upstream ItemEnchant.WriteTo).</summary>
    public readonly Dictionary<int, float> OptionRates = new();
}

/// <summary>UnlimitedEnchantInfo::ReadFromStream (unlimitedenchantinfo.cpp:101): level, stat options, special options.</summary>
public sealed class ItemLimitBreak {
    public int Level;
    public readonly Dictionary<int, int> Stat = new(), Special = new();
    /// <summary>GMS2 only: BasicOption.Rate and SpecialOption.Rate per id (upstream ItemLimitBreak.WriteTo); Special holds SpecialOption.Value truncated.</summary>
    public readonly Dictionary<int, float> StatRate = new(), SpecialRate = new();
}

/// <summary>CItemTransfer::vfunc_2: rule, m_b38, count, max, m_b3F, m_b42, then the binding when present.</summary>
public sealed class ItemTransfer {
    /// <summary>BreakDisabled: m_b3F (CItemTransfer::CanBreak refuses; FUN_140635300 sets it). SocketTransferEnabled: m_b42
    /// (SetSocketTransferFlag; CanTransferSocket).</summary>
    public int Rule, Count, Max; public bool TransferFlag38, BreakDisabled, SocketTransferEnabled;
    public bool HasBinding; public long BindingId; public string BindingName = "";
    /// <summary>A copy of the block (its fields are values and strings).</summary>
    public ItemTransfer Copy() => (ItemTransfer) MemberwiseClone();
}

/// <summary>CItemSocket: m_nMaxSlot and the slots (null = empty). A gem: TSocketGemStoneInfo::ReadFromStream (itemsocket.cpp:228).</summary>
public sealed class ItemSocket {
    public int MaxSlot;
    public readonly List<SocketGem> Gems = new();

    /// <summary>CItemSocket::HasEmptyOpenSlot (itemsocket.cpp:505): an open slot (GetOpenSlotCount, the slot list's count) and
    /// fewer filled ones (GetFilledSlotCount, :344: a slot with a gem whose id is not 0).</summary>
    public bool HasEmptyOpenSlot() {
        int open = Gems.Count;
        if (open == 0) return false;
        int filled = 0;
        foreach (var g in Gems) if (g != null && g.GemId != 0) filled++;
        return filled < open;
    }

    /// <summary>CItemSocket::SetGemInfo (itemsocket.cpp:532): the gem put in open slot <paramref name="index"/>; false for no gem
    /// or a slot past the open ones. The stats are rebuilt from the slots where they are read.</summary>
    public bool SetGemInfo(int index, SocketGem gem) {
        if (gem == null || index < 0 || index >= Gems.Count) return false;
        Gems[index] = gem;
        return true;
    }

    /// <summary>CItemSocket::RemoveGem (itemsocket.cpp:564): the gem of open slot <paramref name="index"/> taken out, an empty gem
    /// put in its place; null when the slot is past the open ones or holds nothing.</summary>
    public SocketGem RemoveGem(int index) {
        if (index < 0 || index >= Gems.Count || Gems[index] is not { } gem) return null;
        Gems[index] = new SocketGem();
        return gem;
    }
}

/// <summary>TSocketGemStoneInfo: the gem id, the bind (TSocketGemStoneBind::Read :37) and the lock (TSocketGemStoneLock :51).</summary>
public sealed class SocketGem {
    public int GemId;
    public bool HasBind; public long BindCharacterId; public string BindName = "";
    public bool HasLock; public byte LockState; public long LockExpireTime;
}

/// <summary>The blocks CItem::ReadFromStream reads after the item status, in this order: ugc, gem (a badge), custom music score, pet.</summary>
[Flags] public enum ItemExtra { None = 0, Ugc = 1, Gem = 2, Music = 4, Pet = 8 }

/// <summary>CUgcItemLook (ugcdef.cpp:1551), the fields the item tooltip reads: m_18 the UGC id, m_48 the author and m_50
/// the creation time (ASTooltip::SetItemCreateTime).</summary>
public sealed class UgcLook {
    public long Uid; public string Author = ""; public long CreationTime;
    /// <summary>m_str20 (the file name), m_str28 (the item name GetUgcItemName shows), m_n30 (GetLocalPath tests it) and m_strUrl
    /// (cleared at read in UGC mode 1, ugcdef.cpp:1565).</summary>
    public string FileName = "", ItemName = "", Url = ""; public byte Flag30;
    /// <summary>The i32 and the two i64 after m_n30 (m_n34, m_n38 and m_n40, ugcdef.cpp:1558-1560): the account and the character
    /// by the reader's doc; kept so <see cref="ItemReader.WriteUgcLook"/> writes them back.</summary>
    public int Value34; public long AccountId, CharacterId;
    /// <summary>The look's state byte, the last one CUgcItemLook::Read (0x140893250) reads (m_n60); CUgcItemLook::FUN_140893520 tests it for 2.</summary>
    public byte State;
}

/// <summary>CBlueprintItemData (blueprintitemdata.h, Read ugcdef.cpp:1385), the blueprint a UGC block carries after its look:
/// i64 m_n18, three i32, i64, i32, two i64 and a string. <see cref="Uid"/> (m_n18) is what the client reads back
/// (CItemUgc::FUN_1406320c0, itemsocketsystemutil.cpp:1688) and the blueprint upload sends; the rest is kept as read, named by the
/// servers' ItemBlueprint (blueprint uid, length, width, height, creation time, type, account, character, character name).</summary>
public sealed class UgcBlueprint {
    public long Uid; public int Length, Width, Height; public long CreationTime; public int Type; public long AccountId, CharacterId;
    public string CharacterName = "";

    /// <summary>CBlueprintItemData::Read (@0x140892750, ugcdef.cpp:1385), for the item's UGC block and ResponseCube 0x3f alike.</summary>
    public static UgcBlueprint Read(ByteReader r) => new() {
        Uid = r.ReadLong(), Length = r.ReadInt(), Width = r.ReadInt(), Height = r.ReadInt(), CreationTime = r.ReadLong(),
        Type = r.ReadInt(), AccountId = r.ReadLong(), CharacterId = r.ReadLong(), CharacterName = r.ReadUnicodeString(),
    };
}

/// <summary>
/// Readers for the item records (CItem::ReadFromStream, item.cpp:2655). An equip record carries its slot byte, which picks the
/// body's appearance variant (HR, FD, CP); an inventory record takes it from <see cref="SlotOf"/>. The extra blocks (ugc, gem,
/// music, pet) come from <see cref="ExtraOf"/> when the item data is loaded; without it a ugc block is recognised from its bytes.
/// </summary>
public static class ItemReader {

    /// <summary>
    /// Optional override: tells which extra block an item carries, from the player's item table (the client decides by item data).
    /// When null, a UGC block is recognised from its bytes: it starts with an i64 id followed by that id as text, which no
    /// transfer block can look like. Pet and music blocks are never worn, so they are only read when this returns them.
    /// </summary>
    public static Func<int, ItemExtra?> ExtraOf;

    /// <summary>
    /// Tells whether the item id is in the item data. CItem::FUN_140523c40 (item.cpp:2759) fails for an unknown id, so an inventory
    /// record of it reads no body and is not added. Null = every id is taken as known.
    /// </summary>
    public static Func<int, bool> Known;

    /// <summary>CGemTransparency's ten hidden flags (one byte each, CGemTransparency::m_aHidden).</summary>
    static bool[] ReadGemHidden(ByteReader r) {
        var hidden = new bool[10];
        for (int i = 0; i < hidden.Length; i++) hidden[i] = r.ReadBool();
        return hidden;
    }

    /// <summary>UgcItemLook (CUgcItemLook::Read, ugcdef.cpp:1551): i64 id, file name, item name, u8, i32, i64 account, i64 character, author, i64 creation time, url, u8.</summary>
    public static UgcLook ReadUgcLook(ByteReader r) {
        var look = new UgcLook { Uid = r.ReadLong() };
        look.FileName = r.ReadUnicodeString(); look.ItemName = r.ReadUnicodeString(); look.Flag30 = r.ReadByte();
        look.Value34 = r.ReadInt(); look.AccountId = r.ReadLong(); look.CharacterId = r.ReadLong();
        look.Author = r.ReadUnicodeString(); look.CreationTime = r.ReadLong();
        look.Url = r.ReadUnicodeString(); look.State = r.ReadByte();
        if (UgcMode?.Invoke() == 1) look.Url = "";      // TSingleton<CUgcManager>::GetMode() == 1
        return look;
    }

    /// <summary>CUgcItemLook::Write (@0x140893070, ugcdef.cpp:1522): the fields in <see cref="ReadUgcLook"/>'s order; with state 1 the
    /// url goes out empty (:1532-1538).</summary>
    public static void WriteUgcLook(ByteWriter w, UgcLook look) {
        w.WriteLong(look.Uid);
        w.WriteUnicodeString(look.FileName ?? ""); w.WriteUnicodeString(look.ItemName ?? ""); w.WriteByte(look.Flag30);
        w.WriteInt(look.Value34); w.WriteLong(look.AccountId); w.WriteLong(look.CharacterId);
        w.WriteUnicodeString(look.Author ?? ""); w.WriteLong(look.CreationTime);
        w.WriteUnicodeString(look.State == 1 ? "" : look.Url ?? ""); w.WriteByte(look.State);
    }

    /// <summary>CUgcManager::GetMode (the UGC mode the server sets); null reads as mode 0.</summary>
    public static Func<int> UgcMode;

    /// <summary>A pet item as FieldAddUser carries it: i32 id, i64 uid, i32 rarity, then the item body with a pet block.</summary>
    public static EquipItem ReadPetItem(ByteReader r) => ReadPetItem(r, ProtocolProfile.Kms2525);

    /// <summary><see cref="ReadPetItem(ByteReader)"/> for a profile; GMS2 reads the item body in its layout (upstream Item.WriteTo).</summary>
    public static EquipItem ReadPetItem(ByteReader r, ProtocolProfile profile) {
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt(), Slot = EquipSlot.Unknown };
        ReadBody(r, it, EquipSlot.Unknown, forceExtra: ItemExtra.Pet, gms2: profile.IsGms2);
        return it;
    }

    static bool LooksUgc(ByteReader r) {
        if (r.Available < 10) return false;
        var b = r.Buffer; int p = r.Position;
        long id = BitConverter.ToInt64(b, p);
        int len = BitConverter.ToUInt16(b, p + 8);
        if (r.Available < 10 + len * 2) return false;
        string text = new string(Enumerable.Range(0, len).Select(i => (char) BitConverter.ToUInt16(b, p + 10 + i * 2)).ToArray());
        // the file name of the ugc: a uuid (8-4-4-4-12) or, for a blank look, the id as text
        if (len == 36) return text[8] == '-' && text[13] == '-' && text[18] == '-' && text[23] == '-';
        return text == id.ToString();
    }

    /// <summary>
    /// Tells the first model slot of an item, from the item data (itemmodel slots after the itemdata preset). The body's appearance
    /// variant follows it (hair HR, decal FD, cap CP; CItemData::CreateExtraData). Null = every body is read without one.
    /// </summary>
    public static Func<int, EquipSlot> SlotOf;

    /// <summary>
    /// An inventory record (OnItemInventory modes 0, 6, 8): i32 id, i64 uid, i16 bag slot, i32 rarity, then the item body.
    /// Null for an id the item data does not know: no body is read (the client's item create fails there).
    /// </summary>
    public static EquipItem ReadInventory(ByteReader r) => ReadInventory(r, ProtocolProfile.Kms2525, false);

    /// <summary>
    /// GMS2 form (upstream ItemInventoryPacket.cs): the same id, uid, slot, rarity head, then (only for the Add command,
    /// <paramref name="slotName"/>) one unicode equip slot string, then the GMS2 item body.
    /// STILL-OPEN: the client's own read of the slot string is not recovered; it is skipped.
    /// </summary>
    public static EquipItem ReadInventory(ByteReader r, ProtocolProfile profile, bool slotName) {
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong(), InventorySlot = r.ReadShort(), Rarity = r.ReadInt() };
        if (profile.IsGms2 && slotName) r.ReadUnicodeString();
        if (Known != null && !Known(it.Id)) return null;
        it.Slot = SlotOf?.Invoke(it.Id) ?? EquipSlot.Unknown;
        ReadBody(r, it, it.Slot, gms2: profile.IsGms2);
        return it;
    }

    /// <summary>The body alone of a known item (OnItemInventory mode 0xe re-reads it into the item found by uid).</summary>
    public static void ReadBodyInto(ByteReader r, EquipItem it) => ReadBodyInto(r, it, ProtocolProfile.Kms2525);

    public static void ReadBodyInto(ByteReader r, EquipItem it, ProtocolProfile profile) {
        ReadBody(r, it, it.Slot, gms2: profile.IsGms2);
    }

    /// <summary>
    /// CItem::ReadFromStream into the item the bag already holds (OnItemInventory mode 0xe, scenestategame.cpp:2960, and the
    /// enchant scroll's result, uienchantscrolldialog.cpp:277), as a new record: a <see cref="EquipItem.Clone"/> of
    /// <paramref name="held"/> with its own transfer block, then the body read into it. What the body does not write keeps the
    /// held item's value, as the client's read in place does: the new mark and its notified name (mode 7), a transfer binding the
    /// stream leaves out (item.cpp vfunc_2 keeps an earlier one), and the blocks only some item kinds carry. The held item itself
    /// is not changed, so a read that fails leaves the bag as it was.
    /// </summary>
    public static EquipItem ReadBodyCopy(ByteReader r, EquipItem held, ProtocolProfile profile) {
        var it = held.Clone();
        it.Transfer = held.Transfer.Copy();
        ReadBody(r, it, it.Slot, gms2: profile.IsGms2);
        return it;
    }

    /// <summary>
    /// The item a skipped Update body is checked against. OnItemInventory mode 0xe (scenestategame.cpp:2960) reads the body only
    /// for an uid Unk_Inventory::FindItemByUid (inventory.cpp:561) finds in the bag, so the client (and the port) skip the body
    /// of an item the Remove took out (an equip's bind update); the live check reads it anyway, as: the bag item the last
    /// Remove took out when it has the uid, else the worn equip or outfit, else the worn gem; null without one.
    /// </summary>
    public static EquipItem SkippedUpdateItem(EquipItem lastRemoved, long uid, MyCharacter me) {
        if (lastRemoved?.Uid == uid) return lastRemoved;
        if (me == null) return null;
        if (me.EquipByUid(uid) is { } worn) return worn;
        if (me.Gems is { } gems)
            for (int i = 0; i < gems.Count; i++) if (gems[i].Uid == uid) return gems[i];
        return null;
    }

    /// <summary>A skipped Update body read as <paramref name="known"/>'s body into a copy (the item itself is not changed);
    /// <paramref name="r"/> is left after the body.</summary>
    public static EquipItem ReadSkippedBody(ByteReader r, EquipItem known, ProtocolProfile profile) {
        var copy = new EquipItem { Id = known.Id, Uid = known.Uid, Rarity = known.Rarity, Slot = known.Slot, InventorySlot = known.InventorySlot, Variant = known.Variant };
        ReadBodyInto(r, copy, profile);
        return copy;
    }

    /// <summary>
    /// An item made from its id and rarity and then read (CItem::FUN_140523c40 + ReadFromStream, as the npc shop's products,
    /// npcshopproductbase.cpp:186): the body alone, its first model slot from <see cref="SlotOf"/>.
    /// </summary>
    public static EquipItem ReadItem(ByteReader r, int id, int rarity) => ReadItem(r, id, rarity, ProtocolProfile.Kms2525);

    public static EquipItem ReadItem(ByteReader r, int id, int rarity, ProtocolProfile profile) {
        var it = new EquipItem { Id = id, Rarity = rarity, Slot = SlotOf?.Invoke(id) ?? EquipSlot.Unknown };
        ReadBody(r, it, it.Slot, gms2: profile.IsGms2);
        return it;
    }

    /// <summary>
    /// A saved hair of the style list (both profiles): CItem::ReadProxyFromPacket (item.cpp:806) reads only the hair proxy,
    /// CHairExtraData::vfunc_6 (itemextradata.cpp:659): the item's colour, then the 14 hair floats, with nothing else of an item body.
    /// The item is a hair (slot HR) of rarity 1, as the saved-style list makes it.
    /// </summary>
    public static EquipItem ReadHairAppearance(ByteReader r, int id) {
        var it = new EquipItem { Id = id, Rarity = 1, Slot = EquipSlot.HR };
        it.Color = r.ReadEquipColor();
        it.Appearance = ReadFloats(r, 1 + 3 + 3 + 1 + 3 + 3);
        return it;
    }

    /// <summary>
    /// The body <see cref="ReadBody"/> reads for an item with every block empty and no extra block (no UGC, gem, music or
    /// pet; not a hair, decal or cap), the amount set (tests and offline fixtures).
    /// </summary>
    public static void WriteEmptyBody(ByteWriter w, int amount) {
        w.WriteInt(amount); w.WriteInt(0); w.WriteLong(0); w.WriteLong(0); w.WriteLong(0); w.WriteInt(0); w.WriteInt(0);
        w.WriteByte(0); w.WriteLong(0); w.WriteShort(0); w.WriteBool(false); w.WriteInt(0);
        for (int i = 0; i < 3; i++) w.WriteInt(0);          // the colour: three rgba
        w.WriteInt(0); w.WriteInt(0);                        // its index and palette
        for (int i = 0; i < 5; i++) { w.WriteShort(0); w.WriteShort(0); }   // the option sets
        w.WriteInt(0);
        w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteLong(0); w.WriteInt(0); w.WriteInt(0); w.WriteBool(false); w.WriteInt(0); w.WriteByte(0);   // the enchant
        w.WriteInt(0); w.WriteInt(0); w.WriteInt(0);         // the limit break
        w.WriteInt(0); w.WriteBool(false); w.WriteInt(0); w.WriteInt(0); w.WriteByte(0); w.WriteByte(0); w.WriteBool(false);   // the transfer
        w.WriteByte(0); w.WriteByte(0);                      // the socket
        w.WriteLong(0);                                      // no couple
        w.WriteLong(0); w.WriteUnicodeString("");            // the binding
    }

    public static EquipItem ReadEquip(ByteReader r) {
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong(), Slot = (EquipSlot) r.ReadByte(), Rarity = r.ReadInt() };
        ReadBody(r, it, it.Slot);
        return it;
    }

    /// <summary>The equip slot as the GMS2 server names it (upstream EquipPacketHelper.WriteEquip: the EquipSlot name, a unicode
    /// string). A name we do not know is <see cref="EquipSlot.Unknown"/>, as the KMS byte of no slot is: the item is not shown, the others are.</summary>
    public static EquipSlot ParseSlotName(string name) =>
        Enum.TryParse<EquipSlot>(name, out var slot) && Enum.IsDefined(slot) ? slot : EquipSlot.Unknown;

    /// <summary><see cref="ReadEquip(ByteReader)"/> for a profile. GMS2 (upstream EquipPacketHelper.WriteEquip, Item.WriteTo): the slot is a
    /// unicode name and the body is the GMS2 body. KMS2 is the untouched original.</summary>
    public static EquipItem ReadEquip(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadEquip(r);
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong() };
        it.Slot = ParseSlotName(r.ReadUnicodeString());
        it.Rarity = r.ReadInt();
        ReadBody(r, it, it.Slot, gms2: true);
        return it;
    }

    /// <summary><see cref="ReadBadge(ByteReader)"/> for a profile. GMS2 (upstream WriteBadge): u8 BadgeType, i32 id, i64 uid, i32 rarity, then
    /// the GMS2 body, whose badge block is upstream ItemBadge.WriteTo.</summary>
    public static EquipItem ReadBadge(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadBadge(r);
        var it = new EquipItem { IsBadge = true, BadgeSlot = r.ReadByte(), Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        ReadBody(r, it, EquipSlot.Unknown, badge: true, gms2: true);
        return it;
    }

    /// <summary>ItemPutOn (CSceneStateGame::OnItemPutOn): i32 object id, i32 item id, i64 uid, u8 slot, i32 rarity, u8 kind, then the item body. Worn by another player, or the local one.</summary>
    public static (int ObjectId, byte Kind, EquipItem Item) ReadPutOn(ByteReader r) {
        int obj = r.ReadInt();
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong(), Slot = (EquipSlot) r.ReadByte(), Rarity = r.ReadInt() };
        byte kind = r.ReadByte();
        ReadBody(r, it, it.Slot);
        return (obj, kind, it);
    }

    /// <summary><see cref="ReadPutOn(ByteReader)"/> for a profile. GMS2 (upstream EquipPacket.EquipItem): the slot is a unicode name and the body is the GMS2 body. KMS2 is the untouched original.</summary>
    public static (int ObjectId, byte Kind, EquipItem Item) ReadPutOn(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadPutOn(r);
        int obj = r.ReadInt();
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong() };
        it.Slot = ParseSlotName(r.ReadUnicodeString());
        it.Rarity = r.ReadInt();
        byte kind = r.ReadByte();
        ReadBody(r, it, it.Slot, gms2: true);
        return (obj, kind, it);
    }

    /// <summary>OnBadgeEquip mode 0 after the mode (scenestategame.cpp:11011-11022): i32 object id, i32 item id, i64 uid, i32
    /// rarity, u8 slot (SetSlot: the gem's BadgeSlot), then CItem::ReadFromStream (a gem item: the gem block). FUN_140523c40
    /// (item id, rarity) runs before ReadFromStream and an unknown id stops the read there: the item is null, no body read.</summary>
    public static (int ObjectId, EquipItem Item) ReadBadgeEquip(ByteReader r) {
        int obj = r.ReadInt();
        var it = new EquipItem { IsBadge = true, Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        it.BadgeSlot = r.ReadByte();
        if (Known != null && !Known(it.Id)) return (obj, null);
        ReadBody(r, it, EquipSlot.Unknown, badge: true);
        return (obj, it);
    }

    /// <summary><see cref="ReadBadgeEquip(ByteReader)"/> for a profile: the GMS2 head is the same, the item body after it is the GMS2 body
    /// (recorded GMS2 0x81 mode 0, 268-317 bytes).</summary>
    public static (int ObjectId, EquipItem Item) ReadBadgeEquip(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadBadgeEquip(r);
        int obj = r.ReadInt();
        var it = new EquipItem { IsBadge = true, Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        it.BadgeSlot = r.ReadByte();
        if (Known != null && !Known(it.Id)) return (obj, null);
        ReadBody(r, it, EquipSlot.Unknown, badge: true, gms2: true);
        return (obj, it);
    }

    public static EquipItem ReadBadge(ByteReader r) {
        var it = new EquipItem { IsBadge = true, BadgeSlot = r.ReadByte(), Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        ReadBody(r, it, EquipSlot.Unknown, badge: true);
        return it;
    }

    /// <summary><see cref="ReadEquip"/>'s layout as CPCDataPack::ReadItems reads it (commonfiles/pcdata.cpp:259): null, with
    /// the header read and no body, when <see cref="Known"/> says the id is not in the item data (CItem::FUN_140523c40
    /// fails and the list ends there).</summary>
    public static EquipItem ReadKnownEquip(ByteReader r) {
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong(), Slot = (EquipSlot) r.ReadByte(), Rarity = r.ReadInt() };
        if (Known != null && !Known(it.Id)) return null;
        ReadBody(r, it, it.Slot);
        return it;
    }

    /// <summary><see cref="ReadKnownEquip(ByteReader)"/> for a profile: GMS2 (upstream WriteEquip, PlayerInfoPacket) names the slot with a
    /// unicode string and writes the GMS2 body. An id <see cref="Known"/> rejects returns null after the header, as on KMS.</summary>
    public static EquipItem ReadKnownEquip(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadKnownEquip(r);
        var it = new EquipItem { Id = r.ReadInt(), Uid = r.ReadLong() };
        it.Slot = ParseSlotName(r.ReadUnicodeString());
        it.Rarity = r.ReadInt();
        if (Known != null && !Known(it.Id)) return null;
        ReadBody(r, it, it.Slot, gms2: true);
        return it;
    }

    /// <summary><see cref="ReadKnownBadge(ByteReader)"/> for a profile: GMS2 (upstream WriteBadge) has the same head and the GMS2 body.</summary>
    public static EquipItem ReadKnownBadge(ByteReader r, ProtocolProfile profile) {
        if (!profile.IsGms2) return ReadKnownBadge(r);
        var it = new EquipItem { IsBadge = true, BadgeSlot = r.ReadByte(), Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        if (Known != null && !Known(it.Id)) return null;
        ReadBody(r, it, EquipSlot.Unknown, badge: true, gms2: true);
        return it;
    }

    /// <summary><see cref="ReadBadge"/>'s layout as ReadItems reads the extra buffer (pcdata.cpp:296): null, with the header
    /// read and no body, for an id <see cref="Known"/> rejects.</summary>
    public static EquipItem ReadKnownBadge(ByteReader r) {
        var it = new EquipItem { IsBadge = true, BadgeSlot = r.ReadByte(), Id = r.ReadInt(), Uid = r.ReadLong(), Rarity = r.ReadInt() };
        if (Known != null && !Known(it.Id)) return null;
        ReadBody(r, it, EquipSlot.Unknown, badge: true);
        return it;
    }

    static void ReadBody(ByteReader r, EquipItem it, EquipSlot slot, bool badge = false, ItemExtra? forceExtra = null, bool gms2 = false) {
        it.Amount = r.ReadInt();
        it.HeaderInt60 = r.ReadInt();
        if (gms2) r.ReadInt();      // upstream Item.WriteTo: a second int (-1) after the first
        it.CreationTime = r.ReadLong();
        it.ExpiryTime = r.ReadLong();
        it.RetrievableUntil = r.ReadLong();
        it.RemakeCount = r.ReadInt();
        it.RemainUses = r.ReadInt();
        it.LockState = r.ReadByte();
        it.UnlockTime = r.ReadLong();
        it.GlamorForges = (ushort) r.ReadShort();
        it.HeaderFlagD4 = r.ReadBool();
        it.GachaDismantleId = r.ReadInt();

        it.Color = r.ReadEquipColor();
        switch (slot) {
            case EquipSlot.HR:
                it.Appearance = ReadFloats(r, 1 + 3 + 3 + 1 + 3 + 3);
                break;
            case EquipSlot.FD:
                it.Appearance = ReadFloats(r, 4);
                break;
            case EquipSlot.CP:
                it.Appearance = ReadFloats(r, 3 * 4 + 1);
                break;
        }

        // CItemStatus::ReadFromStream: the options, the enchant, the limit break
        // a re-read starts over as the client's do (ClearAll, Reset, the clears, RemoveAll)
        if (gms2) { ReadGms2Status(r, it); goto afterStatus; }
        var o = it.Options = new ItemOptions();
        for (int i = 0; i < 5; i++) {
            int basic = (ushort) r.ReadShort();
            for (int j = 0; j < basic; j++) { int id = (ushort) r.ReadShort(); o.Stat[i][id] = r.ReadInt(); }
            int special = (ushort) r.ReadShort();
            for (int j = 0; j < special; j++) { int id = (ushort) r.ReadShort(); o.Special[i][id] = r.ReadInt(); }
        }
        o.MergeId = r.ReadInt();

        var e = it.Enchant = new ItemEnchant();
        e.Level = r.ReadInt(); e.Charge = r.ReadInt(); e.Version = r.ReadByte();
        e.HistoryItemId = r.ReadLong(); e.Attempts = r.ReadInt(); e.Failures = r.ReadInt(); e.HistoryEnabled = r.ReadBool(); e.FailStack = r.ReadInt();
        int ench = r.ReadByte();
        for (int i = 0; i < ench; i++) { int id = r.ReadInt(); e.Options[id] = r.ReadInt(); }

        var lb = it.LimitBreak = new ItemLimitBreak();
        lb.Level = r.ReadInt();
        uint n = (uint) r.ReadInt();
        for (uint i = 0; i < n; i++) { int id = (ushort) r.ReadShort(); lb.Stat[id] = r.ReadInt(); }
        n = (uint) r.ReadInt();
        for (uint i = 0; i < n; i++) { int id = (ushort) r.ReadShort(); lb.Special[id] = r.ReadInt(); }

        afterStatus:
        var extra = forceExtra ?? (badge ? ItemExtra.Gem : ExtraOf?.Invoke(it.Id)) ?? (LooksUgc(r) ? ItemExtra.Ugc : ItemExtra.None);
        it.HasUgc = (extra & ItemExtra.Ugc) != 0;
        if (it.HasUgc) {
            it.Ugc = ReadUgcLook(r);
            // CItemUgc::ReadFromStream (itemsocketsystemutil.cpp:1650): the look, then CBlueprintItemData::Read (ugcdef.cpp:1385)
            it.Blueprint = UgcBlueprint.Read(r);
        }
        if (gms2 && (badge || (extra & ItemExtra.Gem) != 0)) {
            // upstream Item.WriteTo writes ItemBadge for any badge-tab item, in an inventory list as in a worn badge
            // upstream ItemBadge.WriteTo: u8 1, u8 BadgeType, the item id as a string; Transparency: 10 bools; PetSkin: i32 pet id
            // GMS2 CItemGem read 0x14036bde5: a bool first, nothing more when it is false
            if (r.ReadBool()) {
                it.GemType = r.ReadByte();
                int.TryParse(r.ReadUnicodeString(), out it.GemId);
                if (it.GemType == 1) it.GemHidden = ReadGemHidden(r);
                else if (it.GemType == 11) it.GemPetId = r.ReadInt();
            }
        } else if ((extra & ItemExtra.Gem) != 0) {
            // CItemGem::vfunc_4 0x1405a7920: bool has; u8 type, i32 gem id, then the gem (type 1 transparency: 10 bytes, type 11 pet skin: i32)
            if (r.ReadBool()) {
                byte type = r.ReadByte();
                it.GemType = type;
                it.GemId = r.ReadInt();
                if (type == 1) it.GemHidden = ReadGemHidden(r);
                else if (type == 11) it.GemPetId = r.ReadInt();
            }
        }
        if ((extra & ItemExtra.Music) != 0) {
            // CItemCustomMusicScore::ReadFromStream 0x140632620: i32, i32, string, string, i32, i64, u8, i64, i64
            it.HasMusic = true;
            it.MusicDuration = r.ReadInt(); it.MusicCategory = r.ReadInt(); it.MusicTitle = r.ReadUnicodeString(); it.MusicWriter = r.ReadUnicodeString();
            r.ReadInt(); it.MusicOwnerId = r.ReadLong(); it.MusicState = r.ReadByte(); r.ReadLong(); r.ReadLong();
        }
        if ((extra & ItemExtra.Pet) != 0) {
            // item.cpp:2655: string, i64, i32, i32 pet level, u8
            it.PetName = r.ReadUnicodeString(); it.PetExp = r.ReadLong(); it.PetEvolutionPoint = r.ReadInt(); it.PetLevel = r.ReadInt(); it.PetHasItems = r.ReadBool();
        }

        ReadTransfer(r, it.Transfer);

        it.Socket = ReadSocket(r);

        // the couple's name and flag are only read for a partner (an earlier name stays otherwise)
        if ((it.CoupleId = r.ReadLong()) != 0) { it.CoupleName = r.ReadUnicodeString(); it.CoupleFlag = r.ReadBool(); }
        it.BindingId = r.ReadLong(); it.BindingName = r.ReadUnicodeString();
    }

    /// <summary>CItemTransfer::vfunc_2 (itemsocketsystemutil.cpp:2711) into <paramref name="t"/>: i32 rule, bool m_b38, i32 count,
    /// i32 max, u8 m_b3F, u8 m_b42, then bool + i64 + string the binding; the binding is only assigned when present (vfunc_2
    /// keeps an earlier one otherwise).</summary>
    public static void ReadTransfer(ByteReader r, ItemTransfer t) {
        t.Rule = r.ReadInt(); t.TransferFlag38 = r.ReadBool(); t.Count = r.ReadInt(); t.Max = r.ReadInt(); t.BreakDisabled = r.ReadByte() != 0; t.SocketTransferEnabled = r.ReadByte() != 0;
        if (r.ReadBool()) { t.HasBinding = true; t.BindingId = r.ReadLong(); t.BindingName = r.ReadUnicodeString(); }
    }

    /// <summary>CItemSocket::ReadFromStream (itemsocket.cpp:314): u8 the most slots, u8 the open slots, then each a bool
    /// (a gem sits there) and the gem (TSocketGemStoneInfo: i32 id, bool bound + i64 character + its name, bool locked + u8
    /// state + i64 expiry); an open slot without a gem is null.</summary>
    public static ItemSocket ReadSocket(ByteReader r) {
        var so = new ItemSocket();
        so.MaxSlot = r.ReadByte();
        int count = r.ReadByte();
        for (int i = 0; i < count; i++) {
            so.Gems.Add(r.ReadBool() ? ReadSocketGem(r) : null);
        }
        return so;
    }

    /// <summary>TSocketGemStoneInfo::ReadFromStream (itemsocket.cpp:228): i32 id, bool bound + i64 character + its name, bool
    /// locked + u8 state + i64 expiry.</summary>
    public static SocketGem ReadSocketGem(ByteReader r) {
        var g = new SocketGem { GemId = r.ReadInt() };
        if (g.HasBind = r.ReadBool()) { g.BindCharacterId = r.ReadLong(); g.BindName = r.ReadUnicodeString(); }
        if (g.HasLock = r.ReadBool()) { g.LockState = r.ReadByte(); g.LockExpireTime = r.ReadLong(); }
        return g;
    }

    /// <summary>Upstream Item.WriteTo after the appearance, GMS2: ItemStats (u8, then 9 sets of u16 count + (u16 id, BasicOption: i32 Value + f32 Rate),
    /// u16 count + (u16 id, SpecialOption: f32 Rate + f32 Value), i32 merge id), ItemEnchant (the KMS fields with 8-byte options) and ItemLimitBreak
    /// (8-byte options).</summary>
    static void ReadGms2Status(ByteReader r, EquipItem it) {
        var o = it.Options = ItemOptions.ForGms2();
        o.TitleActive = r.ReadByte() == 1;
        for (int i = 0; i < 9; i++) {
            int basic = (ushort) r.ReadShort();
            for (int j = 0; j < basic; j++) { int id = (ushort) r.ReadShort(); o.Stat[i][id] = r.ReadInt(); o.StatRate[i][id] = r.ReadFloat(); }
            int special = (ushort) r.ReadShort();
            for (int j = 0; j < special; j++) { int id = (ushort) r.ReadShort(); float rate = r.ReadFloat(); o.SpecialRate[i][id] = rate; o.Special[i][id] = (int) r.ReadFloat(); }
            o.MergeIds[i] = r.ReadInt();
        }
        o.MergeId = o.MergeIds[4];
        var e = it.Enchant = new ItemEnchant();
        e.Level = r.ReadInt(); e.Charge = r.ReadInt(); e.Version = r.ReadByte();
        e.HistoryItemId = r.ReadLong(); e.Attempts = r.ReadInt(); e.Failures = r.ReadInt(); e.HistoryEnabled = r.ReadBool(); e.FailStack = r.ReadInt();
        int ench = r.ReadByte();
        for (int i = 0; i < ench; i++) { int id = r.ReadInt(); e.Options[id] = r.ReadInt(); e.OptionRates[id] = r.ReadFloat(); }
        var lb = it.LimitBreak = new ItemLimitBreak();
        lb.Level = r.ReadInt();
        uint n = (uint) r.ReadInt();
        for (uint i = 0; i < n; i++) { int id = (ushort) r.ReadShort(); lb.Stat[id] = r.ReadInt(); lb.StatRate[id] = r.ReadFloat(); }
        n = (uint) r.ReadInt();
        for (uint i = 0; i < n; i++) { int id = (ushort) r.ReadShort(); lb.SpecialRate[id] = r.ReadFloat(); lb.Special[id] = (int) r.ReadFloat(); }
    }

    static float[] ReadFloats(ByteReader r, int n) {
        var f = new float[n];
        for (int i = 0; i < n; i++) f[i] = r.ReadFloat();
        return f;
    }
}
