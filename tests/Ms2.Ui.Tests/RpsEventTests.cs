using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The rock paper scissors event window (uirpseventdialog, UIRpsEventDialog 0x4f5f, uirpseventdialog.cpp): <see cref="RpsBoard"/> over the held
/// event and the user values 0x708 / 0x709, and the movie of <see cref="RpsEventDialogController"/> on the restored data (MS2_DATA) and the GMS2
/// data (MS2_GMS2_DATA). Neither data set has an Rps event row, so the event is injected. The board and the controller are new, so these do not
/// compile on the old code.
/// </summary>
[DataFixture]
public class RpsEventTests
{
    const long Begin = 1_700_000_000;
    const long Day = 86_400;
    const int Key = 1234;
    const int Potion = 20000004;

    static RpsEvent Event(params int[] counts)
    {
        var rows = new List<RpsReward>();
        foreach (var c in counts.Length > 0 ? counts : new[] { 3, 10 })
            rows.Add(new RpsReward(c, new[] { new GuildStorageItem(Potion, 1, 2, false, false, false, false) }));
        return new RpsEvent(31, "rps", rows, 0, Key, Begin + 100 * Day);
    }

    sealed class Rig
    {
        public RpsEvent Held;
        public long Now = Begin + 12 * 3600;
        public GameEventUserValues Values;
        public RpsBoard Board;
        public List<IOutPacket> Sent = new();
        public bool Banner;
        public Rig(RpsEvent e)
        {
            Held = e;
            Values = new GameEventUserValues(() => Now);
            Board = new RpsBoard { Event = () => Held, Values = Values, Send = Sent.Add, BannerOpen = () => Banner };
        }
        public void Set(int type, string v, int list = 0) =>
            Values.Apply(new GameEventUserValueMessage(1, (byte)list, new[] { new GameEventVariable(type, Key, v, Begin + 1000 * Day) }));
    }

    [Test]
    public void ThePlayCountAndTheReceivedRewardsAreTheUserValuesUnderTheEventsKey()
    {
        var r = new Rig(Event());
        Assert.That((r.Board.PlayCount(), r.Board.Received()), Is.EqualTo((0, new List<int>())));
        r.Set(RpsBoard.PlayCountType, "4");
        r.Set(RpsBoard.ReceivedType, "1,0, 2");
        Assert.That(r.Board.PlayCount(), Is.EqualTo(4));
        Assert.That(r.Board.Received(), Is.EqualTo(new[] { 1, 0, 2 }));
        r.Held = null;
        Assert.That((r.Board.PlayCount(), r.Board.Received().Count, r.Board.ClaimableCount()), Is.EqualTo((0, 0, 0)), "no event");
    }

