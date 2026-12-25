using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The timed event reward list (uidteventdialog, UIDTEventDialog 0x4f01, uidteventdialog.cpp): <see cref="DtEventBoard"/> over the held DTReward
/// events and the user values 0x2be / 0x2bd / 700, and the movie of <see cref="DtEventDialogController"/> on the restored data (MS2_DATA) and the
/// GMS2 data (MS2_GMS2_DATA). Neither data set has a DTReward event row, so the events are injected. The board and the controller are new, so
/// these do not compile on the old code.
/// </summary>
[DataFixture]
public class DtEventTests
{
    const long Begin = 1_700_000_000;
    const long Day = 86_400;
    const uint Potion = 20000004;

    static DtRewardStep Step(uint seconds, uint count = 2, uint item = Potion, uint rank = 1) => new(0, seconds, 0, item, count, rank, 0, 0, 0);

    static DtRewardEvent Event(int id = 12, int level = 20, bool last = false, params DtRewardStep[] steps) =>
        new(id, steps.Length > 0 ? steps : new[] { Step(100), Step(200, 5) }, true, level, false, last);

    sealed class Rig
    {
        public List<DtRewardEvent> Held = new();
        public long Now = Begin + 12 * 3600;
        public int Level = 25;
        public GameEventUserValues Values;
        public DtEventBoard Board;
        public Rig(params DtRewardEvent[] events)
        {
            Held.AddRange(events);
            Values = new GameEventUserValues(() => Now);
            Board = new DtEventBoard { Events = () => Held, Values = Values, ServerNow = () => Now, Level = () => Level };
        }
        public void Set(int type, int id, string v, int list = 0) =>
            Values.Apply(new GameEventUserValueMessage(1, (byte)list, new[] { new GameEventVariable(type, id, v, Begin + 1000 * Day) }));
    }

    [Test]
    public void AnEventIsRewardedOnceTheLevelIsReached()
    {
        var r = new Rig(Event(level: 20), Event(id: 13, level: 40));
        Assert.That(r.Board.HasReward(19), Is.False);
        Assert.That(r.Board.HasReward(20), Is.True);
        r.Held.Clear();
        Assert.That(r.Board.HasReward(99), Is.False, "no events");
    }

    [Test]
    public void TheElapsedSecondsAddTheTimeSinceTheStartAreCappedAtTheStepAndTheGaugeIsPercent()
    {
        var e = Event(steps: new[] { Step(200) });
        var r = new Rig(e);
        // nothing set: the start is now, no seconds done
        var p = r.Board.ProgressOf(e, e.Rewards[0], 10);
        Assert.That((p.Start, p.Elapsed, p.Remain, p.Gauge, p.Vibrate), Is.EqualTo((r.Now, 0u, 200u, 0, false)));
        // 50 seconds done before, started 100 seconds ago: 150 of 200
        r.Set(DtEventBoard.ElapsedType, e.Id, "50");
        r.Set(DtEventBoard.StartType, e.Id, (r.Now - 100).ToString());
        p = r.Board.ProgressOf(e, e.Rewards[0], 10);
        Assert.That((p.Elapsed, p.Remain, p.Gauge, p.Vibrate), Is.EqualTo((150u, 50u, 75, false)));
        // 195 of 200: five seconds left, vibrating at the new item's limit 10 but not at the update's limit 1
        r.Set(DtEventBoard.StartType, e.Id, (r.Now - 145).ToString());
        Assert.That(r.Board.ProgressOf(e, e.Rewards[0], DtEventBoard.NewVibrateLimit).Vibrate, Is.True);
        Assert.That(r.Board.ProgressOf(e, e.Rewards[0], DtEventBoard.UpdateVibrateLimit).Vibrate, Is.False);
        // far past the step: capped, nothing left, full gauge
        r.Set(DtEventBoard.StartType, e.Id, (r.Now - 100000).ToString());
        p = r.Board.ProgressOf(e, e.Rewards[0], 1);
        Assert.That((p.Elapsed, p.Remain, p.Gauge, p.Vibrate), Is.EqualTo((200u, 0u, 100, true)));
        // a start in the future wraps the unsigned add and is capped too
        r.Set(DtEventBoard.StartType, e.Id, (r.Now + 500).ToString());
        Assert.That(r.Board.ProgressOf(e, e.Rewards[0], 1).Elapsed, Is.EqualTo(200u));
    }

