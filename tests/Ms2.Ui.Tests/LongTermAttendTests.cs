using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The long term attendance gift window (uilongtermattendgiftdialog, UILongTermAttendGiftDialog, uilongtermattendgiftdialog.cpp):
/// <see cref="LongTermAttendState"/> over the held event and the user values 0xa8c-0xa8e, and the movie of
/// <see cref="LongTermAttendDialogController"/> on the restored data (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA). Neither data set has a
/// long term attendance event row, so the event is injected. The state and the controller are new, so these do not compile on the old code.
/// </summary>
[DataFixture]
public class LongTermAttendTests
{
    const long Begin = 1_700_000_000;
    const long Day = 86_400;

    static GuildStorageItem It(int id, int count) => new(id, 1, count, false, false, false, false);

    static LongTermAttendEvent Event(int max = 28) => new(5, "lta",
        new[] { new LongTermAttendReward(3, It(20300001, 2), It(0, 0)), new LongTermAttendReward(7, It(20300002, 1), It(20300003, 4)) },
        Begin, Begin + 28 * Day, "Attend {0} to {1}", 300, max);

    sealed class Rig
    {
        public LongTermAttendEvent Event = LongTermAttendTests.Event();
        public long Now = Begin + 2 * Day;
        public GameEventUserValues Values;
        public LongTermAttendState State;
        public List<byte[]> Sent = new();
        public List<MessageBoxData> Boxes = new();
        public int LackAsks;
        public Rig()
        {
            Values = new GameEventUserValues(() => Now);
            State = new LongTermAttendState(() => Event, Values, () => Now, id => id == 20300003 ? null : "icon/" + id);
        }
        public void Set(int type, string v) =>
            Values.Apply(new GameEventUserValueMessage(1, 0, new[] { new GameEventVariable(type, Event.Id, v, Begin + 1000 * Day) }));
        public LongTermAttendDialogController Controller() => new(State)
        {
            Send = p => { var w = new Maple2.PacketLib.Tools.ByteWriter(); w.WriteShort((short)(int)p.Op); p.Write(w); Sent.Add(w.ToArray()); },
            ShowBox = Boxes.Add,
            LackMeratAsk = () => LackAsks++,
        };
    }

    [Test]
    public void ADayIsClaimedAttendedOrNotYet()
    {
        var r = new Rig();
        r.Set(LongTermAttendState.AttendedType, "5");
        r.Set(LongTermAttendState.ClaimedType, "1,3,,x");
        Assert.That(r.State.GetDayState(3), Is.EqualTo(2), "in the claimed list");
        Assert.That(r.State.GetDayState(1), Is.EqualTo(2));
        Assert.That(r.State.GetDayState(4), Is.EqualTo(1), "attended, not claimed");
        Assert.That(r.State.GetDayState(5), Is.EqualTo(1));
        Assert.That(r.State.GetDayState(6), Is.EqualTo(0), "not attended yet");
    }

    [Test]
    public void TheMissedDaysAreTheDaysSinceTheBeginPlusOneLessTheAttendedOnesAtMostEighty()
    {
        var r = new Rig();
        Assert.That(r.State.GetMissedDayCount(), Is.EqualTo(3), "two days later: three days, none attended");
        r.Set(LongTermAttendState.AttendedType, "1");
        Assert.That(r.State.GetMissedDayCount(), Is.EqualTo(2));
        r.Set(LongTermAttendState.AttendedType, "9");
        Assert.That(r.State.GetMissedDayCount(), Is.EqualTo(0), "more attended than days passed");
        r.Now = Begin + 200 * Day;
        r.Set(LongTermAttendState.AttendedType, "10");
        Assert.That(r.State.GetMissedDayCount(), Is.EqualTo(70), "the limit is 80 days");
    }

    [Test]
    public void TheDayFrameIsCompleteReleaseOrDisableAndRewardDaysAddReward()
    {
        var r = new Rig();
        Assert.That(r.State.GetDayStateFrame(1, 2, 3), Is.EqualTo("complete"));
        Assert.That(r.State.GetDayStateFrame(2, 2, 3), Is.EqualTo("complete"));
        Assert.That(r.State.GetDayStateFrame(4, 2, 3), Is.EqualTo("release"));
        Assert.That(r.State.GetDayStateFrame(5, 2, 3), Is.EqualTo("release"));
        Assert.That(r.State.GetDayStateFrame(6, 2, 3), Is.EqualTo("disable"));
        Assert.That(r.State.GetDayStateFrame(3, 2, 3), Is.EqualTo("release_reward"));
        Assert.That(r.State.GetDayStateFrame(7, 7, 0), Is.EqualTo("complete_reward"));
        Assert.That(r.State.GetDayStateFrame(8, 2, 3), Is.EqualTo("disable"));
    }

    [Test]
    public void TheIconPathIsEmptyForNoItemAndAnUnknownItem()
    {
        var r = new Rig();
        Assert.That(r.State.ItemIconPath(0), Is.EqualTo(""));
        Assert.That(r.State.ItemIconPath(20300003), Is.EqualTo(""));
        Assert.That(r.State.ItemIconPath(20300001), Is.EqualTo("icon/20300001"));
    }

