using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cash attendance dialog (uicashattendgiftdialog, UICashAttendDialog, uicashattenddialog.cpp): <see cref="CashAttendState"/> over the
/// held GameEventCashAttend events, the AttendGiftData table of the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA), and the
/// movie of <see cref="CashAttendDialogController"/>. Neither data set has a cash attendance event row, so the events here are
/// injected, with the first table of the data set. The state is new, so these do not compile on the old code.
/// </summary>
[DataFixture]
public class CashAttendTests
{
    const long Now = 1_700_000_000;

    static CashAttendEvent Event(int id, int table = 1, int icon = 20300001) => new(id, Now, Now + 864_000, table, icon, "desc " + id);

    static GameEventMessage Msg(byte kind, params CashAttendEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = e.Cast<object>().ToList() };

    static GameEventMessage Removed(params int[] ids) =>
        new(2, Array.Empty<ShutdownInteractObjectEvent>(), ids, false);

    sealed class Log : List<string> { public bool Open, Loaded; }

    sealed class Rig
    {
        public HeldEventContexts<CashAttendEvent> Held = new(e => e.Id);
        public AttendEvents Attend = new();
        public GameEventUserValues Values = new(() => Now);
        public Log Log = new();
        public CashAttendState State;
        public AttendGiftDataTable Table = new(new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("ms2",
            new System.Xml.Linq.XElement("AttendGiftData", new System.Xml.Linq.XAttribute("giftID", 1),
                Day(20300001, 1), Day(20300002, 2), Day(20300003, 3)))));
    }

    static System.Xml.Linq.XElement Day(int item, int count) =>
        new("group", new System.Xml.Linq.XAttribute("daygroup", item),
            new System.Xml.Linq.XElement("v", new System.Xml.Linq.XAttribute("itemID", item), new System.Xml.Linq.XAttribute("count", count),
                new System.Xml.Linq.XAttribute("grade", 0)));

    static Rig Make()
    {
        var r = new Rig();
        r.State = new CashAttendState(r.Held, r.Attend, r.Values, () => r.Table, id => "item" + id)
        {
            IsOpen = () => r.Log.Open, IsLoaded = () => r.Log.Loaded, RefreshAll = () => r.Log.Add("refresh"),
            UpdateEventButtons = () => r.Log.Add("buttons"), UpdateUsePointButton = () => r.Log.Add("usePoint"),
            Close = () => r.Log.Add("close"), Open = () => r.Log.Add("open"), SystemNotice = k => r.Log.Add("notice " + k),
        };
        return r;
    }

    static GameEventUserValueMessage Value(int type, int id, string v) => new(1, 0, new[] { new GameEventVariable(type, id, v, Now + 100) });

    [Test]
    public void EveryHeldEventIsActiveAndTheStateFollowsTheHeldList()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(2), Event(1)));
        Assert.That(r.State.Events.Select(e => e.Id), Is.EqualTo(new[] { 1, 2 }), "the map is ordered by id");
        Assert.That(r.State.ActiveEvents.Select(e => e.Id), Is.EqualTo(new[] { 2, 1 }), "the active list is in add order");
        Assert.That(r.State.HasActiveEvents, Is.True);
        r.Held.Apply(Removed(2, 1));
        Assert.That(r.State.Events, Is.Empty);
        Assert.That(r.State.HasActiveEvents, Is.False);
    }

    [Test]
    public void TheNameIsTheIconItemsNameAndTheBadgeSumsThePointsOfEveryEvent()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(1), Event(2, icon: 20300002)));
        Assert.That(r.State.NameOf(r.State.Events.Last()), Is.EqualTo("item20300002"));
        Assert.That(r.State.GetTotalUsablePoints(), Is.EqualTo(0));
        r.Values.Apply(Value(0x69, 1, "5"));
        r.Values.Apply(Value(0x69, 2, "7"));
        Assert.That(r.State.GetTotalUsablePoints(), Is.EqualTo(12));
    }

    [Test]
    public void TheDaysAreTheTablesGroupsAndAPastDayHasNone()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(1)));
        var e = r.State.Events.Single();
        Assert.That(r.State.GroupCount(e), Is.EqualTo(3));
        Assert.That(r.State.DayGroup(e, 2)[0], Is.EqualTo(new AttendGiftDataTable.Gift(20300003, 3, 0)));
        Assert.That(r.State.DayGroup(e, 3), Is.Null);
        Assert.That(r.State.DayGroup(e, -1), Is.Null);
    }

    [Test]
    public void ASelectEventPacketOpensAClosedWindowAndRefreshesAnOpenOneAndIgnoresAnUnknownId()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(1), Event(2)));
        r.State.OnAttendance(new AttendanceMessage.SelectEvent(9));
        Assert.That(r.Log, Is.Empty, "no held event has the id");
        r.State.OnAttendance(new AttendanceMessage.SelectEvent(2));
        Assert.That(r.Log, Is.EqualTo(new[] { "open" }));
        Assert.That(r.State.EventId, Is.EqualTo(2));
        r.Log.Clear(); r.Log.Open = true;
        r.State.OnAttendance(new AttendanceMessage.SelectEvent(1));
        Assert.That(r.Log, Does.Contain("refresh"));
        Assert.That(r.State.Selected.Id, Is.EqualTo(1));
    }

    [Test]
    public void ARemovedShownEventMovesTheSelectionAndTheLastOneClosesTheWindow()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(1), Event(2)));
        r.Log.Open = true;
        r.State.ResolveSelectedEvent();
        Assert.That(r.State.Selected.Id, Is.EqualTo(1));
        r.Held.Apply(Removed(1));
        Assert.That(r.State.Selected.Id, Is.EqualTo(2));
        r.Log.Clear();
        r.Held.Apply(Removed(2));
        Assert.That(r.Log, Does.Contain("close"));
    }

    [Test]
    public void AChangedPointsValueUpdatesALoadedWindowsUsePointButton()
    {
        var r = Make();
        r.Held.Apply(Msg(0, Event(1)));
        r.Values.Apply(Value(0x69, 1, "1"));
        Assert.That(r.Log, Is.Empty, "not loaded");
        r.Log.Loaded = true;
        r.Values.Apply(Value(0x69, 1, "2"));
        r.Values.Apply(Value(0x66, 1, "1"));
        Assert.That(r.Log, Is.EqualTo(new[] { "usePoint", "refresh" }));
    }

    [Test]
    public void AFailedPayShowsTheSystemNotice()
    {
        var r = Make();
        r.State.OnAttendance(new AttendanceMessage.Error((byte)1));
        Assert.That(r.Log.Single(), Does.StartWith("notice "));
    }

    // ---- the table and the movie ----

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
    public void TheDataSetsTableHasDayGroupsOfItems(string set)
    {
        var (packs, _) = SetData();
        var t = GameTables.Shared(packs, "en").AttendGiftData;
        Assert.That(t.Count, Is.GreaterThan(0));
        foreach (int id in t.Ids)
        {
            Assert.That(t.GroupCount(id), Is.GreaterThan(0), "table " + id);
            Assert.That(t.DayGroup(id, 0), Is.Not.Empty);
            Assert.That(t.DayGroup(id, 0)[0].ItemId, Is.GreaterThan(0));
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieShowsTheEventButtonsTheDaysThePeriodAndTheUsePointButtonAndAnswersTheClicks(string set)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        int table = tables.AttendGiftData.Ids.First();
        int days = tables.AttendGiftData.GroupCount(table);
        var r = Make();
        r.Table = tables.AttendGiftData;
        var sent = new List<byte[]>();
        r.Held.Apply(Msg(0, Event(1, table), Event(2, table, 20300002)));
        r.Values.Apply(Value(0x69, 1, "3"));
        r.Values.Apply(Value(0x66, 1, "1"));
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = new CashAttendDialogController(r.State)
        {
            Send = p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); w.WriteShort((short)(int)p.Op); p.Write(w); sent.Add(w.ToArray()); },
        };
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(c.Movie, Is.EqualTo("uicashattendgiftdialog"));
        Assert.That(r.State.Selected.Id, Is.EqualTo(1));
        var b0 = host.Child("m_eventButton0");
        var b1 = host.Child("m_eventButton1");
        var b2 = host.Child("m_eventButton2");
        Assert.That(Rt.ToBoolean(host.Get(b0, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(host.Get(b1, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(host.Get(b2, "visible")), Is.False, "two events, two buttons");
        Assert.That(host.Get(b1, "label")?.ToString(), Is.EqualTo("item20300002"));
        var dp = host.Get(host.Child("m_giftLists"), "dataProvider");
        Assert.That((int)Rt.ToNumber(host.Get(dp, "length")), Is.EqualTo(days), "a row per day of the table");
        var usePoint = host.Child("m_usePointButton");
        Assert.That(Rt.ToBoolean(host.Get(usePoint, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(host.Get(usePoint, "enabled")), Is.True, "3 points");
        // the first row clip shows day 1: its title is set, its first slot is shown
        var row = host.Child("m_giftList1");
        Assert.That(host.Get(host.Child("m_title", row), "text")?.ToString(), Is.Not.Empty);
        Assert.That(Rt.ToBoolean(host.Get(host.Child("m_rewardItem0", row), "visible")), Is.True);
        Assert.That(Rt.ToBoolean(host.Get(host.Child("m_disabled", row), "visible")), Is.True, "one day attended: the first row is covered");
        // the second button selects the second event; the use-point click sends its select-event request
        c.SelectEventByIndex(1);
        Assert.That(r.State.Selected.Id, Is.EqualTo(2));
        Assert.That(Rt.ToBoolean(host.Get(usePoint, "enabled")), Is.False, "no points on event 2");
        c.SendSelectedEventRequest();
        Assert.That(sent, Has.Count.EqualTo(1));
        Assert.That(sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 8, 2, 0, 0, 0 }));
        Assert.That(c.OnAttendMsgBox(0, 0), Is.True);
        Assert.That(sent, Has.Count.EqualTo(2));
        Assert.That(rt.Errors, Is.Empty);
    }
}
