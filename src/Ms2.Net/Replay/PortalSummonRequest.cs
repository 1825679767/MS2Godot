namespace Ms2.Net.Replay;

/// <summary>
/// The quest manager's portal summon request: the target portal's object id and the server tick the request was made at
/// (CQuestManager m_targetObject +0x18c, m_requestTick +0x194, set by OnQuest mode 0x12, questmanager_2.cpp:1122-1124).
/// It is active for QuestPortalSummonTime ms (default 5000, unit_1402ab440_constantsblocks.cpp:1067) after the request, by the server
/// tick (IsPortalSummonRequestActive @0x1416d0610, questmanager_2.cpp:1644-1651); UpdateQuests clears it once the local
/// tick (GetTickCountMs2, a different clock from the server tick) passes request + time (:703-710).
/// </summary>
public sealed class PortalSummonRequest
{
    /// <summary>The client constants key of the active time, in ms.</summary>
    public const string TimeKey = "QuestPortalSummonTime";
    public const uint DefaultTime = 5000;

    public int Target { get; private set; }
    public uint Tick { get; private set; }

    /// <summary>Mode 0x12: the request of <paramref name="target"/> made at <paramref name="tick"/>.</summary>
    public void Set(int target, int tick) { Target = target; Tick = unchecked((uint)tick); }

    /// <summary>IsPortalSummonRequestActive: a request is set (tick not 0) and <paramref name="serverTick"/> is within [tick, tick + time] (unsigned).</summary>
    public bool Active(int serverTick, uint time)
    {
        if (Tick == 0) return false;
        uint now = unchecked((uint)serverTick);
        if (now > unchecked(Tick + time)) return false;
        return now >= Tick;
    }

    /// <summary>UpdateQuests' clear: once <paramref name="localTick"/> passes the request tick + time the request and its target are cleared.</summary>
    public void Expire(int localTick, uint time)
    {
        if (Tick == 0) return;
        if (unchecked((uint)localTick) > unchecked(Tick + time)) { Tick = 0; Target = 0; }
    }

    /// <summary>Clears any pending portal summon request (used on disconnect / return to login).</summary>
    public void Clear() { Target = 0; Tick = 0; }
}
