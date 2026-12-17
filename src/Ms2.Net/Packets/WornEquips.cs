using Maple2.PacketLib.Tools;

namespace Ms2.Net.Packets;

/// <summary>
/// The worn-equip lists of one PC (gear, then layer-2 outfits) and what a put-on / put-off does to them, for the own PC
/// and for the other players alike (CEquipment::EquipItem / FUN_1411e3960 act on the object's own equipment).
/// </summary>
public static class WornEquips
{
    /// <summary>
    /// CSceneStateGame::OnItemPutOn (scenestategame.cpp:3080): put-on kind 0 / 1 / 2 (FUN_140222f60; others are dropped);
    /// kind 2 sets the item's variant 2, the second outfit layer. PC::vfunc_127 (pc.cpp:1400) wears only an item with a
    /// model preset: <paramref name="wornLayer"/> gives the item's layer or null when the item is unknown or has no preset.
    /// The item replaces the one in the same slot and layer and goes after the last one of its layer or a lower one, so the
    /// list keeps FieldAddUser's order and a look built from it in order shows each slot's top layer (CEquipment::GetTopLayerItem
    /// @0x1411e1a50, equipment.cpp:835). CEquipment::FUN_1411ec190 (equipment.cpp:2174-2196) puts the item into the slot of every
    /// group of its model at its layer, over the item there: a worn item of the same layer keeps the other slots of its groups.
    /// That is <see cref="Drawn"/>'s slot claim in list order (the later item of a layer takes the slot). Returns whether the
    /// lists changed.
    /// </summary>
    public static bool PutOn(ref IReadOnlyList<EquipItem> equips, ref IReadOnlyList<EquipItem> outfit2, ItemPutOn p, Func<int, int?> wornLayer)
    {
        if (p.Kind > 2) return false;
        if (wornLayer(p.Item.Id) is not { } dataLayer) return false;
        int layer = p.Kind == 2 ? 2 : dataLayer;
        if (p.Kind == 2) p.Item.Variant = 2;    // SetVariant(nKind), scenestategame.cpp:3103
        var slot = p.Item.Slot;
        var gear = new List<EquipItem>(equips ?? Array.Empty<EquipItem>());
        var outfit = new List<EquipItem>(outfit2 ?? Array.Empty<EquipItem>());
        gear.RemoveAll(e => e.Slot == slot && wornLayer(e.Id) == layer);
        outfit.RemoveAll(e => e.Slot == slot && layer == 2);
        if (layer == 2) outfit.Add(p.Item);
        else gear.Insert(gear.FindLastIndex(e => (wornLayer(e.Id) ?? 0) <= layer) + 1, p.Item);
        equips = gear; outfit2 = outfit;
        return true;
    }

    /// <summary>
    /// CSceneStateGame::OnItemPutOff (scenestategame.cpp:3144): the worn item of that uid (PC::FUN_141655b80) is taken off
    /// when it has a model preset (PC::vfunc_128, pc.cpp:1415; CEquipment::FUN_1411e3960 finds it by uid). The slot it
    /// leaves is returned (null when nothing changed). FUN_1411e3960 (equipment.cpp:1023-1036) takes off by GetItemAt(slot, 3)
    /// instead of by uid when the item's layer (CItem::FUN_14052a170, item.cpp:1629-1641) is 3, which no item reaches: the
    /// variant is set only to 2, 4 and 5 (SetVariant callers: scenestategame.cpp:3103/11263, customize.cpp:216 with
    /// FUN_140cd3e40 = 2, costumemanager.cpp:65/81, pc.cpp:3443, cubecraft_2.cpp:839-863) or copied (customize.cpp:99), and
    /// property.flag08, the data's layer 3, is never loaded (ItemProperty ctor, itemdatastruct.cpp:1115, its only write).
    /// </summary>
    public static EquipSlot? PutOff(ref IReadOnlyList<EquipItem> equips, ref IReadOnlyList<EquipItem> outfit2, long uid, Func<int, int?> wornLayer)
    {
        var item = (equips ?? Array.Empty<EquipItem>()).Concat(outfit2 ?? Array.Empty<EquipItem>()).FirstOrDefault(e => e.Uid == uid);
        if (item == null || wornLayer(item.Id) == null) return null;
        equips = (equips ?? Array.Empty<EquipItem>()).Where(e => e.Uid != uid).ToList();
        outfit2 = (outfit2 ?? Array.Empty<EquipItem>()).Where(e => e.Uid != uid).ToList();
        return item.Slot;
    }

