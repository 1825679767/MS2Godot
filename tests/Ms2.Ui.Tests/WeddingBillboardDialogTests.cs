using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The wedding billboard (uiweddingbillboarddialog, UIWeddingBillboardDialog @0x140fc2c50), run by its own ActionScript on the restored
/// data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA): the movie loads, the load asks the server for the list, the ticket list fills the
/// movie's list (public tickets and the player's own, twelve a page, earlier first and the dearer hall first at the same time),
/// the page buttons move inside the page range, refresh asks again and attend reports the row's wedding number.
/// </summary>
[DataFixture]
public class WeddingBillboardDialogTests
{
    // 2023-11-15 02:00 UTC / 12:00 UTC (the same local day in the zone the client uses, hours 6 to 17 are day)
    const long Dawn = 1_700_013_600, Noon = 1_700_049_600;

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    /// <summary>The running data set's packs and movies, read once per set (the set argument names the case only).</summary>
    static (PackSet, MovieSource) Data(string set)
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    /// <summary>The case of the data set whose fixture is being built (Restore: the restored KMS data, Gms2: the GMS2 data).</summary>
    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    // package 1: hall 1 day field 2000001 night field 2000002 merat 100; hall 2 merat 300
    static WeddingHallTable Halls() => WeddingHallTable.Of(
        (1, 1, new WeddingHallTable.Hall(2000001, 2000002, 100)),
        (1, 2, new WeddingHallTable.Hall(2000011, 2000012, 300)));

    sealed class Rig
    {
        public UiHost Host;
        public WeddingBillboardDialogController C;
        public UiModel Model;
        public readonly List<byte[]> Sent = new();
        public readonly List<ulong> Attended = new();
        public object Child(string n) => Host.Child(n);
        public object Get(object o, string m) => Host.Get(o, m);
        public int Length => (int)Rt.ToNumber(Get(Get(Child("m_list"), "dataProvider"), "length"));
        public object Row(int i) => Host.Invoke(Get(Child("m_list"), "dataProvider"), "requestItemAt", i);
        public string Field(int i, string m) => Rt.ToString(Get(Row(i), m));
        public bool Visible(string n) => Rt.ToBoolean(Get(Child(n), "visible"));
        public string Text(string n) => Rt.ToString(Get(Child(n), "text"));
        public void Tickets(params WeddingBillboardEntry[] e) => C.OnTickets(new WeddingBillboardMessage.List(e));
        public void Callback(string name, params object[] args) => Assert.That(C.OnCallback(name, args), Is.True, name + " is the dialog's");
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    static WeddingBillboardEntry Ticket(long sn, long time, string groom, string bride, bool pub = true, int package = 1, int hall = 1) =>
        new(sn, new WeddingHallTicket(sn + 5000, package, hall, time, pub, 0, 0, groom, bride, new WeddingHallFee(0, 0, 0, 0, 0), 0));

