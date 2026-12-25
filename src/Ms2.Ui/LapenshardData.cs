using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The lapenshards the local player wears: MyPC's slot to item id table, which CSceneStateGame::OnLapenshard
/// (@0x14173d2e0, scenestategame.cpp:8743) fills. Mode 0 clears it and sets every listed slot (ClearLapenshards, then
/// EquipLapenshard(slot, id, 1)); mode 1 sets one (EquipLapenshard(slot, id, 0)); mode 2 removes one
/// (UnequipLapenshard). A live session owns one and applies every packet to it on arrival; the dialog reads
/// <see cref="GetItemId"/> as MyPC::GetLapenshardItemId. Modes 4 to 6 belong to the dialog's upgrade tab and leave it alone.
/// The client keeps two tables, m_map16b0 (slot to id) and m_map16f8 (id to how many times it was equipped): EquipLapenshard
/// (@0x14152f530, mypc.cpp:4195) ignores an id without a lapenshard table row and counts the id up, and never counts a replaced id
/// down; UnequipLapenshard (@0x14152f620) counts the removed id down (the key goes at 1). The packets are kept in order and
/// <see cref="Replay"/> runs them through those two rules with the caller's table, so a packet that arrives before the table
/// is known is still read right. UpdateLapenshardGrades, which mode 0 ends with, only fills the skill level table: <see cref="SkillGrades"/>, built
/// when it is read. STILL-OPEN: the HUD refresh FUN_1419f37f0(5) is not ported.
/// </summary>
public sealed class LapenshardData
{
    readonly SortedDictionary<int, int> worn = new();
    readonly List<LapenshardMessage> log = new();

    public int Count => worn.Count;
    /// <summary>Counts the packets that changed the worn table; a cache of what is read from it is taken again when it moves.</summary>
    public int Version { get; private set; }
    /// <summary>MyPC::GetLapenshardItemId: the item worn in the slot, 0 for none.</summary>
    public int GetItemId(int slot) => worn.TryGetValue(slot, out var id) ? id : 0;

    /// <summary>MyPC::GetLapenshardItemId over the client's slot table: an id the table has no row for was never stored.</summary>
    public int GetItemId(int slot, Func<int, bool> hasRow) => Replay(hasRow).Slots.TryGetValue(slot, out var id) ? id : 0;

    /// <summary>MyPC::HasEquippedLapenshardOfSameGroup (@0x14152f8b0): some id of the count table (m_map16f8) has the group of
    /// <paramref name="itemId"/>, the group 0 of a row-less id included. <paramref name="group"/> is GetGroup.</summary>
    public bool HasSameGroup(int itemId, Func<int, bool> hasRow, Func<int, int> group)
    {
        int g = group(itemId);
        foreach (var id in Replay(hasRow).Counts.Keys) if (group(id) == g) return true;
        return false;
    }

    /// <summary>MyPC::FUN_14152f860 (@0x14152f860, mypc.cpp:4254): the id is a key of the count table (m_map16f8).</summary>
    public bool IsEquipped(int itemId, Func<int, bool> hasRow) => Replay(hasRow).Counts.ContainsKey(itemId);

    /// <summary>The slot table and the count table after every packet, with the client's EquipLapenshard / UnequipLapenshard.</summary>
    public (Dictionary<int, int> Slots, Dictionary<int, int> Counts) Replay(Func<int, bool> hasRow)
    {
        var slots = new Dictionary<int, int>();
        var counts = new Dictionary<int, int>();
        void Equip(int slot, int id)
        {
            if (hasRow != null && !hasRow(id)) return;
            slots[slot] = id;
            counts[id] = (counts.TryGetValue(id, out var n) ? n : 0) + 1;     // the replaced id is not counted down
        }
        foreach (var m in log)
            switch (m)
            {
                case LapenshardMessage.Worn w:
                    slots.Clear(); counts.Clear();
                    foreach (var (slot, id) in w.Entries) Equip(slot, id);
                    break;
                case LapenshardMessage.Equipped e: Equip(e.Slot, e.ItemId); break;
                case LapenshardMessage.Unequipped u:
                    if (slots.Remove(u.Slot, out var gone))
                    {
                        counts.TryGetValue(gone, out var n);
                        if (n == 1) counts.Remove(gone); else counts[gone] = Math.Max(n - 1, 0);
                    }
                    break;
            }
        return (slots, counts);
    }

    /// <summary>MyPC::UpdateLapenshardGrades (@0x14152fa20, mypc.cpp:4294): over the worn ids (the count table), those whose
    /// CItemLapenshardData mask is 1 (red) and whose item row exists give the item's skill id its highest skill level;
    /// MyPC::GetLapenshardSkillLevel (:4335) reads it, 0 while CContentShutdown 0x5b is set (the HUD's
    /// OwnLapenshardSkillLevel).</summary>
    /// <param name="mask">The lapenshard row's mask of an item id, null without a row.</param>
    /// <param name="skill">The item row's (skill id, skill level), null without a row.</param>
    public Dictionary<int, ushort> SkillGrades(Func<int, bool> hasRow, Func<int, uint?> mask, Func<int, (int Skill, int Level)?> skill)
    {
        var grades = new Dictionary<int, ushort>();
        foreach (var id in Replay(hasRow).Counts.Keys)
        {
            if (mask(id) != 1 || skill(id) is not { } s) continue;
            grades.TryGetValue(s.Skill, out var grade);
            grades[s.Skill] = (ushort)Math.Max(s.Level, grade);
        }
        return grades;
    }

    /// <summary>Whether <paramref name="m"/> changed the worn table (modes 0 to 2).</summary>
    public bool Apply(LapenshardMessage m)
    {
        Version++;
        switch (m)
        {
            case LapenshardMessage.Worn w:
                worn.Clear(); log.Clear(); log.Add(m);
                foreach (var (slot, id) in w.Entries) worn[slot] = id;
                return true;
            case LapenshardMessage.Equipped e:
                worn[e.Slot] = e.ItemId; log.Add(m);
                return true;
            case LapenshardMessage.Unequipped u:
                worn.Remove(u.Slot); log.Add(m);
                return true;
        }
        return false;
    }

    /// <summary>Clears worn lapenshards and packet log (used on disconnect / return to login).</summary>
    public void Clear()
    {
        worn.Clear();
        log.Clear();
        Version++;   // not 0: the next character's first packet would give a cache the number it already has
    }
}
