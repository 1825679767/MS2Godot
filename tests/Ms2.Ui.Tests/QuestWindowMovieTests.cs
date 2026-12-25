using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The quest journal without its movie (<see cref="QuestWindow"/>) beside the movie, both on the player's data and driven by their
/// own controller: the same clicks at the same places give the same callbacks, the same rows, the same selection and the same
/// places of everything in the detail pane. What the window does otherwise on purpose is not among the steps (see the window's docs).
/// </summary>
[DataFixture]
public partial class QuestWindowMovieTests
{
    sealed class Folder : ICharacterFolder { public string Read(string file) => null; public void Write(string file, string text) { } }

    const int PlayerLevel = 45, Field = 2000062;
    static readonly string[] EveryButton = { "giveup", "gotoNpc", "gotoDungeon", "gotoReEntry", "gotoDispatch", "partyFind", "partyFindCancel" };

    static readonly PerDataSet<(object Packs, QuestTable Table)> loaded = new();
    /// <summary>The quest table of the packs, read once: nothing writes in it.</summary>
    static QuestTable Quests(Ms2.Formats.Pack.PackSet packs)
    {
        if (loaded.Value.Packs != (object)packs) loaded.Value = (packs, QuestTable.Load(packs, new[] { "en" }, LobbyFeatures.LocaleOf(packs), f => LobbyFeatures.IsEnabled(packs, f)));
        return loaded.Value.Table;
    }

    /// <summary>One of the two journals: its controller, its player and what it told and asked.</summary>
    sealed class Journal
    {
        public QuestDialogController C;
        public QuestShotState State;
        public Player P;
        public UiHost H;
        public QuestWindowHost Native;
        public PhoneQuestHost Phone;
        public object CanAdd;
        public readonly List<string> Said = new();
        public AsDisplayObject Entity => (AsDisplayObject)H.Entity;