    [Test]
    public void TheLastFlagReadsTheSecondValueListAndTheStepIsTheValue()
    {
        var a = Event(id: 5);
        var b = Event(id: 6, last: true);
        var r = new Rig(a, b);
        r.Set(DtEventBoard.StepType, 5, "1", list: 0);
        r.Set(DtEventBoard.StepType, 6, "1", list: 0);
        Assert.That(r.Board.StepOf(a), Is.EqualTo(1u));
        Assert.That(r.Board.StepOf(b), Is.EqualTo(0u), "the second list holds nothing for it");
        r.Set(DtEventBoard.StepType, 6, "1", list: 1);
        Assert.That(r.Board.StepOf(b), Is.EqualTo(1u));
    }

    [Test]
    public void TheTimeSpanIsHoursOfTheDayMinutesAndSeconds()
    {
        Assert.That(DtEventBoard.FormatTimeSpan(0), Is.EqualTo("00:00:00"));
        Assert.That(DtEventBoard.FormatTimeSpan(3661), Is.EqualTo("01:01:01"));
        Assert.That(DtEventBoard.FormatTimeSpan(86399), Is.EqualTo("23:59:59"));
        Assert.That(DtEventBoard.FormatTimeSpan(86400 + 5), Is.EqualTo("00:00:05"), "the hours are the part of the day");
    }

    [Test]
    public void ADayIsEarlierOnlyOnAnotherCalendarDay()
    {
        Assert.That(DtEventBoard.IsEarlierDay(Begin, Begin), Is.False);
        Assert.That(DtEventBoard.IsEarlierDay(Begin, Begin + 2 * Day), Is.True);
        Assert.That(DtEventBoard.IsEarlierDay(Begin + 2 * Day, Begin), Is.False);
    }

    [Test]
    [NonParallelizable]   // sets the process-wide CMsTime zone
    public void TheDayIsTheServersZoneDay()
    {
        const long KstMidnight = 1_699_974_000;                          // 2023-11-15 00:00 KST, 2023-11-14 15:00 UTC
        var zone = Ms2.Net.MsTime.Save();
        try
        {
            Ms2.Net.MsTime.SetTimeZone(-32400, 0);
            Assert.That(DtEventBoard.IsEarlierDay(KstMidnight - 1800, KstMidnight + 1800), Is.True, "23:30 and 00:30 KST");
            Assert.That(DtEventBoard.IsEarlierDay(KstMidnight + 1800, KstMidnight + 7200), Is.False);
            Ms2.Net.MsTime.SetTimeZone(0, 0);
            Assert.That(DtEventBoard.IsEarlierDay(KstMidnight - 1800, KstMidnight + 1800), Is.False, "14:30 and 15:30 UTC");
        }
        finally { Ms2.Net.MsTime.Restore(zone); }
    }

    // ---- the movie ----

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();
    static (PackSet, MovieSource) SetData()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Opened
    {
        public DtEventDialogController C; public UiHost Host; public Runtime Rt; public Player P; public UiModel Model;
    }

