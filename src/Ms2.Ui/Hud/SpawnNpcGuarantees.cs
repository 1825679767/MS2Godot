using Ms2.Net;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// CFieldMetaTable's guaranteed npc spawns (m_guarantee, a CRBMap by field key: fieldmetatable.cpp:718-774), filled by the
/// LegionBattle packet (CSceneStateGame::OnLegionBattle, scenestategame.cpp:8480-8507). The world map search, its field
/// details and the game dictionary add a class 4 boss's next spawn time to its text (s_spawnnpc_guarantee).
/// </summary>
public sealed class SpawnNpcGuarantees
{
    readonly SortedDictionary<int, (int Npc, long Time)> rows = new();   // m_guarantee: key order, as the CRBMap walks it

    public int Count => rows.Count;

    /// <summary>OnLegionBattle: mode 0 sets every row (the list is not cleared first), mode 1 sets one, mode 2 removes a key;
    /// other modes do nothing.</summary>
    public void Apply(LegionBattle p)
    {
        switch (p.Mode)
        {
            case LegionBattle.Replace:
            case LegionBattle.Set:
                foreach (var r in p.Rows) Set(r.FieldId, r.NpcId, r.Time);
                break;
            case LegionBattle.Remove:
                Remove(p.RemovedFieldId);
                break;
        }
    }

    /// <summary>SetSpawnNpcGuarantee (@0x1406fc480): a new key takes the npc; a known key keeps its npc and takes the time.</summary>
    public void Set(int fieldId, int npcId, long time) =>
        rows[fieldId] = rows.TryGetValue(fieldId, out var old) ? (old.Npc, time) : (npcId, time);

    /// <summary>RemoveSpawnNpcGuarantee (@0x1406fc590).</summary>
    public void Remove(int fieldId) => rows.Remove(fieldId);

    /// <summary>Clears all guaranteed spawn rows (used on disconnect / return to login).</summary>
    public void Clear() => rows.Clear();

    /// <summary>FUN_1406fc620 / FUN_1406fc6d0 (@0x1406fc620): the time of the npc's first row in key order; null for none.</summary>
    public long? Find(int npcId)
    {
        foreach (var r in rows.Values)
            if (r.Npc == npcId) return r.Time;
        return null;
    }

    /// <summary>FUN_140f48210 (uigamedictionarydialog.cpp:127): "{0:02d}:{1:02d}" of the time's hour and minute (CMsTime, the
    /// server's zone).</summary>
    public static string Clock(long time)
    {
        var t = MsTime.LocalTm(time);
        return $"{t.Hour:D2}:{t.Minute:D2}";
    }

    /// <summary>The field details' time (worldmapmanager.cpp:1336-1359): the clock on the server's day, else FormatMonthDay
    /// (s_common_month_day, @0x140b8e910).</summary>
    public static string ClockOrDay(long time, long now, Func<int, int, string> monthDay)
    {
        DateTime t = MsTime.LocalTm(time), n = MsTime.LocalTm(now);
        return t.Year == n.Year && t.Month == n.Month && t.Day == n.Day ? Clock(time) : monthDay(t.Month, t.Day);
    }
}
