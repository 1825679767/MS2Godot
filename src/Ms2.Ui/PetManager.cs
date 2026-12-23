using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>What <see cref="PetManager.OnResponsePet"/> asks of the game: the pcs, the own pc's pet fields, the dialogs and the notices.</summary>
public interface IPetResponseHost
{
    /// <summary>WorldService::FindPCById found the pc (the own pc or another one).</summary>
    bool PcExists(int objectId);
    /// <summary>The pc is the local player (GetLocalPlayer).</summary>
    bool IsLocalPc(int objectId);
    /// <summary>
    /// The pc's pet fields after PC::ReadPetItem and FUN_141676a50 / FUN_141676ab0: with <paramref name="replaceItem"/> the pet
    /// item (m_spItem11b8) becomes <paramref name="item"/> (null clears it), else it stays; m_unk_b70 <paramref name="petObjectId"/>,
    /// m_nUidB78 <paramref name="summonedUid"/>. The equipment's refresh flag (CEquipment::FUN_1411e7660, m_54) goes with it.
    /// </summary>
    void SetPcPet(int objectId, bool replaceItem, EquipItem item, int petObjectId, long summonedUid);
    /// <summary>The pc's pet item uid (FUN_1416769f0, m_nUidB78), 0 for none.</summary>
    long PcSummonedUid(int objectId);
    /// <summary>UIInventoryDialog::RefreshItemSlot(uid) (0x4e2d), when the bag is open.</summary>
    void RefreshItemSlot(long uid);
    /// <summary>CPetDataTable::Find(the item <paramref name="uid"/>'s pet id)->m_nType (GetSummonedPetRow), null without a row.</summary>
    int? PetTypeOfItem(long uid);
    /// <summary>UIGameMenuDialog::InitPetInfo (0x4e28) when the game menu is open; the feature 0x97 test is the menu's.</summary>
    void InitPetInfo(bool up, bool attackType, int auto);
    /// <summary>FUN_141275260(id, 1, 1): a common system notice.</summary>
    void Notice(int commonId);
    /// <summary>FUN_140d73bc0(id, 0, 0, ""): a common string message box.</summary>
    void MessageBox(int commonId);
    /// <summary>CUIService::FUN_141add1f0 = ShowLackMeratAsk (uiservice.cpp:1101).</summary>
    void OpenCharge();
    /// <summary>GetPlayerPet(owner) found the pet object, its owner is the local player and the pet's vfunc_127 holds.</summary>
    bool OwnPetShown(int ownerObjectId);
    /// <summary>CEffectService::FUN_1411a5110("ms2sound/sound/system", s_strPetSummonSound, "", 1, the owner's position, 1, 0).</summary>
    void PlaySummonSound(int ownerObjectId);
    /// <summary>GetPlayerPet(owner): the pet object of any pc takes the name (vfunc_76) and its name tag is drawn again
    /// (vfunc_82()->FUN_140f48d80, petmanager.cpp:873-880); nothing without the pet.</summary>
    void RenameFieldPet(int ownerObjectId, string name) { }
    /// <summary>g_143ab2a90.FindItemByUid: the own inventory's item of <paramref name="uid"/>, null when not there.</summary>
    EquipItem InventoryItem(long uid) => null;
    /// <summary>PC::FUN_141663a70: the local player's pet compose count of the day (the character packet's PetFusionCount, read
    /// back by FUN_141663a20); false without a local player.</summary>
    bool SetFusionCount(int count) => true;
    /// <summary>PlaySystemSound(name, ""): a ms2sound/sound/system sound.</summary>
    void PlaySystemSound(string name) { }
    /// <summary>The pc's pet object id (FUN_1416769d0, m_unk_b70), 0 for none, and its pet item (GetPetItem, m_spItem11b8).</summary>
    (int PetObjectId, EquipItem Item) PcPet(int objectId) => (0, null);
    /// <summary>The item's name (CStringTable table 1) when the item data has the id (FUN_14053f870), else null.</summary>
    string ItemName(int itemId) => null;
    /// <summary>GetStringByKey: a common string by its key.</summary>
    string Common(string key) => "";
    /// <summary>FUN_1412751b0(text, 0x14): the system notice's chat line alone.</summary>
    void ChatLine(string text) { }
    /// <summary>CPetInventory::ResetSlots' count (petmanager.cpp:150): the local player's field pet's row m_nSlotNum, 0 without the
    /// pet object or its row.</summary>
    int OwnPetSlotCount() => 0;
}

