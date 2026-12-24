using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quest tracker drawn by the engine: it stands, moves and answers the mouse as the movie does.</summary>
public partial class HudTests
{
    /// <summary>The tracker in one of its two forms, with the same quests and the same mouse.</summary>
    sealed class TrackerRig
    {
        public bool Native { get; private set; }
        public readonly QuestGuideController C;
        public UiHost H { get; private set; }
        readonly Folder folder = new();
        long now = 1000;

        public TrackerRig(bool native)
        {
            Native = native;
            C = new QuestGuideController { Table = new Ms2.Quest.QuestTable("KR", _ => true), State = new ChangingQuests(), Clock = () => now };
            Open();
            Frames(30);
            Most(4, 40);
            H.Calls.Clear();
        }

        /// <summary>A tracker of the player's own quests, which its controller lists.</summary>
        public TrackerRig(bool native, Ms2.Quest.QuestTable table, ChangingQuests quests)
        {
            Native = native;
            C = new QuestGuideController { Table = table, State = quests, Clock = () => now };
            Open();
            Frames(30);
        }

        void Open() => H = Native ? InForm(C, NativeQuestGuide.NewHost(C), Model(), folder) : Load(C, Model(), 0, folder);

        /// <summary>The tracker of the other form takes the place of this one.</summary>
        public void Switch() { C.SavePageIndex(persist: false); LeaveForm(C, H); Native = !Native; Open(); Frames(30); }

        public void Frames(int n)
        {
            for (int i = 1; i <= n; i++)
            {
                now += i % 3 == 0 ? 16 : 17;
                C.Tick();
                H.Player.Tick();
            }
        }

        /// <summary>One frame that took this long.</summary>
        public void Stall(int ms)
        {
            now += ms;
            C.Tick();
            H.Player.Tick();
        }

        AsDisplayObject Clip => (AsDisplayObject)H.Entity;

        /// <summary>A quest as the controller hands it over.</summary>
        public object Quest(uint id, double date, int type = 1, int progress = 1, bool force = false, bool navi = false, bool traced = false,
            int goals = 1, string title = null, string goal = null, string period = null, params string[] go)
        {
            var o = new List<(string, object)>
            {
                ("id", id), ("type", type), ("repeat", 0), ("satisfied", 0), ("progress", progress), ("icon", "progress"), ("title", title ?? "Title " + id),
                ("chapterName", "[Main] Chapter"), ("questIndex", ""), ("acceptedDate", date), ("forceRegistGuide", force), ("conditions", Goals(goals, goal)),
                ("navi", navi ? 1 : 0), ("tracing", traced ? 1 : 0),
            };
            if (go.Length > 0) o.Add(("gotoButton", go.Cast<object>().ToList()));
            if (period != null) o.AddRange(new (string, object)[] { ("period", period), ("expired", 0) });
            return H.Obj(o.ToArray());
        }

        List<object> Goals(int n, string text = null) =>
            Enumerable.Range(0, n).Select(i => (object)new Dictionary<string, object> { ["text"] = text ?? "Goal " + i, ["satisfied"] = 0 }).ToList();

        public object Mission(int goals, bool folded = false, string dungeonGoal = null, string text = null)
        {
            var o = new List<(string, object)> { ("conditions", Goals(goals, text)), ("toggle", folded ? 1 : 0) };
            if (dungeonGoal != null) o.Add(("dungeonGoal", dungeonGoal));
            return H.Obj(o.ToArray());
        }

