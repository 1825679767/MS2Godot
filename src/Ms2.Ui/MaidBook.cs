using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The maid managers (client/ms2/maidmanager.cpp): CFieldMaidManager (FieldMaid 0x9D) holds the maids standing in the field,
/// CUserMaidManager (UserMaid 0x9E) the player's own; both keyed on the maid's uid (CMaid::m_nId). CNpc::GetMaid
/// (unit_14108e1e0_npcactorandvibrate.cpp:1209) looks the npc's maid uid up in the field one first, then in the user one.
/// The manufacture records of MaidCraftItem (0xA9, CManufactureManager) are kept here by their key as well.
/// </summary>
public sealed class MaidBook
{
    readonly Dictionary<long, MaidRecord> field = new();
    readonly Dictionary<long, MaidRecord> user = new();
    readonly Dictionary<long, ManufactureRecord> crafts = new();

    /// <summary>UserMaid mode 3: the open maid dialog's UpdateStatus (maidmanager.cpp:139-144).</summary>
    public event Action StatusChanged;
    /// <summary>UserMaid mode 4 with the npc object id: the open maid dialog's UpdateProperty (:165-170).</summary>
    public event Action<int> PropertyChanged;
    /// <summary>UserMaid mode 3: the open manufacture dialog's SetTitle, and FillRecipeList(0) when the affinity level
    /// (m_nOrder) rose (maidmanager.cpp:145-153); the argument is that rise.</summary>
    public event Action<bool> MaidUpdated;
    /// <summary>UserMaid modes 1-3 and MaidCraftItem modes 1-3: the open manufacture status window refills
    /// (FUN_1412dc3c0, maidmanager.cpp:180-187, manufacturemanager.cpp:280-287).</summary>
    public event Action ManufactureChanged;

    public int FieldCount => field.Count;
    public int UserCount => user.Count;
    public IReadOnlyCollection<ManufactureRecord> Crafts => crafts.Values;
    /// <summary>CManufactureManager::FUN_140d513c0: whether any manufacture record is held (the guide's maid craft line).</summary>
    public bool HasManufacture => crafts.Count != 0;

    /// <summary>CUserMaidManager's map in key order (std::map of the uid), as the status window walks it.</summary>
    public IEnumerable<MaidRecord> UserMaids()
    {
        var keys = new List<long>(user.Keys);
        keys.Sort();
        foreach (var k in keys) yield return user[k];
    }

    /// <summary>CManufactureManager::FUN_140d51370: the manufacture record of a key.</summary>
    public bool TryGetCraft(long id, out ManufactureRecord craft) => crafts.TryGetValue(id, out craft);

    /// <summary>The count of UIUpperHudDialog::UpdateMaidReadyCount (@0x141357d90, uiupperhuddialog.cpp:710-731): the user maids
    /// with m_n4c above 0 whose manufacture record names a known recipe and is ready by the server's time. No allocation.</summary>
    public int CountReady(Func<int, bool> hasRecipe, long serverTime)
    {
        int ready = 0;
        foreach (var (uid, maid) in user)
            if (maid is { Value4C: > 0 } && crafts.TryGetValue(uid, out var craft) && craft.ReadyTime <= serverTime && hasRecipe(craft.RecipeId)) ready++;
        return ready;
    }

    /// <summary>CFieldMaidManager::OnPacket (@0x14127e250): mode 0 sets the maid by its uid, mode 1 removes the uid.</summary>
    public void Apply(FieldMaidPacket packet)
    {
        switch (packet)
        {
            case FieldMaidPacket.Add a: field[a.Maid.Uid] = a.Maid; break;
            case FieldMaidPacket.Remove r: field.Remove(r.Uid); break;
        }
    }

    /// <summary>CUserMaidManager::OnPacket (@0x14127e550): mode 0 replaces the whole list, 1 sets one, 3 sets one and updates
    /// the open dialog's status, 2 removes the uid, 4 updates the open dialog's profile.</summary>
    public void Apply(UserMaidPacket packet)
    {
        switch (packet)
        {
            case UserMaidPacket.List l:
                user.Clear();
                foreach (var m in l.Maids) user[m.Uid] = m;
                return;
            case UserMaidPacket.Add a: user[a.Maid.Uid] = a.Maid; break;
            case UserMaidPacket.Update u:
                bool rose = user.TryGetValue(u.Maid.Uid, out var old) && old.Level < u.Maid.Level;
                user[u.Maid.Uid] = u.Maid;
                StatusChanged?.Invoke();
                MaidUpdated?.Invoke(rose);
                break;
            case UserMaidPacket.Remove r: user.Remove(r.Uid); break;
            case UserMaidPacket.Property p: PropertyChanged?.Invoke(p.NpcObjectId); return;
            default: return;
        }
        ManufactureChanged?.Invoke();
    }

    /// <summary>CManufactureManager::OnPacket's record modes: the list replaces every record, a set keeps one by its key, a
    /// remove drops the key. The result and reward modes carry no record.</summary>
    public void Apply(MaidCraftItemPacket packet)
    {
        switch (packet)
        {
            case MaidCraftItemPacket.List l:
                crafts.Clear();
                foreach (var c in l.Crafts) crafts[c.Id] = c;
                return;
            case MaidCraftItemPacket.Set s: crafts[s.Craft.Id] = s.Craft; break;
            case MaidCraftItemPacket.Remove r: crafts.Remove(r.Id); break;
            default: return;
        }
        ManufactureChanged?.Invoke();
    }

    /// <summary>CFieldMaidManager::RemoveAllMaids: the world's unload (worldservice_1.cpp:10017) empties the field maids.</summary>
    public void ClearField() => field.Clear();

    /// <summary>
    /// CNpc::GetTitle (@0x141093980, unit_14108e1e0_npcactorandvibrate.cpp:1237-1246), the second row of an npc's name tag: the
    /// npc's maid, when it has one, gives its own profile title if that is not empty, else the title of its maid row
    /// (CMaidDescTable::Find, the row's title as it is, empty too) when the table has the row; with no maid, or no row, the
    /// npc's function name (<paramref name="function"/>, string table 10).
    /// </summary>
    public static string NpcTitle(MaidRecord maid, Func<int, MaidDescData> desc, string function)
    {
        if (maid != null)
        {
            if (!string.IsNullOrEmpty(maid.Profile?.Title)) return maid.Profile.Title;
            if (desc?.Invoke(maid.MaidId) is { } d) return d.Title ?? "";
        }
        return function ?? "";
    }

    /// <summary>CUserMaidManager::GetMaid: the own maid of the uid, else null.</summary>
    public MaidRecord FindUser(long uid) => user.TryGetValue(uid, out var m) ? m : null;

    /// <summary>CNpc::GetMaid (@0x141093800): the field maid of the uid, else the user maid, else null.</summary>
    public MaidRecord Find(long uid)
    {
        if (uid == 0) return null;
        if (field.TryGetValue(uid, out var m)) return m;
        return user.TryGetValue(uid, out m) ? m : null;
    }
}
