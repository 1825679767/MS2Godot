using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The gear a pc's craft puts on its body: Unk_PCCubeCraft::FUN_1410ad780 (@0x1410ad780, cubecraft_2.cpp:826-865), run by
/// FUN_1410a8af0(true) when the craft starts, for any pc's craft. Each piece is a CItem made from a constant's item id
/// (FUN_140523c40), given slot (FUN_140526c10) and Variant 5, and worn on layer 5 through the owner's vfunc_127: the
/// safety cap (CubeCraftSafetyCapID, the CP slot 6) always, the two light sticks (CubeCraftLightStickLeftID / RightID, the
/// LH slot 4 and the RH slot 5) only in cube mode 1. A piece whose item cannot be made ends the list there (the function
/// returns). FUN_1410add30 (:807-822) takes all of them off again (vfunc_128) when the craft stops and in its destructor
/// (:305). The ids default to 0 (Define, unit_1402ab440_constantsblocks.cpp:898-900); table/constants.xml sets them.
/// </summary>
public static class CraftGear
{
    /// <summary>The three item ids (ClientConstants +0x39f0, +0x3a48, +0x3aa0, clientconstants.h:314-316).</summary>
    public readonly record struct Ids(int Cap, int LeftStick, int RightStick)
    {
        public static Ids From(ClientConstants c) => c == null ? default : new(
            c.Int("CubeCraftSafetyCapID", 0),
            (int)c.UInt("CubeCraftLightStickLeftID", 0),
            (int)c.UInt("CubeCraftLightStickRightID", 0));
    }

    static readonly EquipItem[] None = System.Array.Empty<EquipItem>();

    /// <summary>The pieces worn while <paramref name="crafting"/> (the pc's craft is made, <see cref="CubeCraftState.Current"/>):
    /// in FUN_1410ad780's order, so on the look they come after the worn items (layer 5 above layers 0-2). Empty without a
    /// craft. <paramref name="itemExists"/> stands for FUN_140523c40's item data lookup.</summary>
    public static IReadOnlyList<EquipItem> Items(bool crafting, bool cubeMode1, Ids ids, Func<int, bool> itemExists)
    {
        if (!crafting) return None;
        if (!Made(ids.Cap, itemExists)) return None;
        var l = new List<EquipItem>(3) { Piece(ids.Cap, EquipSlot.CP) };
        if (!cubeMode1) return l;
        if (!Made(ids.LeftStick, itemExists)) return l;
        l.Add(Piece(ids.LeftStick, EquipSlot.LH));
        if (!Made(ids.RightStick, itemExists)) return l;
        l.Add(Piece(ids.RightStick, EquipSlot.RH));
        return l;
    }

    /// <summary><see cref="Items(bool, bool, Ids, Func{int, bool})"/> for a pc's craft state.</summary>
    public static IReadOnlyList<EquipItem> Of(CubeCraftState cube, Ids ids, Func<int, bool> itemExists) =>
        cube == null ? None : Items(cube.Current != null, cube.CubeMode == 1, ids, itemExists);

    /// <summary>The look with the gear on top (<see cref="WornEquips.Shown"/> takes the last item of a slot).</summary>
    public static IEnumerable<EquipItem> With(IEnumerable<EquipItem> look, IReadOnlyList<EquipItem> gear) =>
        gear.Count == 0 ? look : (look ?? None).Concat(gear);

    /// <summary>
    /// The gear one body wears, as last dressed: <see cref="Set"/> says when the body must be dressed again (the pieces
    /// changed). The gear belongs to the body: a dropped body (a field change) takes it along, and the next body is spawned
    /// from the plain look, so <see cref="BodyDropped"/> empties it and the next craft sync dresses the new body, as
    /// FUN_1410ad780 runs again for the new pc's craft.
    /// </summary>
    public sealed class Dressed
    {
        public IReadOnlyList<EquipItem> Gear { get; private set; } = None;

        /// <summary>True when <paramref name="gear"/> differs from what the body wears (it is kept as worn).</summary>
        public bool Set(IReadOnlyList<EquipItem> gear)
        {
            gear ??= None;
            if (Gear.Select(g => g.Id).SequenceEqual(gear.Select(g => g.Id))) return false;
            Gear = gear;
            return true;
        }

        public void BodyDropped() => Gear = None;
    }

    static bool Made(int id, Func<int, bool> itemExists) => id != 0 && itemExists(id);

    // the client gives each piece a new unique id (GenerateUniqueId); ours keeps uid 0 (no inventory row, a slot-keyed
    // display, the item's default dye), so the slot key stays the same across redresses and the parts are not rebuilt
    // while the craft stays. Each piece is worn on layer 5 (SetVariant(5), cubecraft_2.cpp:839-863), over the gear of its slots
    static EquipItem Piece(int id, EquipSlot slot) => new() { Id = id, Slot = slot, Amount = 1, Variant = 5 };
}