/// <summary>
/// CPetManager's summon part (petmanager.cpp:715-1160): m_nSummonUid, m_nAuto and OnResponsePet for the summon modes.
/// <para>The modes it applies: 0 OnPetSummoned, 1 OnPetUnsummoned, 2 OnPetSummonSound, 0xf OnPetAutoChanged, 0x13 OnPetError, and
/// the own pet's loot flags of 6 OnPetFlagsUpdate and 9 OnPetInfo (<see cref="Loot"/>).
/// The pet window's part (<see cref="Info"/> and <see cref="WindowEvent"/>): 9 the info, 4 the rename, 10 / 0xb / 0x12 the bag
/// pet's experience, level and evolution point, 0x11 the item rewrite and 0xc the fusion count; 0x10 another pc's pet goes to
/// <see cref="OtherPetShown"/>.
/// 7 / 8 keep the collected pet counts (<see cref="GetCountByKey"/>).
/// OnPetLevelUp's effect on the field pet is the live session's (it holds the field).</para>
/// </summary>
public sealed class PetManager
{
    /// <summary>m_nSummonUid: the own summoned pet item's uid, set by ResponsePet 0 / 1 only.</summary>
    public long SummonUid { get; private set; }
    /// <summary>m_nAuto: the pet's attack mode, 1 at construction (CPetManager::CPetManager @0x140c894b0, petmanager.cpp:715).</summary>
    public int Auto { get; private set; } = 1;
    /// <summary>
    /// m_info.flags: the local player's pet loot flags, which the pet's item pick reads (FUN_14072fa70); null before the first info or
    /// flags update. Unsummoning keeps them, as the client does.
    /// </summary>
    public Ms2.Formats.World.PetLoot? Loot { get; private set; }
    /// <summary>m_info.identity: the own pet's name, experience, level and state (the rename's free flag) from ResponsePet 9 and 4;
    /// null before the first info.</summary>
    public PetIdentity Info { get; private set; }
    /// <summary>m_inventory (CPetInventory): the summoned pet's bag, filled by OnPetInventory (0xCE).</summary>
    public PetInventory Inventory { get; } = new();
    /// <summary>UIPetSystemDialog::FUN_140e74640(event) of the open pet window (0x4f38): 1 info, 2 unsummoned, 6 experience,
    /// 7 item rewrite, 8 evolution point, 9 level up, 0xc fusion count, 0xd renamed.</summary>
    public event Action<int> WindowEvent;
    /// <summary>OnOtherPetInfo's UIOtherPetSystemDialog::ShowPet(owner object id, the pet item) (petmanager.cpp:1026-1040).</summary>
    public event Action<int, EquipItem> OtherPetShown;

    readonly Dictionary<int, int> counts = new();

    /// <summary>
    /// CPetManager::GetCountByKey @0x140c8b220 (petmanager.cpp:1089): m_counts[key] from ResponsePet 7 (OnPetCountList @0x140c89810,
    /// ClearCounts then each i32 key + u16 value) and 8 (OnPetCountUpdate @0x140c898f0), 0 for a key it lacks. The pet collection
    /// tab reads it as the pet's collected grade.
    /// </summary>
    public int GetCountByKey(int key) => counts.TryGetValue(key, out int v) ? v : 0;

    /// <summary>Resets summoned pet state, loot flags, collected counts, and pet bag and the own pet's auto-use options (return to character select, disconnect, return to login).</summary>
    public void Reset()
    {
        SummonUid = 0;
        Auto = 1;
        Loot = null;
        Info = null;
        Options = Array.Empty<PetOption>();
        counts.Clear();
        Inventory.ResetSlots(0);
    }

    /// <summary>s_strGemUpgradeSound (petmanager.cpp:58), played by the compose count answer.</summary>
    public const string FusionSound = "System_Gemstone_Upgrade_01";

    /// <summary>FUN_140c8ab80 @0x140c8ab80 (ResponsePet 0xc): with the local player its compose count (PC::FUN_141663a70), the pet
    /// window's event 0xc (FUN_140e74640) and the gem upgrade sound.</summary>
    void OnFusionCount(int count, IPetResponseHost h)
    {
        if (!h.SetFusionCount(count)) return;
        WindowEvent?.Invoke(0xc);
        h.PlaySystemSound(FusionSound);
    }

