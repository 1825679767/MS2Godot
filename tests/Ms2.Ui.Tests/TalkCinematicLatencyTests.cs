using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Talk pacing against a server that answers a next after a round trip: a fake server on the movie's frame clock, a player who
/// presses next every 100 ms (a masher) and one who reads each page out (a reader), over real multi-page talks of the data.
/// </summary>
public partial class TalkCinematicTests
{
    /// <summary>A page of a talk run: the content shown, the button set the server sends with it, and where it is in the data (the
    /// script, the page index, the talk type and quest the server answers with).</summary>
    sealed record PacePage(TalkCinematicController.TalkContent Content, int Buttons, NpcScriptTable.Content Source,
                           NpcScriptTable.Script Script, int Index, int Flags, int Quest);

    /// <summary>A run's count: the presses made, the time to the last page, the presses made while a request was out, the requests.</summary>
    sealed record PaceResult(int Presses, double Ms, int Waiting, int Requests);

    static QuestScriptTable questScripts { get => questScriptsBySet.Value; set => questScriptsBySet.Value = value; }
    static readonly PerDataSet<QuestScriptTable> questScriptsBySet = new();
    static NpcScriptTable npcScripts { get => npcScriptsBySet.Value; set => npcScriptsBySet.Value = value; }
    static readonly PerDataSet<NpcScriptTable> npcScriptsBySet = new();

    static NpcScriptTable NpcScripts()
    {
        var pk = Packs();
        return npcScripts ??= new NpcScriptTable(pk, new GameStrings(pk, "en"), e => FeatureElements.IsAvailable(pk, e));
    }

    static QuestScriptTable QuestScripts()
    {
        var pk = Packs();
        return questScripts ??= new QuestScriptTable(pk, (p, c, k) => FeatureElements.Collect(pk, p, c, k));
    }

    static bool Plain(NpcScriptTable.Content c) => c.Distractors.Count == 0 && c.FunctionId == 0 && c.ButtonSet == 0 && !c.OpenTalkReward && c.Redirect == 0;

    static TalkCinematicController.TalkContent Page(NpcScriptTable.Content c) =>
        TalkCinematicController.TalkContent.Of(c, t => NpcScripts().Resolve(t, "Tester", 0));

    /// <summary>The first quest (by id) whose accept talk (script 100) has six or more plain pages: the pages with the button sets
    /// the server gives a quest talk (flag 4).</summary>
    static (int Quest, List<PacePage> Pages) LongQuestTalk()
    {
        var qs = QuestScripts();
        foreach (var q in qs.QuestIds().OrderBy(x => x))
        {
            var s = qs.Find(q, 100);
            if (s == null || s.Contents.Count < 6 || !s.Contents.All(Plain)) continue;
            return (q, s.Contents.Select((c, i) => new PacePage(Page(c), s.ButtonSet(i, 4, q), c, s, i, 4, q)).ToList());
        }
        return (0, null);
    }

    /// <summary>The first npc talk (by npc and script id) with plain pages, then a choice page whose first choice leads to a script of
    /// three or more plain pages: the pages up to the choice, then that script's pages, with the sets of a talk (flag 2).</summary>
    static (int Npc, int Script, List<PacePage> Pages) ChoiceTalk()
    {
        foreach (var n in NpcScripts().AllNpcs().OrderBy(x => x.Id))
            foreach (var s in n.Scripts.Where(x => x.Kind == "script").OrderBy(x => x.Id))
            {
                int k = s.Contents.FindIndex(c => c.Distractors.Count >= 2);
                if (k < 1 || !s.Contents.Take(k).All(Plain) || s.Contents[k].FunctionId != 0) continue;
                var go = s.Contents[k].Distractors[0].Goto;
                var target = go.Length == 1 ? n.ById(go[0]) : null;
                if (target == null || target == s || target.Contents.Count < 3 || !target.Contents.All(Plain) || target.GotoConditionTalkIds.Length > 0) continue;
                var pages = s.Contents.Take(k + 1).Select((c, i) => new PacePage(Page(c), s.ButtonSet(i, 2, 0), c, s, i, 2, 0)).ToList();
                pages.AddRange(target.Contents.Select((c, i) => new PacePage(Page(c), target.ButtonSet(i, 2, 0), c, target, i, 2, 0)));
                return (n.Id, s.Id, pages);
            }
        return (0, 0, null);
    }