        public void Most(int page, int most) { if (Native) C.Frames.SetMost(page, most); else H.Invoke("setMaxEntity", page, most); }
        public void Build(params object[] quests) => Build(null, false, quests);
        public void Build(object mission, bool dungeon, params object[] quests)
        {
            if (Native) { C.Frames.Build(mission, dungeon, quests); return; }
            H.Invoke("clearAll");
            if (mission != null) H.Invoke("addMission", mission, dungeon ? "dungeon" : "field");
            H.Invoke("buildAll", quests.ToList());
        }
        public void Add(object q) { if (Native) C.Frames.Add(q); else H.Invoke("addEntity", q); }
        public void Update(object q) { if (Native) C.Frames.Update(q); else H.Invoke("updateEntity", q); }
        public void Remove(uint id) { if (Native) C.Frames.Remove(id); else H.Invoke("removeEntity", id); }
        public void Trace(uint id, bool on) { if (Native) C.Frames.Trace(id, on); else H.Invoke("setTracingEntity", id, on); }
        public void SetMission(object m) { if (Native) C.Frames.SetMission(m); else H.Invoke("updateMission", m); }

        List<AsDisplayObject> Clips(string of)
        {
            var found = new List<AsDisplayObject>();
            void Walk(AsDisplayObject o)
            {
                if (o.Class?.Name.ToString().EndsWith(of) == true) { found.Add(o); return; }
                if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
            }
            Walk(Clip);
            return found;
        }

        double Number(object o, string name) => Rt.ToNumber(H.Get(o, name));
        AsDisplayObject In(object o, string name) => (AsDisplayObject)H.Get(o, name);

        IEnumerable<(string Id, double Top, double High, int Frame, object Of)> Parts()
        {
            if (Native)
            {
                if (C.Part.Traced is { } t) yield return (t.Quest.Id.ToString(), C.Part.TopOf(t), t.Height, t.Frame, t);
                foreach (var r in C.Part.Rows) yield return (r.Quest.Id.ToString(), C.Part.TopOf(r), r.Height, r.Frame, r);
                yield break;
            }
            foreach (var r in Clips("qg_movie_guide_entity"))
            {
                if (H.GetSlot(r, "instance") is not AsContainer { Children.Count: > 0 } i) continue;
                var over = In(i.Children[0], "m_over");
                yield return (Rt.ToString(H.Get(i.Children[0], "id")), r.LocalToGlobal(0, 0).Y - Y, over.GetBounds(Clip).H, (int)Number(r, "currentFrame"), i.Children[0]);
            }
        }

        /// <summary>The rows from the top down: quest, top, height, the frame of its clip.</summary>
        public string Rows => string.Join(" ", Parts().OrderBy(r => r.Top).Select(r => $"{r.Id}:{Math.Round(r.Top)}+{Math.Round(r.High)}@{r.Frame}"));

        public double[] Tops => Parts().OrderBy(r => r.Id).Select(r => r.Top).ToArray();

        public string Bar => $"bar {(Native ? C.Part.BarY : In(H.Entity, "m_pageBar").GetBounds(Clip).Y + 2):0.#}{(BarShows ? "" : " hidden")}";
        bool BarShows
        {
            get
            {
                if (Native) return C.Part.BarShown;
                for (var o = In(H.Entity, "m_pageBar"); o != null && o != Clip; o = o.Parent)
                    if (!Rt.ToBoolean(H.Get(o, "visible")) || Number(o, "alpha") <= 0) return false;
                return true;
            }
        }
        public string Page => Native ? $"{C.Frames.Page + 1}" : string.Concat(Clips("TextField").OfType<AsTextField>().Where(t => t.InstanceName == "page").Select(t => t.Text).Take(1));

        /// <summary>Where the texts and the buttons of each row stand below its top.</summary>
        public string Lines
        {
            get
            {
                var s = new List<string>();
                foreach (var (id, top, _, _, of) in Parts().OrderBy(r => r.Top))
                {
                    var y = new List<double>();
                    if (of is NativeQuestGuide.Row r)
                    {
                        y.Add(NativeQuestGuide.LineTop);
                        y.AddRange(r.GoalY);
                        if (r.Quest.Period != null) y.Add(r.PeriodY);
                        y.AddRange(r.Goto.Select(b => b.Place.Y));
                    }
                    else
                    {
                        void Walk(AsDisplayObject o)
                        {
                            string name = o.Class?.Name.ToString() ?? "";
                            if (name.Contains("qg_label_") || name.EndsWith("qd_button_movefield")) { y.Add(o.LocalToGlobal(0, 0).Y - Y - top); return; }
                            if (o is AsContainer c) foreach (var k in c.Children) Walk(k);
                        }
                        Walk((AsDisplayObject)of);
                    }
                    s.Add(id + ":" + string.Join(",", y.OrderBy(v => v).Select(v => Math.Round(v))));
                }
                return string.Join(" ", s);
            }
        }

