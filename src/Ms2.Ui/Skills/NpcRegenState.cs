namespace Ms2.Ui.Skills;

/// <summary>
/// An npc's StateRegen (0x17, statemanager.cpp:949-1056), entered from a sync block of the regen state (CNpc::ApplySyncBlock's
/// plain change, unit_14108e1e0_npcactorandvibrate.cpp:1028-1032, after the block's own sequence played at :953-956).
/// A body without Regen_A goes to the idle state at once (vfunc_4, :955-958). Otherwise the npc is hidden (AddHideReason(9))
/// for a delay drawn from its object id, then shown, Regen_A plays forced at 1, the npc data's regenEffect plays at its place
/// and the npc says its script line of popup state 2 (vfunc_9, :1003-1048). The end of a REGEN sequence (Regen_A or Regen_B,
/// pcactiondata group 0) sends it to the idle state (EndOfSequence, :1052-1056); a block of another state leaves it.
/// A maid npc (a CNpc::GetMaid record) reads its record at the entry (:962-982): an expired maid says no line
/// (m_nSkip), a maid of mode 0 whose body has Regen_B plays it (m_nVariantB) and says line 3, or line 6 when the record's
/// field +0x28 is the own account id (m_nSpecial); see <see cref="MaidInfo"/>.
/// Times are the game clock's milliseconds (Timer, timer.cpp).
/// </summary>
public sealed class NpcRegenState
{
    /// <summary>The state's id (vfunc_1, :1062).</summary>
    public const byte State = 0x17;
    /// <summary>The hide reason the state sets (AddHideReason(9), :962).</summary>
    public const int HideReason = 9;
    /// <summary>The popup state of the line FUN_1410943b0 shows for a plain npc (:1037).</summary>
    public const int LineKind = 2;
    /// <summary>The sequence the state plays (:1012, m_nVariantB 0).</summary>
    public const string Sequence = "Regen_A";
    /// <summary>The sequence of the maid variant B (:1012).</summary>
    public const string SequenceB = "Regen_B";
    /// <summary>The popup state of the line a variant B maid says (:1030) and the one a special maid says (:1028).</summary>
    public const int LineKindB = 3, LineKindSpecial = 6;
    /// <summary>The REGEN action (ActionType 0x2c) that EndOfSequence asks FUN_14166de90 about.</summary>
    public const int RegenAction = 0x2c;

    /// <summary>
    /// What the entry reads of the npc's maid record (CNpc::GetMaid, :962-982): <paramref name="Expired"/> is CMaid::IsExpired,
    /// <paramref name="Mode"/> the record's SetMode value (+0x48, read as FUN_1417e0590) and <paramref name="Own"/> whether
    /// its field +0x28 is the own account id.
    /// </summary>
    public readonly record struct MaidInfo(bool Expired, int Mode, bool Own);

    /// <summary>What the state's entry does (<see cref="Enter"/>).</summary>
    public enum Entry
    {
        /// <summary>No Regen_A on the body: the idle state at once (vfunc_59(1)).</summary>
        Idle,
        /// <summary>The npc is hidden with <see cref="HideReason"/> and the delay runs.</summary>
        Hide,
    }

    /// <summary>What a frame of the state does (<see cref="Update"/>).</summary>
    public enum Step
    {
        /// <summary>Nothing this frame (the delay runs, or the show is done).</summary>
        None,
        /// <summary>The delay ended: Regen_A plays forced at 1, the hide reason goes, the regen effect plays and the line shows.</summary>
        Show,
    }

    /// <summary>Whether the state runs (entered and not left).</summary>
    public bool Active { get; private set; }
    /// <summary>The delay in ms (100..399), <see cref="NpcSpawnState.DelayMs"/>.</summary>
    public int Delay { get; private set; }
    /// <summary>The owner's object id (GetObjectId), as entered.</summary>
    public int ObjectId { get; private set; }
    /// <summary>m_nStarted: the show happened.</summary>
    public bool Started { get; private set; }
    /// <summary>m_nVariantB: the maid plays Regen_B.</summary>
    public bool VariantB { get; private set; }
    /// <summary>m_nSpecial: the maid is the own account's.</summary>
    public bool Special { get; private set; }
    /// <summary>m_nSkip: the maid is expired, the show says no line.</summary>
    public bool Skip { get; private set; }

    /// <summary>The sequence the show plays (:1012).</summary>
    public string ShowSequence => VariantB ? SequenceB : Sequence;
    /// <summary>The popup state of the show's line, 0 for none (:1026-1039).</summary>
    public int ShowLineKind => Skip ? 0 : VariantB ? (Special ? LineKindSpecial : LineKindB) : LineKind;

    double end;   // m_timer's end, ms

    /// <summary>
    /// vfunc_4 (@0x1417dfd50): the state is entered at <paramref name="nowMs"/> by the object <paramref name="objectId"/>; the
    /// caller turns its shadow off first (SetShadowVisible(false)), then on <see cref="Entry.Hide"/> adds the hide reason.
    /// </summary>
    public Entry Enter(int objectId, bool hasRegenA, double nowMs, MaidInfo? maid = null, bool hasRegenB = false)
    {
        Started = false;
        VariantB = Special = Skip = false;
        if (maid is { } m)
        {
            Skip = m.Expired;
            if (m.Mode == 0) { Special = m.Own; VariantB = hasRegenB; }
        }
        ObjectId = objectId;
        if (!hasRegenA) { Active = false; Delay = 0; return Entry.Idle; }
        Active = true;
        Delay = NpcSpawnState.DelayMs(objectId);
        end = nowMs + Delay;
        return Entry.Hide;
    }

    /// <summary>vfunc_5 (@0x1417e0120): the state is left; the caller removes the hide reason (the pet host part is a pet's).</summary>
    public void Leave() => Active = false;

    /// <summary>vfunc_9 (@0x1417e01d0): one frame at <paramref name="nowMs"/>; the show once the timer is over.</summary>
    public Step Update(double nowMs)
    {
        if (!Active || nowMs < end || Started) return Step.None;
        Started = true;
        return Step.Show;
    }

    /// <summary>EndOfSequence (@0x1417e04e0): the ended sequence <paramref name="name"/> is one of the REGEN action's
    /// <paramref name="regenNames"/> (FUN_14166de90(0x2c, seq)), which sends the npc to the idle state.</summary>
    public static bool EndsState(string name, IReadOnlyList<string> regenNames)
    {
        if (string.IsNullOrEmpty(name) || regenNames == null) return false;
        for (int k = 0; k < regenNames.Count; k++)
            if (string.Equals(regenNames[k], name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
