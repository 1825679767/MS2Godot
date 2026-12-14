namespace Ms2.Ui;

/// <summary>
/// The PhysX group of an npc's controller (CNpc m_unk_150), as CNpc::vfunc_126 (@0x1410916a0,
/// unit_14108e1e0_npcactorandvibrate.cpp:845-855) sets it: group 4 when <c>a</c> is set and the row's capsule ignore is
/// not, else 5, which the PC's 0x399 sweep leaves out. It returns first, keeping the group, for an npc the field's quest
/// mask table has a mask for (m_nEB8, CQuestMaskTable::HasNpcMask at the load, :2106) when <c>b</c> is 0, so only
/// UpdateQuestVisibility (b 1) moves such an npc's group. Its callers:
/// <list type="bullet">
/// <item>the spawn (CNpc::vfunc_10, :541): vfunc_126(alive, 0), then UpdateQuestVisibility (:542);</item>
/// <item>UpdateQuestVisibility (@0x141094e60, :1528-1538), once the model is loaded (m_unk_b4, set by GameObject::vfunc_10
/// at the start of the spawn, gameobject.cpp:249): vfunc_126(the mask passes and the npc lives, 1);</item>
/// <item>CNpc::vfunc_43 (@0x1410945c0, :1414-1423), the height off the ground each PlayAnimation sets
/// (animationmanager.cpp:267-269): vfunc_126(0, 0) above the ground, else vfunc_126(1, 0) unless the npc is dead.</item>
/// </list>
/// A null answer is the early return: the group stays as it is.
/// </summary>
public static class NpcControllerGroup
{
    /// <summary>vfunc_126's group of a live npc without capsule ignore.</summary>
    public const int Live = 4;
    /// <summary>vfunc_126's else, and the dead npc's group (StateDeadNPC::vfunc_4, statedead.cpp:248).</summary>
    public const int Out = 5;

    /// <summary>CNpc::vfunc_126(a, b); null when it returns first.</summary>
    public static int? Group(bool questMasked, bool a, bool b, bool capsuleIgnore) =>
        questMasked && !b ? null : a && !capsuleIgnore ? Live : Out;

    /// <summary>The spawn's vfunc_126(m_unk_15c == 0, 0).</summary>
    public static int? Spawn(bool questMasked, bool capsuleIgnore) => Group(questMasked, true, false, capsuleIgnore);

    /// <summary>UpdateQuestVisibility's vfunc_126(CheckNpcObject != 0 &amp;&amp; m_unk_15c == 0, 1); null for an npc
    /// without a mask (the call is inside its m_nEB8 test).</summary>
    public static int? Quest(bool questMasked, bool shows, bool dead, bool capsuleIgnore) =>
        questMasked ? Group(true, shows && !dead, true, capsuleIgnore) : null;

    /// <summary>CNpc::vfunc_43(<paramref name="lift"/>): vfunc_126(0, 0) above the ground, vfunc_126(1, 0) on it unless dead.</summary>
    public static int? Lift(bool questMasked, float lift, bool dead, bool capsuleIgnore) =>
        lift > 0 ? Group(questMasked, false, false, capsuleIgnore)
        : dead ? null : Group(questMasked, true, false, capsuleIgnore);
}
