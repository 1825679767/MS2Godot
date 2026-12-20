using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The lobby map of the character select and create scenes.
/// <para>CGameRule m_lobbyMap is set by GameEventLobbyMap::OnStart (@0x14041c3a0, gameeventlobbymap.cpp:86-96), which calls
/// SetLobbyMap(m_mapId) (gamerule.cpp:1923, @0x14047b990). Its vfunc_6 (@0x14041c3d0) calls SetLobbyMap(0) when the event goes.
/// The last start or stop wins.</para>
/// <para>CSceneStateMulti::GetLobbyMap (@0x14174ff70, scenestatemulti.cpp:828) puts the birthday field (Constants BirthdayFieldID)
/// first when <see cref="IsServerTimeSameMonth"/>. EnterSelectMode (:807) and EnterCreateMode (:817) fall back to the job's
/// map when the lobby map is 0.</para>
/// </summary>
public sealed class LobbyMapEvents
{
    /// <summary>The name of the event class (gameeventlobbymap.cpp).</summary>
    public const string Name = "LobbyMap";

    /// <summary>The ids of the lobby map events the manager holds (GameEventManagerCli keeps an event by its id).</summary>
    readonly HashSet<int> ids = new();

    /// <summary>CGameRule::GetLobbyMap (@0x14047b9b0): the map of the last lobby map event started; 0 after one stops.</summary>
    public int Map { get; private set; }

    /// <summary>CSceneStateMulti m_nServerTime (+0x118), the i64 of the SyncWorld packet (OnServerTimePacket @0x14174fcc0,
    /// scenestatemulti.cpp:766); 0 until one comes.</summary>
    public long SyncTime { get; set; }

    /// <summary>CSceneStateMulti::OnGameEventChanged (@0x14174ffb0, scenestatemulti.cpp:839) for a "LobbyMap" event: the select
    /// mode enters itself again (EnterSelectMode), the create mode too (EnterCreateMode). Kinds 1, 2 and 3 notify, kind 0 does not.</summary>
    public event Action Changed;

    /// <summary>One GameEvent message. Kinds 0 and 1 start a lobby map event the manager does not hold yet. Kind 2 stops a
    /// held one by id. Kind 3 stops the event of the id, then starts the new one (GameEventManagerCli::Update, gameeventmanagercli.cpp:238).</summary>
    public void Apply(GameEventMessage m)
    {
        bool changed = false;
        switch (m.Kind)
        {
            case 0:
            case 1:
                foreach (var (id, name) in m.Names)
                    if (GameEventMessage.BodyName(name) == Name && ids.Add(id))
                    {
                        Map = MapOf(m, id);
                        changed |= m.Kind == 1;
                    }
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                    if (ids.Remove(id)) { Map = 0; changed = true; }
                break;
            case 3:
                foreach (var (id, name) in m.Names)
                {
                    if (ids.Remove(id)) { Map = 0; changed = true; }
                    if (GameEventMessage.BodyName(name) == Name)
                    {
                        ids.Add(id);
                        Map = MapOf(m, id);
                        changed = true;
                    }
                }
                break;
        }
        if (changed) Changed?.Invoke();
    }

    static int MapOf(GameEventMessage m, int id)
    {
        foreach (var o in m.EventContexts)
            if (o is LobbyMapEvent e && e.Id == id) return e.MapId;
        return 0;
    }

    /// <summary>
    /// CSceneStateMulti::IsServerTimeSameMonth (@0x14174fdb0, scenestatemulti.cpp:786): false while no SyncWorld time came. Else
    /// the month of that time equals the month of the server's time now (CMsTime::GetMonth @0x1406c4e30, through GetLocalTm).
    /// </summary>
    public bool IsServerTimeSameMonth(long serverNow) =>
        SyncTime != 0 && Ms2.Net.MsTime.LocalTm(SyncTime).Month == Ms2.Net.MsTime.LocalTm(serverNow).Month;

    /// <summary>CSceneStateMulti::GetLobbyMap (@0x14174ff70, scenestatemulti.cpp:828): the birthday field in the month of the
    /// SyncWorld time, else the lobby map event's map (0: none, the scene takes the job's map).</summary>
    public int GetLobbyMap(long serverNow, int birthdayFieldId) => IsServerTimeSameMonth(serverNow) ? birthdayFieldId : Map;

    /// <summary>A new login: the events and the time of the old connection go.</summary>
    public void Clear()
    {
        ids.Clear();
        Map = 0;
        SyncTime = 0;
    }
}
