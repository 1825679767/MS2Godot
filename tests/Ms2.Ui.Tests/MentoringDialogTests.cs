using Maple2.PacketLib.Tools;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The mentoring dialog (uimentoringdialog, UIMentoringDialog 0x4f4b), its invite dialog (uiinvitementoringdialog,
/// UIInviteMentoringDialog 0x4f4c) with the mentee search, the game menu's mentoring entry and the mentoring event value
/// (CGameEventValueMentoring). The movie tests need MS2_DATA.
/// </summary>
[DataFixture]
public class MentoringDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    static UiHost Load(UiController c, UiModel m)
    {
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, m);
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    static string Text(GameTables tb, string key) => tb.Common(key) ?? "";      // the controllers' Str

    static byte[] Bytes(IOutPacket p)
    {
        var w = new ByteWriter();
        p.Write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    static GameEventMessage Events(byte kind, params MentoringEvent[] e) =>
        new(kind, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { MentoringEvents = e };

    static MentoringBook BookWithRole(byte role)
    {
        var b = new MentoringBook { FindPlayer = id => id == 7, SelfObject = () => 7 };
        var w = new ByteWriter();
        w.WriteByte(1); w.WriteByte(role); w.WriteInt(7);       // mode 1, OnResult: the role of object 7
        b.OnPacket(MentoringPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
        Assert.That(b.LocalRole(), Is.EqualTo(role));
        return b;
    }

    // ---- CGameEventValueMentoring ------------------------------------------------------------------------------------

    [Test]
    public void TheEventValueFollowsTheReturnUserEvents()
    {
        var v = new MentoringEventValue();
        int changes = 0;
        v.Changed += () => changes++;
        v.Apply(Events(0, new MentoringEvent(1, 0, 10, 20, new uint[] { 5 })));
        Assert.That((v.Id, changes), Is.EqualTo((0, 0)), "a mentoring id of 0 sets nothing");
        v.Apply(Events(0, new MentoringEvent(2, 3, 100, 200, new uint[] { 50300001, 50300002 })));
        Assert.That((v.Id, v.BeginTime, v.EndTime), Is.EqualTo((3, 100L, 200L)));
        Assert.That(v.HasId(50300002), Is.True);
        Assert.That(v.HasId(5), Is.False);
        v.Apply(Events(1, new MentoringEvent(2, 4, 0, 0, Array.Empty<uint>())));
        Assert.That(v.Id, Is.EqualTo(3), "Add skips an id held");
        v.Apply(Events(3, new MentoringEvent(2, 4, 300, 400, Array.Empty<uint>())));
        Assert.That((v.Id, v.BeginTime), Is.EqualTo((4, 300L)), "Update: the held one stopped, the new one started");
        v.Apply(new GameEventMessage(2, Array.Empty<ShutdownInteractObjectEvent>(), new[] { 2 }, false));
        Assert.That((v.Id, v.Ids.Count), Is.EqualTo((0, 0)));
        Assert.That(changes, Is.EqualTo(4));
    }

    // ---- UIMentoringDialog ------------------------------------------------------------------------------------------

    [Test]
    public void TheTabsFollowTheRole()
    {
        // GetTabs (@0x140e5f0a0)
        Assert.That(MentoringDialogController.GetTabs(1), Is.EqualTo(new[] { "MenteeRegisterPage", "BuffPage" }));
        Assert.That(MentoringDialogController.GetTabs(4), Is.EqualTo(new[] { "MentorRegisterPage", "BuffPage" }));
        Assert.That(MentoringDialogController.GetTabs(2), Is.EqualTo(new[] { "MenteePage", "RewardPage", "MissionPage", "BuffPage" }));
        Assert.That(MentoringDialogController.GetTabs(5), Is.EqualTo(new[] { "MentorPage", "BuffPage" }));
        Assert.That(MentoringDialogController.GetTabs(3), Is.Empty);
        Assert.That(MentoringDialogController.GetTabs(0), Is.Empty);
    }

    [Test]
    public void TheMissionRewardRequestIsQuestModeOneD()
    {
        // UIMentoringMissionPage::vfunc_5 "onReceiveItem" (uimentoringmentorpage.cpp:576): u8 0x1d, i32 quest id
        var p = new QuestMentoringRewardRequest(50300001);
        Assert.That(p.Op, Is.EqualTo(Ms2.Net.Outbound.Quest));
        Assert.That(Bytes(p), Is.EqualTo(new byte[] { 0x1d, 0x61, 0x84, 0xff, 0x02 }));
    }

    [Test]
    public void TheGameMenuEntryIsBound()
    {
        var def = GameMenuTable.Defs.First(d => d.Id == 42);
        Assert.That(def.Action, Is.EqualTo(GameMenuActions.ToggleMentoring));
        Assert.That(GameMenuBindings.StateOf(def), Is.EqualTo(GameMenuBindings.State.Bound));
        Assert.That(GameMenuBindings.NotPorted.ContainsKey(42), Is.False);
    }

    [Test]
    [GameData]
    public void TheGameMenuClickChecksSeasonShutdownCandidatesAndLevels()
    {
        // FUN_14193c930 (uigamemenudialog.cpp:2052)
        var tb = Tables();
        var m = new UiModel(tb) { HasLocalPlayer = true };
        m.Player.Level = 60;
        var notices = new List<string>();
        var sent = new List<IOutPacket>();
        var ev = new MentoringEventValue();
        bool shut = false;
        var c = new MentoringDialogController
        {
            BoundModel = m, Event = ev, Notice = notices.Add, Send = sent.Add, IsShutdown = id => shut && id == 0x4a,
            Book = BookWithRole(4),
        };
        Assert.That(c.GameMenuClick(false), Is.False);
        Assert.That(notices.Last(), Is.EqualTo(Text(tb, "s_mentoring_error_season")), "no mentoring event");
        ev.Apply(Events(0, new MentoringEvent(1, 3, 0, 0, Array.Empty<uint>())));
        shut = true;
        c.GameMenuClick(false);
        Assert.That(notices.Last(), Is.EqualTo(tb.Common(0x2f7)), "content 0x4a shut down");
        shut = false;
        m.Player.Level = (int)tb.MentorRequireLevel - 1;
        c.GameMenuClick(false);
        Assert.That(notices.Last(), Is.EqualTo(Text(tb, "s_mentoring_error_mentor_candidate_level")));
        Assert.That(sent, Is.Empty);
        m.Player.Level = (int)tb.MentorRequireLevel;
        int n = notices.Count;
        Assert.That(c.GameMenuClick(true), Is.True, "an open dialog closes");
        Assert.That(c.GameMenuClick(false), Is.False);
        Assert.That(notices.Count, Is.EqualTo(n));
        Assert.That(Bytes(sent.Single()), Is.EqualTo(Bytes(MentoringRequest.Load())), "Mentor u8 9");
        c.Book = BookWithRole(3);
        c.GameMenuClick(false);
        Assert.That(notices.Last(), Is.EqualTo(Text(tb, "s_mentoring_error_mentee_none_candidate")), "role 3 without a name");
    }

    [Test]
    public void TheRewardCoinIndexIsAnUnsignedClamp()
    {
        // ASMentoringRewardPage::Refresh (@0x140e62cc0): Clamp<unsigned>((unsigned&)level, 0, 2)
        Assert.That(new[] { 0, 1, 2, 3, -1, int.MinValue }.Select(MentoringDialogController.AttendCoinIndex),
            Is.EqualTo(new[] { 0, 1, 2, 2, 2, 2 }), "a negative level is a large unsigned value: the last coin");
    }

    [Test]
    [GameData]
    public void TheDialogLoadsWithTheRolesTabs()
    {
        var m = new UiModel(Tables()) { HasLocalPlayer = true };
        var c = new MentoringDialogController { Book = BookWithRole(2), Event = new MentoringEventValue() };
        var h = Load(c, m);
        Assert.That(c.Tabs, Is.EqualTo(MentoringDialogController.GetTabs(2)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    // ---- UIInviteMentoringDialog: the mentee search ------------------------------------------------------------------

    [Test]
    [GameData]
    public void TheMenteeSearchIsTheFailedSearchLineAndNoRows()
    {
        // CMenteeSearchManager::RequestSearch (@0x140b6e730) with no search service: OnWebResult's (@0x140b6e800) error branch
        var tb = Tables();
        var lines = new List<(string, int)>();
        var sent = new List<IOutPacket>();
        var c = new InviteMentoringDialogController
        {
            ChatLine = (t, type) => lines.Add((t, type)), Send = sent.Add, FeatureEnabled = f => f == 0x3f,
            Event = new MentoringEventValue(),
        };
        var h = Load(c, new UiModel(tb) { HasLocalPlayer = true });
        Assert.That(c.MentorPage, Is.True);
        Assert.That(lines, Is.EqualTo(new[] { (Text(tb, InviteMentoringDialogController.SearchErrorKey), 20) }));
        if (DataSets.HoldsKmsData)       // GMS2's stringcommon has no s_mentoring_* key: the line is then empty
            Assert.That(Text(tb, InviteMentoringDialogController.SearchErrorKey), Is.Not.Empty);
        Assert.That(c.Mentors, Is.Empty, "no response kept: no rows");
        Assert.That(sent, Is.Empty, "the mentor frame asks the server nothing");
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheMenteeSearchStopsOnShutdownOrTheFeatureOff()
    {
        // RequestSearch: content 0x41 shut down or feature 0x3f off -> nothing
        foreach (var (shutdown, feature) in new[] { (true, true), (false, false) })
        {
            var lines = new List<(string, int)>();
            var c = new InviteMentoringDialogController
            {
                ChatLine = (t, type) => lines.Add((t, type)), IsShutdown = id => shutdown && id == 0x41,
                FeatureEnabled = f => feature && f == 0x3f, Event = new MentoringEventValue(),
            };
            var h = Load(c, new UiModel(Tables()) { HasLocalPlayer = true });
            Assert.That(c.MentorPage, Is.True);
            Assert.That(lines, Is.Empty, $"shutdown {shutdown} feature {feature}");
            Assert.That(h.RT.Errors, Is.Empty);
        }
    }

    [Test]
    [GameData]
    public void TheMenteeFrameAsksTheServerForTheMentorList()
    {
        var lines = new List<(string, int)>();
        var sent = new List<IOutPacket>();
        var c = new InviteMentoringDialogController
        {
            ChatLine = (t, type) => lines.Add((t, type)), Send = sent.Add, FeatureEnabled = _ => true, Event = new MentoringEventValue(),
        };
        c.ShowMenteePage();
        var h = Load(c, new UiModel(Tables()) { HasLocalPlayer = true });
        Assert.That(Bytes(sent.Single()), Is.EqualTo(Bytes(MentoringRequest.MentorList())), "SendOp::Mentor mode 2");
        Assert.That(lines, Is.Empty, "no mentee search on the mentee frame");
        Assert.That(h.RT.Errors, Is.Empty);
    }
}
