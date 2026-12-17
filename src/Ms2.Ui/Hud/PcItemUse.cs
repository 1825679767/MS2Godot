using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// PC::CanUseItem (pc.cpp:4683): the item may be used by this player — the worn gem's gate (PCGemEquip::FUN_1412712e0 /
/// FUN_141270740, gemslot_2.cpp:235/375), so what sets the chat balloon gem's skin. The item is the packet's record
/// (<see cref="EquipItem"/> is CItem::ReadFromStream, item.cpp:2655) and <see cref="Pc"/> the field's state of its owner;
/// the item data flags are <see cref="ItemData"/>.
/// <para>
/// The checks, in the client's order: the item itself (<see cref="ItemUsable"/>, CItem::FUN_140528980 item.cpp:1717: an
/// expired item that is neither a pet nor a maid item, a score item with no uses left), the PC bang requirement
/// (CItem::FUN_14052a2d0 = the data's &lt;PCBang&gt; flag, item.cpp:1004, against the grade byte m_nFF8, set from the add
/// record at scenestategame.cpp:11151), the VIP requirement (FUN_14052a330 = limit flag6a "vip", item.cpp:1013, against
/// PC::IsVip pc.cpp:2209), the wedding requirement (FUN_14052a390 = limit "wedding", item.cpp:1022, against vfunc_146
/// pc.cpp:2218: the wedding state 2, 3 or 4) and the owner bind (FUN_1406343b0,
/// itemsocketsystemutil.cpp:2534: the transfer's binding and every socketed gem's bind must be the character).
/// </para>
/// <para>
/// This is the worn gem's gate: not valid for layer-2 outfits (skipped, unreachable for a gem). Also not ported, each
/// unreachable for a worn gem: the customize preview's flag 1 (CItem::SetFlags, customize.cpp:217; a packet item never
/// has it, so the pc bang / vip / wedding tests run) and the layer test (GetVariant == 2, pc.cpp:4704: m_24 is only set on the
/// layer-2 outfits, SetVariant(2) at scenestategame.cpp:11264, never on a PCGemEquip badge, and the data's kind fallback is 0,
/// 1 or 3, item.cpp:1629). The fitting doll's own state (the feature-0xd4 skip of the bind, pc.cpp:4696, and m_n1198 of IsVip)
/// is <see cref="FittingDoll"/>.
/// </para>
/// <para>
/// The own wedding state needs no retag of the worn items: the client has none. WeddingManager's packet handler touches no
/// equipment (weddingmanager.cpp), PC::FUN_141662e30 (pc.cpp:2215) only stores m_n1220 (FieldAddUser), and CEquipment::Update
/// (equipment.cpp:2943-2990) rechecks the tags only for a PC bang (m_4c), VIP (m_58) or layer (m_5c) change. The wedding limit gives
/// no tag (FUN_1411e46b0, equipment.cpp:1290-1307) and the cover test (equipment.cpp:1311-1320) runs at each retag, so the
/// own <see cref="WornRule"/> reads the manager at the draw, as the client reads vfunc_146 then.
/// </para>
/// </summary>
public static class PcItemUse
{
    /// <summary>
    /// The owner's state the check reads, as the add packets leave it: the PC bang grade byte (PC m_nFF8), the premium
    /// club time (m_n1190, FieldAddUser), the wedding state (m_n1220, FieldAddUser; the own player's is the wedding manager's, see WeddingManagerState) and the character id
    /// (FUN_141656a80). ServerTime is the client's GetServerTime: the session's clock, falling back to the local UTC
    /// when there is no session.
    /// </summary>
    public sealed class Pc
    {
        public byte PcBangGrade;
        public long PremiumTime;
        public short WeddingState;
        /// <summary>The own player's wedding manager: MyPC::vfunc_146 (mypc.cpp:1409) asks it instead of the field state. Null for another player.</summary>
        public WeddingManagerState Manager;
        public long CharacterId;
        /// <summary>PC::m_n1198 (FUN_141662da0, pc.cpp:2201): IsVip is true while it is set (pc.cpp:2209), whatever the premium time. Only the fitting doll sets it.</summary>
        public bool VipFlag;
        /// <summary>PC::CanUseItem's owner bind skip (pc.cpp:4696-4699): with feature 0xd4 on, a FittingDollPC (class id 0x06200046) does not check the bind.</summary>
        public bool OwnerBindSkipped;
        /// <summary>CEquipment::IsLayerActive (pc.cpp:4704): whether the layer-2 outfit tab (codi tab) is active. True by default when not tracking codi period.</summary>
        public bool LayerActive = true;
        public Func<long> ServerTime = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    /// <summary>PC::CanUseItem (pc.cpp:4683-4707): false for no item; no data (an id the item data does not know is never created,
    /// CItem::FUN_140523c40 fails), then CItem::FUN_140528980, PC bang, VIP, wedding, owner bind and layer-2 activity.</summary>
    public static bool CanUseItem(EquipItem item, ItemData data, Pc pc)
    {
        if (item == null || pc == null || data == null) return false;
        if (!ItemUsable(item, data, pc)) return false;
        // FUN_14052a2d0 / FUN_14052a330 / FUN_14052a390: the data flag when the preview's flag 1 is not set
        if (!PcBangOk(data, pc) || !VipOk(data, pc) || !WeddingOk(data, pc)) return false;
        if (!pc.OwnerBindSkipped && !OwnerBindOk(item, pc)) return false;
        // PC::CanUseItem (pc.cpp:4704): CItem::FUN_14052a170() == 2 (layer-2 outfit) requires CEquipment::IsLayerActive()
        if (item.Variant == 2 && !pc.LayerActive) return false;
        return true;
    }