        public static Journal Open(bool native, bool factions, bool phone = false)
        {
            var packs = TestData.Packs(DataSets.Dir());
            var table = Quests(packs);
            var j = new Journal { State = QuestShotState.Played(table, PlayerLevel) };
            var log = new QuestLog(table, j.State)
            {
                Meta = QuestMapGraph.SharedMeta(packs), CurrentField = () => Field,
                FieldCodes = QuestTable.FieldCodes(packs, Ms2.Formats.World.FieldData.Document(packs)),
            };
            // the buttons a quest has go by its number, so that every count and every button comes up
            j.C = new QuestDialogController { Log = log, Detail = new QuestDetailContext { FieldId = Field, Buttons = (d, q) => EveryButton.Skip(q.Id % 7).Take(q.Id % 4).ToArray() } };
            j.C.PlaySound = name => j.Said.Add("sound " + name);
            if (phone)
            {
                j.Phone = new PhoneQuestHost(j.C, new PhoneQuestWindow(new PhoneKit(new PhoneMetrics(PhonePartsTests.Phone, PhoneQuestWindow.LayoutWidth), new PhonePartsTests.Letters())));
                j.P = j.Phone.Player;
            }
            else if (native) { j.Native = new QuestWindowHost(j.C); j.P = j.Native.Player; }
            else (_, j.P) = TestData.Movies(packs).Open(j.C.Movie, r => { r.Budget = 200_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
            (j.P.StageW, j.P.StageH) = (1920, 1080);
            var strings = Ms2.Formats.World.GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
            j.P.Translate = k => strings.TryGetValue(k, out var v) ? v : k;
            j.H = new UiHost(j.P, j.C, new UiModel(GameTables.Shared(packs, "en")) { FeatureEnabledByName = f => factions && f == "FameContents" }) { Folder = new Folder(), ClientStageW = 1920, ClientStageH = 1080 };
            var answers = j.P.External;
            j.P.External = (n, a) =>
            {
                var r = answers?.Invoke(n, a);
                j.Hear(n, a);
                return a.Length > 0 && string.Equals(a[0] as string, "canAdd", StringComparison.OrdinalIgnoreCase) ? j.CanAdd : r;
            };
            Assert.That(j.H.Load(), Is.True);
            j.Pass(40);
            j.Said.Clear();
            return j;
        }

        void Hear(string to, object[] a)
        {
            if (to is "Localize" or "MouseCursor" || a.Length == 0) return;
            string what = Rt.ToString(a[0]).ToLowerInvariant();
            if (to == "Tooltip")
            {
                if (what != "createtooltip") return;
                Said.Add("tooltip " + string.Join(" ", new[] { "tooltip", "text", "tooltipAlign", "offDelay" }.Select(m => Rt.ToString(H.Get(a[2], m)))) + " at " +
                         string.Join(",", new[] { "x", "y", "width", "height" }.Select(m => Math.Round(Rt.ToNumber(H.Get(a[3], m))))));
                return;
            }
            Said.Add(what + "(" + string.Join(",", a.Skip(1).Select(x => x is AsObject o ? o.Class.Name : Rt.ToString(x))) + ")");
        }

        public void Pass(int ticks)
        {
            for (int i = 0; i < ticks; i++) { P.Tick(); if (((NativeWindowHost)Native ?? Phone) is { Running: true } host) host.Advance(1.0 / 60); }
        }

        (double X, double Y) On(double x, double y) => (Entity.x + x, Entity.y + y);
        // a mouse comes to a place in many moves: a row that has just been made hears its first press only after the second one
        public void Move(double x, double y) { for (int i = 1; i >= 0; i--) { var (gx, gy) = On(x - i, y); P.MouseMove(gx, gy); Pass(2); } }
        public void Click(double x, double y) { Move(x, y); P.MouseButton(true); Pass(2); P.MouseButton(false); Pass(25); }
        public void Wheel(double x, double y, int notches) { Move(x, y); for (int i = 0; i < Math.Abs(notches); i++) P.Wheel(Math.Sign(notches)); Pass(8); }
        public void Drag(double x, double y, double to) { Move(x, y); P.MouseButton(true); Pass(2); Move(x, to); P.MouseButton(false); Pass(8); }
        public void Hover(double x, double y) { Move(2, 700); Said.Clear(); Move(x, y); Pass(40); }

        public string Take() { string s = string.Join(" ", Said); Said.Clear(); return s; }

        // ---- what shows

        static AsDisplayObject Find(AsDisplayObject o, string name)
        {
            if (o.InstanceName == name) return o;
            if (o is AsContainer c) foreach (var k in c.Children) if (Find(k, name) is { } r) return r;
            return null;
        }
        AsDisplayObject Info => (AsDisplayObject)H.Child("m_questInfo");
        static IEnumerable<AsDisplayObject> Of(AsDisplayObject o) => o is AsContainer c ? c.Children : Enumerable.Empty<AsDisplayObject>();
        static IEnumerable<T> All<T>(AsDisplayObject o, Func<T, bool> which) where T : AsDisplayObject
        {
            if (o == null || !o.IsVisible) yield break;
            if (o is T t && which(t)) yield return t;
            foreach (var k in Of(o)) foreach (var r in All(k, which)) yield return r;
        }
        double Top(AsDisplayObject o) => o.LocalToGlobal(0, 0).Item2 - Entity.y;
        double Left(AsDisplayObject o) => o.LocalToGlobal(0, 0).Item1 - Entity.x;
        static string N(double v) => (Math.Round(v * 2) / 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The heights of the movie's story field and goals' fields, for the window, which has no fonts here.</summary>
        public (double Story, double[] Goals) Heights()
        {
            var goals = Find(Info, "summary") is { IsVisible: true } s ? All<AsTextField>(Find(s, "container"), _ => true).Select(t => t.GetBounds(null).H).ToArray() : Array.Empty<double>();
            return (Find(Info, "story").GetBounds(null).H, goals);
        }

        /// <summary>How wide the movie writes a quest's name in the shown rows.</summary>
        public double NameWidth(string name) => All<AsTextField>((AsDisplayObject)H.Child("m_questList"), t => t.Text == name).Select(t => (double)t.TextW()).FirstOrDefault();

        public bool HiddenBlockReaches()
        {
            var c = Find(Info, "m_container");
            double End(bool shown) => Of(c).Where(o => o.visible == shown).Select(o => o.GetBounds(null).Y + o.GetBounds(null).H).DefaultIfEmpty(0).Max();
            return End(false) > End(true);
        }
        public List<string> Shown() => Native != null ? OfWindow() : OfMovie();

        List<string> OfMovie()
        {
            var list = (AsDisplayObject)H.Child("m_questList");
            var all = new List<string>
            {
                "categories " + All<AsMovieClip>((AsDisplayObject)H.Child("m_tab"), m => m.Class.Name.ToString() == "export_btn_tab").Count(),
                $"tab {C.GetTab()}/{C.GetSubTab()} selected {Rt.ToString(H.Get(list, "selectedIndex"))} first {Rt.ToString(H.Get(list, "scrollPosition"))} of {Rt.ToString(H.Get(H.Get(list, "dataProvider"), "length"))}",
            };
            foreach (var row in All<AsMovieClip>(list, m => m.Class.Name.ToString().StartsWith("qd_renderer_")).OrderBy(Top))
            {
                if (Top(row) < QuestWindow.ListY - 1 || Top(row) >= QuestWindow.ListY + QuestWindow.ShownRows * QuestWindow.RowHeight - 1) continue;   // kept above and under the clip
                string box = Find(row, "m_checkBox") is AsMovieClip { IsVisible: true } b ? (b.currentLabel.StartsWith("selected") ? " on" : " off") : "";
                string icon = Find(row, "m_stateIcon") is AsMovieClip { IsVisible: true } m ? m.currentLabel : "";
                all.Add($"row {row.Class.Name} {N(Top(row))} {string.Join("|", All<AsTextField>(row, t => t.Text.Length > 0).Select(t => t.Text).Order(StringComparer.Ordinal))}{box} {(icon == "progress" ? "" : icon)}{(row.currentLabel.StartsWith("selected") ? " selected" : "")}");
            }
            var paper = (AsMovieClip)H.Child("m_paper");
            string hint = (Find(paper, "textField") as AsTextField)?.Text ?? "";
            string title = ((AsTextField)Find(Info, "m_title")).Text;
            all.Add("paper " + (paper.currentLabel == "normal" ? "" : hint));
            all.Add($"head {title}|{((AsTextField)Find(Info, "m_standardLevel"))?.Text}|{Find(Info, "m_mainquest").IsVisible}");
            if (title.Length > 0)
            {
                var container = Find(Info, "m_container");
                double off = Top(container);
                all.Add($"content {N(off)}");
                foreach (string block in new[] { "summary", "reward" })
                {
                    if (Find(container, block) is not { IsVisible: true } b) continue;
                    all.Add($"{block} {N(Top(b) - off)} ground {N(Find(b, "bg").GetBounds(null).H)}");
                    foreach (var o in Of(Find(b, "container")).Where(o => o.IsVisible))
                    {
                        string text = (o as AsTextField ?? All<AsTextField>(o, _ => true).FirstOrDefault())?.Text ?? "";
                        bool slot = o.Class.Name.ToString().Contains("slot");
                        all.Add($"  {(slot ? "slot" : "line")} {N(Left(o))},{N(Top(o) - off)} {(slot ? "" : text.TrimEnd('\r', '\n', ' '))}");
                    }
                }
                foreach (var b in Of(Find(Info, "m_buttons")).Where(o => o.IsVisible))
                    all.Add($"button {N(Left(b))} {All<AsTextField>(b, _ => true).First().Text}");
                if (Find(Find(Info, "m_scrollBar"), "thumb") is { IsVisible: true } t) all.Add($"thumb {N(Top(t))} {N(t.GetBounds(null).H)}");
            }
            all.Add("settings " + (Find(Entity, "m_setting") is { IsVisible: true } s ? string.Join(",", new[] { "epic", "world", "repeat" }.Select(n => Rt.ToString(H.Get(Find(s, n), "selected")))) : "closed"));
            all.Add("filter " + (C.GetSubTab() == 1 ? Rt.ToString(H.Get(H.Child("m_progressOnly"), "selected")) : Rt.ToString(H.Get(H.Child("m_properLevel"), "selected"))));
            return all;
        }

        List<string> OfWindow()
        {
            var w = Native.Window;
            string T(string key) => P.Translate(key);
            var all = new List<string> { "categories " + w.Tabs, $"tab {C.GetTab()}/{C.GetSubTab()} selected {w.Selected} first {w.List.First} of {w.RowCount}" };
            for (int i = 0; i < QuestWindow.ShownRows && w.List.First + i < w.RowCount; i++)
            {
                int row = w.List.First + i;
                var n = w.Row(row);
                bool quest = n.Renderer == QuestWindowState.QuestRow;
                var texts = new[] { n.Label, n.Level, n.Field, n.Code }.Where(t => !string.IsNullOrEmpty(t)).Order(StringComparer.Ordinal);
                all.Add($"row {n.Renderer} {N(QuestWindow.ListY + i * QuestWindow.RowHeight)} {string.Join("|", texts)}{(QuestWindowState.HasCheck(n) ? QuestWindowState.Checked(n) ? " on" : " off" : "")} {(quest ? QuestWindowState.StateOf(n) is "progress" ? "" : QuestWindowState.StateOf(n) : "")}{(row == w.Selected ? " selected" : "")}");
            }
            all.Add("paper " + (w.Hint ? T(w.HintText) : ""));
            all.Add($"head {w.Title}|{w.Level}|{w.Main}");
            if (w.Title.Length > 0)
            {
                double at = QuestWindow.ContentX;
                all.Add($"content {N(QuestWindow.ContentY - w.Content.First)}");
                if (w.GoalsY >= 0)
                {
                    var (x, y) = w.GoalsCorner;
                    all.Add($"summary {N(w.GoalsY)} ground {N(w.GoalsGround)}");
                    for (int i = 0; i < w.Goals.Count; i++)
                    {
                        var (gy, _, slot) = w.GoalPlace(i);
                        all.Add($"  line {N(at + x)},{N(y + gy)} {Plain(w.Goals[i].Text)}");
                        if (slot >= 0) all.Add($"  slot {N(at + x)},{N(y + slot)} ");
                    }
                }
                if (w.RewardsY >= 0)
                {
                    var (x, y) = w.RewardsCorner;
                    all.Add($"reward {N(w.RewardsY)} ground {N(w.RewardsGround)}");
                    foreach (var line in w.Rewards.Lines) all.Add($"  line {N(at + x)},{N(y + line.Y)} {line.Text}");
                    for (int i = 0; i < w.Rewards.Slots.Count; i++) { var (sx, sy) = w.Rewards.SlotPlace(i); all.Add($"  slot {N(at + x + sx)},{N(y + sy)} "); }
                }
                for (int i = 0; i < w.Actions.Count; i++) all.Add($"button {N(w.ActionX(i))} {T(w.Actions[i].Label)}");
                if (w.Content.Last > 0) all.Add($"thumb {N(w.Content.ThumbY)} {N(w.Content.ThumbHeight)}");
            }
            all.Add("settings " + (w.SettingsOpen ? string.Join(",", Enumerable.Range(0, 3).Select(i => w.Setting(i) ? "true" : "false")) : "closed"));
            all.Add("filter " + (w.FilterOn ? "true" : "false"));
            return all;
        }

        static string Plain(string html)
        {
            var p = new HtmlText.Parser(true, '\r', false, true, HtmlText.TextCapacity(html));
            p.Feed(html);
            return p.Text(0).TrimEnd('\r', '\n', ' ');
        }
    }

    /// <summary>The movie and the window side by side; a step is done to both and what they say and show compared.</summary>
    sealed class Pair
    {
        public readonly Journal Movie, Window;
        readonly List<string> wrong = new();
        (double Story, double[] Goals) heights;
        bool byController;

        public Pair(bool factions = false)
        {
            (Movie, Window) = (Journal.Open(false, factions), Journal.Open(true, factions));
            var w = Window.Native.Window;
            w.TextHeight = (story, text) => (story ? heights.Story : heights.Goals.ElementAtOrDefault(w.Goals.ToList().FindIndex(g => g.Text == text))) - 5;
            w.NameWidth = Movie.NameWidth;
            Compare("open");
        }

        /// <param name="picked">the step picks the quest without the mouse: the movie's paper then keeps its hint behind the detail.</param>
        public void Do(string step, Action<Journal> what, bool picked = false)
        {
            byController |= picked;
            what(Movie);
            heights = Movie.Heights();
            what(Window);
            Compare(step);
        }

        void Compare(string step)
        {
            string told = Movie.Take(), tells = Window.Take();
            if (told != tells) wrong.Add($"{step}: the movie said {told}\n  the window {tells}");
            if (!Movie.C.IsClosed && !Window.C.IsClosed && Movie.C.GetSelectedID() != Window.C.GetSelectedID())
                wrong.Add($"{step}: the selected quest is {Movie.C.GetSelectedID()} in the movie, {Window.C.GetSelectedID()} in the window");
            var movie = Movie.Shown();
            var window = Window.Shown();
            if (byController) { movie.RemoveAll(s => s.StartsWith("paper")); window.RemoveAll(s => s.StartsWith("paper")); }
            // the movie lets a block of the quest before, hidden now, still count for its bar
            if (Movie.HiddenBlockReaches()) { movie.RemoveAll(s => s.StartsWith("thumb")); window.RemoveAll(s => s.StartsWith("thumb")); }
            foreach (string s in movie.Except(window)) wrong.Add($"{step}: only the movie  {s}");
            foreach (string s in window.Except(movie)) wrong.Add($"{step}: only the window {s}");
        }

        public void Done() => Assert.That(wrong, Is.Empty, string.Join("\n", wrong.Take(200)));
    }

    /// <summary>The count of a goal as the list says it ($s_ms2godot_quest_of): "1 of 5", in Chinese "1/5".</summary>
    static string CountOf(long count, long goal) => DataSets.Name == "cms2" ? $"{count}/{goal}" : $"{count} of {goal}";

    const double RowX = 300, BoxX = 178;
    static double RowY(int shown) => QuestWindow.ListY + shown * QuestWindow.RowHeight + 16;
    static double TabX(int tab) => QuestWindow.TabX + tab * QuestWindow.TabStep + 60;
    static double SubY(int sub) => QuestWindow.SubY + sub * QuestWindow.SubStep + 15;

    [Test, GameData]
    public void TheSameClicksGiveTheSameListsAsInTheMovie()
    {
        var p = new Pair();
        p.Do("a quest", j => j.Click(RowX, RowY(1)));
        p.Do("the quest again", j => j.Click(RowX, RowY(1)));
        p.Do("its chapter closes", j => j.Click(RowX, RowY(0)));
        p.Do("its chapter opens", j => j.Click(RowX, RowY(0)));
        p.Do("a notch", j => j.Wheel(RowX, 300, -1));
        p.Do("a step down", j => j.Click(549, 595));
        p.Do("a step up", j => j.Click(549, 145));
        p.Do("the track", j => j.Click(549, 560));
        p.Do("back up", j => j.Wheel(RowX, 300, 20));
        for (int tab = 0; tab < 3; tab++)
        {
            int t = tab;
            p.Do("in progress before tab " + tab, j => j.Click(75, SubY(1)));
            p.Do("tab " + tab, j => j.Click(TabX(t), 80));
            for (int sub = 0; sub < (tab == 1 ? 2 : 3); sub++)
            {
                int s = sub;
                p.Do($"list {tab}/{sub}", j => j.Click(75, SubY(s)));
                p.Do($"list {tab}/{sub} filter", j => j.Click(549, 113));
                p.Do($"list {tab}/{sub} filter back", j => j.Click(549, 113));
                for (int row = 0; row < 3; row++) { double y = RowY(row); p.Do($"list {tab}/{sub} row {row}", j => { j.Click(RowX, y); }); }
                p.Do($"list {tab}/{sub} open again", j => j.Click(75, SubY(s)));
            }
        }
        p.Done();
    }

    /// <summary>A party search that starts or ends shows the selected quest again, so that its search button turns over; other party
    /// news does not, nor any while no quest is selected.</summary>
    [Test, GameData]
    public void APartySearchTurnsTheButtonOverAsInTheMovie()
    {
        var p = new Pair();
        bool searching = false;
        var asked = new List<string>();
        foreach (var j in new[] { p.Movie, p.Window })
            j.C.Detail.Buttons = (_, q) => { asked.Add($"{(j.Native == null ? "movie" : "window")} {q.Id}"); return new[] { searching ? "partyFindCancel" : "partyFind" }; };
        void Party(string step, int mode) => p.Do(step, j => { new QuestEventListeners { QuestLog = () => j.C }.Party(mode); j.Pass(4); });
        Party("a search, nothing selected", 0x1e);
        Assert.That(asked, Is.Empty);
        p.Do("a quest", j => j.Click(RowX, RowY(1)));
        int id = p.Movie.C.GetSelectedID();
        Assert.That(id, Is.Not.Zero);
        Assert.That(p.Window.Native.Window.Actions.Select(a => a.Name), Is.EqualTo(new[] { "partyFind" }));
        asked.Clear();
        searching = true;
        Party("other news", 7);
        Assert.That(asked, Is.Empty);
        Party("the search starts", 0x1e);
        Assert.That(asked, Is.EqualTo(new[] { "movie " + id, "window " + id }));
        Assert.That(p.Window.Native.Window.Actions.Select(a => a.Name), Is.EqualTo(new[] { "partyFindCancel" }));
        searching = false;
        Party("and ends", 0x1e);
        Assert.That(p.Window.Native.Window.Actions.Select(a => a.Name), Is.EqualTo(new[] { "partyFind" }));
        p.Done();
    }

    /// <summary>A quest the server takes back with a result leaves the open journal; a result that keeps it changes nothing.</summary>
    [Test, GameData]
    public void AQuestTakenBackLeavesBoth()
    {
        foreach (bool native in new[] { false, true })
        {
            var j = Journal.Open(native, false);
            var listeners = new QuestEventListeners { QuestLog = () => j.C, Data = j.C.Log.Table.Quest };
            j.Click(RowX, RowY(1));
            int id = j.C.GetSelectedID();
            Assert.That(id, Is.Not.Zero);
            listeners.Result(id, 1);
            j.Pass(4);
            Assert.That(j.C.GetSelectedID(), Is.EqualTo(id));
            j.C.Log.State = new QuestShotState(j.C.Log.Table, PlayerLevel, j.State.Records.Where(r => r.IsActive && r.Id != id).Select(r => r.Id));
            listeners.Result(id, 0);
            j.Pass(4);
            Assert.That(j.C.GetSelectedID(), Is.Zero, native ? "the window" : "the movie");
            if (native) Assert.That((j.Native.Window.RowOf(id), j.Native.Window.Id, j.Native.Window.Hint), Is.EqualTo((-1, 0u, true)));
        }
    }

    /// <summary>The quest book sent anew closes the journal, in the time the close motion takes.</summary>
    [Test, GameData]
    public void ANewQuestBookClosesEveryJournal()
    {
        foreach (string which in new[] { "movie", "window", "phone" })
        {
            var j = Journal.Open(which == "window", false, which == "phone");
            var book = new Ms2.Net.Packets.QuestBook();
            var listeners = new QuestEventListeners { QuestLog = () => j.C };
            book.Reloaded += listeners.Reloaded;
            j.Pass(120);
            Assert.That(j.C.IsClosed, Is.False);
            book.Apply(new Ms2.Net.Packets.QuestMessage.Load(new List<Ms2.Net.Packets.QuestRecord>()));
            for (int i = 0; i < 120 && !j.C.IsClosed; i++) j.Pass(1);
            Assert.That(j.C.IsClosed, "the " + which + " closes");
            listeners.Reloaded();        // a closed one stays closed
            listeners.Party(0x1e);
        }
    }

    /// <summary>The journal for fingers fills the stage: it stays at its corner on every stage, where a dialog would be put in the
    /// middle and kept off the edge.</summary>
    [Test, GameData]
    public void ThePhonesJournalStaysAtTheScreensCorner()
    {
        var j = Journal.Open(false, false, phone: true);
        j.Pass(120);
        Assert.That((j.Entity.x, j.Entity.y), Is.EqualTo((0.0, 0.0)));
        j.C.Layout(1560, 720);
        Assert.That((j.Entity.x, j.Entity.y), Is.EqualTo((0.0, 0.0)));
    }

    [Test, GameData]
    public void APartySearchTurnsTheButtonOverInThePhonesJournal()
    {
        var j = Journal.Open(false, false, phone: true);
        bool searching = false;
        j.C.Detail.Buttons = (_, _) => new[] { searching ? "partyFindCancel" : "partyFind" };
        var quests = j.Phone.Window.Quests;
        quests.PickRow(Enumerable.Range(0, quests.RowCount).First(i => quests.Row(i).Renderer == QuestWindowState.QuestRow));
        j.Pass(4);
        Assert.That(j.C.GetSelectedID(), Is.Not.Zero);
        string Buttons() => string.Join(" ", quests.Actions.Select(a => a.Name));
        Assert.That(Buttons(), Is.EqualTo("partyFind"));
        foreach (bool on in new[] { true, false })
        {
            searching = on;
            new QuestEventListeners { QuestLog = () => j.C }.Party(0x1e);
            j.Pass(4);
            Assert.That(Buttons(), Is.EqualTo(on ? "partyFindCancel" : "partyFind"));
        }
    }

    /// <summary>A player whose one quest can move on.</summary>
    sealed class Moving(IQuestState all, int id) : IQuestState
    {
        public QuestRecord Now = all.Get(id);
        public IReadOnlyList<QuestRecord> Records => all.Records.Select(q => q.Id == id ? Now : q).ToList();
        public QuestRecord Get(int questId) => questId == id ? Now : all.Get(questId);
        public bool CanStart(int questId) => all.CanStart(questId);
        public int PlayerLevel => all.PlayerLevel;
        public long CharacterId => all.CharacterId;
        public bool NpcFieldOpen(int npcId, int fieldId) => all.NpcFieldOpen(npcId, fieldId);
    }

    /// <summary>A goal's count goes on while the phone's journal shows its quest: the row and the goal say so, the place in the texts
    /// stays, and with the last one the quest has the sign of a ready one. Nothing is asked of the client for it.</summary>
    [Test, GameData]
    public void AGoalsCountGoesOnInThePhonesJournal()
    {
        var j = Journal.Open(false, false, phone: true);
        var table = j.C.Log.Table;
        var q = j.State.Records.First(q => q.IsActive && !q.Complete && table.Quest(q.Id).Type == 0 && table.Quest(q.Id).Conditions is { Count: > 0 } c && c[0].Goal > 1);
        var state = new Moving(j.State, q.Id);
        j.C.Log.State = state;
        var (goals, w) = (table.Quest(q.Id).Conditions, j.Phone.Window);
        j.C.SelectQuest(q.Id);
        j.Pass(30);
        Assert.That(w.Quests.Id, Is.EqualTo((uint)q.Id));
        string Row() { w.Settle(); return w.List.Find("quest " + q.Id).Texts[1].Text; }
        string Count() { w.Settle(); return w.Detail.Find("count 0").Label; }
        string Sign() { w.Settle(); return string.Join(" ", w.Detail.Parts.Concat(w.Detail.List.Parts).First(p => p.Name == "state picture").Icons.Select(i => i.Name)); }
        var listeners = new QuestEventListeners { QuestLog = () => j.C, Data = table.Quest };
        Assert.That(Count(), Is.EqualTo("0/" + goals[0].Goal));
        string sign = Sign();
        j.Take();

        var counts = new long[goals.Count];
        counts[0] = 1;
        state.Now = q with { Progress = counts };
        listeners.Progress(q.Id);
        j.Pass(2);
        Assert.That(Count(), Is.EqualTo("1/" + goals[0].Goal));
        Assert.That(Row(), Does.EndWith(CountOf(1, goals[0].Goal)));
        Assert.That(Sign(), Is.EqualTo(sign));

        state.Now = q with { Progress = goals.Select(g => (long)g.Goal).ToArray(), Complete = true };
        listeners.Progress(q.Id);
        j.Pass(2);
        Assert.That(Sign(), Is.Not.EqualTo(sign));
        Assert.That(j.Take(), Is.Empty);
    }

    /// <summary>The number beside the tracked quests, before the tracker is there, is asked for at each layout.</summary>
    [Test, GameData]
    public void TheTrackersLimitMakesNothing()
    {
        var j = Journal.Open(false, false, phone: true);
        j.C.Guide = static () => null;
        var most = j.Phone.Window.MostTracked;
        int n = most();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) n = Math.Max(n, most());
        Assert.That((GC.GetAllocatedBytesForCurrentThread() - bytes, n), Is.EqualTo((0L, new QuestGuideController().MaxCount)));
    }

    /// <summary>However long the goal's text is, the row says how far it is.</summary>
    [Test, GameData]
    public void ALongGoalKeepsItsCountInTheRow()
    {
        var j = Journal.Open(false, false, phone: true);
        j.Pass(30);
        var w = j.Phone.Window;
        int cut = 0, seen = 0;
        for (int i = 0; i < w.Quests.RowCount; i++)
        {
            w.List.List.Scroll.Jump(w.List.List.Content / w.Quests.RowCount * i); w.Mark(w.List); w.Settle();
            if (w.Quests.Row(i) is not { Id: > 0 } n || w.List.Find("quest " + n.Id) is not { Texts.Count: > 1 } p) continue;
            var (_, ready, next) = w.Notes.Of((int)n.Id);
            if (ready || next < 0 || w.Notes.Goal((int)n.Id, next) is not { Counted: true } g) continue;
            seen++;
            var note = p.Texts[1];
            if (note.Text.Contains('\u2026')) cut++;
            Assert.That(note.Text, Does.EndWith(CountOf(g.Count, g.Goal)));
            Assert.That(note.X + w.Kit.Width(note.Text, note.Size), Is.LessThanOrEqualTo(p.Box.Right));
        }
        TestContext.Out.WriteLine($"rows with a count {seen}, cut {cut}");
        Assert.That(seen, Is.Positive);
        // the Chinese goals are all short enough for the row
        Assert.That(cut, DataSets.Name == "cms2" ? Is.Zero : Is.Positive);
    }

    [Test, GameData]
    public void TheFactionQuestsHaveTheirCategoryAsInTheMovie()
    {
        var p = new Pair(factions: true);
        p.Do("the category", j => j.Click(TabX(3), 80));
        for (int sub = 0; sub < 2; sub++)
        {
            int s = sub;
            p.Do("list " + sub, j => j.Click(75, SubY(s)));
            for (int row = 0; row < 2; row++) { double y = RowY(row); p.Do($"list {sub} row {row}", j => j.Click(RowX, y)); }
        }
        p.Done();
    }

    /// <summary>A row that cuts its quest's name says the whole of it in a tooltip, wherever the mouse is on the row.</summary>
    [Test, GameData]
    public void ACutNameIsToldWholeAsInTheMovie()
    {
        var p = new Pair();
        int told = 0;
        foreach (int tab in new[] { 1, 2 })
        {
            int t = tab;
            p.Do("in progress before tab " + tab, j => j.Click(75, SubY(1)));
            p.Do("tab " + tab, j => j.Click(TabX(t), 80));
            p.Do("the chapter opens", j => j.Click(RowX, RowY(0)));
            for (int page = 0; page < 5; page++)
            {
                for (int row = 0; row < QuestWindow.ShownRows; row++)
                {
                    double y = RowY(row);
                    p.Do($"tab {t} page {page} over row {row}", j => { j.Move(RowX, y); j.Pass(30); if (j.Native == null) told += j.Said.Count(s => s.StartsWith("tooltip")); });
                    if (page == 0) p.Do($"tab {t} over the box of row {row}", j => { j.Move(BoxX, y); j.Pass(30); });
                }
                // the window tells the quest the wheel brings under the mouse, the movie only the one the mouse comes to
                p.Do($"tab {t} page {page} on", j => { j.Wheel(RowX, 300, -4); j.Said.Clear(); });
            }
        }
        p.Done();
        Assert.That(told, Is.GreaterThan(0));
    }

    /// <summary>The mouse over every part of the window, and over every button a quest can have: both explain the same things.</summary>
    [Test, GameData]
    public void EveryPartExplainsItselfAsInTheMovie()
    {
        var p = new Pair();
        var w = p.Window.Native.Window;
        Dictionary<QuestHit, (double X, double Y)> Parts()
        {
            var found = new Dictionary<QuestHit, (double X, double Y)>();
            for (double y = 3; y < QuestWindow.Height; y += 6)
                for (double x = 3; x < QuestWindow.Width; x += 6)
                {
                    var hit = w.HitTest(x, y);
                    // the parts' middles, and all over what is between them
                    if (hit.Part is QuestSpot.Body or QuestSpot.Detail or QuestSpot.DragBar) { if (((int)x / 6) % 12 == 5 && ((int)y / 6) % 6 == 3) found[new QuestHit(hit.Part, (int)(1000 * y + x))] = (x, y); }
                    else if (!found.ContainsKey(hit) && w.HitTest(x + 6, y + 6) == hit) found[hit] = (x + 6, y + 6);
                }
            return found;
        }
        foreach (var (hit, (x, y)) in Parts()) p.Do($"over {hit}", j => j.Hover(x, y));
        var state = p.Movie.State;
        foreach (var q in state.Records.Where(r => r.IsActive && r.Id % 4 != 0).GroupBy(r => r.Id % 28).Select(g => g.First()).ToList())
        {
            p.Do("quest " + q.Id, j => { j.Hover(2, 700); j.C.SetSubTab(1); j.C.SelectQuest(q.Id); j.Pass(4); }, picked: true);
            foreach (var (hit, (x, y)) in Parts()) if (hit.Part == QuestSpot.Action) p.Do($"over {w.Actions[hit.Index].Name}", j => j.Hover(x, y), picked: true);
        }
        p.Done();
    }

    [Test, GameData]
    public void TrackingAsksFirstAndTellsWhenNoMoreFit()
    {
        var p = new Pair();
        p.Do("off", j => j.Click(BoxX, RowY(1)));
        foreach (object answer in new object[] { true, false, null })
        {
            p.Do("answer " + answer, j => { j.CanAdd = answer; j.Click(BoxX, RowY(1)); });
            if (answer is true) p.Do("off again", j => j.Click(BoxX, RowY(1)));
        }
        p.Done();
    }

    [Test, GameData]
    public void TheIndicatorOptionsKeepTheirMarksUntilTheyAreSaved()
    {
        var p = new Pair();
        p.Do("open", j => j.Click(1018, 74));
        p.Do("a box", j => { j.Click(812, 115); });
        p.Do("beside the boxes", j => j.Click(980, 230));
        p.Do("shut", j => j.Click(1018, 74));
        p.Do("open again", j => j.Click(1018, 74));
        p.Do("the others", j => { j.Click(812, 145); j.Click(812, 175); });
        for (int i = 0; i < 3; i++) { double y = 115 + 30 * i; p.Do("over box " + i, j => j.Hover(812, y)); }
        p.Do("saved", j => j.Click(909, 215));
        foreach (var (x, y) in new[] { (75.0, 78.0), (75.0, 115.0), (1018.0, 74.0), (1017.0, 29.0), (549.0, 113.0), (300.0, 146.0), (300.0, 178.0), (650.0, 550.0) })
            p.Do($"over {x},{y}", j => j.Hover(x, y));
        p.Done();
    }

    /// <summary>Every shape of the detail pane: a quest of each kind, with goals, item goals and all rewards, and the longest texts.</summary>
    [Test, GameData]
    public void EveryQuestStandsInTheDetailPaneAsInTheMovie()
    {
        var p = new Pair();
        var table = p.Movie.C.Log.Table;
        var state = p.Movie.State;
        var all = state.Records.Where(r => table.Quest(r.Id) != null).ToList();
        string Shape(QuestRecord r)
        {
            var d = table.Quest(r.Id);
            return $"{d.Type} {r.IsRewarded} {d.Conditions.Count} {d.Conditions.Any(k => k.Type == 2)} {table.Rewards.Karma(d) != 0} {table.Rewards.Lu(d) != 0} {r.Id % 4}";
        }
        var ids = all.GroupBy(Shape).Select(g => g.First().Id).Take(45)
            .Concat(all.OrderByDescending(r => table.QuestDesc(r.Id).Length).Take(4).Select(r => r.Id)).Distinct().ToList();
        Assert.That(ids, Has.Count.GreaterThan(10));
        foreach (int id in ids)
        {
            var r = state.Get(id);
            p.Do("quest " + id, j => { j.C.SetSubTab(r.IsRewarded ? 2 : 1); j.C.SelectQuest(id); j.Pass(4); }, picked: true);
        }
        p.Done();
    }

    /// <summary>The pane's bar: arrows, the track, notches and a drag to a place and past the end, in and out of progress.</summary>
    [Test, GameData]
    public void TheDetailPaneScrollsAsInTheMovie()
    {
        var p = new Pair();
        var table = p.Movie.C.Log.Table;
        var state = p.Movie.State;
        var longest = state.Records.Where(r => table.Quest(r.Id) != null).OrderByDescending(r => table.QuestDesc(r.Id).Length).ToList();
        foreach (var q in new[] { longest.First(r => !r.IsRewarded), longest.First(r => r.IsRewarded) })
        {
            double bottom = QuestWindow.ViewY + (q.IsRewarded ? QuestWindow.WholeView : QuestWindow.ActiveView) - 11;
            p.Do("quest " + q.Id, j => { j.C.SetSubTab(q.IsRewarded ? 2 : 1); j.C.SelectQuest(q.Id); j.Pass(4); }, picked: true);
            p.Do("down", j => j.Click(993, bottom));
            p.Do("down again", j => j.Click(993, bottom));
            // The rewarded quest of the Chinese files scrolls 1.76 steps, and once at that end the movie does not come back as its
            // own code says it should; the window goes back as it does everywhere else.
            if (DataSets.Name == "cms2" && q.IsRewarded) break;
            p.Do("up", j => j.Click(993, 211));
            p.Do("a notch", j => j.Wheel(750, 300, -1));
            p.Do("a notch back", j => j.Wheel(750, 300, 1));
            p.Do("dragged past the end", j => j.Drag(993, QuestWindow.ViewY + 60, 800));
            p.Do("dragged up", j => j.Drag(993, 440, 80));
            p.Do("to the end", j => j.Wheel(750, 300, -20));
            p.Do("the same quest again", j => { j.C.SelectQuest(q.Id); j.Pass(4); }, picked: true);
        }
        p.Done();
    }
}