    /// <summary>
    /// Runs a talk to its last page against a server <paramref name="rttMs"/> away, on the movie's frame clock: the server answers
    /// each next with the following page one round trip later (on the frame after it is due, as the game drains its packets once a
    /// frame). The masher presses next every 100 ms; the reader waits for each page to finish typing, reads it for a second, then
    /// presses once. The run ends when the last page is shown and typed out. With <paramref name="predict"/> the client is wired as the
    /// game wires it on a live server: the page a plain next leads to comes from the talk's own script (the host's PredictNext).
    /// </summary>
    static PaceResult Pace(List<PacePage> pages, int rttMs, bool masher, bool predict = true)
    {
        var (_, c, p, rt) = Load(pages[0].Content, pages[0].Buttons, x =>
        {
            x.Flags = pages[0].Flags;
            x.ScriptId = pages[0].Script.Id;
            x.Page = 0;
            if (!predict) return;
            x.PredictNext = (sid, pg) =>
            {
                int i = pages.FindIndex(e => e.Script.Id == sid && e.Index == pg);
                if (i < 0 || i + 1 >= pages.Count) return null;
                var (here, next) = (pages[i], pages[i + 1]);
                if (next.Script != here.Script || !here.Script.NextPageIsPlain(pg, here.Flags, here.Quest)) return null;
                return new TalkCinematicController.PagePrediction(next.Content, next.Buttons, sid, pg + 1, here.Flags);
            };
        });
        double frameMs = 1000.0 / p.FrameRate, now = 0;
        int served = 0, presses = 0, waiting = 0, requests = 0, outstanding = 0;
        var due = new Queue<(double At, int Index)>();
        c.SendNext += _ =>
        {
            requests++; outstanding++;
            due.Enqueue((now + rttMs, ++served));
        };
        TalkCinematicController.TalkContent seen = null;
        double readAt = double.MaxValue, nextMash = 0;
        bool pressedThisPage = false;
        var last = pages[^1].Content;
        for (int frame = 0; frame < 60 * 60; frame++)
        {
            while (due.Count > 0 && due.Peek().At <= now)
            {
                var (_, i) = due.Dequeue();
                outstanding--;
                if (i < pages.Count)
                {
                    c.Flags = pages[i].Flags;
                    c.OnServerPage(pages[i].Content, pages[i].Buttons, pages[i].Script.Id, pages[i].Index);
                }
            }
            if (ReferenceEquals(c.Content, last) && c.IsTalkComplete) break;
            if (!ReferenceEquals(c.Content, seen)) { seen = c.Content; readAt = double.MaxValue; pressedThisPage = false; }
            bool press = false;
            if (masher) { if (now >= nextMash) { press = true; nextMash = now + 100; } }
            else
            {
                if (c.IsTalkComplete && readAt == double.MaxValue && !pressedThisPage) readAt = now + 1000;
                if (now >= readAt) { press = true; readAt = double.MaxValue; pressedThisPage = true; }
            }
            if (press)
            {
                presses++;
                if (outstanding > 0) waiting++;
                c.Key(TalkCinematicController.TalkKey.Next);
            }
            p.Tick();
            now += frameMs;
        }
        Assert.That(ReferenceEquals(c.Content, last) && c.IsTalkComplete, Is.True, "the talk reaches its last page");
        Assert.That(rt.Errors, Is.Empty);
        return new PaceResult(presses, now, waiting, requests);
    }

    /// <summary>
    /// The numbers: presses and seconds through a long quest talk and a choice talk at 0, 150 and 300 ms, for the client as the
    /// game runs it, and with no page shown ahead (only the kept press). At 300 ms a run takes no more than at 0 ms plus one round
    /// trip per server-paced step (the quest talk has none; the choice talk has its pick, and a masher's pick waits for the pages
    /// before it to be confirmed), and a masher presses no more than that time allows. The client drops every press while a
    /// request is out, so before this a masher needed three times the presses at 300 ms and a reader lost 1.7 s on seven pages.
    /// </summary>
    [Test]
    [GameData]
    public void TalkPaceByLatency()
    {
        var (quest, questPages) = LongQuestTalk();
        var (npc, choiceScript, choicePages) = ChoiceTalk();
        Assert.That(questPages, Is.Not.Null, "a quest talk of six plain pages");
        Assert.That(choicePages, Is.Not.Null, "an npc choice talk");
        TestContext.WriteLine($"quest {quest} script 100: {questPages.Count} pages, sets {string.Join(",", questPages.Select(x => x.Buttons))}");
        TestContext.WriteLine($"npc {npc} script {choiceScript} + choice: {choicePages.Count} pages, sets {string.Join(",", choicePages.Select(x => x.Buttons))}");
        foreach (var (name, pages, steps) in new[] { ("quest", questPages, 0), ("choice", choicePages, 1) })
        {
            TestContext.WriteLine($"{name} text lengths: {string.Join(",", pages.Select(x => x.Content.Script.Length))}");
            foreach (bool predict in new[] { true, false })
                foreach (bool masher in new[] { true, false })
                {
                    PaceResult at0 = null;
                    foreach (int rtt in new[] { 0, 150, 300 })
                    {
                        var r = Pace(pages, rtt, masher, predict);
                        at0 ??= r;
                        TestContext.WriteLine($"{name,-6} {(predict ? "ahead" : "kept"),-5} {(masher ? "masher" : "reader"),-6} {rtt,3} ms: " +
                                              $"{r.Presses,3} presses, {r.Ms / 1000:F2} s, {r.Waiting,3} while waiting, {r.Requests} requests");
                        if (!predict) continue;
                        // a masher's pick waits for the pages before it (one more round trip); two frames of slack for the frame clock
                        int trips = masher ? 2 * steps : steps;
                        double budget = at0.Ms + trips * rtt + 2 * 1000.0 / 30;
                        Assert.That(r.Ms, Is.LessThanOrEqualTo(budget), $"{name} {(masher ? "masher" : "reader")} at {rtt} ms takes as long as at 0 ms plus {trips} round trip(s)");
                        int pressBudget = masher ? at0.Presses + (int)Math.Ceiling((r.Ms - at0.Ms) / 100) + 1 : at0.Presses;
                        Assert.That(r.Presses, Is.LessThanOrEqualTo(pressBudget), $"{name} {(masher ? "masher" : "reader")} at {rtt} ms needs no more presses than its time allows");
                        Assert.That(r.Requests, Is.EqualTo(at0.Requests), $"{name} at {rtt} ms sends one request per page, as at 0 ms");
                    }
                }
        }
    }