    /// <summary>
    /// CEquipment::FUN_1411e4150 (@0x1411e4150, equipment.cpp:1246-1279), called by CSceneStateGame::OnItemPutOnOrOff mode 5
    /// (scenestategame.cpp:2588-2603) with <c>nKind = FUN_140222f60(nType)</c> (unit_1402226b0_featureenumhelpers.cpp:244-252:
    /// 0..2 as is, else 6). Moves the worn item of <paramref name="p"/>'s uid to <paramref name="p"/>'s slot when that slot
    /// is in <c>m_slots</c> (0..19, equipment.cpp:539-543) and the layer index is within <c>CEquipmentSlot::m_items</c> (0..5,
    /// equipment.cpp:390): when <c>nKind</c> is 0 the lookup layer is the item's own (<see cref="Layer"/>), else <c>nKind</c>
    /// (:1256). If another item already occupies that target slot at that layer, the two items swap slots (:1258-1268);
    /// otherwise only the moved item takes the target slot (:1269-1275). Both lists preserve layer order as remove+re-insert
    /// (FUN_1411ebec0 / FUN_1411ec190). Returns whether a move was applied.
    /// </summary>
    public static bool MoveWorn(ref IReadOnlyList<EquipItem> equips, ref IReadOnlyList<EquipItem> outfit2,
        ItemPutOnOrOff.MoveWorn p, Func<int, int?> wornLayer)
    {
        if (p.Slot >= 20) return false;
        int kind = p.Type <= 2 ? p.Type : 6;    // FUN_140222f60 (unit_1402226b0_featureenumhelpers.cpp:244-252)
        if (kind >= 6) return false;
        var gear = new List<EquipItem>(equips ?? Array.Empty<EquipItem>());
        var outfit = new List<EquipItem>(outfit2 ?? Array.Empty<EquipItem>());
        EquipItem item = gear.FirstOrDefault(e => e.Uid == p.Uid) ?? outfit.FirstOrDefault(e => e.Uid == p.Uid);
        if (item == null) return false;
        int itemLayer = Layer(item, wornLayer);
        int lookupLayer = kind == 0 ? itemLayer : kind;
        if ((uint)lookupLayer >= 6) return false;
        var targetSlot = (EquipSlot)p.Slot;
        var oldSlot = item.Slot;
        var targetList = lookupLayer == 2 ? outfit : gear;
        EquipItem other = targetList.FirstOrDefault(e => e.Slot == targetSlot && Layer(e, wornLayer) == lookupLayer);
        if (other != null && !ReferenceEquals(other, item))
        {
            gear.Remove(item); outfit.Remove(item);
            gear.Remove(other); outfit.Remove(other);
            item.Slot = targetSlot;
            other.Slot = oldSlot;
            InsertByLayer(gear, outfit, item, itemLayer, wornLayer);
            InsertByLayer(gear, outfit, other, Layer(other, wornLayer), wornLayer);
        }
        else
        {
            gear.Remove(item); outfit.Remove(item);
            item.Slot = targetSlot;
            InsertByLayer(gear, outfit, item, itemLayer, wornLayer);
        }
        equips = gear; outfit2 = outfit;
        return true;
    }

