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

    /// <summary>
    /// Every plain next of every npc talk script of the data shows the page the servers send, with their button set: none leads to
    /// the last page before a gotoConditionTalkID (the client's set 4, the servers' 3) and none leaves a page whose choices the
    /// client dropped as unreachable (the servers keep them: set 9, and their next goes to another script).
    /// </summary>
    [Test]
    [GameData]
    public void EveryPlainNextOfTheDataShowsTheServersPageAndSet()
    {
        int plain = 0;
        var wrong = new List<string>();
        foreach (var n in NpcScripts().AllNpcs())
            foreach (var s in n.Scripts)
                for (int pg = 0; pg + 1 < s.Contents.Count; pg++)
                {
                    if (!s.NextPageIsPlain(pg, 2, 0)) continue;
                    plain++;
                    if (pg + 1 == s.Contents.Count - 1 && s.GotoConditionTalkIds.Length > 0)
                        wrong.Add($"npc {n.Id} script {s.Id} p{pg}->p{pg + 1}: last page before a gotoConditionTalkID");
                    if (s.Contents[pg].HadDistractors)
                        wrong.Add($"npc {n.Id} script {s.Id} p{pg}: its dropped choices are the servers' choices");
                    if (s.Contents[pg + 1].HadDistractors && s.Contents[pg + 1].Distractors.Count == 0)
                        wrong.Add($"npc {n.Id} script {s.Id} p{pg + 1}: every choice dropped, the servers send set 9");
                    if (s.Kind != "script")
                        wrong.Add($"npc {n.Id} {s.Kind} {s.Id} p{pg}");
                }
        TestContext.WriteLine($"{plain} plain nexts, {wrong.Count} wrong: {string.Join("; ", wrong.Take(8))}");
        Assert.That(plain, Is.GreaterThan(1000));
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>
    /// Two pages shown ahead, and the first answer is another page: the second request is still on its way, so a press on the
    /// server's page waits for its answer (kept) instead of sending a third request that the late answer would then be taken for.
    /// </summary>
    [Test]
    [GameData]
    public void AnotherAnswerKeepsTheRequestsStillOutCounted()
    {
        var r = LoadAhead(predict: true);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Settle(r.P, r.C);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Settle(r.P, r.C);
        Assert.That(r.Sent, Has.Count.EqualTo(2));
        Assert.That(r.C.OnServerPage(new() { Script = "Another page." }, 4, 9, 0), Is.True);
        Settle(r.P, r.C);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "the second answer is still on its way: no third request");
        Assert.That(r.C.Content.Script, Is.EqualTo("Another page."));
        Assert.That(r.C.OnServerPage(new() { Script = "Another page two." }, 4, 9, 1), Is.True);
        Assert.That(r.C.Content.Script, Is.EqualTo("Another page two."), "the late answer is the server's next page and shows");
        Settle(r.P, r.C);
        Assert.That(r.Sent, Has.Count.EqualTo(3), "then the kept press goes on from it, once");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A press at the cap of pages shown ahead is kept, and spent as soon as the first answer opens a slot: it moves on from the page
    /// it was pressed on, and is not left to move a later page on by itself once every answer is in.
    /// </summary>
    [Test]
    [GameData]
    public void APressKeptAtTheCapIsSpentWhenASlotOpens()
    {
        int max = TalkCinematicController.MaxAhead;
        var r = LoadAhead(predict: true, pages: 20);
        for (int i = 0; i < max; i++) { r.C.Key(TalkCinematicController.TalkKey.Next); Settle(r.P, r.C); }
        Assert.That(r.C.Content.Script, Is.EqualTo($"Page {max}."));
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(max), "at the cap the press is kept");
        Assert.That(r.C.OnServerPage(Plain(1), 4, 7, 1), Is.True);
        Settle(r.P, r.C);
        Assert.That(r.C.Content.Script, Is.EqualTo($"Page {max + 1}."), "the first answer opens a slot: the kept press moves on at once");
        Assert.That(r.Sent, Has.Count.EqualTo(max + 1));
        for (int i = 2; i <= max + 1; i++) { Assert.That(r.C.OnServerPage(Plain(i), 4, 7, i), Is.True); Settle(r.P, r.C); }
        Assert.That(r.C.Content.Script, Is.EqualTo($"Page {max + 1}."), "every answer in, the page read stays");
        Assert.That(r.Sent, Has.Count.EqualTo(max + 1), "nine presses, nine requests");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>A page with the data's longest screen effect fade (the buttons hidden and canNext false while it runs).</summary>
    static TalkCinematicController.TalkContent FadePage()
    {
        var pk = Packs();
        var fx = pk.List("Xml").Where(e => e.StartsWith("script/", StringComparison.OrdinalIgnoreCase) && e.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Ms2.Formats.World.GameStrings.Parse(pk.Read("Xml", f)).Descendants("content"))
            .Select(e => NpcScriptTable.Content.Parse(e)).Where(ct => !string.IsNullOrEmpty(ct.ScreenEffectMovie))
            .MaxBy(ct => ct.ScreenEffectValue);
        return new TalkCinematicController.TalkContent
        {
            Script = "Faded page.", ScreenEffectMovie = fx.ScreenEffectMovie, ScreenEffectAction = fx.ScreenEffectAction ?? "",
            ScreenEffectValue = fx.ScreenEffectValue,
        };
    }

    /// <summary>The voices playing after the log's events: started and not stopped.</summary>
    static List<string> Playing(VoiceLog log)
    {
        var on = new List<(string Id, string Voice)>();
        foreach (var e in log.Events)
        {
            var w = e.Split(' ');
            if (w[0] == "start") on.Add((w[1], w[2]));
            else on.RemoveAll(v => v.Id == w[1]);
        }
        return on.Select(v => v.Voice).ToList();
    }

    /// <summary>
    /// A press while a screen effect fades a page in is dropped (canNext, TalkCinematic.canNext: the effect's tween runs), also
    /// while a request is out: it is not kept to move the page on once the fade is over and the answer comes.
    /// </summary>
    [Test]
    [GameData]
    public void APressDuringAScreenEffectFadeIsNotKept()
    {
        var fade = FadePage();
        var r = new AheadRun();
        var (h, c, p, rt) = Load(Plain(0), 4, x =>
        {
            x.Flags = 2; x.ScriptId = 7; x.Page = 0;
            x.PredictNext = (sid, pg) => sid == 7 && pg == 0 ? new TalkCinematicController.PagePrediction(fade, 4, 7, 1, 2) : null;
        });
        c.SendNext += r.Sent.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(c.Content, Is.SameAs(fade), "the faded page shows ahead");
        for (int i = 0; i < 60 && !c.IsTalkComplete; i++) p.Tick();
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "canNext")), Is.False, $"{fade.ScreenEffectMovie}: the fade runs");
        c.Key(TalkCinematicController.TalkKey.Next);
        var buttons = h.Get(Script(h), "m_buttons");
        for (int i = 0; i < 2000 && !Rt.ToBoolean(h.Get(buttons, "visible")); i++) p.Tick();
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "canNext")), Is.True, "the fade is over");
        Assert.That(c.OnServerPage(fade, 4, 7, 1), Is.True);
        Settle(p, c);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the press made in the fade does not move the page on");
        Assert.That(c.Content, Is.SameAs(fade));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A press kept while the server is deciding the next page is spent once the server's page is up: its typing reports itself done
    /// from inside setScript, before the page's voice plays, and the press waits for that. The page's voice plays, stops at the next,
    /// and the page shown ahead plays its own: one voice at a time, in page order.
    /// </summary>
    [Test]
    [GameData]
    public void AKeptPressOnAVoicedServerPagePlaysOneVoiceAtATime()
    {
        var r = LoadAhead(predict: true, choiceAt: 0);      // page 0's next is the server's to decide (nothing shown ahead)
        r.C.Key(TalkCinematicController.TalkKey.Next);
        r.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the second press is kept");
        int from = r.Voices.Events.Count;
        Assert.That(r.C.OnServerPage(Plain(1), 4, 7, 1), Is.True);
        Settle(r.P, r.C);
        var ev = r.Voices.Events.Skip(from).ToList();
        TestContext.WriteLine(string.Join(", ", ev));
        Assert.That(r.Sent, Has.Count.EqualTo(2), "the kept press goes on once the page is up");
        Assert.That(r.C.Content.Script, Is.EqualTo("Page 2."));
        Assert.That(Playing(r.Voices), Is.EqualTo(new[] { "voice_2" }), "one voice plays: the page shown");
        var starts = ev.Where(e => e.StartsWith("start")).Select(e => e.Split(' ')[2]).ToList();
        Assert.That(starts, Is.EqualTo(new[] { "voice_1", "voice_2" }), "page 1's voice, then page 2's");
        Assert.That(ev.IndexOf("stop " + ev[0].Split(' ')[1]), Is.InRange(1, ev.Count - 2), "page 1's voice stops before page 2's starts");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>
    /// A press kept while the server is deciding the next page, and the server's page fades in (a screen effect): the press is not
    /// sent through the fade (canNext is false once the page is up; from inside setScript the fade has not started yet). The page
    /// stays until a press made after the fade.
    /// </summary>
    [Test]
    [GameData]
    public void AKeptPressIsNotSentThroughAServerPagesFade()
    {
        var fade = FadePage();
        var sent = new List<int>();
        var (h, c, p, rt) = Load(Plain(0), 4, x =>
        {
            x.Flags = 2; x.ScriptId = 7; x.Page = 0;
            x.PredictNext = (sid, pg) => sid == 7 && pg == 1 ? new TalkCinematicController.PagePrediction(Plain(2), 4, 7, 2, 2) : null;
        });
        c.SendNext += sent.Add;
        c.Key(TalkCinematicController.TalkKey.Next);
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Has.Count.EqualTo(1), "the second press is kept");
        Assert.That(c.OnServerPage(fade, 4, 7, 1), Is.True);
        Assert.That(sent, Has.Count.EqualTo(1), "no request through the fade");
        Assert.That(c.Content, Is.SameAs(fade));
        Assert.That(Rt.ToBoolean(h.Invoke(h.Entity, "canNext")), Is.False, $"{fade.ScreenEffectMovie}: the fade runs");
        var buttons = h.Get(Script(h), "m_buttons");
        for (int i = 0; i < 2000 && !Rt.ToBoolean(h.Get(buttons, "visible")); i++) p.Tick();
        Assert.That(sent, Has.Count.EqualTo(1), "the kept press is not spent after the fade either");
        Assert.That(c.Content, Is.SameAs(fade));
        c.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(sent, Has.Count.EqualTo(2), "a press after the fade goes on");
        Assert.That(c.Content.Script, Is.EqualTo("Page 2."));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The talk's open (to OnLoadComplete) and close (to OnCloseComplete) in game frames of the movie's rate, the movie
    /// played at the controller's <see cref="TalkCinematicController.FrameSpeed"/> as the game's view plays it: 29 and 15 frames
    /// as the client plays them, half that with fast talk on; the pages keep the movie's rate.</summary>
    [Test]
    [GameData]
    public void FastTalkOpensAndClosesAtTwiceTheRate([Values(false, true)] bool fast)
    {
        var (_, c, p, rt) = Load(Choices(), 9, x => x.FastTalk = () => fast, open: false);
        int Frames(Func<bool> done)
        {
            double t = 0;
            int n = 0;
            for (; n < 200 && !done(); n++)
                for (t += c.FrameSpeed; t >= 1; t--) p.Tick();
            return n;
        }
        int open = Frames(() => c.IsLoaded);
        Assert.That(c.FrameSpeed, Is.EqualTo(1), "the pages play at the movie's rate");
        bool closed = false;
        c.CloseComplete += () => closed = true;
        c.HideForTalkUi();
        int close = Frames(() => closed);
        Assert.That((open, close), Is.EqualTo(fast ? (15, 8) : (29, 15)));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Fast talk on, the action key held (<see cref="TalkCinematicController.Hold"/>, 30 frames a second) goes through
    /// the plain pages whose next page is plain (the host's prediction) and stops on the first page that is a choice, has a screen
    /// fade, shows a reward or has no prediction (the server decides it): three nexts, no end, and holding on sends nothing more.</summary>
    [Test]
    [GameData]
    public void HoldingTheKeyGoesThroughPlainPagesToTheNextStop([Values("choice", "fade", "reward", "unpredicted")] string stop)
    {
        var pages = new[]
        {
            Plain(0), Plain(1), Plain(2), stop switch
            {
                "choice" => Plain(3, 3),
                "fade" => FadePage(),
                "reward" => new() { Script = "Here you go.", OpenTalkReward = true },
                _ => Plain(3),
            },
        };
        var sent = new List<int>();
        int ends = 0;
        var (_, c, p, rt) = Load(pages[0], 4, x =>
        {
            x.Flags = 2; x.ScriptId = 7; x.Page = 0; x.FastTalk = () => true;
            if (stop == "reward") x.OnRewardMeso(500);
            x.PredictNext = (sid, pg) => sid == 7 && pg < 3
                ? new TalkCinematicController.PagePrediction(pages[pg + 1], pg + 1 == 3 && stop == "choice" ? 9 : 4, 7, pg + 1, 2)
                : null;
        });
        c.SendNext += sent.Add;
        c.SendEnd += () => ends++;
        for (int f = 0; f < 30 * 8; f++) { c.Hold(true, 1 / 30.0); p.Tick(); }
        Assert.That(c.Content, Is.SameAs(pages[3]), $"{stop}: it went to the stop");
        Assert.That((sent.Count, ends), Is.EqualTo((3, 0)), $"{stop}: three nexts, no end");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>With fast talk on, a hold shorter than <see cref="TalkCinematicController.HoldDelay"/> goes nowhere.</summary>
    [Test]
    [GameData]
    public void HoldingTheKeyBelowTheDelayGoesNowhere()
    {
        var r = LoadAhead(predict: true);
        r.C.FastTalk = () => true;
        for (int k = 0; k < 5; k++)
        {
            for (int f = 0; f < 11; f++) { r.C.Hold(true, 1 / 30.0); r.P.Tick(); }
            r.C.Hold(false, 1 / 30.0);
        }
        Assert.That(r.Sent, Is.Empty, "holds of 11 frames");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    // ---- the client's own repeat, fast talk off (UITalkCinematic IsNextKeyPressed @0x141b1c530) -----------------------------

    /// <summary>A talk whose page is written out and whose key was up a moment ago, fast talk off.</summary>
    static AheadRun LoadHeld(bool predict)
    {
        var r = LoadAhead(predict);
        Settle(r.P, r.C);
        r.C.Hold(false, 0.125);
        return r;
    }

    static void HoldFor(AheadRun r, int eighths) { for (int i = 0; i < eighths; i++) r.C.Hold(true, 0.125); }

    [Test]
    [GameData]
    public void TheHeldKeyPressesNextOncePerInterval()
    {
        var r = LoadHeld(predict: false);
        Assert.That(r.C.AutoPressSeconds, Is.EqualTo(0.5));
        HoldFor(r, 3);
        Assert.That(r.Sent, Is.Empty, "375 ms");
        HoldFor(r, 1);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "500 ms");
        Assert.That(r.C.OnServerPage(Plain(1), 4), Is.True);
        Settle(r.P, r.C);
        HoldFor(r, 3);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "375 ms after the first");
        HoldFor(r, 1);
        Assert.That(r.Sent, Has.Count.EqualTo(2), "and every 500 ms");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>The repeat is a press on every kind of page: on a choice page it picks the focused choice.</summary>
    [Test]
    [GameData]
    public void TheHeldKeyPicksTheFocusedChoice()
    {
        var r = LoadHeld(predict: false);
        Assert.That(r.C.OnServerPage(Choices(), 9), Is.True);
        Settle(r.P, r.C);
        HoldFor(r, 4);
        Assert.That(r.Sent, Is.EqualTo(new[] { 0 }));
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>While the answer is out the client drops a next (m_nPending): the repeats sent in that time are not kept for the page
    /// that comes.</summary>
    [Test]
    [GameData]
    public void ARepeatWhileTheAnswerIsOutIsNotKept()
    {
        var r = LoadHeld(predict: false);
        HoldFor(r, 16);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "two seconds with no answer: one request");
        r.C.Hold(false, 0.125);
        Assert.That(r.C.OnServerPage(Plain(1), 4), Is.True);
        Settle(r.P, r.C);
        for (int i = 0; i < 30; i++) r.P.Tick();
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the key is up: the new page stays");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>A key still down from the press that opened the talk: the new timer's last time is 0, so its first check passes.</summary>
    [Test]
    [GameData]
    public void AKeyStillDownFromTheOpeningPressesAtOnce()
    {
        var r = LoadAhead(predict: false);
        Settle(r.P, r.C);
        r.C.Hold(true, 0.125);
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AHitchWithFastTalkOffSendsOneNext()
    {
        var r = LoadHeld(predict: true);
        r.C.Hold(true, 2.0);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the long frame sends one next");
        Settle(r.P, r.C);
        HoldFor(r, 3);
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the time over it is not saved up");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    [GameData]
    public void TheRepeatIntervalIsTheDatasConstant(string variable)
    {
        var constants = FeatureElements.Constants(TestData.Packs(DataSets.Dir()));
        uint ms = constants.UInt("AutoPressActionKeyDuration", 500);
        TestContext.WriteLine($"{variable}: AutoPressActionKeyDuration {ms}");
        Assert.That(ms, Is.InRange(1u, 5000u));
    }

    /// <summary>Each path that lets the held key go starts <see cref="TalkCinematicController.HoldDelay"/> again: 11 frames held,
    /// the reset, 11 frames held send nothing (22 frames held through send a next). Focus loss: the game window inactive reads
    /// as not held, the pad's key too (<see cref="TalkCinematicController.HoldKeyDown"/>); the option off: the host lets go
    /// (<see cref="TalkCinematicController.ReleaseHold"/>); a close or a talk ui: the hide lets go and a hidden talk holds nothing.</summary>
    [Test]
    [GameData]
    public void EveryResetPathStartsTheHoldDelayAgain([Values("none", "focus", "option", "typing", "cover", "messagebox",
        "messageboxkey", "hidden", "cutscene", "inputblock", "photo", "dead")] string reset, [Values] bool fast)
    {
        var r = LoadAhead(predict: true);
        r.C.FastTalk = () => fast;
        r.C.Hold(false, 0);
        for (int f = 0; f < 22; f++)
        {
            bool at = f == 11;
            bool open = TalkCinematicController.KeysOpen(viewShown: !(at && reset == "hidden"), inCutScene: at && reset == "cutscene",
                messageBox: at && reset is "messagebox" or "messageboxkey", inputBlocked: at && reset == "inputblock",
                photoMode: at && reset == "photo", dead: at && reset == "dead");
            bool down = TalkCinematicController.HoldKeyDown(appActive: !(at && reset == "focus"), keysOpen: open,
                typing: at && reset == "typing", coverUp: at && reset == "cover", keyDown: true);
            if (f == 11 && reset == "option") r.C.ReleaseHold();
            else r.C.Hold(down, 1 / 30.0);
            r.P.Tick();
        }
        Assert.That(r.Sent.Count, reset == "none" ? Is.GreaterThan(0) : Is.EqualTo(0), reset);
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>The talk closed (the end key, a talk ui's hide) or its movie unloaded (a field change, a relog: the talk's teardown)
    /// while the key is held: the hold sends nothing more, however long it stays down.</summary>
    [Test]
    [GameData]
    public void AClosedOrUnloadedTalkHoldsNothing([Values("end", "talkui", "unload", "server_end")] string how, [Values] bool fast)
    {
        var r = LoadAhead(predict: true);
        r.C.FastTalk = () => fast;
        r.C.Hold(false, 0);
        for (int f = 0; f < 11; f++) { r.C.Hold(true, 1 / 30.0); r.P.Tick(); }
        switch (how)
        {
            case "end": r.C.Key(TalkCinematicController.TalkKey.End); break;
            case "talkui": r.C.HideForTalkUi(); break;
            case "server_end": r.C.OnServerEnd(); break;   // the server's mode 0: a death, the npc leaving
            default: r.C.Host.Unload(); break;
        }
        int ends = r.Ends;
        for (int f = 0; f < 90; f++) { r.C.Hold(true, 1 / 30.0); if (how != "unload") r.P.Tick(); }
        Assert.That((r.Sent.Count, r.Ends), Is.EqualTo((0, ends)), how);
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>One long frame (a hitch of 2 s) while the key is held sends one next; the frame after it sends none, and the
    /// repeat goes on <see cref="TalkCinematicController.HoldRepeat"/> later.</summary>
    [Test]
    [GameData]
    public void AHitchSendsOneNextNotABurst()
    {
        var r = LoadAhead(predict: true);
        r.C.FastTalk = () => true;
        r.C.Hold(true, 2.0);
        Assert.That(r.Sent.Count, Is.EqualTo(1), "the long frame sends one next");
        r.P.Tick();
        r.C.Hold(true, 1 / 30.0);
        Assert.That(r.Sent.Count, Is.EqualTo(1), "the frame after the hitch sends none");
        Assert.That(r.Rt.Errors, Is.Empty);
    }

    /// <summary>Each of the talk key gates alone closes the added keys (number keys, held key): a hidden window, a cutscene
    /// over it, a modal message box, an input block, photo mode, death.</summary>
    [Test]
    public void EachTalkKeyGateAloneClosesTheKeys()
    {
        Assert.That(TalkCinematicController.KeysOpen(true, false, false, false, false, false), Is.True);
        for (int i = 0; i < 6; i++)
            Assert.That(TalkCinematicController.KeysOpen(i != 0, i == 1, i == 2, i == 3, i == 4, i == 5), Is.False, $"gate {i}");
    }

    /// <summary>The per-frame and per-key talk work allocates nothing: the hold below its delay (fast talk on) and below its interval
    /// (off), the hold let go, the key test, and a number key on a page without choices.</summary>
    [Test]
    [GameData]
    public void PerFrameHoldAndNumberKeyAllocateNothing()
    {
        var r = LoadAhead(predict: true);
        bool on = true;
        r.C.FastTalk = () => on;
        r.C.ReleaseHold();
        void Frames()
        {
            for (int f = 0; f < 10; f++)
            {
                on = !on;
                r.C.Hold(TalkCinematicController.HoldKeyDown(true, true, false, false, keyDown: true), 1 / 30.0);
                r.C.Hold(TalkCinematicController.HoldKeyDown(true, true, false, false, keyDown: false), 1 / 30.0);
                r.C.ChoiceKey(1);
            }
        }
        Frames();
        // the least of three rounds: a round's first pass may meet the JIT's tier-up
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) Frames();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        Assert.That(least, Is.EqualTo(0));
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Rt.Errors, Is.Empty);
    }
}
