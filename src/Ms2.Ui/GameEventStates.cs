using System;
using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// GameEventManagerCli's held events by id and m_states, the count of held events per type name (gameeventmanagercli.cpp): Add
/// (@0x140ceb730, :211) holds an id not held yet and counts its name up, Remove (@0x140ceb880, :225) counts it down; kinds 0 and 1
/// add, 2 removes the ids it lists, 3 replaces the held event of the id (Update). <see cref="IsEnabled"/> is
/// GameEventManagerCli::IsEnabled (@0x140cead80, :121): a name with a count above 0.
/// </summary>
public sealed class GameEventStates
{
    readonly Dictionary<int, string> held = new();
    readonly Dictionary<string, int> counts = new();
    /// <summary>The ids whose event in m_events is a GameEventGuildChampionship (Update keeps an id it has not held too).</summary>
    readonly HashSet<int> championships = new();
    /// <summary>The ids whose event in m_events is a GameEventGuildVsGameOpen.</summary>
    readonly HashSet<int> vsGames = new();
    /// <summary>CGameRule m_3a0: the ids of the started GameEventFreeAirTaxi events.</summary>
    readonly HashSet<int> freeAirTaxis = new();

    /// <summary>The event name of GameEventGuildChampionship (gameevent.cpp:3084, GameEventManagerCli::Create drops the prefix).</summary>
    public const string GuildChampionshipName = "GuildChampionship";
    /// <summary>The feature GameEventGuildChampionship::OnStart tests (IsFeatureEnabled(0x110), gameevent.cpp:3111).</summary>
    public const int GuildChampionshipFeatureId = 0x110;

    /// <summary>CGameRule::IsGuildChampionshipOpen (m_9d0, gamerule.cpp:2605-2622): GameEventGuildChampionship::OnStart
    /// (@0x1403c6a10, gameevent.cpp:3109) sets it when <see cref="GuildChampionshipFeature"/> is on, its vfunc_6 (@0x1403c6a50,
    /// :3118) clears it: Add starts the event (gameeventmanagercli.cpp:211), Remove and Clear stop it (:225, :98), Update
    /// stops the event it replaces and starts the new one (GameEvent::vfunc_7, gameeventbase.cpp:203). The guild manager's
    /// attendance notices and the guild dialog's championship tab read it.</summary>
    public bool GuildChampionshipOpen { get; private set; }
    /// <summary>IsFeatureEnabled(0x110): off until the session sets it.</summary>
    public Func<bool> GuildChampionshipFeature = () => false;

    /// <summary>The event name of GameEventGuildVsGameOpen (gameevent.cpp:4606-4640; it reads only the base id).</summary>
    public const string GuildVsGameOpenName = "GuildVsGameOpen";
    /// <summary>CGameRule::IsGuildVsGameOpen (m_d10, @0x14047eca0, gamerule.cpp:2679): GameEventGuildVsGameOpen::OnStart
    /// (@0x1403cc250, gameevent.cpp:4629) sets it with SetGuildVsGameOpen(true) (@0x14047ec80), its vfunc_6 (@0x1403cc280, :4637)
    /// clears it, whatever other such event is still held. Add, Remove, Clear and Update start and stop it as they do the
    /// championship.</summary>
    public bool GuildVsGameOpen { get; private set; }
    /// <summary>GameEventGuildVsGameOpen::OnStart's second call, after the flag is set: CGuildManager::NotifyVsGameCanRegister
    /// (@0x1413bd4c0, guildmanager.cpp:1459).</summary>
    public event Action GuildVsGameStarted;

    /// <summary>The event name of GameEventFreeAirTaxi (gameevent.cpp:1041; it reads only the base id, :1060).</summary>
    public const string FreeAirTaxiName = "FreeAirTaxi";
    /// <summary>CGameRule::IsFreeAirTaxiActive (@0x140477ea0, gamerule.cpp:975): m_3a0 is not empty. GameEventFreeAirTaxi::OnStart
    /// (@0x1403bd520, gameevent.cpp:1065) inserts its id (AddFreeAirTaxiEvent @0x140477dc0, gamerule.cpp:959), its vfunc_6
    /// (@0x1403bd560, :1069) erases it (RemoveFreeAirTaxiEvent @0x140477e30, :967), so the taxi stays free while any one runs.
    /// Add, Remove, Clear and Update start and stop it as they do the championship. The air taxi call
    /// (CCashCallManager::FUN_140b030b0, cashcallmanager.cpp:91) and the world map's TakeCashTaxi box
    /// (uiworldmapdialog.cpp:2484) read it.</summary>
    public bool FreeAirTaxiActive => freeAirTaxis.Count > 0;