        /// <summary>The sign on the fold button: the minus, or the two squares of its selected look.</summary>
        public string Sign => Native
            ? C.Part.Shows.Mission == null ? "" : C.Part.MissionFolded ? "squares" : "minus"
            : string.Concat(Clips("qg_button_toggle").Take(1).Select(t => Rt.ToString(H.Get(t, "currentLabel")).StartsWith("selected") ? "squares" : "minus"));

        public double X => Rt.ToNumber(H.Get(H.Entity, "x"));
        public double Y => Rt.ToNumber(H.Get(H.Entity, "y"));

        public void To(double x, double y) { H.Player.MouseMove(X + x, Y + y); Frames(3); }
        public void By(double x, double y) { H.Player.MouseMove(H.Player.MouseX + x, H.Player.MouseY + y); Frames(3); }
        public void Down(int button = 0) { H.Player.MouseButton(true, button); Frames(3); }
        public void Let(int button = 0) { H.Player.MouseButton(false, button); Frames(3); }
        public void Click(double x, double y, int button = 0) { To(x, y); Down(button); Let(button); }

        /// <summary>The quests whose close button shows.</summary>
        public string Closes => Native
            ? string.Join(",", Parts().Where(r => C.Part.Hovered((NativeQuestGuide.Row)r.Of)).Select(r => r.Id))
            : string.Join(",", Parts().Where(r => Number(H.Get(r.Of, "m_close"), "alpha") > 0.5 && Rt.ToBoolean(H.Get(H.Get(r.Of, "m_close"), "visible"))).Select(r => r.Id));

        public string Place => $"{X:0.#},{Y:0.#}";
        public string Calls { get { string s = string.Join(" ", H.Calls); H.Calls.Clear(); return s; } }
        public string All => $"{Bar} {Page} [{Rows}] {Calls}";
    }