    /// <summary>
    /// The state of a FittingDollPC as PC::CanUseItem and the worn tags read it: FittingDollPC::InitFromItem
    /// (@0x14121bab0, fittingdollslot_1.cpp:263-264) sets the PC bang grade to 1 (FUN_141658ed0) and m_n1198 (FUN_141662da0), so
    /// the doll is a PC bang and VIP wearer; its wedding state m_n1220 stays 0 (only the add-user packet sets it,
    /// scenestategame.cpp:11290, and FittingDollPC does not override vfunc_146, fittingdollpc.h:548-571), so a wedding limit
    /// item does not pass; the premium time m_n1190 and the character id m_nCharIdDB8 stay 0. With feature 0xd4 on
    /// (<paramref name="bindSkipped"/>) CanUseItem does not check the bind for the doll (pc.cpp:4696).
    /// </summary>
    public static Pc FittingDoll(bool bindSkipped, Func<long> serverTime = null)
    {
        var pc = new Pc { PcBangGrade = 1, VipFlag = true, OwnerBindSkipped = bindSkipped };
        if (serverTime != null) pc.ServerTime = serverTime;
        return pc;
    }

    /// <summary>
    /// The state of the window avatar a character record builds (CreateAvatarFromPCRecord @0x1409f3fd0, avatarpc.cpp:469-494): the
    /// PC bang grade (FUN_141658ed0) and IsVip (FUN_141662da0) of the record's PC when the field has it (WorldService
    /// FUN_141bd1530), else 1 and set; the record's character id (FUN_14107c030 -> TCreateCharInfo::ApplyToPC's FUN_141656a50,
    /// unit_14107ac30_tcreatecharinfo.cpp:332). Its wedding state and premium time stay 0.
    /// </summary>
    public static Pc RecordAvatar(long characterId, Pc fieldPc, Func<long> serverTime = null)
    {
        var pc = new Pc { CharacterId = characterId, PcBangGrade = 1, VipFlag = true };
        if (serverTime != null) pc.ServerTime = serverTime;
        if (fieldPc != null) { pc.PcBangGrade = fieldPc.PcBangGrade; pc.VipFlag = IsVip(fieldPc); }
        return pc;
    }

    /// <summary>PC::IsVip (pc.cpp:2209): m_n1198 set, or premium time left.</summary>
    public static bool IsVip(Pc pc) => pc.VipFlag || pc.PremiumTime > pc.ServerTime();

    /// <summary>
    /// The tags CEquipment::FUN_1411e46b0 (equipment.cpp:1290-1307) puts on a worn item from its own tests, each of which hides
    /// its models: "Expired" or "Invalid" when CItem::FUN_140528980 fails (<see cref="ItemUsable"/>), "PCBang" without a PC bang
    /// grade and "VIP" without IsVip. The wedding limit and the owner bind of <see cref="CanUseItem"/> give no tag: such an item
    /// still draws, it only does not cover the items under it (the Lower tag, <see cref="WornRule"/>). No data: no tag.
    /// </summary>
    public static bool Untagged(EquipItem item, ItemData data, Pc pc) =>
        item != null && (data == null || pc == null || ItemUsable(item, data, pc) && PcBangOk(data, pc) && VipOk(data, pc));

    /// <summary>
    /// A wearer's two tests of the body's draw (CEquipment::FUN_1411e46b0, equipment.cpp:1283-1325; WornEquips.Drawn):
    /// <see cref="Shown"/> = the item has no tag of its own (<see cref="Untagged"/>), <see cref="Covers"/> = PC::CanUseItem
    /// (<see cref="CanUseItem"/>), which tags the items under it in each of its slots Lower. <see cref="Of"/> reads the PC state
    /// on every call; with no state (null) every item is shown and covers.
    /// </summary>
    public sealed class WornRule
    {
        public readonly Func<EquipItem, bool> Shown, Covers;
        public WornRule(Func<EquipItem, bool> shown, Func<EquipItem, bool> covers) { Shown = shown; Covers = covers; }

        public static WornRule Of(Func<int, ItemData> data, Func<Pc> pc) => new(
            it => it != null && (pc() is not { } p || Untagged(it, data(it.Id), p)),
            it => it != null && (pc() is not { } p || CanUseItem(it, data(it.Id), p)));
    }

