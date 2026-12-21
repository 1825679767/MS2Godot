namespace Ms2.Net.Packets;

/// <summary>
/// MyPC m_n15e4 (mypc.cpp:879 starts it 0; FUN_141530700 sets it, FUN_141527eb0 reads it): while it is set, the item notices
/// of a bulk cube build are held back. CSceneStateGame::OnResponseCube 0x20 (scenestategame.cpp:10378-10386) closes
/// UIInventoryDialog (0x4e2d) and sets it, 0x21 (:10387-10393) clears it; both only with the local player (MyPC). Both modes
/// carry no body. The readers, each skipping only the item event hub's call while it is set: OnPetInventory mode 2 (:2721,
/// vfunc_7), OnFurnishingStorage mode 5 (:2780, vfunc_16), OnItemInventory mode 0 (:2830, vfunc_1), mode 7 (:2851, vfunc_4)
/// and mode 2 (:2906, vfunc_3); with no local player they notify. A new MyPC starts at 0, so it is dropped with the own pc.
/// </summary>
public sealed class CubeNoticeHold
{
    /// <summary>OnResponseCube 0x20: hold the notices, close the inventory dialog.</summary>
    public const byte ModeHold = 0x20;
    /// <summary>OnResponseCube 0x21: notify again.</summary>
    public const byte ModeRelease = 0x21;

    /// <summary>MyPC m_n15e4 != 0 while the local player exists.</summary>
    public bool Held { get; private set; }

    /// <summary>OnResponseCube 0x20 / 0x21 with <paramref name="ownPc"/> the local player's presence. True when 0x20 ran,
    /// so the caller closes the inventory dialog (CloseDialog(0x4e2d)); without the local player neither mode does anything.</summary>
    public bool Apply(byte mode, bool ownPc)
    {
        if (!ownPc) return false;
        if (mode == ModeHold) { Held = true; return true; }
        if (mode == ModeRelease) Held = false;
        return false;
    }

    /// <summary>The own pc dropped (SetMyPC(0)): the next MyPC starts with m_n15e4 0.</summary>
    public void DropOwnPc() => Held = false;
}
