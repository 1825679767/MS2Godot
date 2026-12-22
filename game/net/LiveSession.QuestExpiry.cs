using Godot;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2Godot.Net;

/// <summary>
/// CQuestManager::FUN_1416d3010 (@0x1416d3010, questmanager_2.cpp:2157-2182), the first call of UpdateQuests' one second part (:676-677):
/// the client reports the started quests whose time ran out (the Maple2 server has no timer of its own for them, it waits for this report;
/// <see cref="LiveQuestState.TakeExpired"/>, each once), and the server's mode 7 answer shows the notice and takes them out of the log and
/// the tracker (<see cref="QuestBook.Expired"/>).
/// </summary>
public partial class LiveSession
{
    double questExpiryWait;
    LiveQuestState questExpiryState;
    (ClientSession Session, QuestTable Table) questExpiryKey;

    /// <summary>UpdateQuests runs in the MyPC's update (mypc.cpp:2977), and the report needs the game scene (scene 0x620000c, :2159): the
    /// own pc in a field.</summary>
    void TickQuestExpiry(double delta)
    {
        if ((questExpiryWait += delta) < 1) return;   // m_counter198.Check(1000)
        questExpiryWait = 0;
        if (selfObject < 0 || FieldId is not int || Quests.All.Count == 0) return;
        System.Collections.Generic.List<int> ids;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var key = (GameSession, Ms2Godot.World.NpcTalk.ClientQuests(packs));
            if (questExpiryState == null || key != questExpiryKey) questExpiryState = QuestStartState(packs, (questExpiryKey = key).Table);
            ids = questExpiryState.TakeExpired();
        }
        catch (System.Exception e)
        {
            questExpiryWait = double.NegativeInfinity;   // no quest data: it stays missing for this session
            GD.PushWarning($"live: quest expiry report off ({e.Message})");
            return;
        }
        if (ids == null) return;
        Send(new QuestExpiredRequest(ids));
        GD.Print($"live: quest expiry sent {string.Join(" ", ids)}");
    }
}