    /// <summary>The common string ids the handlers show.</summary>
    public const int UnsummonedNotice = 0xc0c, ErrorDefaultNotice = 0x979;

    /// <summary>
    /// SendRequestPet @0x140c8b340 (petmanager.cpp:1118): m_nAuto flips, RequestPet 0xf with m_nAuto == 1 goes out, the new
    /// m_nAuto comes back (UIGameMenuDialog::OnPetAttack hands it to setPetAttackState).
    /// </summary>
    public int ToggleAuto(Action<IOutPacket> send)
    {
        Auto = Auto == 0 ? 1 : 0;
        send?.Invoke(new PetAttackRequest(Auto == 1));
        return Auto;
    }

    /// <summary>CPetManager::OnResponsePet @0x140c895e0 (petmanager.cpp:722-745) for one read packet.</summary>
    public void OnResponsePet(PetResponse r, IPetResponseHost h)
    {
        if (r == null || h == null) return;
        switch (r.Kind)
        {
            case PetResponseKind.Summoned: OnPetSummoned(r, h); break;
            case PetResponseKind.Unsummoned: OnPetUnsummoned(r, h); break;
            case PetResponseKind.SummonSound: OnPetSummonSound(r, h); break;
            case PetResponseKind.AutoChanged: Auto = r.Flag != 0 ? 1 : 0; break;    // OnPetAutoChanged @0x140c8b070: m_nAuto = ReadBool
            case PetResponseKind.Error: OnPetError(r.Value, h); break;
            case PetResponseKind.FlagsUpdate: OnPetFlags(r, h); break;
            case PetResponseKind.Info: OnPetFlags(r, h); OnPetOptions(r, h); OnPetInfo(r, h); break;
            case PetResponseKind.OptionsUpdate: OnPetOptions(r, h); break;
            case PetResponseKind.Renamed: OnPetRenamed(r, h); break;
            case PetResponseKind.Experience: OnBagPet(r, h, 6, it => it.PetExp = r.Exp, i => i with { Exp = r.Exp }); break;
            case PetResponseKind.LevelUp: OnBagPet(r, h, 9, it => it.PetLevel = (short)r.Value, i => i with { Level = (short)r.Value }); break;
            case PetResponseKind.ItemValue: OnBagPet(r, h, 8, it => it.PetEvolutionPoint = r.Value, null); break;
            case PetResponseKind.ItemDataUpdate:
                if (r.Item != null && h.PcExists(r.OwnerId) && h.IsLocalPc(r.OwnerId)) WindowEvent?.Invoke(7);
                break;
            case PetResponseKind.FusionCount: OnFusionCount(r.Value, h); break;
            case PetResponseKind.TrapSkillConsumed:   // OnPetTrapSkillConsumed @0x140c8b0c0 (:1074): the chat line with the item's name
                if (h.ItemName(r.Value) is { } trap) h.ChatLine(Ms2.Quest.ClientFormat.Format(h.Common("s_skill_consume_by_pet_trap"), trap));
                break;
            case PetResponseKind.PetItem: OnPetItem(r, h); break;
            case PetResponseKind.CountList: counts.Clear(); goto case PetResponseKind.CountUpdate;   // OnPetCountList: ClearCounts first
            case PetResponseKind.CountUpdate:
                foreach (var kv in r.Counts) counts[kv.Key] = kv.Value;
                break;
            case PetResponseKind.OtherPetInfo:
                if (r.Item?.Item != null) OtherPetShown?.Invoke(r.OwnerId, r.Item.Item);
                break;
        }
    }

    /// <summary>
    /// OnPetInfo @0x140c89980 (petmanager.cpp:768-789), the local pc only: the identity (m_info.FUN_1401ffd00); an empty name takes
    /// the summoned item's (FUN_140527b10, the pet name it keeps), and without that item the window is not told; then event 1.
    /// The pet bag's ResetSlots runs first (m_inventory.ResetSlots, :776).
    /// </summary>
    void OnPetInfo(PetResponse r, IPetResponseHost h)
    {
        if (r.Identity == null || !h.PcExists(r.OwnerId) || !h.IsLocalPc(r.OwnerId)) return;
        Inventory.ResetSlots(h.OwnPetSlotCount());
        Info = r.Identity;
        if (string.IsNullOrEmpty(Info.Name))
        {
            if (h.InventoryItem(SummonUid) is not { } item) return;
            Info = Info with { Name = item.PetName ?? "" };
        }
        WindowEvent?.Invoke(1);
    }

