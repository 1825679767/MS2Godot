using System.Collections.Generic;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// GameEventManagerCli's per-name count of held events (gameeventmanagercli.cpp): Add (@0x140ceb730, :211) holds an id not
/// held yet and counts its name, Remove (@0x140ceb880, :225) counts it down, Update (kind 3) replaces the held event of an
/// id; IsEnabled (@0x140cead80, :121) is a count above 0. The festival item's use reads it.
/// </summary>
public class GameEventStatesTests
{
    static GameEventMessage M(byte kind, (int, string)[] names, params int[] removed) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), removed, false) { Names = names };

    [Test]
    public void ANameIsEnabledWhileOneOfItsEventsIsHeld()
    {
        var s = new GameEventStates();
        Assert.That(s.IsEnabled("Festival"), Is.False);
        s.Apply(M(0, new[] { (41, "Festival"), (42, "Festival"), (77, "FinishPayback") }));
        s.Apply(M(1, new[] { (41, "Festival") }));
        Assert.That((s.IsEnabled("Festival"), s.IsEnabled("FinishPayback"), s.IsEnabled(null)), Is.EqualTo((true, true, false)));
        s.Apply(M(2, Array.Empty<(int, string)>(), 41));
        Assert.That(s.IsEnabled("Festival"), Is.True, "an id held twice counts once: 42 still holds it");
        s.Apply(M(2, Array.Empty<(int, string)>(), 42, 99));
        Assert.That(s.IsEnabled("Festival"), Is.False, "both removed; an unknown id changes nothing");
        s.Apply(M(3, new[] { (77, "Festival") }));
        Assert.That((s.IsEnabled("Festival"), s.IsEnabled("FinishPayback")), Is.EqualTo((true, false)), "the update replaces id 77's event");
        s.Apply(M(3, new[] { (999, "GhostEvent") }));
        Assert.That(s.IsEnabled("GhostEvent"), Is.False, "an update of an id not held holds nothing");
        s.Clear();
        Assert.That(s.IsEnabled("Festival"), Is.False);
    }

    /// <summary>CGameRule::IsGuildChampionshipOpen (gamerule.cpp:2605): GameEventGuildChampionship::OnStart (@0x1403c6a10,
    /// gameevent.cpp:3109) opens it with feature 0x110 on, its vfunc_6 (@0x1403c6a50) closes it. Add starts (gameeventmanagercli.cpp:211),
    /// Remove (:225) and Clear (:98) stop, Update (:238) stops the replaced event and starts the new one (GameEvent::vfunc_7,
    /// gameeventbase.cpp:203).</summary>
    [Test]
    public void TheGuildChampionshipEventOpensTheChampionship()
    {
        var s = new GameEventStates { GuildChampionshipFeature = () => true };
        Assert.That(s.GuildChampionshipOpen, Is.False);
        s.Apply(M(0, new[] { (5, "Festival") }));
        Assert.That(s.GuildChampionshipOpen, Is.False, "another event");
        s.Apply(M(1, new[] { (7, "GuildChampionship") }));
        Assert.That(s.GuildChampionshipOpen, Is.True, "added");
        s.Apply(M(2, Array.Empty<(int, string)>(), 7));
        Assert.That(s.GuildChampionshipOpen, Is.False, "removed");
        s.Apply(M(0, new[] { (7, "GuildChampionship") }));
        Assert.That(s.GuildChampionshipOpen, Is.True, "the bulk list adds too");
        s.Apply(M(3, new[] { (7, "Festival") }));
        Assert.That(s.GuildChampionshipOpen, Is.False, "the update replaces it with another event");
        s.Apply(M(3, new[] { (8, "GuildChampionship") }));
        Assert.That(s.GuildChampionshipOpen, Is.True, "an update starts the new event");
        s.Apply(M(3, new[] { (8, "GuildChampionship") }));
        Assert.That(s.GuildChampionshipOpen, Is.True, "the replaced one stops, the new one starts");
        s.Clear();
        Assert.That(s.GuildChampionshipOpen, Is.False, "cleared");

        var off = new GameEventStates { GuildChampionshipFeature = () => false };
        off.Apply(M(1, new[] { (7, "GuildChampionship") }));
        Assert.That((off.IsEnabled("GuildChampionship"), off.GuildChampionshipOpen), Is.EqualTo((true, false)), "feature 0x110 off: held, not open");
    }

    /// <summary>CGameRule::IsGuildVsGameOpen (m_d10, gamerule.cpp:2679): GameEventGuildVsGameOpen::OnStart (@0x1403cc250,
    /// gameevent.cpp:4629) sets it and calls CGuildManager::NotifyVsGameCanRegister (@0x1413bd4c0), its vfunc_6 (@0x1403cc280,
    /// :4637) clears it whatever other vs game event is held. The old code held the name only: never open, no notice.</summary>
    [Test]
    public void TheGuildVsGameOpenEventOpensTheRegistrationAndNotifies()
    {
        var s = new GameEventStates();
        int started = 0;
        s.GuildVsGameStarted += () => started++;
        s.Apply(M(0, new[] { (5, "Festival"), (6, "GuildChampionship") }));
        Assert.That((s.GuildVsGameOpen, started), Is.EqualTo((false, 0)), "other events");
        s.Apply(M(1, new[] { (9, "GuildVsGameOpen") }));
        Assert.That((s.GuildVsGameOpen, started), Is.EqualTo((true, 1)), "added: OnStart");
        s.Apply(M(1, new[] { (9, "GuildVsGameOpen") }));
        Assert.That(started, Is.EqualTo(1), "an id already held is not added again");
        s.Apply(M(1, new[] { (10, "GuildVsGameOpen") }));
        Assert.That(started, Is.EqualTo(2), "a second event starts too");
        s.Apply(M(2, Array.Empty<(int, string)>(), 10));
        Assert.That(s.GuildVsGameOpen, Is.False, "vfunc_6 clears the flag although 9 is still held");
        s.Apply(M(3, new[] { (9, "GuildVsGameOpen") }));
        Assert.That((s.GuildVsGameOpen, started), Is.EqualTo((true, 3)), "the update stops 9 and starts its new event");
        s.Apply(M(3, new[] { (9, "Festival") }));
        Assert.That(s.GuildVsGameOpen, Is.False, "replaced with another event");
        s.Apply(M(0, new[] { (11, "GuildVsGameOpen") }));
        Assert.That((s.GuildVsGameOpen, started), Is.EqualTo((true, 4)), "the bulk list adds and starts too");
        s.Clear();
        Assert.That((s.GuildVsGameOpen, s.GuildChampionshipOpen), Is.EqualTo((false, false)), "cleared");
    }

    /// <summary>CGameRule::IsFreeAirTaxiActive (@0x140477ea0, gamerule.cpp:975): m_3a0, the set of ids GameEventFreeAirTaxi::OnStart
    /// (@0x1403bd520, gameevent.cpp:1065) inserts and its vfunc_6 (@0x1403bd560, :1069) erases, is not empty. The air taxi call
    /// (cashcallmanager.cpp:91) then takes a visited field for free: kind 2 with no ticket. The old code read the event and kept
    /// nothing, so the taxi was never free.</summary>
    [Test]
    public void AFreeAirTaxiEventMakesTheVisitedFieldTaxiFreeWhileAnyOneRuns()
    {
        var s = new GameEventStates();
        s.Apply(M(0, new[] { (5, "Festival") }));
        Assert.That(s.FreeAirTaxiActive, Is.False, "other events");
        s.Apply(M(1, new[] { (20, "FreeAirTaxi"), (21, "freeairtaxi") }));
        Assert.That(s.FreeAirTaxiActive, Is.True, "added: OnStart, the class by its name in any case");
        s.Apply(M(2, Array.Empty<(int, string)>(), 20));
        Assert.That(s.FreeAirTaxiActive, Is.True, "erase drops only its own id: 21 still runs");
        s.Apply(M(3, new[] { (21, "Festival") }));
        Assert.That(s.FreeAirTaxiActive, Is.False, "the update stops 21's taxi event");
        s.Apply(M(3, new[] { (30, "FreeAirTaxi") }));
        Assert.That((s.FreeAirTaxiActive, s.Has(30)), Is.EqualTo((true, false)), "Update starts an id it does not hold (vfunc_7)");
        s.Clear();
        Assert.That(s.FreeAirTaxiActive, Is.False, "cleared");

        s.Apply(M(1, new[] { (40, "FreeAirTaxi") }));
        var facts = new CashCallFacts { HasPlayer = true, Visited = true, CanEnterCashCall = true, FreeAirTaxi = s.FreeAirTaxiActive };
        Assert.That((CashCall.Start(facts, out int kind, out long item), kind, item),
            Is.EqualTo((CashCall.Outcome.Call, CashCall.KindTicket, 0L)), "free: kind 2 with no ticket");
        s.Apply(M(2, Array.Empty<(int, string)>(), 40));
        facts.FreeAirTaxi = s.FreeAirTaxiActive;
        Assert.That((CashCall.Start(facts, out kind, out item), kind, item),
            Is.EqualTo((CashCall.Outcome.Call, CashCall.KindMeso, 0L)), "no event, no ticket: mesos");
    }

    /// <summary>CreateClassObject finds the event class by a case-insensitive name (classobject.cpp:24-30), so a name sent in
    /// another case still runs the class's OnStart and vfunc_6; IsEnabled keys the count by the name as sent (case-sensitive).</summary>
    [Test]
    public void ANameInAnotherCaseStillStartsItsEvent()
    {
        var s = new GameEventStates { GuildChampionshipFeature = () => true };
        int started = 0;
        s.GuildVsGameStarted += () => started++;
        s.Apply(M(1, new[] { (9, "guildvsgameopen") }));
        Assert.That((s.GuildVsGameOpen, started), Is.EqualTo((true, 1)), "OnStart in any case");
        Assert.That((s.IsEnabled("guildvsgameopen"), s.IsEnabled("GuildVsGameOpen")), Is.EqualTo((true, false)), "IsEnabled by the sent name");
        s.Apply(M(2, Array.Empty<(int, string)>(), 9));
        Assert.That(s.GuildVsGameOpen, Is.False, "vfunc_6");
        s.Apply(M(0, new[] { (12, "GUILDCHAMPIONSHIP") }));
        Assert.That(s.GuildChampionshipOpen, Is.True, "the championship in any case");
        s.Apply(M(3, new[] { (12, "guildVsGameOpen") }));
        Assert.That((s.GuildChampionshipOpen, s.GuildVsGameOpen, started), Is.EqualTo((false, true, 2)), "the update stops and starts by class");
    }

    /// <summary>CGuildManager::NotifyVsGameCanRegister (guildmanager.cpp:1459-1467): only in a guild and while the flag is set,
    /// ShowSystemNotice(GetStringCommonByKey(s_guild_vsGame_can_regist), 4, 1).</summary>
    [Test]
    public void TheVsGameNoticeNeedsAGuild()
    {
        var s = new GameEventStates();
        var book = new GuildBook { CommonByKey = k => "<" + k + ">", GuildVsGameOpen = () => s.GuildVsGameOpen };
        var notices = new List<(string, int, bool)>();
        book.Notice += (t, type, log) => notices.Add((t, type, log));
        s.GuildVsGameStarted += book.NotifyVsGameCanRegister;
        s.Apply(M(1, new[] { (9, "GuildVsGameOpen") }));
        Assert.That(notices, Is.Empty, "not in a guild");
        s.Apply(M(2, Array.Empty<(int, string)>(), 9));
        book.Apply(new GuildMessage((byte)0) { GuildId = 7 });
        book.NotifyVsGameCanRegister();
        Assert.That(notices, Is.Empty, "in a guild, the vs game closed");
        s.Apply(M(1, new[] { (9, "GuildVsGameOpen") }));
        Assert.That(notices, Is.EqualTo(new[] { ("<s_guild_vsGame_can_regist>", 4, true) }));
    }

    [Test]
    public void HasAnswersForAHeldIdNotAName()
    {
        // GameEventManagerCli::Find (the type 2 require of CAchieve::CheckRequire, achievecondition.cpp:266)
        var s = new GameEventStates();
        Assert.That(s.Has(41), Is.False);
        s.Apply(M(0, new[] { (41, "Festival") }));
        Assert.That((s.Has(41), s.Has(42)), Is.EqualTo((true, false)));
        s.Apply(M(2, Array.Empty<(int, string)>(), 41));
        Assert.That(s.Has(41), Is.False);
        s.Apply(M(0, new[] { (41, "Festival") }));
        s.Clear();
        Assert.That(s.Has(41), Is.False);
    }

    [Test]
    public void GameEventChangedNotifiesAddUpdateAndIgnoresRemoveForQuestAutoStart()
    {
        // CQuestManager::OnNotifyGameEventChanged (questmanager_2.cpp:756-762) + GameEventManagerCli (gameeventmanagercli.cpp:163, :184, :201)
        var s = new GameEventStates();
        var log = new List<(int Id, string Name, int Type)>();
        int questDirty = 0;
        s.Changed += (id, name, type) =>
        {
            log.Add((id, name, type));
            if (GameEventStates.MarksQuestAvailableDirty(type)) questDirty++;
        };

        // GameEventManagerCli::Packet0 (gameeventmanagercli.cpp:131-149) adds without posting NotifyGameEventChanged
        s.Apply(M(0, new[] { (10, "Initial") }));
        Assert.That(s.IsEnabled("Initial"), Is.True);
        Assert.That(log, Is.Empty, "Packet0 bulk list must not fire Changed");
        Assert.That(questDirty, Is.EqualTo(0));

        // GameEventManagerCli::Packet1 (gameeventmanagercli.cpp:152-164) posts NotifyGameEventChanged(id, name, 0) when Add succeeds
        s.Apply(M(1, new[] { (41, "Festival") }));       // add -> type 0 -> marks dirty
        s.Apply(M(1, new[] { (41, "Festival") }));       // duplicate id -> Add returns false -> no notify
        s.Apply(M(2, Array.Empty<(int, string)>(), 41)); // remove -> type 1 -> ignored by OnNotifyGameEventChanged
        s.Apply(M(2, Array.Empty<(int, string)>(), 99)); // unknown id -> no notify
        s.Apply(M(3, new[] { (77, "UpdateEv") }));       // update -> type 2 -> marks dirty

        Assert.That(log, Is.EqualTo(new[] { (41, "Festival", 0), (41, "Festival", 1), (77, "UpdateEv", 2) }));
        Assert.That(questDirty, Is.EqualTo(2));
        Assert.That(GameEventStates.MarksQuestAvailableDirty(0), Is.True);
        Assert.That(GameEventStates.MarksQuestAvailableDirty(1), Is.False);
        Assert.That(GameEventStates.MarksQuestAvailableDirty(2), Is.True);
    }

    [Test]
    public void AchieveClearedNotifiesNonType8GradeOrStateCompletion()
    {
        // CAchieveManager::NotifyClear (achievemanager.cpp:569, :588) -> NotifyClearAchieve -> CQuestManager::FUN_1416ca780 (questmanager_2.cpp:742)
        var normal = new AchieveData(21100001, 2, 1, 1, new Dictionary<int, int> { [1] = 1, [2] = 1 }) { MaxGrade = 2 };
        var hiddenType8 = new AchieveData(81100001, 8, 1, 1, new Dictionary<int, int> { [1] = 1 }) { MaxGrade = 1 };
        var book = new AchieveBook(new Dictionary<int, AchieveData> { [normal.Id] = normal, [hiddenType8.Id] = hiddenType8 });
        var cleared = new List<int>();
        book.Cleared += cleared.Add;

        book.Apply(new AchieveMessage.Reload());
        // Progress without grade/state change does not fire Cleared
        book.Apply(new AchieveMessage.Update(normal.Id, new AchieveProgress(2, 1, 1, 1, false, 5, new Dictionary<int, long> { [1] = 5 })));
        Assert.That(cleared, Is.Empty);
        // Advancing CurGrade fires Cleared
        book.Apply(new AchieveMessage.Update(normal.Id, new AchieveProgress(2, 1, 2, 1, false, 10, new Dictionary<int, long> { [1] = 10 })));
        // Completing to state 3 fires Cleared
        book.Apply(new AchieveMessage.Update(normal.Id, new AchieveProgress(3, 1, 2, 1, false, 20, new Dictionary<int, long> { [1] = 10, [2] = 20 })));
        // Type 8 trophy returns early before NotifyClearAchieve (achievemanager.cpp:569)
        book.Apply(new AchieveMessage.Update(hiddenType8.Id, new AchieveProgress(3, 1, 1, 1, false, 1, new Dictionary<int, long> { [1] = 1 })));

        Assert.That(cleared, Is.EqualTo(new[] { normal.Id, normal.Id }));
    }
}