    /// <summary>The same steps in the movie and in the drawn tracker; what each step leaves must be the same.</summary>
    static void BothTrackers(params (string What, Action<TrackerRig> Do, Func<TrackerRig, string> See)[] steps)
    {
        TrackerRig movie = new(false), native = new(true);
        var wrong = new List<string>();
        foreach (var (what, act, see) in steps)
        {
            act(movie);
            act(native);
            string a = see(movie), b = see(native);
            if (a != b) wrong.Add($"{what}:\n  movie  {a}\n  native {b}");
        }
        foreach (var e in native.H.RT.Errors) wrong.Add("native error " + e);
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    static string All(TrackerRig t) => t.All;

    static void Six(TrackerRig t) => t.Build(Enumerable.Range(1, 6).Select(i => t.Quest((uint)i, i)).ToArray());

    [Test, GameData]
    public void NativeTracker_ListsTheQuestsInTheMoviesOrder() => BothTrackers(
        ("nothing", t => t.Build(), All),
        ("built", t =>
        {
            t.Most(40, 40);
            t.Build(t.Quest(1, 50), t.Quest(2, 40), t.Quest(3, 60, type: 0), t.Quest(4, 70, type: 8), t.Quest(5, 90, force: true), t.Quest(6, 30, type: 0), t.Quest(7, 40));
            t.Frames(40);
        }, All),
        ("one more", t => { t.Add(t.Quest(8, 45)); t.Frames(40); }, All),
        ("a main quest", t => { t.Add(t.Quest(9, 10, type: 0)); t.Frames(40); }, All),
        ("updated", t => { t.Update(t.Quest(2, 40, goals: 3)); t.Frames(40); }, All));

    [Test, GameData]
    public void NativeTracker_LaysARowOutAsTheMovie() => BothTrackers(
        ("plain", t => { t.Build(t.Quest(1, 1)); t.Frames(40); }, t => t.All + t.Lines),
        ("three goals", t => { t.Build(t.Quest(1, 1, goals: 3), t.Quest(2, 2, goals: 0)); t.Frames(40); }, t => t.All + t.Lines),
        ("long texts", t =>
        {
            t.Build(t.Quest(1, 1, title: string.Concat(Enumerable.Repeat("A long title ", 6)), goal: string.Concat(Enumerable.Repeat("a longer goal ", 9)), goals: 2));
            t.Frames(40);
        }, t => t.All + t.Lines),
        ("period and buttons", t => { t.Build(t.Quest(1, 1, period: "1 day", go: "gotoNpc"), t.Quest(2, 2, go: new[] { "gotoDungeon", "partyFind" })); t.Frames(40); }, t => t.All + t.Lines),
        ("navigated", t =>
        {
            t.Build(t.Quest(1, 1, navi: true), t.Quest(2, 2, navi: true, goals: 4), t.Quest(3, 3, navi: true, title: string.Concat(Enumerable.Repeat("A long title ", 4)), go: "gotoNpc"));
            t.Frames(40);
        }, t => t.All + t.Lines));

    [Test, GameData]
    public void NativeTracker_PagesTurnAsInTheMovie() => BothTrackers(
        ("six", t => { Six(t); t.Frames(40); }, All),
        ("next", t => { t.Click(244, 16); t.Frames(30); }, All),
        ("next again", t => t.Click(244, 16), All),
        ("last again", t => t.Click(276, 16), All),
        ("first", t => t.Click(16, 16), All),
        ("prev", t => t.Click(46, 16), All),
        ("last", t => t.Click(276, 16), All),
        ("number", t => t.Click(147, 16), All),
        ("added on the page before", t => { t.Add(t.Quest(9, 0.5)); t.Frames(40); }, All),
        ("all of the page gone", t => { foreach (uint i in new uint[] { 4, 5, 6 }) t.Remove(i); t.Frames(60); }, All),
        ("built with the page kept", t => { Six(t); t.Frames(40); t.Click(244, 16); Six(t); t.Frames(40); }, All),
        ("built short", t => { t.Build(t.Quest(1, 1)); t.Frames(40); }, All));

    [Test, GameData]
    public void NativeTracker_RowsComeAndGoAsInTheMovie() => BothTrackers(
        ("six", t => { Six(t); t.Frames(40); }, All),
        ("one goes", t => { t.Remove(2); t.Frames(10); }, All),
        ("gone", t => t.Frames(50), All),
        ("the last goes", t => { t.Remove(5); t.Frames(50); }, All),
        ("one comes", t => { t.Add(t.Quest(8, 1.5)); t.Frames(5); }, t => t.Bar + t.Page + t.Calls),
        ("it is there", t => t.Frames(40), All),
        ("two go", t => { t.Remove(1); t.Remove(3); t.Frames(60); }, All),
        ("all go", t => { foreach (uint i in new uint[] { 8, 4, 6 }) t.Remove(i); t.Frames(80); }, All),
        ("one again", t => { t.Add(t.Quest(1, 1)); t.Frames(40); }, All),
        ("traced alone", t => { t.Trace(1, true); t.Frames(40); }, All),
        ("it goes", t => { t.Remove(1); t.Frames(80); }, All));

    [Test, GameData]
    public void NativeTracker_TracesAsTheMovie() => BothTrackers(
        ("six", t => { t.Build(Enumerable.Range(1, 6).Select(i => t.Quest((uint)i, i, navi: true)).ToArray()); t.Frames(40); }, All),
        ("trace 2", t => { t.Trace(2, true); t.Frames(40); }, All),
        ("trace 4", t => { t.Trace(4, true); t.Frames(40); }, All),
        ("trace 1", t => { t.Trace(1, true); t.Frames(40); }, All),
        ("none", t => { t.Trace(1, false); t.Frames(40); }, All),
        ("four", t => { t.Build(Enumerable.Range(1, 4).Select(i => t.Quest((uint)i, i, navi: true)).ToArray()); t.Frames(40); }, All),
        ("trace 3", t => { t.Trace(3, true); t.Frames(40); }, All),
        ("it goes", t => { t.Remove(3); t.Frames(60); }, All),
        ("built with one", t => { t.Build(t.Quest(1, 1), t.Quest(2, 2, navi: true, traced: true), t.Quest(3, 3)); t.Frames(40); }, All),
        ("its button", t => { t.Click(60, 105); t.Frames(40); t.By(1, 0); }, All));

    [Test, GameData]
    public void NativeTracker_AQuestThatWasTracedKeepsTheMoviesPlace() => BothTrackers(
        ("built", t =>
        {
            t.Build(t.Quest(1, 1), t.Quest(2, 2, navi: true, traced: true), t.Quest(3, 3, type: 8), t.Quest(4, 4, force: true));
            t.Frames(40);
        }, All),
        ("it is no longer traced", t => { t.Trace(2, false); t.Frames(40); }, All),
        ("another", t => { t.Trace(3, true); t.Frames(40); }, All),
        ("none", t => { t.Trace(3, false); t.Frames(40); }, All),
        ("one is forced", t => { t.Update(t.Quest(1, 1, force: true)); t.Frames(40); }, All),
        ("the list is put in order", t => { t.Trace(3, true); t.Trace(3, false); t.Frames(60); }, All));

    /// <summary>Three faults of the movie are not taken over: a traced quest that grows covers the page bar there, the place of one
    /// that goes stays empty until the page is turned, and the room of a mission that is gone stays free until the next field.</summary>
    [Test, GameData]
    public void NativeTracker_TheListFollowsTheTracedQuest()
    {
        var t = new TrackerRig(true);
        t.Build(Enumerable.Range(1, 6).Select(i => t.Quest((uint)i, i, navi: true)).ToArray());
        t.Trace(4, true);
        t.Frames(40);
        double high = t.C.Part.Traced.Height, bar = t.C.Part.BarY;
        t.Update(t.Quest(4, 4, navi: true, traced: true, goals: 5));
        t.Frames(40);
        Assert.That(t.C.Part.Traced.Height, Is.GreaterThan(high + 40));
        Assert.That(t.C.Part.BarY - bar, Is.EqualTo(t.C.Part.Traced.Height - high).Within(.01));
        t.Remove(4);
        t.Frames(60);
        Assert.That(t.C.Part.Rows.Select(r => r.Quest.Id), Is.EqualTo(new uint[] { 1, 2, 3, 5 }));
        t.Build(t.Mission(3), false, t.Quest(1, 1));
        Assert.That(t.C.Part.ListY, Is.GreaterThan(100));
        t.Build(t.Quest(1, 1));
        Assert.That(t.C.Part.ListY, Is.EqualTo(39));
    }

    /// <summary>A new layout puts the tracker where it stood when the interface opened, whatever it shows: the box of a mission's
    /// goals reaches past the part's room and does not count.</summary>
    [Test, GameData]
    public void NativeTracker_ANewLayoutLeavesItInPlace()
    {
        var t = new TrackerRig(true);
        double X() { t.C.Layout(1560, 720); return Rt.ToNumber(t.C.Host.Get(t.C.Host.Entity, "x")); }
        double empty = X();
        t.Build(t.Mission(3), false, t.Quest(1, 1));
        t.Frames(40);
        Assert.That(Rt.ToNumber(t.C.Host.Get(t.C.Host.Entity, "width")), Is.GreaterThan(t.C.PartHost.Area.W), "the goals reach past the room");
        Assert.That(X(), Is.EqualTo(empty), "with goals");
        t.Build(t.Quest(1, 1), t.Quest(2, 2));
        t.Frames(40);
        Assert.That(X(), Is.EqualTo(empty), "with quests");
    }

    [Test, GameData]
    public void NativeTracker_RowsGlideAsInTheMovie()
    {
        TrackerRig movie = new(false), native = new(true);
        foreach (var t in new[] { movie, native }) { Six(t); t.Frames(40); t.Trace(2, true); }
        for (int i = 0; i < 24; i++)
        {
            movie.Frames(1);
            native.Frames(1);
            // the row that comes from the next page is where the movie puts it at once or slides in; those that stay glide alike
            Assert.That(native.Tops[2], Is.EqualTo(movie.Tops[2]).Within(8), "frame " + i);
        }
        Assert.That(native.Rows, Is.EqualTo(movie.Rows));
    }

    [Test, GameData]
    public void NativeTracker_TheMissionStandsAboveAsInTheMovie() => BothTrackers(
        ("field", t => { t.Build(t.Mission(3), false, t.Quest(1, 1), t.Quest(2, 2, navi: true, traced: true)); t.Frames(40); }, t => t.All + " " + t.Sign),
        ("folded", t => { t.Click(278, 18); t.Frames(30); }, t => t.All + " " + t.Sign),
        ("title", t => t.Click(80, 18), t => t.All + " " + t.Sign),
        ("unfolded", t => { t.Click(278, 18); t.Frames(30); }, t => t.All + " " + t.Sign),
        ("a goal", t => t.Click(80, 60), t => t.All + " " + t.Sign),
        ("right click", t => t.Click(80, 60, 1), t => t.All + " " + t.Sign),
        ("fewer goals", t => { t.SetMission(t.Mission(1)); t.Frames(30); }, t => t.All + " " + t.Sign),
        ("no longer traced", t => { t.Trace(2, false); t.Frames(40); }, t => t.All + " " + t.Sign),
        ("dungeon", t => { t.Build(t.Mission(2, dungeonGoal: "Win"), true, t.Quest(1, 1)); t.Frames(40); }, t => t.All + " " + t.Sign),
        ("dungeon without a goal", t => { t.Build(t.Mission(2), true, t.Quest(1, 1)); t.Frames(40); }, t => t.All + " " + t.Sign),
        // no sign: the movie shows the minus here although the goals are folded, the canvas the squares
        ("dungeon folded", t => { t.Build(t.Mission(2, folded: true, dungeonGoal: "Win"), true, t.Quest(1, 1)); t.Frames(40); }, t => t.All),
        ("goals that break", t => { t.Build(t.Mission(3, text: Long(6)), false, t.Quest(1, 1)); t.Frames(40); }, t => t.All + " " + t.Sign),
        ("a dungeon's goal that breaks", t => { t.Build(t.Mission(1, dungeonGoal: Long(9)), true, t.Quest(1, 1)); t.Frames(40); }, t => t.All + " " + t.Sign));

    static string Long(int words) => string.Concat(Enumerable.Repeat("a longer goal ", words));

    [Test, GameData]
    public void NativeTracker_TheMouseTellsWhatTheMovieTells() => BothTrackers(
        ("built", t =>
        {
            t.Build(t.Quest(1, 1, go: "gotoNpc"), t.Quest(2, 2, go: new[] { "gotoDungeon", "partyFind" }), t.Quest(3, 3, navi: true), t.Quest(4, 4, go: new[] { "gotoDispatch", "partyFindCancel" }));
            t.Frames(40);
        }, t => t.All + t.Closes),
        ("over the first", t => t.To(100, 60), t => t.Closes + t.Calls),
        ("its go-to button", t => t.Click(147, 34 + 105), t => t.Closes + t.Calls),
        ("its close button", t => t.Click(280, 34 + 14), t => t.Closes + t.Calls),
        ("its head", t => t.Click(100, 34 + 14), t => t.Closes + t.Calls),
        ("its body", t => t.Click(100, 34 + 70), t => t.Closes + t.Calls),
        ("right click", t => t.Click(100, 34 + 70, 1), t => t.Closes + t.Calls),
        ("the second's buttons", t => { t.Click(80, 34 + 134 + 105); t.Click(215, 34 + 134 + 105); }, t => t.Closes + t.Calls),
        ("the arrow", t => t.Click(30, 34 + 268 + 55), t => t.Closes + t.Calls),
        ("the fourth's buttons", t => { t.Click(80, 34 + 395 + 105); t.Click(215, 34 + 395 + 105); }, t => t.Closes + t.Calls),
        ("the gap", t => t.Click(100, 34 + 131.5), t => t.Closes + t.Calls),
        ("beside", t => { t.To(-60, 60); t.Down(); t.Let(); }, t => t.Closes + t.Calls),
        ("the trace button", t => { t.Click(60, 34 + 268 + 105); t.Frames(40); t.By(1, 0); }, t => t.Closes + t.Calls));

    [Test, GameData]
    public void NativeTracker_IsMovedAsTheMovie()
    {
        static void Moves(TrackerRig t, double x, double y) { t.To(x, y); t.Down(); }
        // let go beside the part, or at a border, the movie tells of the end more than once
        static void Quietly(TrackerRig t) { t.Let(); t.H.Calls.Clear(); }
        BothTrackers(
            ("built", t => { t.Build(t.Mission(2), false, t.Quest(1, 1, go: "gotoNpc"), t.Quest(2, 2)); t.Frames(40); }, t => t.Place),
            ("a row", t => { Moves(t, 100, 180); t.By(-50, 40); t.Let(); }, t => t.Place + t.Calls),
            ("by the page bar", t => { Moves(t, 100, 118); t.By(0, 60); t.Let(); }, t => t.Place + t.Calls),
            ("by the mission", t => { Moves(t, 100, 50); t.By(0, 60); t.Let(); }, t => t.Place + t.Calls),
            ("by its fold button", t => { Moves(t, 278, 18); t.By(0, -60); t.Let(); t.Frames(30); }, t => t.Place + t.Calls + t.Rows),
            ("folded", t => { t.Click(278, 18); t.Frames(30); }, t => t.Place + t.Calls + t.Rows),
            ("unfolded", t => { t.Click(278, 18); t.Frames(30); }, t => t.Place + t.Calls + t.Rows),
            ("by a page button", t => { Moves(t, 278, 118); t.By(0, 60); Quietly(t); }, t => t.Place),
            ("by a close button", t => { Moves(t, 280, 151); t.By(0, 60); t.Let(); }, t => t.Place + t.Calls),
            ("by a go-to button", t => { Moves(t, 147, 136 + 105); t.By(0, -20); t.Let(); }, t => t.Place + t.Calls),
            // where a limit holds the part, the movie takes one move of the mouse for nothing, so the limits come last
            ("to the end", t => { Moves(t, 100, 180); for (int i = 0; i < 10; i++) t.By(0, 80); Quietly(t); }, t => t.Place),
            ("to the top", t => { Moves(t, 100, 180); for (int i = 0; i < 14; i++) t.By(0, -80); Quietly(t); }, t => t.Place));
        BothTrackers(("four rows", t => { Six(t); t.Frames(40); Moves(t, 100, 200); for (int i = 0; i < 12; i++) t.By(0, 60); }, t => t.Place));
        BothTrackers(("one row alone", t => { t.Build(t.Quest(1, 1)); t.Frames(40); Moves(t, 100, 90); for (int i = 0; i < 8; i++) t.By(0, 80); }, t => t.Place));
    }
}
