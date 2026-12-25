using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The attendance countdown popup (uidtattendpopup, UIDTAttendPopup @0x140c032b0, uidtattendpopup.cpp): the entries it keeps, when it
/// shows, its countdown and request gate, its click, and its movie on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA).
/// The popup is new (it had no state or controller), so these do not compile on the old code.
/// </summary>
[DataFixture]
public class DtAttendPopupTests
{
    const long Now = 1_700_000_000;
    const int Potion = 20000004;

    sealed class Rig
    {
        public AttendEvents Attend = new();
        public GameEventUserValues Values;
        public AttendGiftState Dialog;
        public DtAttendPopupState Popup;
        public long Time = Now, Sync;
        public bool Open;
        public int Opens, Closes, Refreshes, AttendOpens;
        public readonly List<byte[]> Sent = new();
        public readonly List<uint> Times = new();
    }

    static AttendGiftEvent Event(int id, int popup = 600, byte kind = 0, int valueId = 0, int gifts = 5) =>
        new(id, Now - 1000, Now + 100000, "n" + id, "", false, true, popup, kind, valueId, 0, 0, 0, 0,
            Enumerable.Range(0, gifts).Select(i => new GuildStorageItem(Potion, 1, 1 + i, false, false, false, false)).ToArray());

    static GameEventMessage Msg(byte kind, params AttendGiftEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { AttendGiftEvents = e };
    static GameEventMessage Removed(params int[] ids) => new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    static Rig Make(Action<Rig> before = null)
    {
        var r = new Rig();
        r.Values = new GameEventUserValues(() => r.Time);
        before?.Invoke(r);
        r.Dialog = new AttendGiftState(r.Attend, r.Values, () => r.Time);
        r.Popup = new DtAttendPopupState(r.Attend, r.Dialog, r.Values, () => r.Time)
        {
            SyncTime = () => r.Sync,
            IsOpen = () => r.Open,
            Open = () => { r.Open = true; r.Opens++; },
            Close = () => { r.Open = false; r.Closes++; },
            Refresh = () => r.Refreshes++,
            SetTime = s => r.Times.Add(s),
            OpenAttendDialog = () => r.AttendOpens++,
            Send = p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); w.WriteShort((short)(int)p.Op); p.Write(w); r.Sent.Add(w.ToArray()); },
        };
        return r;
    }

    static void Value(Rig r, int type, int id, long value) =>
        r.Values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(type, id, value.ToString(), r.Time + 100000) }));

    [Test]
    public void OnlyAnActiveEventWithAPopupLimitIsKeptAndItOpensThePopup()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, popup: 0), Event(2, popup: 600), Event(3, popup: 300, kind: 1, valueId: 7)));
        Assert.That(r.Popup.Entries.Select(e => e.Id), Is.EqualTo(new[] { 2 }), "no popup limit: not told; kind 1 with its flag unset: inactive");
        Assert.That(r.Opens, Is.EqualTo(1));
        Assert.That(r.Open, Is.True);
    }

    [Test]
    public void TheCurrentEntryIsTheLowestIdAndAnEndedEventLeavesIt()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(5), Event(3)));
        Assert.That(r.Popup.Current.Id, Is.EqualTo(3));
        r.Attend.Apply(Removed(3));
        Assert.That(r.Popup.Current.Id, Is.EqualTo(5));
        Assert.That(r.Open, Is.True, "the other entry still shows");
        r.Attend.Apply(Removed(5));
        Assert.That(r.Popup.Current, Is.Null);
        Assert.That(r.Open, Is.False, "no entry: closed");
        Assert.That(r.Closes, Is.EqualTo(1));
    }

    [Test]
    public void ItDoesNotShowOnceAllDaysAreAttendedOrTodayIsCheckedIn()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, gifts: 3)));
        Assert.That(r.Popup.CanShow(), Is.True);
        Value(r, 0x66, 1, 2);
        Assert.That(r.Popup.CanShow(), Is.True, "2 of 3 attended");
        Value(r, 0x66, 1, 3);
        Assert.That(r.Popup.CanShow(), Is.False, "all attended");
        Assert.That(r.Open, Is.False, "the attended-days value (0x66) re-reads the visibility");
        Value(r, 0x66, 1, 1);
        Assert.That(r.Open, Is.True);
        Value(r, 0x65, 1, Now);
        Assert.That(r.Popup.CanShow(), Is.False, "checked in today");
        r.Popup.RefreshVisibility();
        Assert.That(r.Open, Is.False);
    }

    [Test]
    public void TheNextGiftIsTheOneOfTheNextDay()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, gifts: 4)));
        Assert.That(r.Popup.NextGift()?.Count, Is.EqualTo(1));
        Value(r, 0x66, 1, 2);
        Assert.That(r.Popup.NextGift()?.Count, Is.EqualTo(3), "day 3 (index 2)");
        Value(r, 0x66, 1, 4);
        Assert.That(r.Popup.NextGift(), Is.Null, "past the gifts");
    }

    [Test]
    public void TheRemainingSecondsAreTheLimitLessTheCountedSecondsAndTheTimeSinceTheSync()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, popup: 600)));
        var e = r.Popup.Current;
        Assert.That(r.Popup.Remaining(e), Is.EqualTo(600u), "nothing counted, no sync");
        Value(r, 0x6a, 1, 100);
        Assert.That(r.Popup.Remaining(e), Is.EqualTo(500u));
        r.Sync = Now - 30;
        Assert.That(r.Popup.SinceSync(), Is.EqualTo(30));
        Assert.That(r.Popup.Remaining(e), Is.EqualTo(470u), "the 30 s since the sync count too");
        r.Sync = Now - 3 * 86400;
        Assert.That(r.Popup.SinceSync(), Is.EqualTo(0), "the sync's day is over");
        Value(r, 0x6a, 1, 900);
        Assert.That(r.Popup.Remaining(e), Is.EqualTo(0u), "used up");
    }

    [Test]
    public void TheTickRunsEverySecondShowsTheCountdownAndAsksForTheCheckInWhenTheTimeIsUp()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, popup: 600)));
        r.Popup.Tick(1000);
        Assert.That(r.Times, Has.Count.EqualTo(1), "the first call is due");
        Assert.That(r.Times[0], Is.EqualTo(600u), "SetTime(remain) only (vfunc_72 @0x140c03fd0)");
        Assert.That(r.Refreshes, Is.Zero, "the tick sets no slot data (UpdateIcon is the load's)");
        r.Popup.Tick(1500);
        Assert.That(r.Times, Has.Count.EqualTo(1), "under a second later: not due");
        r.Popup.Tick(2000);
        Assert.That(r.Times, Has.Count.EqualTo(2));
        Value(r, 0x6a, 1, 700);
        r.Popup.Tick(3000);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "time is up: the request");
        Assert.That(r.Sent[0], Is.EqualTo(new byte[] { 0x66, 0x00, 0 }).Or.EqualTo(new byte[] { 0x67, 0x00, 0 }));
        r.Popup.Tick(4000);
        r.Popup.Tick(6000);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the request is gated to every 5 s");
        r.Popup.Tick(8000);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
    }

    [Test]
    public void TheTickClosesWhenCheckedInAndNothingTicksWhileClosed()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1)));
        Value(r, 0x65, 1, Now);
        r.Open = true;
        r.Popup.Tick(1000);
        Assert.That(r.Open, Is.False);
        int times = r.Times.Count;
        r.Popup.Tick(5000);
        Assert.That(r.Times, Has.Count.EqualTo(times), "closed: no tick");
    }

    [Test]
    public void TheRequestNeedsAnEntryThatIsNotCheckedIn()
    {
        var r = Make();
        r.Popup.Request(1000);
        Assert.That(r.Sent, Is.Empty, "no entry");
        r.Attend.Apply(Msg(0, Event(1)));
        Value(r, 0x65, 1, Now);
        r.Popup.Request(10000);
        Assert.That(r.Sent, Is.Empty, "checked in");
    }

    [Test]
    public void OnlyTimeSyncCommandThreeAndTheGameSceneReReadTheVisibility()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1)));
        r.Open = false;
        r.Popup.OnTimeSync(1);
        r.Popup.OnNotify(0x6200022);
        Assert.That(r.Open, Is.False, "other commands and scenes do nothing");
        r.Popup.OnTimeSync(3);
        Assert.That(r.Open, Is.True);
        r.Open = false;
        r.Popup.OnNotify(0x620001d);
        Assert.That(r.Open, Is.True);
    }

    [Test]
    public void AClickSelectsTheEventInTheAttendDialogAndOpensIt()
    {
        var r = Make();
        r.Attend.Apply(Msg(0, Event(4)));
        r.Popup.OnClick();
        Assert.That(r.Dialog.Requested?.Id, Is.EqualTo(4));
        Assert.That(r.AttendOpens, Is.EqualTo(1));
    }

    [Test]
    public void EventsHeldBeforeThePopupWasMadeAreKept()
    {
        var r = Make(x => { });
        var late = new AttendEvents();
        late.Apply(Msg(0, Event(9)));
        var dialog = new AttendGiftState(late, r.Values, () => Now);
        var popup = new DtAttendPopupState(late, dialog, r.Values, () => Now);
        Assert.That(popup.Entries.Select(e => e.Id), Is.EqualTo(new[] { 9 }));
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

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieLoadsShowsTheCountdownAndTheNextGiftAndAClickOpensTheAttendDialog(string set)
    {
        var (packs, src) = SetData();
        var r = Make();
        r.Attend.Apply(Msg(0, Event(1, popup: 600)));
        Value(r, 0x6a, 1, 61);
        r.Open = false;
        var model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new DtAttendPopupController(r.Popup);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(c.Movie, Is.EqualTo("uidtattendpopup"));
        Assert.That(c.TimeText, Is.EqualTo("08:59"), "600 - 61 = 539 s");
        var slot = host.Child("m_icon", host.Child("m_item"));
        Assert.That(slot, Is.Not.Null);
        Assert.That((uint)Rt.ToNumber(host.Get(host.Get(slot, "data"), "itemID")), Is.EqualTo((uint)Potion), "the gift of day 1 (setSlotData keeps the slot object as data)");
        host.Invoke(host.Child("m_item"), "dispatchEvent", host.RT.Construct(host.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        Assert.That(r.Dialog.Requested?.Id, Is.EqualTo(1));
        Assert.That(r.AttendOpens, Is.EqualTo(1));
        Assert.That(rt.Errors, Is.Empty);
    }
}