    /// <summary>GameEventManagerCli::Find (gameeventmanagercli.cpp): whether the event of this id is held (CAchieve::CheckRequire
    /// type 2, achievecondition.cpp:266-285).</summary>
    public bool Has(int id) => held.ContainsKey(id);

    /// <summary>NotifyGameEventChanged (gameeventmanagercli.cpp:163, :184, :201): (eventId, typeName, changeType) where
    /// changeType is 0 added, 1 removed, 2 updated.</summary>
    public event Action<int, string, int> Changed;

    /// <summary>CQuestManager::OnNotifyGameEventChanged (@0x1416ca7c0, questmanager_2.cpp:756-762): sets m_availableDirty
    /// for add (0) and update (2), ignoring remove (1).</summary>
    public static bool MarksQuestAvailableDirty(int changeType) => changeType != 1;

    public bool IsEnabled(string name) => name != null && counts.TryGetValue(name, out int n) && n > 0;

    /// <summary>GameEventManagerCli::Clear (@0x140ceac00): every event's vfunc_6 runs, so a championship stops.</summary>
    public void Clear()
    {
        if (championships.Count > 0) GuildChampionshipOpen = false;
        championships.Clear();
        if (vsGames.Count > 0) GuildVsGameOpen = false;
        vsGames.Clear();
        freeAirTaxis.Clear();
        held.Clear();
        counts.Clear();
    }

    public void Apply(GameEventMessage m)
    {
        switch (m.Kind)
        {
            case 0:
            case 1:
                // GameEventManagerCli::Packet0 (gameeventmanagercli.cpp:131-149) adds without notifying;
                // Packet1 (:152-164) posts NotifyGameEventChanged(id, strName, 0) when Add returns true.
                foreach (var (id, name) in m.Names)
                    if (held.TryAdd(id, name))
                    {
                        // Add: OnStart, then SetAt (gameeventmanagercli.cpp:211); the class comes from the name in any case (BodyName)
                        string body = GameEventMessage.BodyName(name);
                        if (body == GuildChampionshipName && !championships.Contains(id)) Start(id);
                        if (body == GuildVsGameOpenName && !vsGames.Contains(id)) StartVsGame(id);
                        if (body == FreeAirTaxiName) freeAirTaxis.Add(id);
                        counts[name] = counts.GetValueOrDefault(name) + 1;
                        if (m.Kind == 1) Changed?.Invoke(id, name, 0);
                    }
                break;
            case 2:
                foreach (int id in m.RemovedIds)
                {
                    if (championships.Remove(id)) GuildChampionshipOpen = false;   // Remove: vfunc_6 (gameeventmanagercli.cpp:228)
                    if (vsGames.Remove(id)) GuildVsGameOpen = false;
                    freeAirTaxis.Remove(id);
                    if (Remove(id, out var name)) Changed?.Invoke(id, name, 1);
                }
                break;
            case 3:
                foreach (var (id, name) in m.Names)
                {
                    // Update (@0x140ceba50, :238): the event of the id it replaces stops, then the new one starts (vfunc_7)
                    if (championships.Remove(id)) GuildChampionshipOpen = false;
                    if (vsGames.Remove(id)) GuildVsGameOpen = false;
                    freeAirTaxis.Remove(id);
                    string body = GameEventMessage.BodyName(name);
                    if (body == GuildChampionshipName) Start(id);
                    if (body == GuildVsGameOpenName) StartVsGame(id);
                    if (body == FreeAirTaxiName) freeAirTaxis.Add(id);
                    if (held.ContainsKey(id))      // Update replaces a held event; an id not held stays unheld (gameeventmanagercli.cpp:238)
                    {
                        Remove(id, out _);
                        held[id] = name;
                        counts[name] = counts.GetValueOrDefault(name) + 1;
                    }
                    Changed?.Invoke(id, name, 2);  // gameeventmanagercli.cpp:201 posts type 2 after Update(gameEvent)
                }
                break;
        }
    }

    /// <summary>GameEventGuildChampionship::OnStart: opens only with the feature on.</summary>
    void Start(int id)
    {
        championships.Add(id);
        if (GuildChampionshipFeature()) GuildChampionshipOpen = true;
    }

    /// <summary>GameEventGuildVsGameOpen::OnStart: the flag, then the guild manager's notice.</summary>
    void StartVsGame(int id)
    {
        vsGames.Add(id);
        GuildVsGameOpen = true;
        GuildVsGameStarted?.Invoke();
    }

    bool Remove(int id, out string name)
    {
        if (!held.Remove(id, out name)) return false;
        counts[name] = counts.GetValueOrDefault(name) - 1;
        return true;
    }
}