    [Test]
    public void TheClaimableCountIsTheUnreceivedRowsThePlaysReach()
    {
        var r = new Rig(Event(3, 10, 20));
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(0));
        r.Set(RpsBoard.PlayCountType, "10");
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(2), "rows 0 and 1");
        r.Set(RpsBoard.ReceivedType, "0");
        Assert.That(r.Board.ClaimableCount(), Is.EqualTo(1), "row 0 is received");
    }

    [Test]
    public void ARewardIsRequestedOnlyForARowThePlaysReach()
    {
        var r = new Rig(Event(3, 10));
        r.Set(RpsBoard.PlayCountType, "5");
        Assert.That(r.Board.RequestReward(1), Is.False, "10 plays needed");
        Assert.That(r.Board.RequestReward(2), Is.False, "no such row");
        Assert.That(r.Board.RequestReward(-1), Is.False);
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Board.RequestReward(0), Is.True);
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new RpsRewardRequest(0) }));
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
        public RpsEventDialogController C; public UiHost Host; public Runtime Rt; public Player P; public UiModel Model;
        public List<MessageBoxData> Boxes = new(); public List<string> Notices = new();
    }

    /// <summary>Loads the dialog on the data set; both data sets have the movie.</summary>
    static Opened Open(string set, Rig r)
    {
        var (packs, src) = SetData();
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        var o = new Opened();
        var c = new RpsEventDialogController(r.Board);
        c.ShowBox = o.Boxes.Add;
        c.Notice = o.Notices.Add;
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c, model);
        Assert.That(host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        o.C = c; o.Host = host; o.Rt = rt; o.P = p; o.Model = model;
        return o;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieIsInitWithTheRowsAndAValueChangeAndTheDailyResetUpdateIt(string set)
    {
        var r = new Rig(Event(3, 10, 20));
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.Movie, Is.EqualTo("uirpseventdialog"));
        Assert.That(c.RowCount, Is.EqualTo(3), "init sent a row per reward");
        Assert.That(c.UpdateCount, Is.EqualTo(0));
        r.Set(RpsBoard.PlayCountType, "3");
        Assert.That(c.UpdateCount, Is.EqualTo(1), "the play count listener");
        r.Set(RpsBoard.ReceivedType, "0");
        Assert.That(c.UpdateCount, Is.EqualTo(2), "the received listener");
        c.OnDailyReset();
        Assert.That(c.UpdateCount, Is.EqualTo(3));
        for (int i = 0; i < 5; i++) o.P.Tick();
        c.Close();
        r.Set(RpsBoard.PlayCountType, "4");
        Assert.That(c.UpdateCount, Is.EqualTo(3), "the listeners come off at the close");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ClosingRpsDialogInvokesCloseInBannerState(string set)
    {
        var r = new Rig(Event(3, 10)) { Banner = true };
        var o = Open(set, r);
        int closedBanner = 0;
        o.C.CloseInBannerState = () => closedBanner++;
        o.C.Close();
        Assert.That(closedBanner, Is.EqualTo(1), "UIRpsEventDialog::vfunc_67 leaves StateBanner 0x3b on dialog close");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieCallbacksSendTheRewardAndAnswerTheBannerChecks(string set)
    {
        var r = new Rig(Event(3, 10));
        var o = Open(set, r);
        var c = o.C;
        r.Set(RpsBoard.PlayCountType, "4");
        Assert.That(c.OnCallback("onReward", new object[] { 0u }), Is.True);
        Assert.That(c.OnCallback("onReward", new object[] { 1u }), Is.True, "answered, nothing sent: 10 plays needed");
        Assert.That(r.Sent, Is.EqualTo(new IOutPacket[] { new RpsRewardRequest(0) }));
        // the banner open checks, in order: each failed one shows its notice
        Assert.That(c.OnCallback("onOpenBanner", Array.Empty<object>()), Is.True);
        Assert.That(o.Notices.Count, Is.EqualTo(1));
        r.Board.MinigameAvailable = () => true;
        Assert.That(c.OnCallback("onOpenBanner", Array.Empty<object>()), Is.True);
        r.Board.PlayerMayStart = () => true;
        Assert.That(c.OnCallback("onOpenBanner", Array.Empty<object>()), Is.True);
        Assert.That(o.Notices.Count, Is.EqualTo(3));
        Assert.That(r.Sent, Has.Count.EqualTo(1), "no banner request yet");
        r.Board.InReadyState = () => true;
        Assert.That(c.OnCallback("onOpenBanner", Array.Empty<object>()), Is.True);
        Assert.That(r.Sent[^1], Is.EqualTo(new RpsOpenBannerRequest()));
        // the close banner box shows only while the banner is open
        Assert.That(c.OnCallback("onCloseBanner", Array.Empty<object>()), Is.False);
        r.Banner = true;
        Assert.That(c.OnCallback("onCloseBanner", Array.Empty<object>()), Is.True);
        Assert.That(o.Boxes, Has.Count.EqualTo(1));
        Assert.That(o.Boxes[0].Extra, Is.EqualTo("bannerClose"));
        Assert.That(o.Boxes[0].EnterAllowed, Is.False, "Enter does not close the banner");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheCloseAsksWhileTheBannerIsOpenAndTheBannerButtonFollowsItsState(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.RequestClose(), Is.False, "no banner: the window just closes");
        r.Banner = true;
        c.RefreshBannerButton();
        Assert.That(c.IsBannerOpen, Is.True);
        Assert.That(c.RequestClose(), Is.True);
        Assert.That(o.Boxes, Has.Count.EqualTo(1));
        Assert.That(o.Boxes[0].Extra, Is.EqualTo("askClose"));
        Assert.That(o.Boxes[0].EnterAllowed, Is.True, "the client leaves Enter on for this one");
        Assert.That(c.IsClosed, Is.False);
        r.Banner = false;
        c.RefreshBannerButton();
        Assert.That(c.IsBannerOpen, Is.False);
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>Esc and the window's close button (UIDialog vfunc_69 / vfunc_70, uidialog.cpp:637 / :645) both run vfunc_71
    /// (@0x140e82e40) first: the open banner asks, without it the window closes.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void EscAndTheCloseButtonAskWhileTheBannerIsOpen(string set)
    {
        foreach (bool esc in new[] { true, false })
        {
            var r = new Rig(Event());
            var o = Open(set, r);
            var c = o.C;
            void Ask() { if (esc) c.EscapeClose(); else Assert.That(c.OnCallbackBeforeDialog("onCloseDialog", Array.Empty<object>()), Is.True); }
            r.Banner = true;
            c.RefreshBannerButton();
            Ask();
            Assert.That(o.Boxes.Select(b => b.Extra), Is.EqualTo(new[] { "askClose" }), $"esc {esc}");
            Assert.That(c.IsClosed, Is.False, $"esc {esc}: the box decides");
            r.Banner = false;
            c.RefreshBannerButton();
            Ask();
            for (int i = 0; i < 60; i++) o.P.Tick();   // the close motion
            Assert.That(o.Boxes, Has.Count.EqualTo(1));
            Assert.That(c.IsClosed, Is.True, $"esc {esc}: no banner");
            Assert.That(o.Rt.Errors, Is.Empty);
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheTooltipIsTheItemByIdAndRank(string set)
    {
        var r = new Rig(Event());
        var o = Open(set, r);
        var c = o.C;
        Assert.That(c.GetUserData("getTooltipItem", new object[] { (uint)Potion, 1u }), Is.Not.Null);
        Assert.That(c.GetUserData("getTooltipItem", new object[] { 999999999u, 1u }), Is.Null, "an unknown item has none");
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void WithoutALocalPlayerNothingIsSent(string set)
    {
        var r = new Rig(Event());
        var (packs, src) = SetData();
        var o = Open(set, r);
        var c2 = new RpsEventDialogController(r.Board);
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = false };
        var (rt, p) = src.Open(c2.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        var host = new UiHost(p, c2, model);
        host.Load();
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(c2.RowCount, Is.EqualTo(0));
        Assert.That(c2.OnCallback("onReward", new object[] { 0u }), Is.False);
        Assert.That(r.Sent, Is.Empty);
    }
}