    static void InsertByLayer(List<EquipItem> gear, List<EquipItem> outfit, EquipItem item, int layer, Func<int, int?> wornLayer)
    {
        if (layer == 2) outfit.Add(item);
        else gear.Insert(gear.FindLastIndex(e => Layer(e, wornLayer) <= layer) + 1, item);
    }

    /// <summary>The worn item of a hand slot that PC::UpdateWeaponAction (pc.cpp:2838-2964) and GetNormalAttackSkillId read when
    /// no held item fills it: FUN_141655ee0(slot, 1), the layer 0 item of the slot. The gear list holds layers 0 and 1 (a
    /// layer 1 weapon skin sits after the weapon), so the first item of the slot whose layer is 0; null when there is none.
    /// An item without a model preset (<paramref name="wornLayer"/> null) counts as layer 0, as the put-on keeps it.</summary>
    public static EquipItem Hand(IReadOnlyList<EquipItem> equips, int slot, Func<int, int?> wornLayer)
    {
        if (equips == null) return null;
        for (int k = 0; k < equips.Count; k++)
            if ((int)equips[k].Slot == slot && (wornLayer(equips[k].Id) ?? 0) == 0) return equips[k];
        return null;
    }

    /// <summary>Whether an item of that uid is worn (PC::FUN_141655b80 finds it), with or without a model preset.</summary>
    public static bool IsWorn(IReadOnlyList<EquipItem> equips, IReadOnlyList<EquipItem> outfit2, long uid) =>
        (equips ?? Array.Empty<EquipItem>()).Concat(outfit2 ?? Array.Empty<EquipItem>()).Any(e => e.Uid == uid);

    /// <summary>The look's items in order: gear, then outfits, in the order the layers stack (<see cref="Drawn"/> picks the ones drawn). Layer 2 (the
    /// outfits) is left out while the layer switch is off (<see cref="OutfitShown"/>): the client's top-layer lookup then
    /// falls back to layers 1 and 0 (FUN_1411ef780, equipment.cpp:1655). Slots in <paramref name="hiddenSlots"/>
    /// (Customize::Equipment::HideSlot, CEquipItem::AddTag("Customize")) are omitted from the 3D look while staying worn.</summary>
    public static IEnumerable<EquipItem> Look(IReadOnlyList<EquipItem> equips, IReadOnlyList<EquipItem> outfit2,
        bool outfitShown = true, IReadOnlyCollection<EquipSlot> hiddenSlots = null)
    {
        var seq = outfitShown ? (equips ?? Array.Empty<EquipItem>()).Concat(outfit2 ?? Array.Empty<EquipItem>()) : (equips ?? Array.Empty<EquipItem>());
        return hiddenSlots is { Count: > 0 } ? seq.Where(e => !hiddenSlots.Contains(e.Slot)) : seq;
    }

    /// <summary>The look with the held item (HeldItem.WornEquip, layer 5) on top: CEquipment::FUN_1411e2e40
    /// (equipment.cpp:970-985) draws per slot the item of the top layer, from 5 down, that is shown, so the held item's
    /// first group (RH, the only one FUN_1411ec190 shows, equipment.cpp:2174-2196) replaces the worn right hand item. Its
    /// other groups (the LH of every held object model) cover the worn items under it too: FUN_1411ec190 stores it in LH at
    /// layer 5, not shown, and FUN_1411e46b0 tags every lower item of each of its groups Lower, so LH draws nothing while it
    /// is held (<see cref="Drawn"/> with the held item's group slots). Without a held item the look is unchanged.</summary>
    public static IEnumerable<EquipItem> WithHeld(IEnumerable<EquipItem> look, EquipItem held) =>
        held == null ? look : look.Append(held);

