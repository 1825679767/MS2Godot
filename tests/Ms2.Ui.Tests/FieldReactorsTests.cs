using System.Numerics;
using System.Xml.Linq;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CReactor (reactor.cpp), WorldService's reactor map and ReactorAction's checks; CGameRule's reactor context.</summary>
public class FieldReactorsTests
{
    sealed class User : IReactorUser
    {
        public bool CanReact { get; set; } = true;
        public long CharacterId { get; set; } = 77;
        public Dictionary<(int, int), int> Items = new();
        public Dictionary<int, int> Ranks = new();
        public int ItemCount(int code, int rank) => Items.GetValueOrDefault((code, rank));
        public int ItemRank(int code) => Ranks.GetValueOrDefault(code, 1);
    }

    // states: 1 plain (start/idle), 2 connect, 3 sleep, 4 reward, 5 needs 3 of item 900 (consume 2, checkCount 3),
    // 6 needs item 901 at its own rank (rank 0); reactor 10: states [1, 2, 3, 4], 20: [5, 6], 30: [1] with gameEventId 900051
    static ReactorTable Table() => new(
        XDocument.Parse(@"<ms2>
            <reactorState id='1' startAni='Opened_A' idleAni='Idle_A' kfmName='box' actionStringKey='s_open'/>
            <reactorState id='2' type='connect' idleAni='Idle_B'/>
            <reactorState id='3' type='sleep'/>
            <reactorState id='4' type='Reward' startAni='' idleAni='Idle_D'/>
            <reactorState id='5'><condItem code='900' consume='2' checkCount='3'/></reactorState>
            <reactorState id='6'><condItem code='901' rank='0' checkCount='1'/></reactorState>
        </ms2>"),
        XDocument.Parse(@"<ms2>
            <reactor id='10' reactorStateList='1,2,3,4' reactDistance='150' reactTimeMSec='0'/>
            <reactor id='20' reactorStateList='5,6' reactDistance='150'/>
            <reactor id='30' reactorStateList='1' reactDistance='150' gameEventId='900051'/>
        </ms2>"));

    static ReactorState St(int idx, params long[] players) => new(idx, 0, players, 0);
    static ReactorAdd Add(int obj, string name, int reactorId, Vector3 pos, ReactorState s) =>
        new(obj, name, reactorId, pos, Vector3.Zero, s);

    [Test]
    public void AddQueuesIdleAndFailsForUnknownDataOrState()
    {
        var f = new FieldReactors(Table());
        var r = f.Add(Add(1, "a", 10, Vector3.Zero, St(0)), out _);
        Assert.That(r.Animations, Is.EqualTo(new[] { "Idle_A" }), "FUN_140b79490 queues only the idle animation");
        Assert.That(f.Add(Add(2, "b", 99, Vector3.Zero, St(0)), out _), Is.Null, "unknown reactor id");
        Assert.That(f.Add(Add(3, "c", 10, Vector3.Zero, St(4)), out _), Is.Null, "state index past the list");
        Assert.That(f.Count, Is.EqualTo(1));
    }

    [Test]
    public void UpdateQueuesStartThenIdleSkippingEmptyAndKeepsQueueWithoutState()
    {
        var f = new FieldReactors(Table());
        var r = f.Add(Add(1, "a", 10, Vector3.Zero, St(0)), out _);
        f.Update(1, St(0, 5, 6));
        Assert.That(r.Animations, Is.EqualTo(new[] { "Opened_A", "Idle_A" }));
        Assert.That(r.Players, Is.EqualTo(new[] { 5L, 6L }));
        f.Update(1, St(3));
        Assert.That(r.Animations, Is.EqualTo(new[] { "Idle_D" }), "AddAnimation skips the empty startAni");
        f.Update(1, St(9));
        Assert.That(r.Animations, Is.EqualTo(new[] { "Idle_D" }), "no state at the index: the queue is left");
        Assert.That(r.StateIndex, Is.EqualTo(9));
        Assert.That(f.Update(2, St(0)), Is.Null);
    }

    [Test]
    public void EndOfSequencePopsOnlyTheHead()
    {
        var f = new FieldReactors(Table());
        var r = f.Add(Add(1, "a", 10, Vector3.Zero, St(0)), out _);
        f.Update(1, St(0));
        Assert.That(r.EndOfSequence("Idle_A"), Is.False);
        Assert.That(r.EndOfSequence("Opened_A"), Is.True);
        Assert.That(r.Head, Is.EqualTo("Idle_A"));
    }

    [Test]
    public void StateTypesGateTheUse()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        var r = f.Add(Add(1, "a", 10, Vector3.Zero, St(1)), out _);
        Assert.That(r.CanUse(u), Is.True, "connect: not yet in the set");
        f.Update(1, St(1, 77));
        Assert.That(r.CanUse(u), Is.False, "connect: already in the set");
        f.Update(1, St(2, 77));
        Assert.That(r.CanUse(u), Is.False, "sleep refuses everyone");
        f.Update(1, St(3));
        Assert.That(r.CanUse(u), Is.False, "reward: not in the set");
        f.Update(1, St(3, 77));
        Assert.That(r.CanUse(u), Is.True, "reward: in the set");
        u.CanReact = false;
        Assert.That(r.CanUse(u), Is.False, "FUN_140b7a5e0");
    }

    [Test]
    public void ItemConditionNeedsTheLargerCountAtItsRank()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        var r = f.Add(Add(1, "a", 20, Vector3.Zero, St(0)), out _);
        u.Items[(900, 1)] = 2;
        Assert.That(r.CanUse(u), Is.False, "max(checkCount 3, consume 2) = 3");
        u.Items[(900, 1)] = 3;
        Assert.That(r.CanUse(u), Is.True);
        f.Update(1, St(1));
        u.Items[(901, 1)] = 1;
        u.Ranks[901] = 4;
        Assert.That(r.CanUse(u), Is.False, "rank 0 = the item's own rank (4)");
        u.Items[(901, 4)] = 1;
        Assert.That(r.CanUse(u), Is.True);
    }

    [Test]
    public void NearestWalksNamesAndALaterTieWins()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        f.Add(Add(1, "b", 10, new Vector3(100, 0, 0), St(0)), out _);
        f.Add(Add(2, "a", 10, new Vector3(-100, 0, 0), St(0)), out _);
        f.Add(Add(3, "c", 10, new Vector3(0, 160, 0), St(0)), out _);
        f.Add(Add(4, "d", 10, new Vector3(0, 50, 0), St(2)), out _);
        Assert.That(f.ByName.Select(r => r.Name), Is.EqualTo(new[] { "a", "b", "c", "d" }));
        Assert.That(f.Nearest(Vector3.Zero, u).ObjectId, Is.EqualTo(1), "a and b tie: b comes later by name");
        f.Update(1, St(2));
        Assert.That(f.Nearest(Vector3.Zero, u).ObjectId, Is.EqualTo(2), "b sleeps; c is past reactDistance; d sleeps");
        f.Remove(2);
        Assert.That(f.Nearest(Vector3.Zero, u), Is.Null);
    }