    // ---- the kept next and the pages shown ahead, one case each --------------------------------------------------------------

    static void Settle(Player p, TalkCinematicController c)
    {
        for (int i = 0; i < 60 && !c.IsTalkComplete; i++) p.Tick();
        p.Tick();
    }

    /// <summary>A talk of plain pages "Page 0." ... whose voices are voice_0 ...: script 7, talk type 2. The prediction is the host's
    /// shape (the following page of the same script, set 4); <paramref name="choiceAt"/> gives that page choices.</summary>
    static TalkCinematicController.TalkContent Plain(int i, int choiceAt = -1)
    {
        var t = new TalkCinematicController.TalkContent { Script = $"Page {i}.", Voice = $"voice_{i}" };
        if (i == choiceAt) { t.Distractors.Add(("Yes", true)); t.Distractors.Add(("No", true)); }
        return t;
    }

    sealed class AheadRun
    {
        public TalkCinematicController C;
        public Player P;
        public Runtime Rt;
        public VoiceLog Voices = new();
        public List<int> Sent = new();
        public int Ends;
    }

    static AheadRun LoadAhead(bool predict, int pages = 6, int choiceAt = -1)
    {
        var run = new AheadRun();
        TalkVoice tv = null;
        var (_, c, p, rt) = Load(Plain(0), 4, x =>
        {
            tv = new TalkVoice(x, run.Voices.Start, run.Voices.Stop);
            x.Flags = 2; x.ScriptId = 7; x.Page = 0;
            if (predict)
                x.PredictNext = (sid, pg) => sid == 7 && pg + 1 < pages && pg != choiceAt
                    ? new TalkCinematicController.PagePrediction(Plain(pg + 1, choiceAt), pg + 1 == choiceAt ? 9 : 4, 7, pg + 1, 2)
                    : null;
        });
        GC.KeepAlive(tv);
        c.SendNext += run.Sent.Add;
        c.SendEnd += () => run.Ends++;
        (run.C, run.P, run.Rt) = (c, p, rt);
        return run;
    }