    /// <summary>
    /// The items a look draws, the client's own rule. CEquipment::FUN_1411ec190 stores a worn item in the slot of every group
    /// of its model at its layer; FUN_1411e46b0 (equipment.cpp:1290-1320) then walks each of those slots from layer 5 down and
    /// tags every item below the first one PC::CanUseItem passes (pc.cpp:4683) "Lower". The item's own tags come from its own
    /// tests only: "Expired" or "Invalid" when CItem::FUN_140528980 fails (IsExpired, item.cpp:1303/1717), "PCBang" without the
    /// PC bang grade and "VIP" without IsVip (equipment.cpp:1290-1307). The wedding limit and the owner bind give no tag: an
    /// item bound to another character draws, it only does not cover the items under it. A tag
    /// on an item hides all its models (CEquipItem::AddTag, equipitem.cpp:410; FUN_1411dc670 / CEquipModel::vfunc_20, a model
    /// is shown while its tag list is empty, equipmodel.cpp:456), and FUN_1411e2e40 (equipment.cpp:970-985) draws per slot the
    /// top layer item that is shown. So an item is drawn when it has no tag of its own and no item above it in any of its slots
    /// passes CanUseItem, and per slot the top such item draws: an outfit overall (CL+PA) hides the gear pants under it, an
    /// outfit pants over a gear overall hides the whole overall, and an expired top item lets the usable one under it show.
    /// <paramref name="look"/> is in layer order (<see cref="Look"/>, the held item last); <paramref name="slotsOf"/> gives an
    /// item's group slots (its own slot is always counted, as the put-on keeps it). With <paramref name="layerOf"/> (the item's
    /// layer, FUN_14052a170) an item is in a slot only while no later item of its layer claims it: FUN_1411ec190
    /// (equipment.cpp:2174-2196) overwrites m_items[layer] of each group slot, so pants put on over an overall of the same layer
    /// take the overall's PA slot, the overall keeps CL (its first group, the one shown) and both draw; an item that lost its own
    /// slot draws nothing (FUN_1411e2e40 draws per slot the shown item). The result keeps the order in which each item's own
    /// slot first appears in the look, one item per slot.
    /// <paramref name="covers"/> is the wearer's PC::CanUseItem and <paramref name="shown"/> the item's own tags (PcItemUse.WornRule:
    /// the own player's and every other player's PC bang grade, premium time, wedding state and character id); without
    /// <paramref name="shown"/> an item is shown when it covers (a body with no PC state passes the expiry for both). CanUseItem's layer test
    /// (FUN_14052a170 == 2 while IsLayerActive is off, pc.cpp:4704) is the look leaving the layer 2 items out while the outfit
    /// period hides them (<see cref="Look"/>, <see cref="OutfitShown"/>), and the "Customize" tag of a hidden slot is the look
    /// leaving the slot out.
    /// </summary>
    // the maps are keyed by int (the slot, and the layer above its byte), not by the slot enum: a map over the slot (a value type)
    // is a generic instance no precompiled image holds, which the JIT compiled on the first look drawn
    public static List<EquipItem> Drawn(IReadOnlyList<EquipItem> look, Func<EquipItem, EquipSlot[]> slotsOf, Func<EquipItem, bool> covers,
        Func<EquipItem, int> layerOf = null, Func<EquipItem, bool> shown = null)
    {
        shown ??= covers;
        Dictionary<int, int> claim = null;
        if (layerOf != null)
        {
            claim = new Dictionary<int, int>();
            for (int k = 0; k < look.Count; k++)
            {
                var it = look[k];
                int layer = layerOf(it);
                claim[ClaimKey(it.Slot, layer)] = k;
                foreach (var s in slotsOf(it)) claim[ClaimKey(GroupSlot(it, s), layer)] = k;
            }
        }
        bool In(int k, EquipSlot s) => claim == null || claim[ClaimKey(s, layerOf(look[k]))] == k;
        var top = new Dictionary<int, int>();
        for (int k = look.Count - 1; k >= 0; k--)
        {
            var it = look[k];
            if (!covers(it)) continue;
            if (In(k, it.Slot) && !top.ContainsKey((int)it.Slot)) top[(int)it.Slot] = k;
            foreach (var s in slotsOf(it))
                if (In(k, GroupSlot(it, s)) && !top.ContainsKey((int)GroupSlot(it, s))) top[(int)GroupSlot(it, s)] = k;
        }
        var bySlot = new Dictionary<int, EquipItem>();
        for (int k = 0; k < look.Count; k++)
        {
            var it = look[k];
            bySlot.TryAdd((int)it.Slot, null);
            if (!shown(it) || !In(k, it.Slot) || Covered(it.Slot)) continue;
            bool lower = false;
            foreach (var s in slotsOf(it)) if (In(k, GroupSlot(it, s)) && Covered(GroupSlot(it, s))) { lower = true; break; }
            if (!lower) bySlot[(int)it.Slot] = it;   // a later shown item of the slot is above it
            bool Covered(EquipSlot slot) => top.TryGetValue((int)slot, out int t) && t > k;   // an item above it passes CanUseItem: Lower
        }
        var drawn = new List<EquipItem>(bySlot.Count);
        foreach (var it in bySlot.Values) if (it != null) drawn.Add(it);
        return drawn;
    }