    /// <summary>
    /// OnPetRenamed (petmanager.cpp:868-892): the owner's pet in the field takes the name; for the local pc the summoned item found by m_nSummonUid takes the new name
    /// (FUN_140528b00), m_info.identity the read one (CopyFrom), then event 0xd.
    /// </summary>
    void OnPetRenamed(PetResponse r, IPetResponseHost h)
    {
        if (r.Identity == null) return;
        h.RenameFieldPet(r.OwnerId, r.Identity.Name ?? "");
        if (!h.IsLocalPc(r.OwnerId)) return;
        if (h.InventoryItem(SummonUid) is not { } item) return;
        Info = r.Identity;
        item.PetName = r.Identity.Name ?? "";
        WindowEvent?.Invoke(0xd);
    }

    /// <summary>
    /// FUN_140c8a4b0 (mode 10), OnPetLevelUp (0xb) and FUN_140c8a640 (0x12) for the local pc (petmanager.cpp:915-1011): the bag
    /// item of the uid or nothing; its field changes (SetPetExp, SetPetLevel, FUN_140528bb0 m_c8); for the summoned uid the
    /// identity's too; then the window event.
    /// </summary>
    void OnBagPet(PetResponse r, IPetResponseHost h, int ev, Action<EquipItem> edit, Func<PetIdentity, PetIdentity> info)
    {
        if (!h.PcExists(r.OwnerId) || !h.IsLocalPc(r.OwnerId)) return;
        if (h.InventoryItem(r.Uid) is not { } item) return;
        edit(item);
        if (info != null && Info != null && h.PcSummonedUid(r.OwnerId) == r.Uid) Info = info(Info);
        WindowEvent?.Invoke(ev);
    }

    /// <summary>
    /// OnPetFlagsUpdate @0x140c8a390 (petmanager.cpp:894-901) and OnPetInfo @0x140c89980 (:768, m_info.FUN_1401ffd00): the pc must be
    /// found, and only the local player's flags are stored (ReadPetFlags into m_info.flags).
    /// </summary>
    void OnPetFlags(PetResponse r, IPetResponseHost h)
    {
        if (r.Kind == PetResponseKind.Info && h.PcExists(r.OwnerId) && h.IsLocalPc(r.OwnerId)) Options = r.Options;
        if (r.Flags is not { } f || !h.PcExists(r.OwnerId) || !h.IsLocalPc(r.OwnerId)) return;
        Loot = LootOf(f);
    }

    /// <summary>The own pet's auto-use options (m_info.options, Unk_PetOptions): set by OnPetInfo and OnPetOptionsUpdate for the local
    /// player's pc; the auto-use option dialog shows them and RequestPet 5 changes them.</summary>
    public IReadOnlyList<PetOption> Options { get; private set; } = Array.Empty<PetOption>();

    /// <summary>UIItemAutoUseOptionDialog::Slot::FUN_140f4f030 (uiitemautouseoptiondialog.cpp:428): a row dropped on another row
    /// exchanges the two rows of m_info.options; a row the map lacks reads as Unk_PetOption() (0, 0, 0) and is then set.</summary>
    public void SwapOptions(int a, int b)
    {
        if (a < 0 || b < 0 || a == b) return;
        var list = new List<PetOption>(Options);
        while (list.Count <= Math.Max(a, b)) list.Add(new PetOption(0, 0f, 0));
        (list[a], list[b]) = (list[b], list[a]);
        Options = list;
    }

    /// <summary>OnPetOptionsUpdate (ResponsePet 5, petmanager.cpp): the pc must be found; only the local player's options are stored.</summary>
    void OnPetOptions(PetResponse r, IPetResponseHost h)
    {
        if (h.PcExists(r.OwnerId) && h.IsLocalPc(r.OwnerId)) Options = r.Options;
    }

    /// <summary>ReadPetFlags' block (@0x1401ff930) as the pick's filter reads it: F0..F6 at +0..+0x18, F7 at +0x20, the i32 at +0x24, the last byte at +0x1c.</summary>
    public static Ms2.Formats.World.PetLoot LootOf(PetFlags f) => new(f.F0 != 0, f.F1 != 0, f.F2 != 0, f.F3 != 0, f.F4 != 0, f.F5 != 0,
        f.F6 != 0, f.F7 != 0, f.Amount, f.Last != 0);