    /// <summary>Loads the dialog on the data set; both data sets have the movie.</summary>
    static Opened Open(string set, Rig r)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new DtEventDialogController(r.Board);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return new Opened { C = c, Host = host, Rt = rt, P = p, Model = model };
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AWaitingEventIsActivatedWhenTheLevelIsReachedAndTheStepsRunOut(string set)
    {
        var r = new Rig(Event(level: 20)) { Level = 5 };
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uidteventdialog"));
        Assert.That((c.ActiveCount, c.PendingCount, c.WaitingCount), Is.EqualTo((0, 0, 1)), "below the event's level: waiting");
        long ms = 1000;
        c.Tick(ms);
        Assert.That(c.WaitingCount, Is.EqualTo(1));
        // level reached: the next second's tick adds it (a tick inside the second is skipped)
        r.Level = 20;
        c.Tick(ms += 500);
        Assert.That(c.WaitingCount, Is.EqualTo(1));
        c.Tick(ms += 600);
        Assert.That((c.ActiveCount, c.PendingCount, c.WaitingCount), Is.EqualTo((1, 0, 0)));
        Assert.That(c.Binds, Has.Count.EqualTo(1), "step 0's item is bound");
        Assert.That(o.Model.ItemSlots.ContainsKey(c.Binds[0]), Is.True);
        // the next step: a new slot, still active
        r.Set(DtEventBoard.StepType, 12, "1");
        c.Tick(ms += 1000);
        Assert.That((c.ActiveCount, c.PendingCount), Is.EqualTo((1, 0)));
        Assert.That(c.Binds, Has.Count.EqualTo(2));
        // past the last step: removed from the movie, pending
        r.Set(DtEventBoard.StepType, 12, "2");
        c.Tick(ms += 1000);
        Assert.That((c.ActiveCount, c.PendingCount), Is.EqualTo((0, 1)));
        Assert.That(c.IsPending(12), Is.True);
        // a later day with the step back to the first: the pending item is added again
        r.Set(DtEventBoard.StepType, 12, "0");
        r.Now += 2 * Day;
        c.Tick(ms += 1000);
        Assert.That((c.ActiveCount, c.PendingCount), Is.EqualTo((1, 0)));
        // closing destroys the binders
        var binds = c.Binds.ToArray();
        c.Close();
        Assert.That(c.Binds, Is.Empty);
        foreach (var b in binds) Assert.That(o.Model.ItemSlots.ContainsKey(b), Is.False);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheTooltipIsTheItemOfTheEventsCurrentStep(string set)
    {
        var r = new Rig(Event(level: 1));
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.ActiveCount, Is.EqualTo(1));
        Assert.That(c.GetTooltip(new object[] { 12u }), Is.Not.Null, "the active event has an item tooltip");
        Assert.That(c.GetTooltip(new object[] { 99u }), Is.Null, "an unknown event has none");
        Assert.That(c.GetTooltip(Array.Empty<object>()), Is.Null);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnEventStartedWhileOpenIsAddedAndAnEndedOneRemoved(string set)
    {
        var r = new Rig(Event(level: 1));
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.ActiveCount, Is.EqualTo(1));
        var later = Event(id: 13, level: 1);
        r.Held.Add(later);
        c.OnEventStarted(later);                                   // OnStart: CreateRewardItem on the open dialog
        Assert.That(c.IsActive(13), Is.True, "the started event is on the open list");
        Assert.That(c.ActiveCount, Is.EqualTo(2));
        r.Held.Remove(later);
        c.RemoveEvent(13);                                         // vfunc_6: RemoveEvent(GetID())
        Assert.That(c.IsActive(13), Is.False);
        Assert.That(c.ActiveCount, Is.EqualTo(1));
        c.CloseAtOnce();
        c.OnEventStarted(later);
        Assert.That(c.IsActive(13), Is.False, "a closed dialog adds nothing: its next load reads the board");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutALocalPlayerNothingIsAdded(string set)
    {
        var r = new Rig(Event(level: 1));
        var (packs, src) = SetData();
        var o = Open(set, r);
        // the controller's maps were filled on load with a local player; a fresh load without one keeps all three empty
        var c2 = new DtEventDialogController(r.Board);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = false };
        var (rt, p) = src.Open(c2.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c2, model);
        host.Load();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That((c2.ActiveCount, c2.PendingCount, c2.WaitingCount), Is.EqualTo((0, 0, 0)));
    }
}