    /// <summary><see cref="Drawn"/>'s claim key: the slot's byte, the layer above it.</summary>
    static int ClaimKey(EquipSlot slot, int layer) => (layer << 8) | (byte)slot;

    /// <summary>The layer an item is worn on (CItem::FUN_14052a170, item.cpp:1629-1641): its variant when set, else the data's
    /// (<paramref name="dataLayer"/>: 1 for a skin item, 0 otherwise; 0 when the data is missing).</summary>
    public static int Layer(EquipItem item, Func<int, int?> dataLayer) => item.Variant != -1 ? item.Variant : dataLayer?.Invoke(item.Id) ?? 0;

    /// <summary>The slot a group of an item's model stands for: group type OH (0x13, the dual-wield daggers and throwing stars)
    /// is the hand the item is worn in, RH or LH (FUN_141420990, itemservice.cpp:568-588, gives the item's own slot m_68;
    /// CItem::GetEquipSlot, item.cpp:1972-1976, returns m_68 for those subtypes), so two of them worn in both hands never share
    /// a slot. Every other group type is its own slot.</summary>
    public static EquipSlot GroupSlot(EquipItem item, EquipSlot group) => group == EquipSlot.OH ? item.Slot : group;

    /// <summary>CItem::IsExpired (item.cpp:1303): an expiry time (m_80) above 0 that the server time has reached. A server
    /// time of 0 (no session) expires nothing.</summary>
    public static bool Expired(EquipItem item, long serverTime) => serverTime > 0 && item.ExpiryTime > 0 && item.ExpiryTime <= serverTime;

    /// <summary>CEquipmentSlotLayerInfo::IsActive after SetLayerPeriod (FUN_1411df910, equipment.cpp:401-459): the layer is
    /// off when feature 0x8e is on (FUN_1411df7d0) and the period never started (start 0) or has ended (end above 0 and the
    /// server time reached it) - FUN_1411df700. The period is read from FieldAddUser (scenestategame.cpp:11245-11248) and
    /// changed by <see cref="CodiTab"/>.</summary>
    public static bool OutfitShown(bool feature8e, long start, long end, long serverTime) =>
        !(feature8e && (start == 0 || (end > 0 && serverTime >= end)));

    /// <summary>The server time the layer switch next flips from shown to hidden by itself: the period's end while it is
    /// running (started, end above <paramref name="serverTime"/>), else <see cref="long.MaxValue"/> (the client re-checks on a
    /// timer, FUN_1411ebde0 / FUN_1411df910; a coarse one is enough here).</summary>
    public static long NextFlip(long start, long end, long serverTime) =>
        start != 0 && end > serverTime ? end : long.MaxValue;

    /// <summary>What a slot's model was built from: a change in any of these rebuilds the slot (an item update that
    /// reads the body again goes through the forced path, the same object being edited in place).</summary>
    public readonly record struct SlotKey(int Id, long Uid, EquipColor Color);

