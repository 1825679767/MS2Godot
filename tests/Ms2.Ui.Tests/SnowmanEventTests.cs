using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The snowman event widget (uisnowmaneventdialog, UISnowmanEventDialog 0x4f5d, uisnowmaneventdialog.cpp): <see cref="SnowmanBoard"/> over the held
/// event and the comma separated attend values 0x6a4 to 0x6a7, and the movie of <see cref="SnowmanEventDialogController"/> on the restored data
/// (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA). Neither data set has a snowman event row, so the event is injected. The board and the controller
/// are new, so these do not compile on the old code.
/// </summary>
[DataFixture]
public class SnowmanEventTests
{
    const long Day = 86_400;
    const int EventId = 9;

    static GuildStorageItem Item(int id, int rank, int count) => new(id, rank, count, false, false, false, false);

    static SnowmanEvent Event() => new(55, EventId, "winter",
        new[]
        {
            new SnowmanRow(10, 3, 5, new[] { Item(20300001, 1, 3) }, new[] { Item(20300003, 1, 7) }),
            new SnowmanRow(20, 4, 6, new[] { Item(20300002, 1, 1) }, Array.Empty<GuildStorageItem>()),
        }, 1_800_000_000L, "");

    sealed class Rig
    {
        public SnowmanEvent Held;
        public long Now = 1_700_000_000;
        public GameEventUserValues Values;
        public SnowmanBoard Board;
        public List<IOutPacket> Sent = new();
        public Rig(SnowmanEvent e = null)
        {
            Held = e;
            Values = new GameEventUserValues(() => Now);
            Board = new SnowmanBoard { Event = () => Held, Values = Values, Send = Sent.Add, ServerNow = () => Now };
        }
        public void Value(int type, string v) =>
            Values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(type, EventId, v, Now + 1000 * Day) }));
    }

    [Test]
    public void TheCountsAreTheCommaSeparatedValuesOfTheEventByIndex()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.CurSnowflake(0), Is.EqualTo(0), "no value yet");
        r.Value(SnowmanBoard.SnowflakeType, "7,12");
        r.Value(SnowmanBoard.DailyType, "2");
        r.Value(SnowmanBoard.AccumType, "1,x,4");
        Assert.That((r.Board.CurSnowflake(0), r.Board.CurSnowflake(1)), Is.EqualTo((7, 12)));
        Assert.That((r.Board.CurDaily(0), r.Board.CurDaily(1)), Is.EqualTo((2, 0)), "past the end of the list");
        Assert.That((r.Board.CurAccum(1), r.Board.CurAccum(2)), Is.EqualTo((0, 4)), "atoi of a bad part is 0");
        Assert.That(r.Board.CurSnowflake(-1), Is.EqualTo(0));
        Assert.That(new Rig().Board.CurSnowflake(0), Is.EqualTo(0), "no event");
    }

    [Test]
    public void TheAccumulatedRewardIsReceivedWhenItsIndexIsInTheList()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.AccumReceived(0), Is.False);
        r.Value(SnowmanBoard.ReceivedType, "1");
        Assert.That((r.Board.AccumReceived(0), r.Board.AccumReceived(1)), Is.EqualTo((false, true)));
        r.Value(SnowmanBoard.ReceivedType, "0,1");
        Assert.That((r.Board.AccumReceived(0), r.Board.AccumReceived(1)), Is.EqualTo((true, true)));
    }

    [Test]
    public void TheRequestsGoOnlyForASnowmanOfTheEvent()
    {
        var r = new Rig(Event());
        Assert.That(r.Board.SendDaily(1), Is.True);
        Assert.That(r.Board.SendAccum(0), Is.True);
        Assert.That(r.Board.SendDaily(2), Is.False, "no third snowman");
        Assert.That(r.Board.SendAccum(-1), Is.False);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new SnowmanDailyRewardRequest(1), new SnowmanAccumRewardRequest(0) }));
        var none = new Rig();
        Assert.That(none.Board.SendDaily(0), Is.False);
        Assert.That(none.Board.SendAccum(0), Is.False);
        Assert.That(none.Sent, Is.Empty);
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
        yield return DataSets.Name == "kms" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Opened
    {
        public SnowmanEventDialogController C; public UiHost Host; public Runtime Rt; public Player P;
    }

    /// <summary>Loads the widget on the data set; null when the GMS2 data has no such movie (pinned as a FileNotFoundException).</summary>
    static Opened Open(string set, Rig r, bool localPlayer = true, string layout = null, ICharacterFolder folder = null)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = localPlayer };
        var c = new SnowmanEventDialogController(r.Board);
        if (layout != null) c.ReadLayout(layout);
        if (set == "gms2")
        {
            try { src.Open(c.Movie); }
            catch (FileNotFoundException) { return null; }
        }
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model) { Folder = folder, ClientStageW = 1280, ClientStageH = 720 };
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return new Opened { C = c, Host = host, Rt = rt, P = p };
    }

    const string NoMovie = "the GMS2 data has no uisnowmaneventdialog movie";

    // ---- the place: CAlignmentInfo and the event's layout (FUN_140e96a90, vfunc_43, vfunc_53, vfunc_54) ----

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    /// <summary>GetAlignFromName (gfxutilwrappers.cpp:490-509): the nine names without case; anything else is centre.</summary>
    [Test]
    public void TheNineAlignNamesGiveTheirAlignTypes()
    {
        var names = new[] { "topLeft", "topCenter", "topRight", "centerLeft", "center", "centerRight", "bottomLeft", "bottomCenter", "bottomRight" };
        Assert.That(names.Select(AlignmentInfo.FromName), Is.EqualTo(new[] { 5, 1, 6, 3, 0, 4, 7, 2, 8 }));
        Assert.That(AlignmentInfo.FromName("BOTTOMRIGHT"), Is.EqualTo(8));
        Assert.That(AlignmentInfo.FromName("middle"), Is.EqualTo(0));
        Assert.That(AlignmentInfo.FromName(""), Is.EqualTo(0));
    }

    /// <summary>FUN_140e96a90 (uisnowmaneventdialog.cpp:512-535): the root's first child element; a missing offset keeps the old one; a
    /// layout that does not parse or has no child changes nothing and does not mark the widget.</summary>
    [Test]
    public void TheLayoutIsTheRootsFirstChildAndABadOneChangesNothing()
    {
        var c = new SnowmanEventDialogController(new Rig(Event()).Board);
        Assert.That(c.LayoutAlign, Is.EqualTo((6, 0, 0)), "the ctor: top right, no offset");
        c.ReadLayout("<ms2><dialog align=\"bottomLeft\" offsetX=\"12\" offsetY=\"-30\"/><other align=\"center\"/></ms2>");
        Assert.That(c.LayoutAlign, Is.EqualTo((7, 12, -30)));
        c.ReadLayout("<ms2><dialog align=\"topCenter\" offsetY=\"4\"/></ms2>");
        Assert.That(c.LayoutAlign, Is.EqualTo((1, 12, 4)), "offsetX kept");
        c.ReadLayout("<ms2><dialog offsetX=\"x\"/></ms2>");
        Assert.That(c.LayoutAlign, Is.EqualTo((0, 12, 4)), "no align is centre, a bad number is kept");
        foreach (var bad in new[] { "", null, "<ms2>", "<ms2/>", "<ms2>text</ms2>", "not xml" })
        {
            var d = new SnowmanEventDialogController(new Rig(Event()).Board);
            d.ReadLayout(bad);
            Assert.That(d.LayoutAlign, Is.EqualTo((6, 0, 0)), "unchanged by " + (bad ?? "null"));
        }
    }

    /// <summary>CAlignmentInfo::FUN_141901880: the quarter of the stage and the offset from its corner; FUN_1419015e0 / FUN_141901660 the
    /// three root attributes, false when one is missing.</summary>
    [Test]
    public void TheRecordIsTheQuarterOfTheStageAndRoundTripsThroughTheFile()
    {
        var a = new AlignmentInfo(6, 0, 0);
        a.Classify(100, 50, 300, 200, 1280, 720);
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((5, 100f, 50f)));
        a.Classify(900, 50, 300, 200, 1280, 720);
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((6, -80f, 50f)));
        a.Classify(1100, 50, 300, 200, 1280, 720);
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((6, 0f, 50f)), "top right offset is at most 0");
        a.Classify(100, 600, 300, 200, 1280, 720);
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((7, 100f, 80f)));
        a.Classify(900, 400, 300, 200.5f, 1280, 720);
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((8, -80f, -119f)));
        var s = new DialogSettings("SnowmanEventDialog");
        a.Save(s);
        var b = new AlignmentInfo(6, 0, 0);
        Assert.That(b.Load(DialogSettings.Parse("SnowmanEventDialog", s.ToString())), Is.True);
        Assert.That((b.Align, b.X, b.Y), Is.EqualTo((8, -80f, -119f)));
        var partial = new DialogSettings("SnowmanEventDialog");
        partial.SetAttr("alignType", 7);
        Assert.That(new AlignmentInfo(6, 0, 0).Load(partial), Is.False);
        a.Reset();
        Assert.That((a.Align, a.X, a.Y), Is.EqualTo((6, 0f, 0f)));
    }

    static (int X, int Y, int W, int H) Place(Opened o)
    {
        var e = o.Host.Entity;
        int Win(string m) => (int)Math.Ceiling(Rt.ToNumber(o.Host.Invoke(e, m)));
        return ((int)Rt.ToNumber(o.Host.Get(e, "x")), (int)Rt.ToNumber(o.Host.Get(e, "y")), Win("getWindowWidth"), Win("getWindowHeight"));
    }

    /// <summary>vfunc_43 (uisnowmaneventdialog.cpp:207-213) after the load: without a layout top right by its window size, with the event's
    /// layout at its align and offsets, and with a saved record (vfunc_54) at the saved place.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWidgetIsPlacedByTheEventsLayout(string set)
    {
        var o = Open(set, new Rig(Event()));
        if (o == null) { Assert.Pass(NoMovie); return; }
        var p = Place(o);
        Assert.That(p.W, Is.GreaterThan(0), "the movie answers getWindowWidth");
        Assert.That((p.X, p.Y), Is.EqualTo((1280 - p.W, 0)), "no layout: top right");
        o = Open(set, new Rig(Event()), layout: "<ms2><dialog align=\"bottomLeft\" offsetX=\"12\" offsetY=\"-30\"/></ms2>");
        p = Place(o);
        Assert.That((p.X, p.Y), Is.EqualTo((12, 720 - p.H - 30)), "bottom left, offset");
        o = Open(set, new Rig(Event()), layout: "<ms2><dialog align=\"center\" offsetX=\"5\"/></ms2>");
        p = Place(o);
        Assert.That((p.X, p.Y), Is.EqualTo(((int)((1280 - p.W) * 0.5f) + 5, (int)((720 - p.H) * 0.5f))), "centre");
        var saved = new DialogSettings("SnowmanEventDialog");
        saved.SetAttr("offsetX", "-40");
        saved.SetAttr("offsetY", "-20");
        saved.SetAttr("alignType", 8);
        var folder = new MemoryFolder();
        folder.Files["SnowmanEventDialog.xml"] = saved.ToString();
        o = Open(set, new Rig(Event()), folder: folder);
        p = Place(o);
        Assert.That((p.X, p.Y), Is.EqualTo((1280 - p.W - 40, 720 - p.H - 20)), "the saved record");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWidgetOpensWithItsRowsAndTheButtonsSendModesTwelveAndThirteen(string set)
    {
        var r = new Rig(Event());
        r.Value(SnowmanBoard.SnowflakeType, "4,5");
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uisnowmaneventdialog"));
        Assert.That(c.TypeName, Is.EqualTo("SnowmanEventDialog"));
        Assert.That(c.AlwaysOn, Is.True);
        Assert.That(c.RowCount, Is.EqualTo(2));
        Assert.That(c.OnCallback("OnDailyCompleteReward", new object[] { 1u }), Is.True);
        Assert.That(c.OnCallback("OnAccumCompleteReward", new object[] { 0u }), Is.True);
        Assert.That(c.OnCallback("OnDailyCompleteReward", new object[] { 5u }), Is.True, "answered, nothing sent: no such snowman");
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new SnowmanDailyRewardRequest(1), new SnowmanAccumRewardRequest(0) }));
        Assert.DoesNotThrow(() => c.GetUserData("getTooltipItem", new object[] { 20300001u, 1u }));
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AValueChangeAndANewDayUpdateTheMovie(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        var c = o.C;
        int before = c.UpdateCount;
        r.Value(SnowmanBoard.DailyType, "1,2");
        Assert.That(c.UpdateCount, Is.GreaterThan(before), "the listener of 0x6a5");
        r.Value(SnowmanBoard.ReceivedType, "0");
        r.Value(SnowmanBoard.SnowflakeType, "9");
        r.Value(SnowmanBoard.AccumType, "3");
        Assert.That(c.UpdateCount, Is.EqualTo(before + 4));
        c.Tick(0);
        Assert.That(c.UpdateCount, Is.EqualTo(before + 4), "the same day");
        r.Now += 2 * Day;
        c.Tick(500);
        Assert.That(c.UpdateCount, Is.EqualTo(before + 4), "not a second yet");
        c.Tick(1500);
        Assert.That(c.UpdateCount, Is.EqualTo(before + 5), "the day changed");
        for (int i = 0; i < 20; i++) o.P.Tick();
        c.Close();
        int closed = c.UpdateCount;
        r.Value(SnowmanBoard.DailyType, "5");
        Assert.That(c.UpdateCount, Is.EqualTo(closed), "the listeners are off after the close");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutAnEventTheMovieStaysEmptyAndTheButtonsAreNotAnswered(string set)
    {
        var r = new Rig();
        var o = Open(set, r);
        if (o == null) { Assert.Pass(NoMovie); return; }
        Assert.That(o.C.RowCount, Is.EqualTo(0));
        Assert.That(o.C.OnCallback("OnDailyCompleteReward", new object[] { 0u }), Is.False, "vfunc_28 returns 0 without the event");
        Assert.That(r.Sent, Is.Empty);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheWidgetFillsAndSendsBeforeTheLocalPlayerIsKnown(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r, localPlayer: false);
        if (o == null) { Assert.Pass(NoMovie); return; }
        Assert.That(o.C.RowCount, Is.EqualTo(2), "init has no local player check");
        o.C.UpdateInfo();
        Assert.That(o.C.UpdateCount, Is.EqualTo(1));
        Assert.That(o.C.OnCallback("OnDailyCompleteReward", new object[] { 1u }), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new SnowmanDailyRewardRequest(1) }));
        Assert.That(o.Rt.Errors, Is.Empty);
    }
}
