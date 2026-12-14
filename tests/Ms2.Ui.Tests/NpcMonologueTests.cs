using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The npc monologue (CNpc::UpdateMonologue, UITalkManager::ShowNpcMonologue) over the npc scripts and the
/// uipopupimageballoon movie (needs MS2_DATA).
/// </summary>
[DataFixture]
public class NpcMonologueTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static NpcScriptTable scripts { get => scriptsBySet.Value; set => scriptsBySet.Value = value; }
    static readonly PerDataSet<NpcScriptTable> scriptsBySet = new();

    static void Data()
    {
        if (packs != null) return;
        var d = DataSets.Dir();
        packs = TestData.Packs(d);
        src = TestData.Movies(packs);
        tables = GameTables.Shared(packs, "en");
        scripts = new NpcScriptTable(packs, new GameStrings(packs, "en"), e => FeatureElements.IsAvailable(packs, e));
    }

    static UiHost Load(UiController c)
    {
        Data();
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) p.Tick();
        return h;
    }

    static Func<uint> Seq(params uint[] v)
    {
        int i = 0;
        return () => v[Math.Min(i++, v.Length - 1)];
    }

    [Test]
    [GameData]
    public void MonologuesCarryTheirPopupStateAndWeight()
    {
        Data();
        // npc 11003520: two <monologue popupProp="10">, no popupState (the CTalkScript default 9)
        var list = scripts.Monologues(11003520);
        Assert.That(list, Is.Not.Null);
        Assert.That(list.Select(s => s.Id), Is.EqualTo(new[] { 10, 20 }));
        Assert.That(list.All(s => s.PopupState == 9 && s.PopupProp == 10), Is.True);
        // an npc without popup attributes: weight 100
        Assert.That(scripts.Monologues(11000004)?.All(s => s.PopupState == 9 && s.PopupProp == 100), Is.True);
        Assert.That(scripts.Monologues(11003520).All(s => s.Kind == "monologue" && s.Contents.Count > 0), Is.True);
        // the npc keeps them among its scripts too
        Assert.That(scripts.Find(11003520).Scripts.Count(s => s.Kind == "monologue"), Is.EqualTo(2));
        // a mob (friendly 0) has monologues too: UpdateMonologue has no mob test
        Assert.That(scripts.Monologues(21000003), Is.Not.Null.And.Not.Empty);
        Assert.That(new NpcTable(packs).Find(21000003)?.Friendly, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void ThePickRollsUnderTheWeightsThenByWeight()
    {
        Data();
        // total 20: a first roll of 5 (< 20) picks by 13 % 20: 10 > 13 no, 20 > 13 the second
        Assert.That(scripts.PickMonologue(11003520, 9, Seq(5, 13))?.Id, Is.EqualTo(20));
        Assert.That(scripts.PickMonologue(11003520, 9, Seq(5, 9))?.Id, Is.EqualTo(10));
        // a first roll at or over the total shows nothing (105 % 100 = 5 is under it again)
        Assert.That(scripts.PickMonologue(11003520, 9, Seq(20)), Is.Null);
        Assert.That(scripts.PickMonologue(11003520, 9, Seq(99)), Is.Null);
        Assert.That(scripts.PickMonologue(11003520, 9, Seq(105, 0))?.Id, Is.EqualTo(10));
        // no monologue of that state, or none at all
        Assert.That(scripts.PickMonologue(11003520, 7, Seq(0, 0)), Is.Null);
        Assert.That(scripts.PickMonologue(1, 9, Seq(0, 0)), Is.Null);
    }

    [Test]
    [GameData]
    public void TheTimerShowsAMonologueThenStopsItAfterTheShowTime()
    {
        var balloons = new ChatBalloonController { ProgressiveLoading = false };
        Load(balloons);
        int talkingWith = 0;
        var voices = new List<string>();
        var m = new NpcMonologue(balloons, scripts)
        {
            IntervalMs = 15000,
            RandomMs = 10000,
            ShowTimeMs = 5000,
            Rand = Seq(3, 0, 0),
            TalkingObjectId = () => talkingWith,
            Resolve = t => scripts.Resolve(t, "P"),
            PlayVoice = (_, v) => voices.Add(v),
        };
        var npc = new NpcMonologue.Npc { ObjectId = 5, NpcId = 11003520, Balloon = new ChatBalloonController.Actor { ObjectId = 5, IsNpc = true } };
        // a quest mark: no monologue
        m.QuestState = _ => 0;
        m.Update(npc, 30f);
        Assert.That(npc.Elapsed, Is.EqualTo(0));
        m.QuestState = _ => 4;
        // the CNpc constructor's 0 head start: 24.999 s is short of 15 s + 10 s
        m.Update(npc, 24.999f);
        var e = balloons.NpcBalloon(npc.Balloon);
        Assert.That(e.Active, Is.False);
        m.Update(npc, 0.001f);
        // shown: the picked monologue's text (Rand 3 < 20, then 0 % 20: the first) with its words replaced
        Assert.That(e.Active, Is.True);
        Assert.That(e.Text, Is.EqualTo(scripts.Resolve(scripts.Monologues(11003520)[0].Contents[0].Text, "P")));
        Assert.That(e.Text, Is.Not.Empty.And.Not.Contain("$script"));
        // ResetMonologueTimer: elapsed 0, the head start from Unk_Random(5 * (Rand() % 10000)) mod 10000
        Assert.That(npc.Elapsed, Is.EqualTo(0));
        Assert.That(npc.HeadStart, Is.EqualTo((int)(new QuestRandom(0).Next() % 10000)));
        // active: MonologueShowTime stops it
        m.Update(npc, 4.9f);
        Assert.That(e.Active, Is.True);
        m.Update(npc, 0.1f);
        Assert.That(e.Active, Is.False);
        Assert.That(npc.Elapsed, Is.EqualTo(0));
        // the npc in talk gets none
        talkingWith = 5;
        m.Show(npc);
        Assert.That(e.Active, Is.False);
        // a kept balloon (a chat) stops the timer
        talkingWith = 0;
        ChatBalloonController.Keep(e);
        m.Update(npc, 60f);
        Assert.That(npc.Elapsed, Is.EqualTo(0));
        Assert.That(e.Active, Is.False);
    }

    [Test]
    [GameData]
    public void ASubSceneStopsTheTimer()
    {
        var balloons = new ChatBalloonController { ProgressiveLoading = false };
        Load(balloons);
        var m = new NpcMonologue(balloons, scripts) { InSubScene = () => true, Rand = Seq(0) };
        var npc = new NpcMonologue.Npc { ObjectId = 9, NpcId = 11003520, Balloon = new ChatBalloonController.Actor { ObjectId = 9, IsNpc = true } };
        m.Update(npc, 100f);
        Assert.That(npc.Elapsed, Is.EqualTo(0));
        Assert.That(balloons.Entities.Count, Is.EqualTo(0));
    }

    [Test]
    [GameData]
    public void AStatesLineShowsThePopupStatesPickAndItsVoiceThenResetsTheTimer()
    {
        var balloons = new ChatBalloonController { ProgressiveLoading = false };
        Load(balloons);
        // the first npc whose popup state 2 monologue has a text (StateRegen's line, FUN_1410943b0(npc, 2))
        var npcs = NpcTable.For(packs);
        NpcScriptTable.Script line = null;
        int npcId = 0;
        foreach (var row in npcs.Rows)
        {
            var list = scripts.Monologues(row.Id);
            line = list?.FirstOrDefault(x => x.PopupState == 2 && x.PopupProp > 0 && x.Contents.Count > 0 && !string.IsNullOrEmpty(x.Contents[0].Text));
            if (line != null) { npcId = row.Id; break; }
        }
        Assert.That(line, Is.Not.Null, "a popup state 2 monologue");
        var voices = new List<string>();
        var m = new NpcMonologue(balloons, scripts)
        {
            Rand = Seq(0, (uint)scripts.Monologues(npcId).Where(x => x.PopupState == 2).TakeWhile(x => x != line).Sum(x => x.PopupProp), 0),
            TalkingObjectId = () => 7,          // the npc in talk still says it: the line has no talk test
            Resolve = t => scripts.Resolve(t, "P"),
            PlayVoice = (_, v) => voices.Add(v),
        };
        var npc = new NpcMonologue.Npc { ObjectId = 7, NpcId = npcId, Balloon = new ChatBalloonController.Actor { ObjectId = 7, IsNpc = true }, Elapsed = 1234 };
        m.Line(npc, 2);
        var e = balloons.NpcBalloon(npc.Balloon);
        Assert.That(e.Active, Is.True);
        Assert.That(e.Text, Is.EqualTo(scripts.Resolve(line.Contents[0].Text, "P")));
        Assert.That(voices, Is.EqualTo(string.IsNullOrEmpty(line.Contents[0].VoiceId) ? Array.Empty<string>() : new[] { line.Contents[0].VoiceId }));
        Assert.That(npc.Elapsed, Is.EqualTo(0), "ResetMonologueTimer");
        // an npc without a line of the kind: no balloon, the timer still resets
        balloons.Stop(e);
        npc.Elapsed = 99;
        m.Line(npc, 77);
        Assert.That(e.Active, Is.False);
        Assert.That(npc.Elapsed, Is.EqualTo(0));
    }
    [Test]
    [GameData]
    public void SpawnDrawsEachNpcsHeadStartSoAFieldLoadDoesNotSpeakAtOnce()
    {
        var balloons = new ChatBalloonController { ProgressiveLoading = false };
        Load(balloons);
        var m = new NpcMonologue(balloons, scripts) { IntervalMs = 15000, RandomMs = 10000, ShowTimeMs = 5000, Rand = Seq(1234, 4321, 999, 3, 0) };
        // CNpc::vfunc_124's ResetMonologueTimer: Unk_Random(object id * (Rand() % MonologueRandom)), its first draw mod MonologueRandom
        var npcs = new[] { 101, 102, 103 }.Select(id => m.Spawn(id, 11003520, new ChatBalloonController.Actor { ObjectId = id, IsNpc = true })).ToArray();
        uint[] draws = { 1234, 4321, 999 };
        for (int i = 0; i < npcs.Length; i++)
        {
            Assert.That(npcs[i].Elapsed, Is.EqualTo(0));
            Assert.That(npcs[i].HeadStart, Is.EqualTo((int)(new QuestRandom(unchecked(npcs[i].ObjectId * (int)(draws[i] % 10000))).Next() % 10000)));
        }
        Assert.That(npcs.Select(n => n.HeadStart).Distinct().Count(), Is.EqualTo(3));
        // the first monologue comes once m_nDE0 + m_nDE4 reaches 15 s + 10 s: each npc at its own time (the picks draw 3 then 0s)
        foreach (var n in npcs)
        {
            var e = balloons.NpcBalloon(n.Balloon);
            m.Update(n, (25000 - n.HeadStart - 1) / 1000f);
            Assert.That(e.Active, Is.False, $"npc {n.ObjectId} early");
            n.Elapsed = 25000 - n.HeadStart - 1;    // the float step's truncation kept out of the threshold check
            m.Update(n, 0.001f);
            Assert.That(e.Active, Is.True, $"npc {n.ObjectId} at {25000 - n.HeadStart} ms");
        }
        // no MonologueRandom: no head start
        var flat = new NpcMonologue(balloons, scripts) { RandomMs = 0, Rand = Seq(1234) };
        Assert.That(flat.Spawn(104, 11003520, new ChatBalloonController.Actor { ObjectId = 104, IsNpc = true }).HeadStart, Is.EqualTo(0));
    }

    static MaidRecord Maid(long expire, MaidProfile profile = null) =>
        new(0, 0, 9, 0, 0, 0, 0, 1, 0, 50, 1, 0, expire, Array.Empty<int>(), profile ?? MaidProfile.Empty);

    [Test]
    public void AnAffinityNpcAsksKind7WhenItsMaidIsNotExpiredAndKind8WhenItIs()
    {
        Assert.That(NpcMonologue.KindOf(0, Maid(2000), 1000), Is.EqualTo(9), "no maid uid (vfunc_128)");
        Assert.That(NpcMonologue.KindOf(9, null, 1000), Is.EqualTo(9), "no GetMaid record");
        Assert.That(NpcMonologue.KindOf(9, Maid(2000), 1000), Is.EqualTo(7));
        Assert.That(NpcMonologue.KindOf(9, Maid(1000), 1000), Is.EqualTo(7), "CMaid::IsExpired: the expiry before the server time");
        Assert.That(NpcMonologue.KindOf(9, Maid(999), 1000), Is.EqualTo(8));
    }

    [Test]
    [GameData]
    public void ShowAsksTheKindOfItsNpcAndLineFillsAMaidsWords()
    {
        var balloons = new ChatBalloonController { ProgressiveLoading = false };
        Load(balloons);
        // the whole list: every npc with monologues of kind 7 or 8, and what each kind holds
        int with7 = 0, with8 = 0, with9 = 0, words = 0;
        int id7 = 0;
        foreach (var row in NpcTable.For(packs).Rows)
        {
            var list = scripts.Monologues(row.Id);
            if (list == null) continue;
            if (list.Any(x => x.PopupState == 7)) { with7++; if (id7 == 0) id7 = row.Id; }
            if (list.Any(x => x.PopupState == 8)) with8++;
            if (list.Any(x => x.PopupState == 9)) with9++;
            words += list.Count(x => x.Contents.Any(c => c.Text != null && (c.Text.Contains("$Maid") || c.Text.Contains("$Owner"))));
        }
        TestContext.WriteLine($"npcs with monologue kind 7: {with7}, kind 8: {with8}, kind 9: {with9}; scripts with maid words: {words}");
        // a synthetic npc id keeps the test independent of which npcs carry the kinds: the kind asked is the kind picked
        var asked = new List<int>();
        var m = new NpcMonologue(balloons, scripts) { Rand = Seq(0, 0, 0), Resolve = t => t };
        Assert.That(id7, Is.Not.Zero, "an npc with kind 7 monologues");
        var npc = new NpcMonologue.Npc { ObjectId = 5, NpcId = id7, Balloon = new ChatBalloonController.Actor { ObjectId = 5, IsNpc = true } };
        m.Kind = n => { asked.Add(7); return 7; };
        m.Show(npc);
        Assert.That(asked, Is.EqualTo(new[] { 7 }), "Show asks Kind(npc)");
        var first = scripts.Monologues(id7).First(x => x.PopupState == 7);
        var e = balloons.NpcBalloon(npc.Balloon);
        if (first.PopupProp > 0 && first.Contents.Count > 0)
        {
            Assert.That(e.Active, Is.True);
            Assert.That(e.Text, Is.EqualTo(first.Contents[0].Text), "the kind 7 line, not the kind 9 one");
        }
        // Line: a maid's words go through MaidWords before the balloon
        var l = new NpcMonologue(balloons, scripts) { Rand = Seq(0, 0, 0), MaidWords = (_, t) => t + "|words" };
        NpcScriptTable.Script line = null; int lineId = 0;
        foreach (var row in NpcTable.For(packs).Rows)
        {
            line = scripts.Monologues(row.Id)?.FirstOrDefault(x => x.PopupState == 2 && x.PopupProp > 0 && x.Contents.Count > 0 && !string.IsNullOrEmpty(x.Contents[0].Text));
            if (line != null) { lineId = row.Id; break; }
        }
        Assert.That(line, Is.Not.Null);
        l.Rand = Seq(0, (uint)scripts.Monologues(lineId).Where(x => x.PopupState == 2).TakeWhile(x => x != line).Sum(x => x.PopupProp), 0);
        var n2 = new NpcMonologue.Npc { ObjectId = 6, NpcId = lineId, Balloon = new ChatBalloonController.Actor { ObjectId = 6, IsNpc = true } };
        l.Line(n2, 2);
        Assert.That(balloons.NpcBalloon(n2.Balloon).Text, Does.EndWith("|words"));
    }
}