    /// <summary>
    /// A next pressed while the answer is on its way is kept (the client drops it, m_nPending): when the answer's page is shown out
    /// it goes on once, and only once however many presses were made; a page that came with no press waiting stays.
    /// </summary>
    [Test]
    [GameData]
    public void ANextPressedWhileWaitingGoesOnOnceWhenThePageArrives()
    {
        var r = LoadAhead(predict: false);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "one request out at a time");
        Assert.That(r.C.OnServerPage(Plain(1), 4), Is.True);
        Settle(r.P, r.C);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "the kept press goes on from the page once it is shown out");
        Assert.That(r.C.OnServerPage(Plain(2), 4), Is.True);
        Settle(r.P, r.C);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "three presses while waiting are one kept press, spent on page 1");
        Assert.That(r.C.Content.Script, Is.EqualTo("Page 2."));
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>A kept next never picks a choice nor closes: the page waits for a press made on it. Esc while waiting ends at once.</summary>
    [Test]
    [GameData]
    public void AKeptNextLeavesAChoiceOrClosePageAndEscIsImmediate()
    {
        var r = LoadAhead(predict: false);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.C.OnServerPage(Choices(), 9), Is.True);
        Settle(r.P, r.C);
        Assert.That(r.Sent, Is.EqualTo(new[] { 0 }), "no pick from a press made before the choices were shown");
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "a press on the choice page picks");
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.C.OnServerPage(new() { Script = "Bye." }, 3), Is.True);
        Settle(r.P, r.C);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "nor a close");
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(3));
        r.C.Key(TalkCinematicController.TalkKey.End);
        Assert.That(r.Ends, Is.EqualTo(1), "Esc while the answer is on its way ends the talk at once (SendNpcTalkMode0)");
        Assert.That(r.C.Talking, Is.False);
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A plain next whose page the script decides shows that page with its voice at once, and sends the request; the server's
    /// answer with the same page changes nothing: no second show, no second voice.
    /// </summary>
    [Test]
    [GameData]
    public void APlainNextShowsItsPageAtOnceAndTheSameAnswerChangesNothing()
    {
        var r = LoadAhead(predict: true);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Is.EqualTo(new[] { 0 }), "the request still goes out");
        Assert.That(r.C.Content.Script, Is.EqualTo("Page 1."), "the page shows before the answer");
        Assert.That(r.Voices.Events, Is.EqualTo(new[] { "start 1 voice_0", "stop 1", "start 2 voice_1" }));
        var shown = r.C.Content;
        Settle(r.P, r.C);
        Assert.That(r.C.OnServerPage(Plain(1), 4, 7, 1), Is.True);
        Assert.That(r.C.Content, Is.SameAs(shown), "the same page: nothing shows again");
        Assert.That(r.Voices.Events, Has.Count.EqualTo(3), "and its voice does not start again");
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.C.Content.Script, Is.EqualTo("Page 2."), "the next press shows the next page at once again");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>An answer with another page than the one shown ahead replaces it at once (its voice stops, the server's page and voice
    /// show); an end from the server wins over pages shown ahead.</summary>
    [Test]
    [GameData]
    public void AnotherAnswerReplacesThePageShownAheadAndAnEndWins()
    {
        var r = LoadAhead(predict: true);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.C.Content.Script, Is.EqualTo("Page 1."));
        Assert.That(r.C.OnServerPage(new() { Script = "Another page.", Voice = "voice_x" }, 4, 9, 0), Is.True);
        Assert.That(r.C.Content.Script, Is.EqualTo("Another page."), "the server's page wins");
        Assert.That(r.Voices.Events, Is.EqualTo(new[] { "start 1 voice_0", "stop 1", "start 2 voice_1", "stop 2", "start 3 voice_x" }));
        Settle(r.P, r.C);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "a press on the server's page sends");
        Assert.That(r.C.Content.Script, Is.EqualTo("Another page."), "script 9 is not predicted here: its page waits for the answer");

        var e = LoadAhead(predict: true);
        e.C.Key(TalkCinematicController.TalkKey.Next);
        Settle(e.P, e.C);
        e.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(e.C.Content.Script, Is.EqualTo("Page 2."));
        e.C.OnServerEnd();
        Assert.That(e.C.Talking, Is.False, "the server's end wins");
        Assert.That(e.C.Content, Is.Null);
        Assert.That(r.Rt.Errors, Is.Empty);
        Assert.That(e.Rt.Errors, Is.Empty);
    }

    /// <summary>
    /// Presses on pages shown ahead send one request each while the next page is also decided, up to
    /// <see cref="TalkCinematicController.MaxAhead"/> out; a choice page shown ahead waits for every answer before its pick goes.
    /// </summary>
    [Test]
    [GameData]
    public void PagesShownAheadGoOnePerPressUpToTheCapAndAChoiceWaits()
    {
        var r = LoadAhead(predict: true, pages: 20);
        for (int i = 0; i < 12; i++) { r.C.Key(TalkCinematicController.TalkKey.Next); Settle(r.P, r.C); }
        Assert.That(r.Sent, Has.Count.EqualTo(TalkCinematicController.MaxAhead), "one request per press, at most eight out");
        Assert.That(r.C.Content.Script, Is.EqualTo($"Page {TalkCinematicController.MaxAhead}."));

        var c = LoadAhead(predict: true, choiceAt: 2);
        for (int i = 0; i < 4; i++) { c.C.Key(TalkCinematicController.TalkKey.Next); Settle(c.P, c.C); }
        Assert.That(c.C.Content.Script, Is.EqualTo("Page 2."), "the choice page shows ahead");
        Assert.That(c.Sent, Has.Count.EqualTo(2), "its pick waits for the answers");
        Assert.That(c.C.OnServerPage(Plain(1), 4, 7, 1), Is.True);
        Assert.That(c.C.OnServerPage(Plain(2, 2), 9, 7, 2), Is.True);
        Settle(c.P, c.C);
        Assert.That(c.Sent, Has.Count.EqualTo(2), "a kept press does not pick");
        c.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.Sent, Has.Count.EqualTo(3), "a press on the confirmed choice page picks");
        Assert.That(r.Rt.Errors, Is.Empty);
        Assert.That(c.Rt.Errors, Is.Empty);
    }
}