    /// <summary>Skin (the body) and face decals draw no item model.</summary>
    public static bool DrawsModel(EquipSlot slot) => slot != EquipSlot.SK && slot != EquipSlot.FD;

    /// <summary>The shown item of each model-drawing slot: the last one listed for it.</summary>
    public static Dictionary<EquipSlot, SlotKey> Shown(IEnumerable<EquipItem> look)
    {
        var d = new Dictionary<EquipSlot, SlotKey>();
        foreach (var it in look) if (DrawsModel(it.Slot)) d[it.Slot] = new SlotKey(it.Id, it.Uid, it.Color);
        return d;
    }

    /// <summary>The slots whose model has to be rebuilt to go from <paramref name="built"/> to the new look: new, changed
    /// and removed ones; the others keep their nodes.</summary>
    public static List<EquipSlot> Changed(IReadOnlyDictionary<EquipSlot, SlotKey> built, IReadOnlyDictionary<EquipSlot, SlotKey> now)
    {
        var l = new List<EquipSlot>();
        foreach (var (slot, key) in now) if (!built.TryGetValue(slot, out var k) || k != key) l.Add(slot);
        foreach (var slot in built.Keys) if (!now.ContainsKey(slot)) l.Add(slot);
        return l;
    }

    /// <summary>CEquipment::FUN_1411e99a0 (@0x1411e99a0, equipment.cpp:2511-2528): a replace="1" asset takes the body meshes
    /// named its part name (CEquipModel::GetPartName, equipmodel.cpp:1084-1102: the asset's targetnode, itemdata.h:127) plus one
    /// of the client's mesh suffixes (CEquipment ctor, equipment.cpp:545-566). Names compare exactly, as NiAVObject::GetObjectByName
    /// does: a face (targetnode FA) takes FA and FA_Skin but not the ears FA_EA, which only an ear asset (targetnode FA_EA) takes.</summary>
    public static bool Replaces(string partName, string node)
    {
        if (string.IsNullOrEmpty(partName) || !node.StartsWith(partName, StringComparison.Ordinal)) return false;
        var rest = node.AsSpan(partName.Length);
        foreach (var s in MeshSuffixes) if (rest.SequenceEqual(s)) return true;
        return false;
    }

    /// <summary>s_meshSuffixes in the client's order (equipment.cpp:545-566).</summary>
    public static readonly string[] MeshSuffixes = { "", ":0", ":1", ":2", ":3", ":4", ":5", ":6", ":7", ":8", ":9", "_Belt", "_Wrist",
        "_Knee", "_Ankle", "_Stocking", "_Armor", "_Skin", "_Bra", "_Panty" };
}

/// <summary>ItemUse mode 5, OnActiveCodiTab (scenestategame.cpp:8663): an outfit tab was activated for a player; the
/// layer period goes to that player's equipment (SetLayerPeriod). The record is FUN_1407a8250's read.</summary>
public sealed record CodiTab(int ActorId, long Start, long End, long Expire, bool Silent)
{
    public static CodiTab Read(ByteReader r) => new(r.ReadInt(), r.ReadLong(), r.ReadLong(), r.ReadLong(), r.ReadBool());

    public const string LimitlessKey = "s_msg_item_active_codi_tab_complete_limitless", PeriodKey = "s_msg_item_active_codi_tab_complete_period";

    /// <summary>The own player's completion box (scenestategame.cpp:8675-8685): none when silent; the limitless key when expire is 0;
    /// else the period key with the days, SecondsToDays(int(expire)) = low 32 bits / 86400 (0x14086be70), none when that is 0.</summary>
    public string CompleteKey(out int days)
    {
        days = 0;
        if (Silent) return null;
        if (Expire == 0) return LimitlessKey;
        days = (int) ((int) Expire / 86400L);
        return days > 0 ? PeriodKey : null;
    }
}