    /// <summary>
    /// OnPetSummoned @0x140c89b20 (petmanager.cpp:791-815): the owner (FindPCById) or nothing; ReadPetItem, FUN_141676a50(its
    /// uid, the packet's value), the equipment's refresh flag; for the local pc m_nSummonUid, the bag slot of the uid and the game
    /// menu's InitPetInfo(1, row type == 1, m_nAuto) when the summoned row is found.
    /// ReadPetItem without an item clears the pet item and keeps m_nUidB78; with an id the item data does not know it returns
    /// before both (pc.cpp:3357-3380).
    /// </summary>
    void OnPetSummoned(PetResponse r, IPetResponseHost h)
    {
        if (!h.PcExists(r.OwnerId)) return;
        long uid = h.PcSummonedUid(r.OwnerId);
        if (r.Item == null) h.SetPcPet(r.OwnerId, true, null, r.Value, uid);                   // no item: m_spItem11b8 = 0, m_nUidB78 kept
        else if (r.Item.Item == null) h.SetPcPet(r.OwnerId, false, null, r.Value, uid);        // FUN_140523c40 failed: both kept
        else h.SetPcPet(r.OwnerId, true, r.Item.Item, r.Value, uid = r.Item.Uid);              // SetPetItem, FUN_1416769a0(uid)
        if (!h.IsLocalPc(r.OwnerId)) return;
        SummonUid = uid;
        h.RefreshItemSlot(uid);
        if (h.PetTypeOfItem(SummonUid) is int type) h.InitPetInfo(true, type == 1, Auto);
    }

    /// <summary>
    /// FUN_140c8afa0 (mode 0x15, petmanager.cpp:1056-1068): the pc must be found with its pet out and a pet item, then
    /// PC::ReadPetItem (pc.cpp:3354-3380): no item clears it, an id the item data lacks keeps it, else the read one with its uid
    /// and the equipment's refresh flag. The client keeps the old rarity of an item of the same uid; here the packet's stands.
    /// </summary>
    static void OnPetItem(PetResponse r, IPetResponseHost h)
    {
        if (!h.PcExists(r.OwnerId)) return;
        var (petObjectId, held) = h.PcPet(r.OwnerId);
        if (petObjectId == 0 || held == null) return;
        if (r.Item == null) h.SetPcPet(r.OwnerId, true, null, petObjectId, h.PcSummonedUid(r.OwnerId));
        else if (r.Item.Item != null) h.SetPcPet(r.OwnerId, true, r.Item.Item, petObjectId, r.Item.Uid);
    }

    /// <summary>
    /// OnPetUnsummoned @0x140c89d00 (petmanager.cpp:817-842): the owner or nothing; FUN_141676ab0(uid), SetPetItem(0), the
    /// equipment's refresh flag; for the local pc m_nSummonUid 0, the bag slot of the uid, InitPetInfo(0, 0, 0), the pet window's
    /// FUN_140e74640(2) and notice 0xc0c.
    /// </summary>
    void OnPetUnsummoned(PetResponse r, IPetResponseHost h)
    {
        if (!h.PcExists(r.OwnerId)) return;
        h.SetPcPet(r.OwnerId, true, null, 0, 0);
        if (!h.IsLocalPc(r.OwnerId)) return;
        SummonUid = 0;
        h.RefreshItemSlot(r.Uid);
        h.InitPetInfo(false, false, 0);
        WindowEvent?.Invoke(2);
        h.Notice(UnsummonedNotice);
    }

    /// <summary>OnPetSummonSound @0x140c89ea0 (petmanager.cpp:845-865): the owner's pet object, owned by the local player and
    /// shown (vfunc_127), plays the summon sound at the owner.</summary>
    void OnPetSummonSound(PetResponse r, IPetResponseHost h)
    {
        if (h.OwnPetShown(r.OwnerId)) h.PlaySummonSound(r.OwnerId);
    }

    /// <summary>OnPetError @0x140c8ae50 (petmanager.cpp:1042-1055) by the error code.</summary>
    public static void OnPetError(int error, IPetResponseHost h)
    {
        switch (error)
        {
            case 0x1b: h.Notice(0x34); break;
            case 0x1c: h.OpenCharge(); break;
            case 0x20: h.MessageBox(0xc24); break;
            case 0x1e: h.Notice(0xf2); break;
            case 0x27: break;
            case 0x21: h.Notice(0xc21); break;
            default: h.Notice(ErrorDefaultNotice); break;
        }
    }
}
