using Maple2.PacketLib.Tools;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The skill window drawn by the client itself and the movie's window, side by side: the same mouse at the same places
/// has to leave the same tree, the same tooltips and the same packets, for every job.</summary>
public partial class SkillBookTreeTests
{
    /// <summary>One of the two windows with everything that goes out of it.</summary>
    sealed class Side
    {
        public SkillWindowHost N;   // null for the movie's
        public UiHost H;
        public Player P;
        public SkillBookTreeController C;
        public readonly List<string> Log = new();
        public Func<MessageBoxData, (int Result, bool First, bool Second)> Answer = _ => (0, true, false);
        public bool KeepBoxes;
        public readonly List<MessageBoxData> Boxes = new();
        public SkillBook Book;
        /// <summary>The tooltip on the screen.</summary>
        public string Tip = "";
        /// <summary>The player's time in ms: a step of it apart, two clicks are no double click.</summary>
        public int Frames = 6000;
        public double Time => Frames * 1000.0 / 60;
        public void Tick() { Frames++; P.Tick(); }

        AsDisplayObject Window => N != null ? N.Entity : (AsDisplayObject)H.Entity;

        /// <summary>The tabs get their ids from the clock: they are named by their place.</summary>
        string Hex(Ms2.Net.Wire.IOutPacket p)
        {
            var w = new ByteWriter();
            if (p is Ms2.Net.Wire.IProfileOutPacket pp) pp.Write(w, DataSets.Name == "gms2" ? Ms2.Net.ProtocolProfile.Gms2 : Ms2.Net.ProtocolProfile.Kms2525); else p.Write(w);
            string s = Convert.ToHexString(w.Buffer.AsSpan(0, w.Length));
            for (int i = 0; i < C.Tabs.Count; i++) s = s.Replace(Convert.ToHexString(BitConverter.GetBytes(C.Tabs[i].Id)), $"<tab {i}>");
            return s;
        }

        public void Wire()
        {
            C.Send = p => { Log.Add($"send {p.Op} {Hex(p)}"); return true; };
            C.SystemNotice += t => Log.Add("notice " + t);
            C.ChatLine += (t, k) => Log.Add($"line {k} {t}");
            C.Sound += k => Log.Add("sound " + k);
            C.PaymentShort += () => Log.Add("payment short");
            C.Button += b => Log.Add("button " + b);
            C.RegisterShortcut = s => Log.Add("shortcut " + s);
            C.OpenAutoDistribute = p => Log.Add("auto distribute " + p?.Count);
            C.CheckboxChecked = (b, i) => i == 0 ? b.Check0Selected : b.Check1Selected;
            C.InputText = _ => "Second";
            C.ShowBox = b =>
            {
                Log.Add($"box {b.Type} {b.Msg} [{b.Check0} {b.Check0Selected} | {b.Check1} {b.Check1Selected}]");
                Boxes.Add(b);
                if (!KeepBoxes) AnswerBox(b);
            };
        }

        public void AnswerBox(MessageBoxData b)
        {
            var (result, first, second) = Answer(b);
            if (b.Check0.Length > 0 && b.Check1.Length > 0) (b.Check0Selected, b.Check1Selected) = (first, second);
            bool r = b.Callback?.Invoke(result, b) ?? true;
            Log.Add($"answered {result} {r}");
        }

        public void WatchTooltips()
        {
            var ext = P.External;
            P.External = (id, args) =>
            {
                if (id == "Tooltip") Tip = args[0] is "createTooltip" ? string.Join(" ", args.Skip(2).Select(Text)) : "";
                return ext(id, args);
            };
        }