    /// <summary>
    /// MyPC::FUN_1415272b0 (mypc.cpp:1887, the dungeon room window's recommended weapon line): the layer 0 item of the right hand
    /// slot (GetItemAt(5, 0)) must be usable (<see cref="CanUseItem"/>) and recommended for the job group
    /// (<see cref="ItemData.IsJobRecommended"/>); a weapon that is not two-handed (CItemData::FUN_14053d460,
    /// <see cref="WornEquipment.IsTwoHanded"/>) needs the layer 0 left hand item (GetItemAt(4, 0)) to pass the same two tests.
    /// No right hand item, or no left hand item when one is needed, is false. <paramref name="layer0"/> is the worn layer 0 items.
    /// </summary>
    public static bool WearsRecommendedWeapon(IEnumerable<EquipItem> layer0, Func<int, ItemData> data, ItemModelTable models, int jobGroup, Pc pc)
    {
        EquipItem rh = null, lh = null;
        foreach (var it in layer0)
        {
            if (it.Slot == EquipSlot.RH) rh ??= it;
            else if (it.Slot == EquipSlot.LH) lh ??= it;
        }
        bool Passes(EquipItem it, out ItemData d)
        {
            d = it == null ? null : data(it.Id);
            return d != null && CanUseItem(it, d, pc) && d.IsJobRecommended(jobGroup);
        }
        if (!Passes(rh, out var weapon)) return false;
        return WornEquipment.IsTwoHanded(weapon, models) || Passes(lh, out _);
    }

    /// <summary>IsPCBangItem (the data's PCBang flag, item.cpp:1004) against the PC bang grade (FUN_141658f30: grade above 0).</summary>
    public static bool PcBangOk(ItemData data, Pc pc) => !data.PCBang || pc.PcBangGrade != 0;

    /// <summary>FUN_140525db0 (the limit flag "vip", item.cpp:1013) against IsVip (pc.cpp:2209: m_n1198 is set or the premium time is ahead of the server time).</summary>
    public static bool VipOk(ItemData data, Pc pc) => !data.Vip || IsVip(pc);

    /// <summary>
    /// HasWeddingLimit ("wedding", item.cpp:1022) against vfunc_146: MyPC's (mypc.cpp:1409) is WeddingManager::IsInProgress
    /// (weddingmanager.cpp:1174, the manager's proxy state 2, 3 or 4: <see cref="WeddingManagerState"/>); another PC's (PC::vfunc_146,
    /// pc.cpp:2218) is its own wedding state 2, 3 or 4.
    /// </summary>
    public static bool WeddingOk(ItemData data, Pc pc) =>
        !data.Wedding || (pc.Manager?.IsInProgress ?? WeddingManagerState.InProgress(pc.WeddingState));

    /// <summary>
    /// FUN_1406343b0 (itemsocketsystemutil.cpp:2534): the transfer's binding must be the character
    /// (CItemTransfer::IsBindingCompatible, :2881) and so must every socketed gem's bind (AllGemsUsableByCharacter,
    /// TSocketGemStoneInfo::IsUsableBy itemsocket.cpp:139).
    /// </summary>
    public static bool OwnerBindOk(EquipItem item, Pc pc)
    {
        if (item == null) return false;
        if (item.Transfer is { HasBinding: true } t && t.BindingId != pc.CharacterId) return false;   // no transfer block: unbound
        if (item.Socket != null)
            foreach (var g in item.Socket.Gems)
            {
                if (g == null || g.GemId == 0) continue;      // an empty slot (IsEmpty: gem id 0)
                // TSocketGemStoneInfo::IsBound (itemsocket.cpp:131): a bind with character id 0 is not bound
                if (g.HasBind && g.BindCharacterId != 0 && g.BindCharacterId != pc.CharacterId) return false;
            }
        return true;
    }

    /// <summary>
    /// CItem::FUN_140528980 (@0x140528980, item.cpp:1717-1738): an expired item is unusable unless it is a pet (data
    /// type 0xb, itemdata.cpp:675) or has a maid id (type 6, subtype 7, param2, itemdata.cpp:1163); a score item (type
    /// 0xc) needs either an empty custom score (FUN_140525730, item.cpp:813) or remaining uses &gt;= 1 (m_a0,
    /// FUN_140527340, item.cpp:371), and a custom-note score (FUN_140525680, item.cpp:780) needs its music block with
    /// state m_n38 equal to 0 or 1.
    /// </summary>
    public static bool ItemUsable(EquipItem item, ItemData data, Pc pc)
    {
        bool expired = item.ExpiryTime > 0 && item.ExpiryTime <= pc.ServerTime();   // CItem::IsExpired (item.cpp:1303, m_80)
        if (expired && !data.IsPetItem && !data.HasMaidId) return false;
        if (data.IsScoreItem)
        {
            bool empty = data.CustomNote && item.HasMusic && string.IsNullOrEmpty(item.MusicWriter);   // FUN_140525730 (item.cpp:813)
            if (!empty && item.RemainUses < 1) return false;                                 // FUN_140527340 (item.cpp:371)
            if (data.CustomNote && (!item.HasMusic || item.MusicState > 1)) return false;    // FUN_140525680 / m_n38 (item.cpp:1731-1733)
        }
        return true;
    }
}
