using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIAllianceQuestDialog (unit_140bf60f0_uialliancequestdialog.cpp, UI id 0x4f50, movie uialliancequestdialog) as
/// <see cref="AllianceQuestDialogController"/>: the officer npc's talk ui, the list over every alliance's type 9 quests of the
/// data in the real movie, the rows of every quest with property bit 0 (special) or bit 2 (completion ticket), the fameLimit
/// and season texts, and the sends.
/// </summary>
[DataFixture]
public class AllianceQuestDialogTests
{
    static readonly PerDataSet<WorldMapQuestRig> rigs = new();

    static WorldMapQuestRig Rig() => WorldMapQuestRig.For(rigs, DataSets.Name == "kms" ? "MS2_DATA" : "MS2_GMS2_DATA");

    static void SetPoints(FameBook book, int alliance, int points)
    {
        var w = new ByteWriter();
        w.WriteByte(0xb); w.WriteShort((short)alliance); w.WriteInt(points);
        book.Apply(UserEnvMessage.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray())));
    }

    sealed class Opened
    {
        public AllianceQuestDialogController C;
        public UiHost H;
        public Runtime Rt;
        public UiModel Model;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public int EndTalks;
        public int Rows => (int)Ms2.Avm2.Rt.ToNumber(H.Get(H.Get(H.Child("m_list"), "dataProvider"), "length"));
    }

    /// <summary>The dialog of the alliance's officer kind over the rig, its movie loaded; every alliance at its top grade unless
    /// <paramref name="points"/> says otherwise.</summary>
    static Opened Open(WorldMapQuestRig r, int alliance, Func<int, int> points = null, int level = 99, int tickets = 0)
    {
        var fame = r.Names.Fame;
        var book = new FameBook();
        foreach (int a in fame.AllianceIds)
            SetPoints(book, a, points?.Invoke(a) ?? fame.GetGradePoint(a, fame.GetMaxGrade(a)));
        r.FameGradeOf = a => fame.GetGradeByPoint(a, book.GetFamePoints(a));
        r.Lv = level;
        int kind = fame.Defs.First(d => d.Alliance == alliance).OfficerNpcKind;
        var o = new Opened();
        o.Model = new UiModel(r.Names) { HasLocalPlayer = true };
        o.Model.Player.Level = level;
        o.Model.Features.Add(AllianceQuestDialogController.TicketFeature);
        o.C = new AllianceQuestDialogController
        {
            Quests = r.Table, State = r, Context = r, Rules = r.Rules,
            Fame = new FameTexts { Table = fame, Book = book, CommonByKey = r.Names.Common },
            NpcKind = kind,
            ItemCountByTag = tag => tag == AllianceQuestDialogController.TicketTag ? tickets : 0,
            Send = o.Sent.Add, ShowBox = o.Boxes.Add, EndTalk = () => o.EndTalks++,
        };
        var (rt, player) = TestData.Movies(r.Packs).Open(o.C.Movie, x => x.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        o.Rt = rt;
        o.H = new UiHost(player, o.C, o.Model);
        Assert.That(o.H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) player.Tick();
        return o;
    }

    /// <summary>The dialog over an npc whose only page says <paramref name="text"/> with a voice, and the voices played from its first line on.</summary>
    internal static void OpenSaying(string text, string player, Action<AllianceQuestDialogController, UiHost, UiModel, List<string>> then)
    {
        var r = Rig();
        var def = r.Names.Fame.Defs.First();
        PassSeason(r, def.Alliance);
        var npc = new NpcScriptTable.Npc { Id = 99990001 };
        npc.Scripts.Add(new NpcScriptTable.Script { Kind = "select", Id = 1, Contents = { new NpcScriptTable.Content { Text = text, VoiceId = "voice" } } });
        var o = Open(r, def.Alliance);
        var voices = new List<string>();
        o.C.PlayVoice += voices.Add;
        o.Model.Player.Name = player;
        o.C.NpcScripts = npc;
        o.C.ScriptText = s => s;
        o.C.SetNpc();
        try { then(o.C, o.H, o.Model, voices); }
        finally { r.Reset(); }
    }

    /// <summary>The season's require quest rewarded: the list shows the quests instead of the requirement row.</summary>
    static void PassSeason(WorldMapQuestRig r, int alliance)
    {
        r.Reset();
        if (r.Names.Fame.GetSeason(alliance) is { RequireQuest: not 0 } s) r.Reward(s.RequireQuest);
    }

    [Test]
    public void TheOfficerNpcsTalkUiIsPorted()
    {
        // NpcTalk opens a talk ui only when it is ported; before the dialog an officer npc's talk without a script ended at once
        Assert.That(NpcTalkUi.IsPorted(AllianceQuestDialogController.UiId), Is.True);
        Assert.That(NpcTalkUi.FameId, Is.EqualTo(AllianceQuestDialogController.UiId));
    }

    [Test]
    public void TheGradeLetterAndTheTicketCostFollowTheRank()
    {
        Assert.That(Enumerable.Range(-1, 7).Select(AllianceQuestDialogController.GradeLetter),
            Is.EqualTo(new[] { "", "S", "A", "B", "C", "D", "" }));
        Assert.That(Enumerable.Range(-1, 7).Select(rank => QuestRewards.LuaFameCompletionTicketCount(1, rank)),
            Is.EqualTo(new[] { 0, 90, 60, 50, 20, 10, 0 }));
    }

    [Test]
    public void FameLimitRowsAreReadByAllianceInIdOrder()
    {
        var t = new FameTable(
            XDocument.Parse("<ms2><season name='SkyFotress' requireQuest='91000013' requireLv='50' limitNpcScriptTag='tagA'>" +
                            "<fame alliance='DarkWind' officerNpcKind='100' symbol='DarkWind'/><fame alliance='GreenHood' officerNpcKind='104' symbol='GreenHood'/>" +
                            "<fame alliance='LumiKnight' officerNpcKind='102' symbol='LumiKnight'/></season></ms2>"),
            null, null,
            XDocument.Parse("<ms2><condition alliance='GreenHood' requireAlliance='' requireGrade=''/>" +
                            "<condition alliance='DarkWind' requireAlliance='LumiKnight,GreenHood' requireGrade='3,2'/>" +
                            "<condition alliance='LumiKnight' requireAlliance='DarkWind' requireGrade='2,4'/></ms2>"),
            _ => true);
        int dark = FameTable.Alliance("DarkWind"), green = FameTable.Alliance("GreenHood"), lumi = FameTable.Alliance("LumiKnight");
        Assert.That(t.GetLimit(dark), Is.EqualTo(new SortedDictionary<int, int> { [lumi] = 3, [green] = 2 }));
        Assert.That(t.GetLimit(dark)!.Keys, Is.Ordered, "the walk is in alliance id order");
        Assert.That(t.GetLimit(green), Is.Null, "no other alliance named");
        Assert.That(t.GetLimit(lumi), Is.Null, "list lengths differ: the row does not read");
        Assert.That((t.GetAllianceByNpcKind(100), t.GetAllianceByNpcKind(104), t.GetAllianceByNpcKind(1)), Is.EqualTo((dark, green, 0)));
        Assert.That(t.GetSeason(dark)!.LimitNpcScriptTag, Is.EqualTo("tagA"));
    }

    [Test]
    public void TheAllianceIndexHoldsTheType9QuestsInIdOrder()
    {
        var t = new QuestTable("NA", _ => true);
        static string Q(int id, int type, string alliance) =>
            $@"<quest id=""{id}""><basic questType=""{type}"" alliance=""{alliance}""/></quest>";
        t.AddQuests(XDocument.Parse("<ms2>" + Q(30, 9, "DarkWind") + Q(10, 9, "DarkWind") + Q(20, 1, "DarkWind") + Q(40, 9, "GreenHood") + "</ms2>"));
        t.BuildIndexes();
        int dark = FameTable.Alliance("DarkWind");
        Assert.That(t.QuestIdsByAlliance(dark), Is.EqualTo(new uint[] { 10, 30 }));
        Assert.That(t.QuestIdsByAlliance(99), Is.Empty);
    }

    /// <summary>Every alliance of the data: its index holds every type 9 quest of it, and the movie's list gets a row per listed quest.</summary>
    [Test, GameData]
    public void EveryAllianceListsItsQuestsInTheMovie()
    {
        var r = Rig();
        var fame = r.Names.Fame;
        Assert.That(fame.Defs, Is.Not.Empty, "fameDef.xml has alliances");
        r.DailyCountOf = _ => 1;        // GetDailyCompletedFlag: a repeat 2 quest lists only with a daily count entry
        int rows = 0;
        foreach (var def in fame.Defs)
        {
            int a = def.Alliance;
            var type9 = r.Table.Quests.Where(d => d.Type == 9 && d.Alliance == a).Select(d => (uint)d.Id).OrderBy(id => id).ToList();
            Assert.That(r.Table.QuestIdsByAlliance(a), Is.EqualTo(type9), $"alliance {a}");
            PassSeason(r, a);
            // a character past the story: every quest outside the alliance list that one of its quests requires is done
            foreach (uint q in type9.SelectMany(id => r.Table.Quest((int)id).RequireQuest).Distinct())
                if (r.Table.Quest((int)q) is { Type: not 9 }) r.Reward((int)q);
            var o = Open(r, a);
            Assert.That(o.C.Alliance, Is.EqualTo(a));
            var listed = o.C.ListQuests();
            Assert.That(o.C.RequirementText(), Is.Empty, $"alliance {a}: the season is passed");
            Assert.That(o.Rows, Is.EqualTo(listed.Count), $"alliance {a}: a row per listed quest");
            Assert.That(listed.Select(d => d.Id), Is.SubsetOf(type9.Select(id => (int)id)));
            Assert.That(o.Rt.Errors, Is.Empty);
            TestContext.WriteLine($"{DataSets.Name}: alliance {a} ({FameTable.AllianceName(a)}): {type9.Count} quests, {listed.Count} listed (repeat 0/2/3: {listed.Count(d => d.Repeat == 0)}/{listed.Count(d => d.Repeat == 2)}/{listed.Count(d => d.Repeat == 3)})");
            rows += listed.Count;
            o.C.Close();
            Assert.That(o.EndTalks, Is.EqualTo(1), "the close ends the talk");
        }
        r.DailyCountOf = _ => 0;
        Assert.That(rows, Is.GreaterThan(0), "some alliance lists a quest");
    }

    /// <summary>Every quest with property bit 0 or 2 (the whole list per bit): its row's grade is "Special" for bit 0, and a
    /// ticket cost shows for an active bit 2 quest with feature 0xef on, none when it is not active.</summary>
    [Test, GameData]
    public void EverySpecialAndTicketQuestRow()
    {
        var r = Rig();
        var all = r.Table.Quests.ToList();
        var special = all.Where(d => d.Special).ToList();
        var ticket = all.Where(d => d.AvailableCompletionTicket).ToList();
        TestContext.WriteLine($"{DataSets.Name}: {special.Count} special quests, {ticket.Count} completion ticket quests; " +
            $"not type 9: {string.Join(" ", special.Concat(ticket).Where(d => d.Type != 9).Select(d => d.Id).Distinct().Take(10))}");
        if (special.Count + ticket.Count == 0) Assert.Ignore("no quest has property bit 0 or 2 in this data");
        var byAlliance = special.Concat(ticket).Where(d => d.Type == 9).GroupBy(d => d.Alliance);
        foreach (var g in byAlliance)
        {
            if (!r.Names.Fame.Defs.Any(d => d.Alliance == g.Key)) continue;
            PassSeason(r, g.Key);
            var o = Open(r, g.Key);
            foreach (var d in g.Distinct())
            {
                var row = o.C.Row(d, "").ToDictionary(x => x.Item1, x => x.Item2);
                Assert.That(row["id"], Is.EqualTo((uint)d.Id));
                Assert.That(row["grade"], Is.EqualTo(d.Special ? "Special" : AllianceQuestDialogController.GradeLetter(d.Rank)), $"quest {d.Id}");
                Assert.That(row.ContainsKey("ticketStr"), Is.False, $"quest {d.Id}: no ticket without an active record");
                if (!d.AvailableCompletionTicket) continue;
                r.Start(d.Id);
                bool cost = QuestRewards.LuaFameCompletionTicketCount(d.Alliance, d.Rank) > 0;
                row = o.C.Row(d, "").ToDictionary(x => x.Item1, x => x.Item2);
                Assert.That(o.C.CanUseCompletionTicket(d.Id), Is.True, $"quest {d.Id}");
                Assert.That(row.ContainsKey("ticketStr"), Is.EqualTo(cost), $"quest {d.Id}: the ticket cost of rank {d.Rank}");
                o.Model.Features.Remove(AllianceQuestDialogController.TicketFeature);
                Assert.That(o.C.CanUseCompletionTicket(d.Id), Is.False, $"quest {d.Id}: feature 0xef off");
                o.Model.Features.Add(AllianceQuestDialogController.TicketFeature);
                r.Book.Remove(d.Id);
            }
            Assert.That(o.Rt.Errors, Is.Empty);
        }
    }

    /// <summary>The accept, complete, ticket and all buttons over the data's first alliance with quests.</summary>
    [Test, GameData]
    public void TheButtonsSendTheAllianceRequests()
    {
        var r = Rig();
        var def = r.Names.Fame.Defs.FirstOrDefault(d => r.Table.QuestIdsByAlliance(d.Alliance).Count > 0);
        if (def == null) Assert.Ignore("no alliance quests in this data");
        PassSeason(r, def.Alliance);
        var o = Open(r, def.Alliance);
        var startable = r.Table.QuestIdsByAlliance(def.Alliance).Select(id => (int)id).FirstOrDefault(q => r.CanStart(q));
        if (startable != 0)
        {
            o.C.OnCallback("onAccept", new object[] { (uint)startable });
            Assert.That(o.Sent.Last(), Is.EqualTo(new NpcTalkAllianceQuestRequest(startable, 0)), "accept");
            r.Start(startable, complete: true);
            o.C.OnCallback("onAccept", new object[] { (uint)startable });
            Assert.That(o.Sent.Last(), Is.EqualTo(new NpcTalkAllianceQuestRequest(startable, 2)), "complete");
            r.Start(startable, complete: false);
            int before = o.Sent.Count;
            o.C.OnCallback("onAccept", new object[] { (uint)startable });
            Assert.That(o.Sent.Count, Is.EqualTo(before), "an active quest not complete sends nothing");
            r.Book.Remove(startable);
        }
        o.C.OnCallback("onTalk", Array.Empty<object>());
        Assert.That(o.Sent.Last(), Is.EqualTo(new NpcTalkAllianceRequest()));

        // accept all: a box; yes sends Quest 0x22 and collects the quests
        var repeat = r.Table.QuestIdsByAlliance(def.Alliance).Select(id => r.Table.Quest((int)id))
            .FirstOrDefault(d => d is { Repeat: 2 or 3 } && d.Require.UnrequireGroup.Length == 0 && r.CanStart(d.Id));
        Assert.That(o.C.CanAcceptAllQuests(), Is.EqualTo(repeat != null));
        if (repeat != null)
        {
            o.C.OnCallback("onAcceptAll", Array.Empty<object>());
            Assert.That(o.Boxes, Has.Count.EqualTo(1));
            o.Boxes[0].Callback(1, o.Boxes[0]);
            Assert.That(o.Sent.OfType<QuestAllianceAcceptAllRequest>(), Is.Empty, "no sends nothing");
            o.Boxes[0].Callback(0, o.Boxes[0]);
            Assert.That(o.Sent.Last(), Is.EqualTo(new QuestAllianceAcceptAllRequest()));
            Assert.That(o.C.IsAcceptableQuest(repeat.Id), Is.True);
            o.Boxes.Clear();

            // complete all: a complete record makes it usable
            r.Start(repeat.Id, complete: true);
            Assert.That(o.C.CanCompleteAllQuests(), Is.True);
            o.C.OnCallback("onCompleteAll", Array.Empty<object>());
            o.Boxes.Single().Callback(0, o.Boxes[0]);
            Assert.That(o.Sent.Last(), Is.EqualTo(new QuestAllianceCompleteAllRequest()));
            Assert.That(o.C.IsCompletableQuest(repeat.Id), Is.True);
            r.Book.Remove(repeat.Id);
            o.Boxes.Clear();
        }
        Assert.That(o.Rt.Errors, Is.Empty);
    }

    /// <summary>The completion ticket: too few tickets go to the meret market's box; enough give the use box whose yes sends Quest 0x21.</summary>
    [Test, GameData]
    public void TheTicketUsesTheBagCount()
    {
        var r = Rig();
        var d = r.Table.Quests
            .FirstOrDefault(q => q is { Type: 9, AvailableCompletionTicket: true } && QuestRewards.LuaFameCompletionTicketCount(q.Alliance, q.Rank) > 0
                                 && r.Names.Fame.Defs.Any(x => x.Alliance == q.Alliance));
        if (d == null) Assert.Ignore("no completion ticket alliance quest in this data");
        int cost = QuestRewards.LuaFameCompletionTicketCount(d.Alliance, d.Rank);
        PassSeason(r, d.Alliance);
        r.Start(d.Id);
        var o = Open(r, d.Alliance, tickets: cost - 1);
        var market = new List<string>();
        o.C.OpenMeretMarket += (_, item) => market.Add(item);
        o.C.OnCallback("onTicket", new object[] { (uint)d.Id });
        Assert.That((market.Count, o.Boxes.Count), Is.EqualTo((1, 0)), "short: the market box");
        o.C.ItemCountByTag = _ => cost;
        o.C.OnCallback("onTicket", new object[] { (uint)d.Id });
        Assert.That(o.Boxes, Has.Count.EqualTo(1));
        o.Boxes[0].Callback(0, o.Boxes[0]);
        Assert.That(o.Sent.Last(), Is.EqualTo(new QuestAllianceTicketRequest(d.Id)));
        r.Reset();
    }

    /// <summary>The season's level and quest (GetRequirementText) and every fameLimit row of the data (FUN_140bf9e10).</summary>
    [Test, GameData]
    public void TheSeasonAndLimitTextsFollowTheCharacter()
    {
        var r = Rig();
        var fame = r.Names.Fame;
        int limited = 0;
        foreach (var def in fame.Defs)
        {
            int a = def.Alliance;
            var season = fame.GetSeason(a);
            if (season is { RequireLv: > 1 })
            {
                PassSeason(r, a);
                var low = Open(r, a, level: season.RequireLv - 1);
                Assert.That(low.C.RequirementText(), Is.Not.Empty, $"alliance {a}: below the season level");
                Assert.That(low.Rows, Is.EqualTo(1), $"alliance {a}: the requirement row alone");
                r.Reset();
                var noQuest = Open(r, a);
                Assert.That(noQuest.C.RequirementText().Length != 0, Is.EqualTo(season.RequireQuest != 0), $"alliance {a}: the season quest");
            }
            PassSeason(r, a);
            var top = Open(r, a);
            Assert.That(top.C.LimitText(), Is.Empty, $"alliance {a}: every grade at the top");
            if (fame.GetLimit(a) is not { Count: > 0 } limit) continue;
            limited++;
            var none = Open(r, a, points: _ => 0);
            Assert.That(none.C.LimitText(), Is.Not.Empty, $"alliance {a}: grades below {string.Join(",", limit)}");
            Assert.That(none.Rt.Errors, Is.Empty);
        }
        TestContext.WriteLine($"{DataSets.Name}: {limited} alliances with fameLimit rows");
        r.Reset();
    }

    /// <summary>Every officer npc of the data (an npc whose kind is an alliance's officerNpcKind): SetNpc over its own talks in
    /// the three states (FindNpcTalkByTag of "limitFameGrade" and of the season's limitNpcScriptTag).</summary>
    [Test, GameData]
    public void EveryOfficerNpcSetsItsTalk()
    {
        var r = Rig();
        var fame = r.Names.Fame;
        var scripts = new NpcScriptTable(r.Packs, new GameStrings(r.Packs, "en"), e => FeatureElements.IsAvailable(r.Packs, e));
        var kinds = fame.Defs.ToDictionary(d => d.OfficerNpcKind, d => d.Alliance);
        var officers = NpcTable.For(r.Packs).Rows.Where(n => kinds.ContainsKey(n.Kind)).ToList();
        Assert.That(officers, Is.Not.Empty, "the npc table has officers");
        int select = 0, limitTalk = 0, seasonTalk = 0, checkedLines = 0;
        // FindNpcTalkByTag walks s_npcTalks only (talkscript.cpp:372-383, :694-714): the <script> talks, never the <select> or <job>
        NpcScriptTable.Script Talk(NpcScriptTable.Npc npc, string tag) => npc?.Scripts.FirstOrDefault(s => NpcScriptTable.InNpcTalks(s) && s.Tag == tag);
        foreach (var n in officers)
        {
            int a = kinds[n.Kind];
            var npc = scripts.Find(n.Id);
            if (npc?.Select != null) select++;
            if (npc?.ByTag("limitFameGrade") != null) limitTalk++;
            var season = fame.GetSeason(a);
            if (season != null && season.LimitNpcScriptTag.Length != 0 && npc?.ByTag(season.LimitNpcScriptTag) != null) seasonTalk++;
            if (fame.GetLimit(a) is { Count: > 0 })
                Assert.That(npc?.ByTag("limitFameGrade"), Is.Not.Null, $"npc {n.Id}: the officer of a limited alliance has the limit talk");
            if (season is { LimitNpcScriptTag.Length: > 0 })
                Assert.That(npc?.ByTag(season.LimitNpcScriptTag), Is.Not.Null, $"npc {n.Id}: the season's tag talk");
            var voices = new List<string>();
            foreach (var (points, level) in new[] { ((Func<int, int>)null, 99), (_ => 0, 99), (null, 1) })
            {
                PassSeason(r, a);
                var o = Open(r, a, points, level);
                o.C.NpcId = n.Id; o.C.NpcScripts = npc; o.C.NpcIllust = _ => n.Illust; o.C.ScriptText = scripts.ObjectText;
                o.C.PlayVoice += voices.Add;
                o.C.SetNpc();
                Assert.That(o.Rt.Errors, Is.Empty, $"npc {n.Id}");
                // the movie assigns the line as htmlText; Text is its plain form (a data line may hold <i> tags)
                var field = o.H.FindNamed("npcScript") as AsTextField;
                var line = field == null ? "" : field.IsHtml ? field.Html ?? "" : field.Text;
                Assert.That(line, Does.Not.Contain("$script:"), $"npc {n.Id}: the balloon shows the script string, not its key");
                if (npc?.Select is { Contents.Count: > 0 } sel && !string.IsNullOrEmpty(sel.Contents[0].Text) && points == null && level == 99)
                    Assert.That(line, Is.Not.Empty, $"npc {n.Id}: the select talk's line is shown");
                // the talk FUN_140bf70f0 picks in this state (uialliancequestdialog.cpp:433-444); no season with a requirement sets nothing
                var want = npc?.Select;
                if (o.C.LimitText().Length != 0) want = Talk(npc, "limitFameGrade");
                if (o.C.RequirementText().Length != 0)
                {
                    if (season == null) continue;
                    want = Talk(npc, season.LimitNpcScriptTag);
                }
                string wantLine = want is { Contents.Count: > 0 } w && w.Contents[0].Text is { } t
                    ? scripts.Resolve(t, o.Model.HasLocalPlayer ? o.Model.Player.Name : null, o.Model.HasLocalPlayer ? o.Model.Player.Gender : null)
                    : "";
                Assert.That(line, Does.Not.Contain("$male:").And.Not.Contain("$female:").And.Not.Contain("$MyPCName$"),
                    $"npc {n.Id}: value words expanded");
                Assert.That(line, Is.EqualTo(wantLine), $"npc {n.Id} (points {(points == null ? "top" : "0")}, level {level}): the line of {want?.Kind} {want?.Id}");
                checkedLines++;
            }
        }
        TestContext.WriteLine($"{DataSets.Name}: {officers.Count} officer npcs, {select} with a select talk, {limitTalk} with limitFameGrade, {seasonTalk} with the season tag, {checkedLines} lines checked");
        Assert.That(checkedLines, Is.GreaterThan(0));
        r.Reset();
    }

    /// <summary>SetNpc expands player value words ($male:...,female:...$ and $MyPCName$) by the local player's gender and name
    /// (CReservedWordTable::ReplaceValueWords, reservedwordtable.cpp:179-180).</summary>
    [Test, GameData]
    public void SetNpcExpandsGenderAndPlayerValueWords()
    {
        var r = Rig();
        var def = r.Names.Fame.Defs.First();
        PassSeason(r, def.Alliance);
        var fakeNpc = new NpcScriptTable.Npc { Id = 99990001 };
        fakeNpc.Scripts.Add(new NpcScriptTable.Script
        {
            Kind = "select",
            Id = 1,
            Contents = { new NpcScriptTable.Content { Text = "Hello $MyPCName$, $male:Sir,female:Ma'am$!" } },
        });
        foreach (var (gender, want) in new[] { (0, "Hello Hero, Sir!"), (1, "Hello Hero, Ma'am!") })
        {
            var o = Open(r, def.Alliance);
            o.Model.HasLocalPlayer = true;
            o.Model.Player.Name = "Hero";
            o.Model.Player.Gender = gender;
            o.C.NpcScripts = fakeNpc;
            o.C.ScriptText = s => s;
            o.C.SetNpc();
            var field = o.H.FindNamed("npcScript") as AsTextField;
            var line = field == null ? "" : field.IsHtml ? field.Html ?? "" : field.Text;
            Assert.That(line, Is.EqualTo(want), $"gender {gender}");
            Assert.That(o.Rt.Errors, Is.Empty);
        }
        r.Reset();
    }

    [Test, GameData]
    public void ARewardedType9QuestClosesTheDialog()
    {
        var r = Rig();
        var def = r.Names.Fame.Defs.FirstOrDefault(d => r.Table.QuestIdsByAlliance(d.Alliance).Count > 0);
        if (def == null) Assert.Ignore("no alliance quests in this data");
        PassSeason(r, def.Alliance);
        var o = Open(r, def.Alliance);
        int other = r.Table.Quests.First(d => d.Type != 9).Id;
        o.C.OnQuestRewarded(other);
        Assert.That(o.C.IsClosed, Is.False);
        Assert.That(o.EndTalks, Is.Zero);
        o.C.OnQuestRewarded((int)r.Table.QuestIdsByAlliance(def.Alliance)[0]);
        for (int i = 0; i < 120 && !o.C.IsClosed; i++) o.H.Player.Tick();     // the close tween runs, then OnEndClose unloads
        Assert.That((o.C.IsClosed, o.EndTalks), Is.EqualTo((true, 1)));
        r.Reset();
    }
}