        string Text(object o) => o switch
        {
            null => "null",
            double d => Math.Round(d, 0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            AsObject a => "{" + string.Join(",", new[] { "tooltip", "skillID", "level", "text", "tooltipAlign", "enablePuton", "x", "y", "width", "height" }
                .Select(k => (k, v: H.Get(a, k))).Where(t => t.v is not null && !ReferenceEquals(t.v, Rt.Undef)).Select(t => t.k + ":" + Text(t.v is int or uint ? Rt.ToNumber(t.v) : t.v))) + "}",
            _ => o.ToString(),
        };

        public void Settle(int ticks = 3)
        {
            if (N != null) SkillBookTreeTests.Settle(N);
            for (int i = 0; i < ticks; i++) Tick();
        }

        public void Move(double lx, double ly) { var (x, y) = Window.LocalToGlobal(lx, ly); P.MouseMove(x, y); Tick(); }
        public void Click(double lx, double ly) { Move(lx, ly); P.MouseButton(true); Tick(); P.MouseButton(false); Settle(2); }

        bool On(string child) => Rt.ToBoolean(H.Get(H.Child(child), "enabled"));

        public string State()
        {
            var s = new List<string>();
            if (N != null)
            {
                var w = N.Window;
                s.Add("tabs " + string.Join("|", Enumerable.Range(0, w.TabCount).Select(w.TabName)) + " selected " + w.SelectedTab);
                s.Add($"points {w.Remain} apply {w.CanApply} reset {w.CanReset} distribute {w.CanDistribute} current {w.Current}");
                for (int i = 0; i < w.SkillCount; i++)
                {
                    var k = w.Skill(i);
                    var (x, y) = SkillWindow.SkillPlace(k);
                    s.Add($"{k.Id} at {x - SkillWindow.TreeX},{y - SkillWindow.TreeY} '{k.Level}' off {k.Disable} + {k.CanNext} - {k.CanPrev}");
                }
            }
            else
            {
                var bar = H.Child("m_buttonBar");
                var dp = H.Get(bar, "dataProvider");
                int tabs = (int)Rt.ToNumber(H.Get(dp, "length"));
                s.Add("tabs " + string.Join("|", C.Tabs.Take(tabs).Select(t => t.Name)) + " selected " + Rt.ToNumber(H.Get(bar, "selectedIndex")));
                s.Add($"points {Rt.ToString(H.Get(H.Get(H.Child("m_point"), "textField"), "text"))} apply {On("m_applySkill")} reset {On("m_skillReset")} distribute {On("m_autoDistribute")} current {Rt.ToBoolean(H.Get(H.Child("m_currentTab"), "visible"))}");
                var tree = H.Child("m_treeSkills");
                int n = (int)Rt.ToNumber(H.Get(tree, "numChildren"));
                for (int i = 0; i < n; i++)
                {
                    var k = H.Invoke(tree, "getChildAt", i);
                    s.Add($"{Rt.ToNumber(H.Get(k, "m_skillID"))} at {Rt.ToNumber(H.Get(k, "x"))},{Rt.ToNumber(H.Get(k, "y"))} '{Rt.ToString(H.Get(H.Get(H.Get(k, "m_currentLevel"), "textField"), "text"))}'"
                        + $" off {Rt.ToBoolean(H.Get(H.Get(k, "m_skillSlot"), "m_disabled"))} + {Rt.ToBoolean(H.Get(H.Get(k, "m_nextLevel"), "enabled"))} - {Rt.ToBoolean(H.Get(H.Get(k, "m_prevLevel"), "enabled"))}");
                }
            }
            return string.Join("\n", s);
        }
    }

    static Side Open(bool native, int group, int rank, int level, int maxTabs = 2, bool learnt = false)
    {
        var model = new UiModel(Tables()) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(packs, f), HasLocalPlayer = true };
        model.Player.Level = (short)level;
        var t = model.Tables.Skills;
        var s = new Side { Book = new SkillBook { Rank = rank, JobGroup = group, Skills = t.Jobs.GetJobData(group).Skills.Select(r => new BookSkill((int)r.SkillId, 1, false, r.IsLearn || learnt, false)).ToList() } };
        var jobs = new JobSystem(t);
        jobs.Read(s.Book);
        var points = new SkillPoints { Extra = 0 };
        points.ByRank[1] = 12; points.ByRank[2] = 9;
        s.C = new SkillBookTreeController { JobChange01 = true, Jobs = jobs, Points = points, AutoTable = AutoDistributeTable.Load(Packs()) };
        s.C.SkillTooltip = (d, id, lv) => new AsTooltip { ["tooltip"] = "export_common_tooltip_kindsSkill", ["skillID"] = id, ["level"] = lv };
        if (native)
        {
            s.N = new SkillWindowHost(s.C);
            s.N.Window.Clock = () => (long)s.Time;
            s.P = s.N.Player;
            opened?.Add(s.P.RT);
        }
        else (_, s.P) = OpenMovie(src, s.C.Movie, r => r.Budget = 40_000_000);
        s.P.StageW = 1280; s.P.StageH = 960;
        s.P.Clock = () => s.Time;
        s.H = new UiHost(s.P, s.C, model);
        Assert.That(s.H.Load(), Is.True, "load: " + string.Join("; ", s.P.RT.Errors));
        s.Wire();
        s.C.OnSkillBookTree(SkillBookTreePacket.Read(new ByteReader(SkillBookTreePacket.WriteTabs(maxTabs, 0, Array.Empty<SkillTreeTab>()))));
        s.Settle(40);
        s.WatchTooltips();
        if (native) { var start = s.N.Window.SkillDrag; s.N.Window.SkillDrag = id => { s.Log.Add("drag"); start(id); }; }
        else s.P.Call(s.P.Stage, "addEventListener", new object[] { "dragStart", new AsPlainFunction(s.H.RT, new NativeMethod("dragStart", (_, _) => { s.Log.Add("drag"); return Rt.Undef; })) });
        return s;
    }