    static Rig Open(string set, string localName = "Me", WeddingHallTable halls = null)
    {
        var (packs, src) = Data(set);
        var r = new Rig();
        r.Model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = localName != null };
        r.C = new WeddingBillboardDialogController
        {
            Send = p => r.Sent.Add(Bytes(p)),
            Halls = halls ?? Halls(),
            LocalName = () => localName,
            HallName = f => "map" + f,
            Attend = r.Attended.Add,
        };
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1600; p.StageH = 1200;
        r.Host = new UiHost(p, r.C, r.Model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return r;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieLoadsAndAsksTheServerForTheList(string set)
    {
        var r = Open(set);
        Assert.That(r.C.Movie, Is.EqualTo("uiweddingbillboarddialog"));
        Assert.That(r.C.TypeName, Is.EqualTo("WeddingBillboardDialog"));
        Assert.That(r.Child("m_list"), Is.Not.Null, "the movie's list");
        Assert.That(r.Child("m_page"), Is.Not.Null);
        Assert.That(r.Child("m_notice"), Is.Not.Null);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new byte[] { 4, 0, 0, 0, 0 }), "SendWeddingBillboard: type 4 and a zero i32");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheTicketsFillTheListEarlierFirstWithThePublicOnesAndTheOwn(string set)
    {
        var r = Open(set);
        r.Tickets(
            Ticket(3, Noon + 7200, "Ann", "Bob"),
            Ticket(1, Noon, "Cy", "Di"),
            Ticket(2, Noon + 3600, "Ed", "Me", pub: false),
            Ticket(4, Noon + 3600, "Fay", "Gus", pub: false));
        Assert.That(r.C.TicketCount, Is.EqualTo(4));
        Assert.That(r.C.Shown, Is.EqualTo(new long[] { 1, 2, 3 }), "own private ticket kept, the other private one left out");
        Assert.That(r.Length, Is.EqualTo(3));
        Assert.That(r.Field(0, "weddingSN"), Is.EqualTo("1"));
        Assert.That(r.Field(0, "groomName"), Is.EqualTo("Cy"));
        Assert.That(r.Field(0, "brideName"), Is.EqualTo("Di"));
        Assert.That(r.Field(0, "weddingHall"), Is.EqualTo("map2000001"));
        Assert.That(r.Field(1, "brideName"), Is.EqualTo("Me"));
        Assert.That(r.Text("m_page"), Is.EqualTo("1"), "the pages count from 1");
        Assert.That(r.Visible("m_notice"), Is.False, "rows shown: no notice");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheDateIsTheCommonYearMonthDayHourString(string set)
    {
        var r = Open(set);
        r.Tickets(Ticket(1, Noon, "Cy", "Di"));
        var t = Ms2.Net.MsTime.LocalTm(Noon);
        string expected = ClientFormat.Format(r.Model.Tables.Common("s_common_year_month_day_hour") ?? "", t.Year, t.Month, t.Day, t.Hour);
        Assert.That(expected, Is.Not.Empty);
        Assert.That(r.Field(0, "date"), Is.EqualTo(expected));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EqualTimesShowTheDearerHallFirst(string set)
    {
        var r = Open(set);
        r.Tickets(Ticket(1, Noon, "A", "B", hall: 1), Ticket(2, Noon, "C", "D", hall: 2), Ticket(3, Noon - 60, "E", "F", hall: 1));
        Assert.That(r.C.Shown, Is.EqualTo(new long[] { 3, 2, 1 }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ANightWeddingShowsTheNightHall(string set)
    {
        Assert.That(WeddingHallTable.IsNight(Dawn), Is.True);
        Assert.That(WeddingHallTable.IsNight(Noon), Is.False);
        var r = Open(set);
        r.Tickets(Ticket(1, Dawn, "A", "B"), Ticket(2, Noon, "C", "D"));
        Assert.That(r.Field(0, "weddingHall"), Is.EqualTo("map2000002"), "night field");
        Assert.That(r.Field(1, "weddingHall"), Is.EqualTo("map2000001"), "day field");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TwelveATicketPageAndThePageButtonsStayInsideTheRange(string set)
    {
        var r = Open(set);
        r.Tickets(Enumerable.Range(1, 30).Select(i => Ticket(i, Noon + i, "G" + i, "B" + i)).ToArray());
        Assert.That(r.Length, Is.EqualTo(12));
        Assert.That(r.C.Shown[0], Is.EqualTo(1));
        r.Callback("onPrev");
        Assert.That(r.C.Page, Is.EqualTo(0), "not before the first page");
        r.Callback("onNext");
        Assert.That(r.C.Page, Is.EqualTo(1));
        Assert.That(r.Length, Is.EqualTo(12));
        Assert.That(r.C.Shown[0], Is.EqualTo(13));
        Assert.That(r.Text("m_page"), Is.EqualTo("2"));
        r.Callback("onNext");
        Assert.That(r.C.Page, Is.EqualTo(2));
        Assert.That(r.Length, Is.EqualTo(6), "the last page");
        r.Callback("onNext");
        Assert.That(r.C.Page, Is.EqualTo(2), "not past the last page");
        r.Callback("onPrev");
        Assert.That(r.C.Page, Is.EqualTo(1));
    }

    /// <summary>The movie's page buttons take a click only while enabled: each is enabled while there is a page to go to.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ThePageButtonsAreEnabledWhileThereIsAPageToGoTo(string set)
    {
        var r = Open(set);
        (bool Prev, bool Next) Buttons() => (Rt.ToBoolean(r.Get(r.Child("m_prevPage"), "enabled")), Rt.ToBoolean(r.Get(r.Child("m_nextPage"), "enabled")));
        WeddingBillboardEntry[] Many(int n) => Enumerable.Range(1, n).Select(i => Ticket(i, Noon + i, "G" + i, "B" + i)).ToArray();
        r.Tickets();
        Assert.That(Buttons(), Is.EqualTo((false, false)), "no ticket");
        r.Tickets(Many(12));
        Assert.That(Buttons(), Is.EqualTo((false, false)), "one full page");
        r.Tickets(Many(30));
        Assert.That(Buttons(), Is.EqualTo((false, true)), "the first of three");
        r.Callback("onNext");
        Assert.That(Buttons(), Is.EqualTo((true, true)), "the second");
        r.Callback("onNext");
        Assert.That(Buttons(), Is.EqualTo((true, false)), "the last");
    }

    /// <summary>24 tickets are two pages, and a shorter list than the one before shows its own last page.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void NoPageAfterTheLastTicketIsShown(string set)
    {
        var r = Open(set);
        WeddingBillboardEntry[] Many(int n) => Enumerable.Range(1, n).Select(i => Ticket(i, Noon + i, "G" + i, "B" + i)).ToArray();
        r.Tickets(Many(24));
        for (int i = 0; i < 3; i++) r.Callback("onNext");
        Assert.That((r.C.Page, r.C.Shown.Count), Is.EqualTo((1, 12)));
        r.Tickets(Many(3));
        Assert.That((r.C.Page, r.C.Shown.Count, r.Visible("m_notice")), Is.EqualTo((0, 3, false)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void NoTicketsShowTheNotice(string set)
    {
        var r = Open(set);
        r.Tickets();
        Assert.That(r.Length, Is.EqualTo(0));
        Assert.That(r.Visible("m_notice"), Is.True);
        r.Tickets(Ticket(1, Noon, "Fay", "Gus", pub: false));
        Assert.That(r.Length, Is.EqualTo(0), "only another couple's private ticket");
        Assert.That(r.Visible("m_notice"), Is.True);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutALocalPlayerTheListStaysEmpty(string set)
    {
        var r = Open(set, localName: null);
        r.Tickets(Ticket(1, Noon, "Cy", "Di"));
        Assert.That(r.C.Shown, Is.Empty);
        Assert.That(r.Length, Is.EqualTo(0));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ANewListReplacesTheOldOne(string set)
    {
        var r = Open(set);
        r.Tickets(Ticket(1, Noon, "A", "B"), Ticket(2, Noon + 1, "C", "D"));
        r.Tickets(Ticket(9, Noon, "E", "F"));
        Assert.That(r.C.TicketCount, Is.EqualTo(1));
        Assert.That(r.C.Shown, Is.EqualTo(new long[] { 9 }));
        Assert.That(r.Length, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void RefreshAsksAgainAndAttendReportsTheRowsWeddingNumber(string set)
    {
        var r = Open(set);
        r.Sent.Clear();
        r.Callback("onRefresh");
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new byte[] { 4, 0, 0, 0, 0 }));
        r.Callback("onAttend", "18446744073709551000");
        Assert.That(r.Attended, Is.EqualTo(new[] { 18446744073709551000UL }), "the movie's string is the unsigned number");
        r.Callback("onAttend", "not a number");
        Assert.That(r.Attended, Has.Count.EqualTo(1));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ListsAfterTheCloseAreDropped(string set)
    {
        var r = Open(set);
        r.Tickets(Ticket(1, Noon, "A", "B"));
        Assert.That(r.C.DialogCallback("onCloseDialog"), Is.True);
        r.Tickets(Ticket(2, Noon, "C", "D"), Ticket(3, Noon, "E", "F"));
        Assert.That(r.C.TicketCount, Is.EqualTo(1), "the handler is unregistered by the close");
        Assert.That(r.C.OnCallback("unknown", Array.Empty<object>()), Is.False);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieIsPlacedAtTheCentreFiftyUp(string set)
    {
        var r = Open(set);
        r.C.Layout(1600, 1200);
        var e = r.Host.Entity;
        double w = Rt.ToNumber(r.Get(e, "width")), h = Rt.ToNumber(r.Get(e, "height"));
        double x = Rt.ToNumber(r.Get(e, "x")), y = Rt.ToNumber(r.Get(e, "y"));
        Assert.That(x + w / 2, Is.EqualTo(800).Within(2), "centred across");
        Assert.That(y + h / 2, Is.EqualTo(550).Within(2), "centred down, 50 up");
    }

    // the KMS rows come from the KMS data set
    [Test, GameData("kms")]
    public void TheHallTableReadsTheRestoredRows()
    {
        var restore = WeddingHallTable.Load(TestData.Packs(RcGap.KmsData()));
        Assert.That(restore.Count, Is.GreaterThan(0), "table/weddingpackage.xml rows");
    }

    [Test, GameData("gms2")]
    public void TheGms2DataHasNoHallRows()
    {
        var gms2 = WeddingHallTable.Load(Data("gms2").Item1);
        Assert.That(gms2.Count, Is.EqualTo(0), "the GMS2 table is empty");
        Assert.That(gms2.FieldId(1, 1, false), Is.EqualTo(0));
    }
}
