using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CTrafficOptimizer (trafficoptimizer.cpp): the ms a state sync record waits before it goes out.
/// <para>GameEventTrafficOptimizerCli::OnStart (@0x140ce41d0, gameeventcli.cpp:674-679) puts the event's 7 values in the optimizer's map
/// (SetTraffic(i, values[i]), @0x14087d5b0); its vfunc_6 (@0x140ce4250, :682-687) sets all 7 to 0 when the event goes. The last start or
/// stop wins. GetTraffic (@0x14087d5f0) reads 0 for a key never set, so without the event every limit is MIN_TRAFFIC, 100.</para>
/// <para>GetTrafficLimit (@0x14087d2f0, :33-63) picks the part by the entity's class: the pc (0x6200003, FUN_14087d410), the
/// mount (0x6200045, FUN_14087d540) or the guide object (0x6200065, FUN_14087d500). StatePcGuideObjectController::IsRecordDue
/// (@0x1417b7490, state.cpp:411-423) sends the current record once its age reaches the limit.</para>
/// </summary>
public sealed class TrafficOptimizerEvents
{
    /// <summary>The name of the event class (gameeventcli.cpp).</summary>
    public const string Name = "TrafficOptimizer";

    /// <summary>CTrafficOptimizer::MIN_TRAFFIC.</summary>
    public const int MinTraffic = 100;

    /// <summary>The state id GetCurStateId returns for the idle state (StateIdle, <c>Player.StateId(MoveState.Idle)</c>).</summary>
    public const byte IdleStateId = 1;

    /// <summary>The ids of the TrafficOptimizer events the manager holds.</summary>
    readonly HashSet<int> ids = new();
    readonly uint[] traffic = new uint[7];

    /// <summary>CFieldData::m_nMapType of a field id, null when the field has no data (FindField fails). Set once.</summary>
    public Func<int, int?> MapTypeOf;
    int cachedField = int.MinValue;
    bool cachedLimited;

    /// <summary>GetTraffic(key): the value the last event set, 0 for none.</summary>
    public int Traffic(int key) => (int)traffic[key];

    /// <summary>One GameEvent message, as <see cref="LobbyMapEvents.Apply"/>: kinds 0 and 1 start an event the manager does not
    /// hold yet, kind 2 stops a held one by id, kind 3 stops the event of the id and starts the new one
    /// (GameEventManagerCli::Update, gameeventmanagercli.cpp:238).</summary>
    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
                foreach (var (id, name) in m.Names)
                    if (GameEventMessage.BodyName(name) == Name && ids.Add(id)) Start(m, id);
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                    if (ids.Remove(id)) Stop();
                break;
            case 3:
                foreach (var (id, name) in m.Names)
                {
                    if (ids.Remove(id)) Stop();
                    if (GameEventMessage.BodyName(name) == Name) { ids.Add(id); Start(m, id); }
                }
                break;
        }
    }

    void Start(GameEventMessage m, int id)
    {
        foreach (var o in m.EventContexts)
            if (o is TrafficOptimizerEvent e && e.Id == id)
            {
                for (int i = 0; i < traffic.Length; i++) traffic[i] = i < e.Values.Count ? (uint)e.Values[i] : 0;
                return;
            }
    }

    void Stop() => Array.Clear(traffic);

    /// <summary>CFieldData::FUN_140375270 (@0x140375270, fielddata.cpp:776-780): map types 4, 5, 9, 11 and 17.</summary>
    public static bool LimitedMapType(int mapType) => mapType is 4 or 5 or 9 or 11 or 17;

    /// <summary>CTrafficOptimizer::FUN_14087d630 (@0x14087d630): the field's data is found and its map type is one of
    /// <see cref="LimitedMapType"/>. Read once per field id.</summary>
    public bool LimitedField(int fieldId)
    {
        if (fieldId != cachedField)
        {
            cachedField = fieldId;
            cachedLimited = MapTypeOf?.Invoke(fieldId) is int t && LimitedMapType(t);
        }
        return cachedLimited;
    }

    static int AtLeastMin(uint traffic) => (int)Math.Min(Math.Max(traffic, (uint)MinTraffic), int.MaxValue);

    /// <summary>FUN_14087d410 (@0x14087d410, :66-84), the pc: GetTraffic(3) in a <see cref="LimitedField"/>, else GetTraffic(4),
    /// plus GetTraffic(5) while the current state is idle, else GetTraffic(6); at least MIN_TRAFFIC.</summary>
    public int PcLimit(int fieldId, byte stateId) =>
        AtLeastMin(traffic[LimitedField(fieldId) ? 3 : 4] + traffic[stateId == IdleStateId ? 5 : 6]);

    /// <summary>FUN_14087d540 (@0x14087d540, :93-102), the mount: GetTraffic(1) while idle, else GetTraffic(2); at least MIN_TRAFFIC.</summary>
    public int RideLimit(byte stateId) => AtLeastMin(traffic[stateId == IdleStateId ? 1 : 2]);

    /// <summary>FUN_14087d500 (@0x14087d500, :87-91), the guide object: GetTraffic(0); at least MIN_TRAFFIC.</summary>
    public int GuideLimit() => AtLeastMin(traffic[0]);

    /// <summary>A new login: the events of the old connection go.</summary>
    public void Clear()
    {
        ids.Clear();
        Stop();
        cachedField = int.MinValue;
    }
}