    static IEnumerable<int> JobGroups() => new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 };

    /// <summary>What differs between the two windows after a step, by kind.</summary>
    sealed class Differences
    {
        readonly SortedDictionary<string, (int Count, string First)> found = new(StringComparer.Ordinal);

        public void Check(Side own, Side movie, string kind, string when, bool tips = true)
        {
            string a = own.State(), b = movie.State();
            if (a != b) Add(kind + " state", when + "\n own   " + string.Join("\n       ", a.Split('\n').Except(b.Split('\n'))) + "\n movie " + string.Join("\n       ", b.Split('\n').Except(a.Split('\n'))));
            if (!own.Log.SequenceEqual(movie.Log)) Add(kind + " log", when + "\n own   " + string.Join("\n       ", own.Log) + "\n movie " + string.Join("\n       ", movie.Log));
            if (tips && own.Tip != movie.Tip) Add(kind + " tip", when + "\n own   " + own.Tip + "\n movie " + movie.Tip);
            own.Log.Clear(); movie.Log.Clear();
        }

        /// <summary>After the first one the two windows go their own ways.</summary>
        public bool None => found.Count == 0;

        void Add(string kind, string text) => found[kind] = found.TryGetValue(kind, out var f) ? (f.Count + 1, f.First) : (1, text);
        public override string ToString() => string.Join("\n", found.Select(f => $"{f.Key} x{f.Value.Count}: {f.Value.First}"));
    }

    [Test, GameData]
    public void EveryJobsTreesAreTheMovies([ValueSource(nameof(JobGroups))] int group, [Values(1, 2)] int rank)
    {
        if (Tables().Skills.Jobs.GetJobData(group) is not { } job || job.GetSubJob(rank) == 0) { Assert.Ignore("no such job in this data"); return; }
        var d = new Differences();
        foreach (int level in new[] { 10, 80 })
        {
            var (own, movie) = (Open(true, group, rank, level), Open(false, group, rank, level));
            d.Check(own, movie, "open", $"level {level} open");
            TestContext.WriteLine($"level {level}: {own.N.Window.SkillCount} skills");
            for (int r = 1; r <= rank; r++)
            {
                if (group != 1) foreach (var s in new[] { own, movie }) s.Click(SkillWindow.RankX + 30, SkillWindow.RankTop(r - 1) + 50);
                d.Check(own, movie, "tree", $"level {level} tree {r}");
                Assert.That(own.N.Window.SkillCount, Is.InRange(1, 32), "the window has a drawn place for so many");
                // over every part of every skill and a click on it, up and down again
                for (int i = 0; i < own.N.Window.SkillCount; i++)
                {
                    uint id = own.N.Window.Skill(i).Id;
                    foreach (var part in new[] { SkillPart.Skill, SkillPart.Next, SkillPart.Prev })
                    {
                        var (x, y) = On(own.N, id, part);
                        foreach (var s in new[] { own, movie }) s.Move(x, y);
                        d.Check(own, movie, "over " + part, $"level {level} tree {r} over {id} {part}");
                        foreach (var s in new[] { own, movie }) s.Click(x, y);
                        // ours takes the tooltip away for a press on the skill, which may become a drag
                        d.Check(own, movie, "click " + part, $"level {level} tree {r} click {id} {part}", tips: part != SkillPart.Skill);
                        foreach (var s in new[] { own, movie }) s.Move(700, 80);
                        d.Check(own, movie, "off " + part, $"level {level} tree {r} off {id} {part}");
                    }
                }
            }
        }
        Assert.That(d.ToString(), Is.Empty);
    }

    /// <summary>A long random use of the window, the server's answers included.</summary>
    [Test, GameData]
    public void ARandomUseSendsWhatTheMoviesSends([ValueSource(nameof(JobGroups))] int group, [Values(1, 2)] int rank, [Range(1, 3)] int seed)
    {
        if (Tables().Skills.Jobs.GetJobData(group) is not { } job || job.GetSubJob(rank) == 0) { Assert.Ignore("no such job in this data"); return; }
        var rnd = new Random(seed * 1000 + group + rank);
        int level = rnd.Next(10, 100);
        var (own, movie) = (Open(true, group, rank, level), Open(false, group, rank, level));
        var both = new[] { own, movie };
        var d = new Differences();
        int wait = 0;
        void Do(string kind, Action<Side> a)
        {
            // the mouse leaves the window's parts after each step: a movie's button that was made anew under it misses the next click
            foreach (var s in both) { a(s); s.Move(700, 80); s.Settle(wait); }
            TestContext.WriteLine($"[{wait}] " + kind + " -> " + string.Join(" ; ", movie.Log.Select(l => l.Length > 60 ? l[..60] : l)) + (movie.C.WaitServer ? " (waits)" : ""));
            d.Check(own, movie, System.Text.RegularExpressions.Regex.Replace(kind, "[0-9]+", "") + (movie.C.WaitServer ? " waiting" : ""), "seed " + seed + " " + kind);
        }
        for (int step = 0; step < 120 && d.None; step++)
        {
            int k = rnd.Next(100);
            wait = rnd.Next(3, 45);
            int at = rnd.Next(own.N.Window.SkillCount);
            uint id = own.N.Window.Skill(at).Id;
            bool yes = rnd.Next(4) != 0, first = rnd.Next(2) == 0, second = !first || rnd.Next(2) == 0;
            foreach (var s in both) s.Answer = _ => (yes ? 0 : 1, first, second);
            if (k < 45)
            {
                var part = k < 32 ? SkillPart.Next : k < 41 ? SkillPart.Prev : SkillPart.Skill;
                var (x, y) = On(own.N, id, part);
                Do($"click a {part} {id}", s => s.Click(x, y));
            }
            else if (k < 49) { var (x, y) = On(own.N, id, SkillPart.Skill); Do("right click " + id, s => { s.Move(x, y); s.P.MouseButton(true, Player.RightButton); s.P.MouseButton(false, Player.RightButton); }); }
            else if (k < 52) { var (x, y) = On(own.N, id, SkillPart.Skill); Do("drag " + id, s => { s.Move(x, y); s.P.MouseButton(true); s.Tick(); s.Move(x + 9, y + 9); s.Move(x + 60, y + 30); s.P.MouseButton(false); s.Tick(); }); }
            else if (k < 56) { int t = rnd.Next(own.N.Window.TabCount + 1); Do(t == own.N.Window.TabCount ? "click add tab" : "click tab " + t, s =>
            {
                double x = SkillWindow.TabX + SkillWindow.TabStep * t + 30, y = SkillWindow.TabY + 16;
                s.Click(x, y);
                // the movie's tabs miss a first click now and then and take the second
                if (s == movie && t < s.C.Tabs.Count && Rt.ToNumber(s.H.Get(s.H.Child("m_buttonBar"), "selectedIndex")) != t) { s.Move(700, 80); s.Settle(40); s.Click(x, y); }
            }); }
            else if (k < 61) { int r = rnd.Next(2); Do("click rank " + r, s => s.Click(SkillWindow.RankX + 30, SkillWindow.RankTop(r) + 50)); }
            else if (k < 68) Do("click apply", s => s.Click(580, 903));
            else if (k < 71) Do("click reset", s => s.Click(450, 903));
            else if (k < 74) Do("click distribute", s => s.Click(340, 903));
            else if (k < 78) Do("click use tab", s => s.Click(880, 903));
            else if (k < 79) Do("click lapenshard", s => s.Click(80, 420));
            else if (k < 82) { int n = rnd.Next(4); Do("preset", s => s.C.ApplyDistribute(n)); }
            else if (k < 90)
            {
                bool all = rnd.Next(3) == 0;
                Do("server book", s => s.C.OnJob(9, all ? s.Book : new SkillBook
                {
                    Rank = rank, JobGroup = group,
                    Skills = s.C.Simulator.GetSnapshot(0).Select(q => new BookSkill((int)q.Id, q.Level, false, q.Learned, q.Extra)).ToList(),
                }));
            }
            else if (k < 92) { int t = rnd.Next(own.C.Tabs.Count); Do("server used tab", s => s.C.OnSkillBookTree(new SkillBookTreePacket { Mode = 1, TabId = s.C.Tabs[t].Id, SavedTabId = s.C.Tabs[t].Id, Rank = 0 })); }
            else if (k < 93) { int t = rnd.Next(own.C.Tabs.Count); Do("server name", s => s.C.OnSkillBookTree(new SkillBookTreePacket { Mode = 2, TabId = s.C.Tabs[t].Id, Name = "Name" + t, Result = (byte)(yes ? 0 : 1) })); }
            else if (k < 95) { if (movie.C.WaitServer && movie.C.Tabs.Count < 3) Do("server paid tab", s => s.C.OnSkillBookTree(new SkillBookTreePacket { Mode = 4, MaxTabs = 3 })); }
            else if (k < 97) { int l = rnd.Next(10, 100); Do("level", s => { s.H.Model.Player.Level = (short)l; s.C.OnLevelChanged(l); }); }
            else if (k < 98) { int n = rnd.Next(30); Do("points", s => { s.C.Points.ByRank[1] = n; s.C.OnSkillPointsChanged(); }); }
            else if (k < 99) { bool coupon = first, pay = second; foreach (var s in both) { s.C.HasTabCoupon = () => coupon; s.C.CanPayTab = _ => pay; } }
            else Do("server tabs", s =>
            {
                var tabs = s.C.Tabs.Select(t => new SkillTreeTab(t.Id, t.Name, t.Slots.Select(q => ((int)q.Key, (int)q.Value)).ToList())).ToList();
                s.C.OnSkillBookTree(new SkillBookTreePacket { Mode = 0, MaxTabs = 3, TabId = tabs[^1].Id, Tabs = tabs });
            });
        }
        Assert.That(d.ToString(), Is.Empty);
    }

    /// <summary>Which skills go to the quick slots by a right click and by a drag: every mix of what the tree says of a skill and
    /// what its slot says. The slot may be another tab's: the slots stay when the tab is changed.</summary>
    [Test, GameData]
    public void TheSameSkillsGoToTheBar()
    {
        var (own, movie) = (Open(true, 10, 1, 40), Open(false, 10, 1, 40));
        var both = new[] { own, movie };
        var wrong = new List<string>();
        var active = Enumerable.Range(0, own.N.Window.SkillCount).First(n => !own.N.Window.Look(n).NoDrag);
        var passive = Enumerable.Range(0, own.N.Window.SkillCount).First(n => own.N.Window.Look(n).NoDrag);
        foreach (var skill in new[] { own.N.Window.Skill(active), own.N.Window.Skill(passive) })
        {
            var (x, y) = On(own.N, skill.Id, SkillPart.Skill);
            for (int mix = 0; mix < 32; mix++)
            {
                bool Set(int bit) => (mix >> bit & 1) != 0;
                foreach (var s in both)
                {
                    s.C.Simulator.GetEditSkill(skill.Id).Learned = Set(4);
                    s.C.RefreshSlots(true);
                    var i = skill with { Learn = Set(0), Disable = Set(1), Change = Set(2), Passive = Set(3) };
                    if (s.N != null) s.N.Window.UpdateSkill(i);
                    else s.H.Invoke("updateSkill", s.H.Obj(("index", (uint)i.Index), ("x", i.X), ("y", i.Y), ("skillID", i.Id), ("passive", i.Passive), ("newSkill", i.New), ("change", i.Change), ("learn", i.Learn),
                        ("disable", i.Disable), ("highlight", i.Highlight), ("currentLevel", i.Level), ("canPrevLevel", 0), ("canNextLevel", 0)));
                    s.Settle(20);
                    s.Log.Clear();
                    s.Move(x, y); s.Settle(20);
                    s.P.MouseButton(true, Player.RightButton); s.Tick(); s.P.MouseButton(false, Player.RightButton); s.Settle(20);
                    s.P.MouseButton(true); s.Tick(); s.Move(x + 9, y + 9); s.Move(x + 30, y + 30); s.Tick();
                    s.P.MouseButton(false); s.Settle(20);
                    s.Move(700, 80); s.Settle(20);
                }
                string what = $"{skill.Id} learn {Set(0)} disable {Set(1)} change {Set(2)} passive {Set(3)} slot learnt {Set(4)}";
                TestContext.WriteLine($"{what}: {string.Join(" ", movie.Log)}");
                if (string.Join(" ", own.Log) is var a && string.Join(" ", movie.Log) is var b && a != b) wrong.Add($"{what}: own '{a}' movie '{b}'");
            }
        }
        Assert.That(string.Join("\n", wrong), Is.Empty);
    }
}
