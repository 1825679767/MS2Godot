namespace Ms2.Net.Replay;

/// <summary>
/// CStateManager's m_requests (a std::list, oldest first): the sync records an actor of another client still has to play. Another
/// player's body (<see cref="RemotePcStates"/>) and another player's guide object (CGuideObject::vfunc_114, cubecraft_1.cpp:449-453)
/// go through the same queue. No allocation but the list's growth.
/// </summary>
public sealed class SyncRecordQueue
{
    readonly List<SyncRecord> requests = new();

    public int Count => requests.Count;

    /// <summary>Nothing is left to play or to count down: no record, or only the last one, played and run out (it is kept so).</summary>
    public bool Idle => requests.Count == 0 || requests.Count == 1 && requests[0] is { Fired: true, Time: 0f };

    /// <summary>
    /// CStateManager::FUN_1417db2e0 (@0x1417db2e0, statemanager.cpp:355-386): the record goes to the back; then, newest
    /// first, from the newest record with a non-zero time the times are summed, and the record that takes the sum past
    /// 100 ms is dropped with every older one.
    /// </summary>
    public void Push(SyncRecord r)
    {
        requests.Add(r);
        int i = requests.Count - 1;
        while (i >= 0 && requests[i].Time == 0f) i--;
        if (i < 0) return;                           // no record with a time: erase(begin, rend().base()) erases nothing
        float sum = requests[i].Time;
        i--;
        for (; i >= 0; i--)
        {
            sum += requests[i].Time;
            if (sum > 0.1f) break;                   // FUN_14028d280(100): 100 ms in seconds
        }
        if (i >= 0) requests.RemoveRange(0, i + 1);
    }

    /// <summary>
    /// CStateManager::FUN_1417dc230 (@0x1417dc230, statemanager.cpp:519-560): the front record is counted down by the
    /// frame and played once; a record shorter than the frame is dropped for the next one when there is one (which is
    /// returned at once, without the played test), else it is held at 0.
    /// </summary>
    public SyncRecord Next(float delta)
    {
        if (requests.Count == 0) return null;
        var r = requests[0];
        if (r.Time >= delta)
        {
            r.Time -= delta;
            if (r.Fired) return null;
            r.Fired = true;
            return r;
        }
        if (requests.Count == 1)
        {
            r.Time = 0f;
            if (r.Fired) return null;
            r.Fired = true;
            return r;
        }
        requests.RemoveAt(0);
        return requests[0];
    }

    /// <summary>Every record, oldest first; the queue is empty after it (FlushRequests).</summary>
    public SyncRecord[] TakeAll()
    {
        var all = requests.ToArray();
        requests.Clear();
        return all;
    }
}
