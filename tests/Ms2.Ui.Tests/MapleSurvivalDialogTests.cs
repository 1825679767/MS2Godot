using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Mushking Royale lobby UIMapleSurvivalDialog (0x4fc0, movie uimaplesurvivaldialog) as <see cref="MapleSurvivalDialogController"/>
/// over <see cref="MapleSurvivalManager"/> (the restored client's maplesurvival.cpp and maplesurvivaldialog.cpp): the register and
/// unregister buttons follow the queue state, the clicks send the MapleSurvival requests byte for byte.
/// </summary>
[DataFixture]
public class MapleSurvivalDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet Packs, MovieSource Src) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }
    static SurvivalPacket Mode(byte m) => new(m);

    sealed class Rig
    {
        public UiHost Host;
        public MapleSurvivalDialogController C;
        public MapleSurvivalManager M;
        public UiModel Model;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new(), Lines = new();
        public object Page => Host.Child("m_mainPage");
        public object Child(string n) => Host.Child(n, Page);
        public bool Visible(string n) => Child(n) is { } o && Rt.ToBoolean(Host.Get(o, "visible"));
        public string Text(string n) => Rt.ToString(Host.Get(Child(n), "text"));
        public void Click(string n) => Host.Invoke(Child(n), "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        public byte[][] SentBytes => Sent.Select(p => { Assert.That(p.Op, Is.EqualTo(Outbound.MapleSurvival)); return Bytes(p); }).ToArray();
    }

    static Rig Open()
    {
        var (packs, src) = Data();
        var r = new Rig();
        r.Model = new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f) };
        long now = 1000;
        r.M = new MapleSurvivalManager
        {
            Send = r.Sent.Add, CommonByKey = k => r.Model.Tables.Common(k), SystemLine = r.Lines.Add,
            ShowBox = _ => { }, NowMsec = () => now, Throttle = new PacketThrottle(),
        };
        var c = r.C = new MapleSurvivalDialogController(r.M)
        {
            CommonByKey = k => r.Model.Tables.Common(k),
            SystemNotice = r.Notices.Add,
            Table = () => r.Model.Tables.MapleSurvival,
            FeatureEnabled = r.Model.IsFeatureEnabled,
        };
        r.M.StateChanged += c.RefreshState;
        r.M.LobbySeasonChanged += c.RefreshSeason;
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Host = new UiHost(p, c, r.Model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return r;
    }

    [Test]
    [GameData]
    public void TheLobbyOpensWithRegisterShown()
    {
        var r = Open();
        Assert.That(r.Page, Is.Not.Null);
        Assert.That(r.Visible("m_registerButton"), Is.True);
        Assert.That(r.Visible("m_unregisterButton"), Is.False);
        Assert.That(r.C.GaugeWidth, Is.GreaterThan(0));
        // no season known: the free season texts
        Assert.That(r.Text("m_seasonTitle"), Is.EqualTo(r.Model.Tables.Common("s_maple_survival_ui_free_season_title")));
    }

    [Test]
    [GameData]
    public void RegisterQueuesAndUnregisterLeaves()
    {
        var r = Open();
        r.Click("m_registerButton");
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x00 } }));
        r.M.Apply(Mode(SurvivalPacket.MatchStartedMode));
        Assert.That(r.M.State, Is.EqualTo(1));
        Assert.That((r.Visible("m_registerButton"), r.Visible("m_unregisterButton")), Is.EqualTo((false, true)));
        if (r.Child("m_progressIcon") != null) Assert.That(r.Visible("m_progressIcon"), Is.True);
        r.Sent.Clear();
        r.C.OnRegister();   // queued: the "cant now" notice, nothing sent
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Model.Tables.Common("s_maple_survival_ui_cant_now") }));
        r.Click("m_unregisterButton");
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x02 } }));
        r.M.Apply(Mode(SurvivalPacket.MatchCancelledMode));
        Assert.That((r.Visible("m_registerButton"), r.Visible("m_unregisterButton")), Is.EqualTo((true, false)));
    }

    [Test]
    public void MatchedBoxAcceptsOrRefusesAndRejoinLine()
    {
        var sent = new List<IOutPacket>();
        var lines = new List<string>();
        var boxes = new List<MessageBoxData>();
        var m = new MapleSurvivalManager { Send = sent.Add, SystemLine = lines.Add, CommonByKey = k => k, ShowBox = boxes.Add, Throttle = new PacketThrottle() };
        m.Apply(new SurvivalPacket(SurvivalPacket.MatchedMode) { CharacterId = 5, Short = true });
        Assert.That(m.State, Is.EqualTo(2));
        Assert.That(boxes, Has.Count.EqualTo(1));
        Assert.That(boxes[0].Msg, Does.StartWith("s_maple_survival_matching_complete"));
        m.OnMatchBox(0, boxes[0]);
        m.OnMatchBox(1, boxes[0]);
        Assert.That(sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x01 }, new byte[] { 0x03, 0x00 } }));
        sent.Clear();
        m.RequestMatch();   // matched: the rejoin line, nothing sent
        Assert.That(sent, Is.Empty);
        Assert.That(lines, Is.EqualTo(new[] { "s_maple_survival_matching_rejoin" }));
        m.Apply(new SurvivalPacket(SurvivalPacket.ReinviteMode) { CharacterId = 0 });
        Assert.That(boxes[^1].Msg, Does.Contain("s_maple_survival_ui_notice_firstmatch_char_bind"));
        m.OnRejoinBox(0, boxes[^1]);
        Assert.That(sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x06 } }));
    }

    /// <summary>The global client's numbers (0x140581d40, 0x140581de0, 0x1405822c0, 0x140582380): 1 leaves and 2 accepts the solo match,
    /// 5 leaves and 6 accepts the squad match, each only in its state.</summary>
    [Test]
    public void TheGlobalClientNumbersTheMatchRequestsDifferently()
    {
        long now = 10_000;
        var sent = new List<IOutPacket>();
        var notices = new List<string>();
        var party = default(MapleSurvivalManager.SquadParty);
        var m = new MapleSurvivalManager
        {
            Gms2 = () => true, Send = sent.Add, CommonByKey = k => k, SystemNotice = (t, _) => notices.Add(t), NowMsec = () => now,
            Throttle = new PacketThrottle(), Party = () => party,
        };
        byte[][] Take() { var b = sent.Select(Bytes).ToArray(); sent.Clear(); return b; }
        byte[][] none = [];

        m.CancelMatch(); m.AcceptMatch(); m.RefuseMatch(0);
        Assert.That(Take(), Is.EqualTo(none), "neither queued nor matched");
        m.Apply(Mode(SurvivalPacket.MatchStartedMode));
        m.CancelMatch();
        Assert.That(Take(), Is.EqualTo(new[] { new byte[] { 1 } }), "leaves the queue");

        m.Apply(new SurvivalPacket(SurvivalPacket.MatchedMode) { CharacterId = 5 });
        var box = new MessageBoxData(0);
        m.OnMatchBox(0, box);
        m.OnMatchBox(1, box);
        Assert.That(Take(), Is.EqualTo(new[] { new byte[] { 2 }, new byte[] { 3, 0 } }), "accepts, refuses");
        party = new(true, false, 2, false);
        m.OnMatchBox(0, box);
        Assert.That(Take(), Is.EqualTo(none), "not in a party");
        Assert.That(notices, Is.EqualTo(new[] { "s_maple_survival_error_solo_join" }));

        m.CancelSquadMatch();
        Assert.That(Take(), Is.EqualTo(none), "a member who is not the chief");
        party = new(true, true, 2, false);
        m.CancelSquadMatch(); m.CancelSquadMatch();
        Assert.That(Take(), Is.EqualTo(new[] { new byte[] { 5 } }), "once in 1000 ms");
        m.OnRejoinBox(1, box);
        Assert.That(Take(), Is.EqualTo(none), "the squad box's cancel sends nothing");
        m.OnRejoinBox(0, box); m.OnRejoinBox(0, box);
        Assert.That(Take(), Is.EqualTo(new[] { new byte[] { 6 } }));
        party = default;
        now += 1000;
        m.OnRejoinBox(0, box);
        Assert.That(m.RequestSeasonRecord(), Is.False, "mode 5 is no record request there");
        Assert.That(Take(), Is.EqualTo(none));

        m.EquipSkin(1, 7); m.EquipSkin(1, 8);
        m.ClaimRewards(1, 0); m.ClaimRewards(2, 0);
        Assert.That(Take().Select(b => b[0]), Is.EqualTo(new byte[] { 8, 0x23 }), "both throttled");
    }

    [Test]
    public void RefreshAndSeasonRecordAreThrottled()
    {
        long now = 10_000;
        var sent = new List<IOutPacket>();
        var m = new MapleSurvivalManager { Send = sent.Add, NowMsec = () => now, Throttle = new PacketThrottle() };
        Assert.That((m.RequestRefresh(), m.RequestRefresh()), Is.EqualTo((true, false)));
        Assert.That((m.RequestSeasonRecord(), m.RequestSeasonRecord()), Is.EqualTo((true, false)));
        now += 500;
        Assert.That((m.RequestRefresh(), m.RequestSeasonRecord()), Is.EqualTo((true, false)));
        Assert.That(sent.Select(Bytes), Is.EqualTo(new[] { new byte[] { 0x12 }, new byte[] { 0x05 }, new byte[] { 0x12 } }));
    }

    [Test]
    [GameData]
    public void TablesAndRewardUrlOfTheDataSet()
    {
        var (packs, _) = Data();
        var t = GameTables.Shared(packs, "en");
        var table = t.MapleSurvival;
        string url = t.MapleSurvivalSeasonRewardUrl;
        TestContext.Out.WriteLine($"{DataSets.Name}: {table.Levels.Count} levels, {table.LevelRewards.Count} rewards, {table.Periods.Count} periods, url '{url}'");
        Assert.That(url == "" || MapleSurvivalDialogController.IsWebAddress(url), Is.True, url);
        // the pass mode (feature 160) skips the level rewards (CMapleSurvivalTable::Load, maplesurvival.cpp:220)
        bool pass = LobbyFeatures.IsEnabled(packs, "SurvivalContents03");
        if (pass) Assert.That(table.LevelRewards, Is.Empty);
        else if (table.Levels.Count > 0) Assert.That(table.LevelRewards, Is.Not.Empty);   // a data set without the survival files has none
        if (table.Levels.Count > 0) Assert.That(MapleSurvivalDialogController.LevelProgress(table, 1, 0).Rate, Is.InRange(0f, 1f));
    }

    [Test]
    public void LevelProgressPeriodAndAddress()
    {
        var table = new MapleSurvivalTable(System.Xml.Linq.XDocument.Parse("<ms2><survivalLevelExp level='2' reqExp='100' grade='1'/><survivalLevelExp level='3' reqExp='9223372036854775807'/></ms2>"),
            null, null, null);
        Assert.That(MapleSurvivalDialogController.LevelProgress(table, 1, 25), Is.EqualTo((100L, 0.25f)));
        Assert.That(MapleSurvivalDialogController.LevelProgress(table, 2, 5).Rate, Is.EqualTo(1f));
        Assert.That(MapleSurvivalDialogController.LevelProgress(table, 9, 5), Is.EqualTo((0L, 1f)));
        Assert.That(MapleSurvivalTable.PeriodParts("2020-1-2-3-4", "2021-x-5"), Is.EqualTo(new[] { 2020, 1, 2, 3, 4, 2021, 0, 0, 0, 0 }));
        Assert.That(MapleSurvivalDialogController.IsWebAddress("HTTPS://a"), Is.True);
        Assert.That(MapleSurvivalDialogController.IsWebAddress("ftp://a"), Is.False);
    }
}