    [Test]
    public void SameNameLeavesThePollButStaysAnObject()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        f.Add(Add(1, "a", 10, new Vector3(10, 0, 0), St(0)), out _);
        f.Add(Add(2, "a", 10, new Vector3(200, 0, 0), St(0)), out var replaced);
        Assert.That(replaced, Is.Null);
        Assert.That(f.Get(1), Is.Not.Null, "still found by id");
        Assert.That(f.Nearest(Vector3.Zero, u), Is.Null, "m_7c8 holds only object 2, out of reach");
        f.Remove(1);
        Assert.That(f.ByName, Is.Empty, "RemoveKey by name takes object 2 from the name map");
        Assert.That(f.Get(2), Is.Not.Null);
    }

    [Test]
    public void GameEventCheckCodes()
    {
        var t = Table();
        var plain = t.Get(10);
        var ev = t.Get(30);
        var rule = new ReactorEvent(1, 900051, 2, 0, new uint[] { 2000062 });
        Assert.That(FieldReactors.CheckGameEvent(null, rule, 2000062), Is.EqualTo(1));
        Assert.That(FieldReactors.CheckGameEvent(plain, null, 0), Is.EqualTo(0), "gameEventId 0");
        Assert.That(FieldReactors.CheckGameEvent(ev, null, 2000062), Is.EqualTo(4));
        Assert.That(FieldReactors.CheckGameEvent(ev, rule with { EventId = 5 }, 2000062), Is.EqualTo(4));
        Assert.That(FieldReactors.CheckGameEvent(ev, rule, 2000063), Is.EqualTo(5));
        Assert.That(FieldReactors.CheckGameEvent(ev, rule, 2000062), Is.EqualTo(0));
        Assert.That(FieldReactors.CheckGameEvent(ev, rule, 2000062, 2), Is.EqualTo(6));
    }

    [Test]
    public void GameEventDailyCountReadsGameEventUserValuesAndExpires()
    {
        var ev = Table().Get(30);
        var rule = new ReactorEvent(1, 900051, 2, 0, new uint[] { 2000062 });
        long now = 1000;
        var values = new GameEventUserValues(() => now);
        values.Apply(new GameEventUserValueMessage(0, 0, new[] { new GameEventVariable(0x76d, 900051, "2", now + 60) }));

        Assert.That(FieldReactors.CheckCreate(ev, rule, 2000062, ClearEnv(), values.GetInt(0, 0x76d, (int)ev.GameEventId)), Is.EqualTo(6));
        now += 61;
        Assert.That(FieldReactors.CheckCreate(ev, rule, 2000062, ClearEnv(), values.GetInt(0, 0x76d, (int)ev.GameEventId)), Is.EqualTo(0));
    }

    [Test]
    public void UseOutcomes()
    {
        var t = Table();
        var instant = t.Get(10);
        var timed = t.Get(20);
        Assert.That(FieldReactors.Use(timed, 6, 1, false), Is.EqualTo(FieldReactors.UseOutcome.FailedRewardCount));
        Assert.That(FieldReactors.Use(timed, 4, 1, false), Is.EqualTo(FieldReactors.UseOutcome.Failed));
        Assert.That(FieldReactors.Use(timed, 0, 1, false), Is.EqualTo(FieldReactors.UseOutcome.Cast));
        Assert.That(FieldReactors.Use(timed, 0, 0x3a, true), Is.EqualTo(FieldReactors.UseOutcome.RideOff));
        Assert.That(FieldReactors.Use(timed, 0, 2, false), Is.EqualTo(FieldReactors.UseOutcome.None), "state 2 may not enter 0x3d");
        Assert.That(FieldReactors.Use(instant, 0, 2, false), Is.EqualTo(FieldReactors.UseOutcome.Send));
        Assert.That(FieldReactors.Use(instant, 0, 0x10, false), Is.EqualTo(FieldReactors.UseOutcome.None));
    }

    [Test]
    public void APollThatFindsNothingKeepsTheLastPolledReactor()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        f.Add(Add(1, "a", 10, new Vector3(100, 0, 0), St(0)), out _);
        int polled = 0;
        Assert.That(f.Poll(Vector3.Zero, u, ref polled), Is.True);
        Assert.That(polled, Is.EqualTo(1));
        Assert.That(f.Poll(new Vector3(1000, 0, 0), u, ref polled), Is.False, "out of reach: the key does not apply");
        Assert.That(polled, Is.EqualTo(1), "ReactorAction::vfunc_1 sets m_nReactorId only for a found reactor");
    }

    [Test]
    public void ThePollMovesTheHighlightAndClearsItWhenNothingIsFound()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        var a = f.Add(Add(1, "a", 10, new Vector3(100, 0, 0), St(0)), out _);
        var b = f.Add(Add(2, "b", 10, new Vector3(-100, 0, 0), St(0)), out _);
        var bare = f.Add(Add(3, "c", 10, new Vector3(0, 300, 0), St(0)), out _);
        a.HasEntity = b.HasEntity = true;
        int polled = 0;
        Assert.That(f.Poll(new Vector3(50, 0, 0), u, ref polled), Is.True);
        Assert.That((a.Highlighted, b.Highlighted), Is.EqualTo((true, false)), "the found reactor gets the highlight");
        Assert.That(f.Poll(new Vector3(-50, 0, 0), u, ref polled), Is.True);
        Assert.That((a.Highlighted, b.Highlighted), Is.EqualTo((false, true)), "the last polled one loses it");
        Assert.That(f.Poll(new Vector3(1000, 0, 0), u, ref polled), Is.False);
        Assert.That(b.Highlighted, Is.False, "none found: the last polled one loses it, polled stays");
        Assert.That(polled, Is.EqualTo(2));
        Assert.That(f.Poll(new Vector3(0, 250, 0), u, ref polled), Is.True);
        Assert.That((polled, bare.Highlighted), Is.EqualTo((3, false)), "FUN_140b78b40 without the entity: nothing");
        int warm = 0;
        f.Poll(new Vector3(50, 0, 0), u, ref warm);
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                f.Poll(new Vector3(50, 0, 0), u, ref warm);
                f.Poll(new Vector3(-50, 0, 0), u, ref warm);
            }
        }), Is.LessThan(512));
    }

    [Test]
    public void ARemovedEntityClearsTheHighlight()
    {
        // CReactor's entity goes with ReactorLayer.Remove: the highlight goes with it
        var f = new FieldReactors(Table());
        var a = f.Add(Add(1, "a", 10, new Vector3(100, 0, 0), St(0)), out _);
        a.HasEntity = true;
        int polled = 0;
        Assert.That(f.Poll(Vector3.Zero, new User(), ref polled), Is.True);
        Assert.That(a.Highlighted, Is.True);
        a.HasEntity = false;
        a.ClearHighlight();
        Assert.That(a.Highlighted, Is.False);
    }

    [Test]
    public void TheHostIsToldOfAHighlightOnlyWhenItChanges()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        var a = f.Add(Add(1, "a", 10, new Vector3(100, 0, 0), St(0)), out _);
        var b = f.Add(Add(2, "b", 10, new Vector3(-100, 0, 0), St(0)), out _);
        var seen = new List<(int, bool)>();
        f.HighlightSet = (id, on) => seen.Add((id, on));
        int polled = 0;
        f.Poll(new Vector3(50, 0, 0), u, ref polled);
        Assert.That(seen, Is.Empty, "no entity yet");
        a.HasEntity = b.HasEntity = true;
        for (int i = 0; i < 3; i++) f.Poll(new Vector3(50, 0, 0), u, ref polled);
        Assert.That(seen, Is.EqualTo(new[] { (1, true) }));
        f.Poll(new Vector3(-50, 0, 0), u, ref polled);
        Assert.That(seen.Skip(1), Is.EqualTo(new[] { (1, false), (2, true) }));
        b.HasEntity = false;
        b.ClearHighlight();
        b.ClearHighlight();
        Assert.That(seen.Skip(3), Is.EqualTo(new[] { (2, false) }), "the model went: the outline goes with it");
    }

    [Test]
    public void TheCaptionIsTheReactorFormatOfTheStateActionString()
    {
        var f = new FieldReactors(Table());
        var strings = new Dictionary<string, string> { ["s_action_reactor"] = "{0} - press", ["s_open"] = "Open" };
        string Common(string k) => strings.GetValueOrDefault(k ?? "", "");
        f.Add(Add(1, "a", 10, Vector3.Zero, St(0)), out _);
        f.Add(Add(2, "b", 10, Vector3.Zero, St(1)), out _);
        Assert.That(f.Caption(1, Common), Is.EqualTo("Open - press"), "GetActionCaption(0x65e, action string)");
        Assert.That(f.Caption(2, Common), Is.EqualTo(""), "state 2 has no action string");
        Assert.That(f.Caption(0, Common), Is.EqualTo(""), "no polled reactor");
        Assert.That(f.Caption(9, Common), Is.EqualTo(""), "a polled reactor that is gone");
        f.Update(1, St(9));
        Assert.That(f.Caption(1, Common), Is.EqualTo(""), "no current state data");
    }

    [Test]
    public void AnActionCaptionWithoutTheArgumentIsCutAtTheFirstDash()
    {
        Assert.That(ActionCaption.Of("{0} - press", ""), Is.EqualTo(" "));
        Assert.That(ActionCaption.Of("Ride - here - now", ""), Is.EqualTo("Ride "));
        Assert.That(ActionCaption.Of("Ride - {0}", "x"), Is.EqualTo("Ride - x"));
        Assert.That(ActionCaption.Of("Plain", ""), Is.EqualTo("Plain"));
    }

    [Test]
    public void NearestAllocatesNothing()
    {
        var f = new FieldReactors(Table());
        var u = new User();
        for (int i = 0; i < 20; i++) f.Add(Add(i, "r" + i, 10, new Vector3(i * 10, 0, 0), St(0)), out _);
        for (int i = 0; i < 100; i++) f.Nearest(Vector3.Zero, u);
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 100000; i++) f.Nearest(Vector3.Zero, u); }), Is.LessThan(512), "100000 polls");
    }

    static GameEventMessage Msg(byte kind, params ReactorEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { ReactorEvents = e };

    [Test]
    public void RuleFollowsTheManager()
    {
        var rule = new ReactorRule();
        var a = new ReactorEvent(1, 900051, 2, 0, new uint[] { 1 });
        var b = new ReactorEvent(2, 900052, 2, 0, new uint[] { 1 });
        rule.Apply(Msg(0, a));
        Assert.That(rule.Current, Is.SameAs(a));
        rule.Apply(Msg(1, a with { MaxCount = 9 }));
        Assert.That(rule.Current, Is.SameAs(a), "an id already held is not added again");
        rule.Apply(Msg(1, b));
        Assert.That(rule.Current, Is.SameAs(b));
        rule.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 1 }, false));
        Assert.That(rule.Current, Is.Null, "vfunc_6 sets null whichever event held it");
        var a2 = a with { MaxCount = 5 };
        rule.Apply(Msg(3, a2));
        Assert.That(rule.Current, Is.SameAs(a2));
        rule.Clear();
        Assert.That(rule.Current, Is.Null);
    }

    [Test]
    public void ReactorActionComesAfterBillBoard()
    {
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, false, reactor: true), Is.EqualTo(ActionKeyTarget.Reactor));
        Assert.That(ActionKeyPoll.Pick(false, false, false, false, true, reactor: true), Is.EqualTo(ActionKeyTarget.BillBoard));
    }

    static ReactorCreateEnv ClearEnv(Vector3 pos = default) => new()
    {
        HasLocalPlayer = true,
        HasFieldData = true,
        PlayerStateId = 1,
        OnWater = false,
        SubSceneId = FieldReactors.FieldSubSceneId,
        PlayerPos = pos == default ? new Vector3(300, 300, 150) : pos,
        CubeAtCell = c => c.Z == 0 ? (true, true, 0) : (false, false, 0),
        GroundWithin = (_, _) => true,
    };

    [Test]
    public void CreateErrorKeysMatchClientNoticeStrings()
    {
        Assert.That(FieldReactors.CreateErrorKey(1), Is.EqualTo("s_reactor_failed"));
        Assert.That(FieldReactors.CreateErrorKey(2), Is.EqualTo("s_reactor_create_failed_invalid_state"));
        Assert.That(FieldReactors.CreateErrorKey(3), Is.EqualTo("s_reactor_create_failed_invalid_position"));
        Assert.That(FieldReactors.CreateErrorKey(4), Is.EqualTo("s_reactor_create_failed_game_event_inactive"));
        Assert.That(FieldReactors.CreateErrorKey(5), Is.EqualTo("s_reactor_create_failed_invalid_field"));
        Assert.That(FieldReactors.CreateErrorKey(6), Is.EqualTo("s_reactor_create_failed_daily_reward_count"));
        Assert.That(FieldReactors.CreateErrorKey(0), Is.Null);
        Assert.That(FieldReactors.CreateErrorKey(-1), Is.Null);
    }

    [Test]
    public void CanCreateReactorChecksGameEventActionAndPlacementInClientOrder()
    {
        var t = Table();
        var plain = t.Get(10);
        var ev = t.Get(30);
        var rule = new ReactorEvent(1, 900051, 2, 0, new uint[] { 2000062 });
        var notices = new List<string>();

        // no player: silent refusal (reactor.cpp:534-535)
        var noPc = ClearEnv(); noPc.HasLocalPlayer = false;
        Assert.That(FieldReactors.CanCreateReactor(plain, null, 2000062, noPc, notices.Add), Is.False);
        Assert.That(notices, Is.Empty);

        // unknown reactor data: error 1 beats action and placement errors
        var badState = ClearEnv(); badState.PlayerStateId = 2; badState.FieldDisallowsReactor = true;
        Assert.That(FieldReactors.CanCreateReactor(null, rule, 2000062, badState, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_failed"));

        // game event inactive / wrong field / daily count (4, 5, 6) beat action and placement errors
        Assert.That(FieldReactors.CanCreateReactor(ev, null, 2000062, badState, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_game_event_inactive"));
        Assert.That(FieldReactors.CanCreateReactor(ev, rule, 2000063, badState, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_field"));
        Assert.That(FieldReactors.CanCreateReactor(ev, rule, 2000062, badState, notices.Add, attendCount: 2), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_daily_reward_count"));

        // action check (FUN_140b7a5e0 -> error 2) beats placement errors
        Assert.That(FieldReactors.CanCreateReactor(ev, rule, 2000062, badState, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_state"));
        var castingSkill = ClearEnv(); castingSkill.PlayerStateId = OwnPcState.StateSkill;
        Assert.That(FieldReactors.CanCreateReactor(plain, null, 2000062, castingSkill, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_state"));
        var wet = ClearEnv(); wet.OnWater = true;
        Assert.That(FieldReactors.CanCreateReactor(plain, null, 2000062, wet, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_state"));
        var wrongScene = ClearEnv(); wrongScene.SubSceneId = 0x620001e;
        Assert.That(FieldReactors.CanCreateReactor(plain, null, 2000062, wrongScene, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_state"));

        // placement check (CheckReactorPlacement -> error 3)
        var badPos = ClearEnv(); badPos.FieldDisallowsReactor = true;
        Assert.That(FieldReactors.CanCreateReactor(plain, null, 2000062, badPos, notices.Add), Is.False);
        Assert.That(notices[^1], Is.EqualTo("s_reactor_create_failed_invalid_position"));

        // passing case emits no notice
        int before = notices.Count;
        Assert.That(FieldReactors.CanCreateReactor(ev, rule, 2000062, ClearEnv(), notices.Add), Is.True);
        Assert.That(notices.Count, Is.EqualTo(before));
    }

    [Test]
    public void CheckCreatePlacementEnforcesEveryClientCellRule()
    {
        // player at (300, 300, 150) snaps via FUN_1408a14c0 to cell (2, 2, 1), ptCenter (300, 300, 150)
        int cellKey = AutoHideZones.PcCell(new Vector3(300, 300, 150));
        Assert.That(FieldReactors.CheckCreatePlacement(ClearEnv()), Is.EqualTo(0));

        var noField = ClearEnv(); noField.HasFieldData = false;
        Assert.That(FieldReactors.CheckCreatePlacement(noField), Is.EqualTo(1));

        // interact object < 230 refuses, >= 230 passes
        var nearInteract = ClearEnv(); nearInteract.InteractPositions = new[] { new Vector3(529, 300, 150) };
        Assert.That(FieldReactors.CheckCreatePlacement(nearInteract), Is.EqualTo(1));
        nearInteract.InteractPositions = new[] { new Vector3(530, 300, 150) };
        Assert.That(FieldReactors.CheckCreatePlacement(nearInteract), Is.EqualTo(0));

        // existing Reactor_{cellKey} refuses
        var sameReactor = ClearEnv(); sameReactor.HasReactorNamed = n => n == $"Reactor_{cellKey}";
        Assert.That(FieldReactors.CheckCreatePlacement(sameReactor), Is.EqualTo(1));

        // portal at cell center refuses
        var portal = ClearEnv(); portal.HasPortalAt = pt => pt == new Vector3(300, 300, 150);
        Assert.That(FieldReactors.CheckCreatePlacement(portal), Is.EqualTo(1));

        // friendly NPC snapped cell center < 230 refuses (cell (3, 2, 1) -> (450, 300, 150), dist 150 < 230)
        var nearNpc = ClearEnv(); nearNpc.FriendlyNpcPositions = new[] { new Vector3(440, 300, 150) };
        Assert.That(FieldReactors.CheckCreatePlacement(nearNpc), Is.EqualTo(1));
        // cell (4, 2, 1) -> (600, 300, 150), dist 300 >= 230 passes
        nearNpc.FriendlyNpcPositions = new[] { new Vector3(600, 300, 150) };
        Assert.That(FieldReactors.CheckCreatePlacement(nearNpc), Is.EqualTo(0));

        // cube occupying player cell (2, 2, 1) refuses
        var occupied = ClearEnv(); occupied.CubeAtCell = c => c.Z <= 1 ? (true, true, 0) : (false, false, 0);
        Assert.That(FieldReactors.CheckCreatePlacement(occupied), Is.EqualTo(1));

        // missing or non-solid ground cube below (2, 2, 0) refuses
        var noGround = ClearEnv(); noGround.CubeAtCell = _ => (false, false, 0);
        Assert.That(FieldReactors.CheckCreatePlacement(noGround), Is.EqualTo(1));
        var softGround = ClearEnv(); softGround.CubeAtCell = c => c.Z == 0 ? (true, false, 0) : (false, false, 0);
        Assert.That(FieldReactors.CheckCreatePlacement(softGround), Is.EqualTo(1));

        // salable plot cube in 3x3 at z-1 refuses
        var salable = ClearEnv();
        salable.CubeAtCell = c => c == (3, 1, 0) ? (true, true, 7) : c.Z == 0 ? (true, true, 0) : (false, false, 0);
        Assert.That(FieldReactors.CheckCreatePlacement(salable), Is.EqualTo(1));

        // each of the 5 ground-distance samples (center + 4 cardinal +/-75 at z+10, max 50) must hit
        var sampled = new List<(Vector3 Pt, float Len)>();
        var probe = ClearEnv();
        probe.GroundWithin = (pt, len) => { sampled.Add((pt, len)); return true; };
        Assert.That(FieldReactors.CheckCreatePlacement(probe), Is.EqualTo(0));
        Assert.That(sampled, Is.EqualTo(new[]
        {
            (new Vector3(300, 300, 160), 50f),
            (new Vector3(375, 300, 160), 50f),
            (new Vector3(225, 300, 160), 50f),
            (new Vector3(300, 375, 160), 50f),
            (new Vector3(300, 225, 160), 50f),
        }));
        var missEdge = ClearEnv();
        missEdge.GroundWithin = (pt, _) => pt.Y >= 250f;
        Assert.That(FieldReactors.CheckCreatePlacement(missEdge), Is.EqualTo(1));

        // restricted entity within 230 refuses
        var restricted = ClearEnv(); restricted.RestrictedEntityPositions = new[] { new Vector3(300, 520, 150) };
        Assert.That(FieldReactors.CheckCreatePlacement(restricted), Is.EqualTo(1));

        // negative coordinates use FUN_1408a14c0 rounding (x = -80 rounds to cell -1 -> center -150)
        var negPos = new Vector3(-80, 0, 150);
        int negKey = AutoHideZones.PcCell(negPos);
        var neg = ClearEnv(negPos);
        neg.HasReactorNamed = n => n == $"Reactor_{negKey}";
        Assert.That(FieldReactors.CheckCreatePlacement(neg), Is.EqualTo(1));
    }

    [Test]
    public void CanPlayerReactMatchesFun140b7a5e0()
    {
        // FUN_140b7a5e0 (reactor.cpp:585-596): state == 1, not on water (FUN_141675ed0 == 0), sub-scene == 0x620001d
        Assert.That(FieldReactors.CanPlayerReact(1, onWater: false, SubSceneId.Field), Is.True);
        Assert.That(FieldReactors.CanPlayerReact(2, onWater: false, SubSceneId.Field), Is.False);
        Assert.That(FieldReactors.CanPlayerReact(1, onWater: true, SubSceneId.Field), Is.False);
        Assert.That(FieldReactors.CanPlayerReact(1, onWater: false, SubSceneId.BeautyShop), Is.False);
        Assert.That(FieldReactors.CanPlayerReact(1, onWater: false, 0), Is.False);
    }
}