    [Test]
    public void TheDaysSinceTheBeginAreWholeCalendarDays()
    {
        Assert.That(LongTermAttendState.DaysBetweenDays(Begin, Begin), Is.EqualTo(0));
        Assert.That(LongTermAttendState.DaysBetweenDays(Begin, Begin + 3 * Day), Is.EqualTo(3));
        Assert.That(LongTermAttendState.DaysBetweenDays(Begin, Begin + 3 * Day + 3600), Is.EqualTo(3), "22:13 to 23:13 UTC, 07:13 to 08:13 KST: no midnight");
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

    /// <summary>The GMS2 data has no long term attendance movie (its client never opens this window); that is the one thing its cases pin.</summary>
    static bool NoMovieInGms2(string set, MovieSource src, string movie)
    {
        if (set != "gms2") return false;
        Assert.Throws<FileNotFoundException>(() => src.Open(movie), "the GMS2 data has no movie " + movie);
        return true;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.HoldsKmsData ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieShowsTheDaysTheRewardsAndTheInfoAndAnswersTheClicks(string set)
    {
        var (packs, src) = SetData();
        if (NoMovieInGms2(set, src, "uilongtermattendgiftdialog")) return;
        var tables = GameTables.Shared(packs, "en");
        var r = new Rig();
        r.Set(LongTermAttendState.AttendedType, "4");
        r.Set(LongTermAttendState.PointsType, "6");
        r.Set(LongTermAttendState.ClaimedType, "3");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = r.Controller();
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(c.Movie, Is.EqualTo("uilongtermattendgiftdialog"));
        Assert.That(c.IsClosed, Is.False, "an event is held");
        var rewards = host.Get(host.Get(host.Child("m_reward"), "dataProvider"), "length");
        Assert.That((int)Rt.ToNumber(rewards), Is.EqualTo(2), "a row per reward");
        var days = host.Get(host.Get(host.Child("m_container"), "dataProvider"), "length");
        Assert.That((int)Rt.ToNumber(days), Is.EqualTo(28), "a cell per day of the event");
        Assert.That(host.Get(host.Child("m_title"), "htmlText")?.ToString(), Does.Contain("Attend"), "the title format is filled");
        // the reward button of day 7 is not attended: nothing is sent; day 4 is attended: one request
        c.ClaimReward(7);
        Assert.That(r.Sent, Is.Empty);
        c.OnCallback("onClickReward", new object[] { 3, false });
        Assert.That(r.Sent, Is.Empty, "claimed already");
        r.Set(LongTermAttendState.AttendedType, "7");
        c.OnCallback("onClickReward", new object[] { 7, false });
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0].Skip(2).ToArray(), Is.EqualTo(new byte[] { 0x19, 7, 0, 0, 0 }));
        // 6 points and days to catch up: the attendance request is sent without merat
        r.Sent.Clear();
        r.Now = Begin + 12 * Day;
        c.OnCallback("onClickAttendance", Array.Empty<object>());
        Assert.That(r.Boxes, Is.Empty);
        Assert.That(r.Sent.Single().Skip(2).ToArray(), Is.EqualTo(new byte[] { 0x1a, 0 }));
        // the server's answers refresh the open window
        c.OnRecv(0x1a); c.OnRecv(0x1b); c.OnRecv(0x19);
        Assert.That(c.IsClosed, Is.False);
        Assert.That(rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutPointsTheAttendanceAsksForMeratOrSaysWhyNot(string set)
    {
        var (packs, src) = SetData();
        if (NoMovieInGms2(set, src, "uilongtermattendgiftdialog")) return;
        var tables = GameTables.Shared(packs, "en");
        var r = new Rig();
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = r.Controller();
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True);
        for (int i = 0; i < 30; i++) p.Tick();
        // no points, days missed: the merat box (type 1) with the price
        c.OnClickAttendance();
        var box = r.Boxes.Single();
        Assert.That(box.Type, Is.EqualTo(1));
        Assert.That(box.Msg, Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common("s_longtermattendgift_dialog_use_merat") ?? "", 300u)));
        // no, then yes with a short wallet asks to charge, with a full one sends the merat request
        Assert.That(box.Callback(1, box), Is.True);
        Assert.That(r.Sent, Is.Empty);
        c.CanAfford = m => m <= 299;
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(r.LackAsks, Is.EqualTo(1));
        Assert.That(r.Sent, Is.Empty);
        c.CanAfford = m => m <= 300;
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(r.Sent.Single().Skip(2).ToArray(), Is.EqualTo(new byte[] { 0x1a, 1 }));
        // no points and nothing to catch up: the empty point notice
        r.Boxes.Clear();
        r.Now = Begin;
        r.Set(LongTermAttendState.AttendedType, "1");
        c.OnClickAttendance();
        Assert.That(r.Boxes.Single().Type, Is.EqualTo(0));
        Assert.That(r.Boxes[0].Msg, Is.EqualTo(tables.Common("s_longtermattendgift_dialog_err_msg_empty_point") ?? ""));
        // points but nothing to catch up: the full notice
        r.Boxes.Clear();
        r.Set(LongTermAttendState.PointsType, "2");
        c.OnClickAttendance();
        Assert.That(r.Boxes[0].Msg, Is.EqualTo(tables.Common("s_longtermattendgift_dialog_err_msg_attendance_full") ?? ""));
        Assert.That(rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutAnEventTheWindowClosesWhenItLoads(string set)
    {
        var (packs, src) = SetData();
        if (NoMovieInGms2(set, src, "uilongtermattendgiftdialog")) return;
        var tables = GameTables.Shared(packs, "en");
        var r = new Rig { Event = null };
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var c = r.Controller();
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        host.Load();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(c.IsClosed, Is.True);
    }
}
