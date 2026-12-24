using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The quest journal laid out for fingers (<see cref="PhoneQuestWindow"/>): what a tap on each part reports, and how much
/// of a long list is made.</summary>
[TestFixture]
public class PhoneQuestWindowTests
{
    internal static QuestLogNode Quest(uint id, bool progress = true, int regist = 0, int force = 0) =>
        new() { Renderer = QuestWindowState.QuestRow, Id = id, Label = "quest " + id, Progress = progress, Regist = regist, ForceRegist = force, Icon = progress ? "progress" : "complete" };

    internal static QuestLogNode Chapter(int id, bool open, params QuestLogNode[] quests) =>
        new() { Renderer = QuestWindowState.ChapterRow, Chapter = id, Label = "chapter " + id, Level = "", Type = open ? QuestLogTree.TypeOpen : QuestLogTree.TypeClosed, Nodes = quests.ToList() };

    static QuestInfoObject Object(params (string Name, object Value)[] members)
    {
        var o = new QuestInfoObject();
        foreach (var (name, value) in members) o.Set(name, value);
        return o;
    }

    static QuestInfoObject Detail(uint id, int goals = 2, int items = 2, string story = "a story", params string[] buttons) => Object(
        ("id", id), ("title", "t" + id), ("level", "1"), ("main", true), ("date", ""), ("story", story), ("progress", true),
        ("gotoButton", buttons.Select(b => (object)b).ToList()),
        ("summary", Enumerable.Range(0, goals).Select(i => (object)Object(("condition", "goal " + i), ("binding", i == 1 ? "S.1" : ""))).ToList()),
        ("reward", Object(("exp", "100"), ("meso", 20L), ("items", Enumerable.Range(0, items).Select(i => (object)("R." + i)).ToList()))));

    internal sealed class Win
    {
        public readonly PhoneQuestWindow W;
        public readonly List<string> Sent = new();
        public bool Room = true;
        public double Now;
        public int Wakes;

        public Win(int quests = 30, PhoneScreen? screen = null, double text = 1)
        {
            W = new PhoneQuestWindow(new PhoneKit(new PhoneMetrics(screen ?? PhonePartsTests.Phone, PhoneQuestWindow.LayoutWidth, text), new PhonePartsTests.Letters())) { Clock = () => Now };
            var q = W.Quests;
            q.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            q.CanTrack = () => { Sent.Add("CanAdd"); return Room; };
            q.LinkAsked = a => Sent.Add("link " + a);
            q.CloseAsked = W.CloseAsked = () => Sent.Add("close");
            q.GuideAsked = () => Sent.Add("guide");
            W.Changed = () => Wakes++;
            W.Start();
            q.SetList(new QuestLogNode
            {
                Type = QuestLogTree.TypeOpen,
                Nodes = new() { Chapter(1, true, Enumerable.Range(1, quests).Select(i => Quest((uint)i)).ToArray()), Chapter(2, false, Quest(5000)) },
            });
            Drawn();
        }

        /// <summary>The areas to draw since the last time.</summary>
        public string Drawn()
        {
            W.Settle();
            string s = string.Join(" ", W.Areas.Where(a => a.Dirty).Select(a => a.Name));
            foreach (var a in W.Areas) { a.Dirty = a.Reframed = false; a.ChangedSlots.Clear(); }
            Wakes = 0;
            return s;
        }

        public void Tap(PhoneArea area, string name)
        {
            W.Settle();
            var p = area.Find(name);
            Assert.That(p, Is.Not.Null, name + " is there");
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            W.MouseDown(b.X + b.W / 2.0, b.Y + b.H / 2.0);
            W.MouseUp(b.X + b.W / 2.0, b.Y + b.H / 2.0, false);
            Now++;       // a second tap this soon after it would count for nothing
        }
        public string Take() { string s = string.Join(" ", Sent); Sent.Clear(); return s; }
        public PhoneArea Categories => W.Areas.First(a => a.Name == "categories");
    }

    [Test]
    public void ATapReportsAsAClickInTheOtherWindowDoes()
    {
        var c = new Win();
        c.Tap(c.W.List, "quest 3");
        Assert.That(c.Take(), Is.EqualTo("OnSelectQuest(3)"));
        c.Tap(c.W.List, "track 4");
        Assert.That(c.Take(), Is.EqualTo("CanAdd onRegister(4,True) OnSelectQuest(4)"));
        c.Tap(c.W.List, "track 4");
        Assert.That(c.Take(), Is.EqualTo("onRegister(4,False) OnSelectQuest(4)"));
        c.Room = false;
        c.Tap(c.W.List, "track 4");
        Assert.That(c.Take(), Is.EqualTo("CanAdd ShowLimitMessage() onRegister(4,False) OnSelectQuest(4)"), "one more than may be tracked");
        c.Tap(c.W.List, "chapter 1");
        Assert.That(c.Take(), Is.EqualTo("OnSelectChapter(1)"));
        c.Tap(c.W.List, "state 0");
        Assert.That(c.Take(), Is.EqualTo("OnChangeTab()"));
        c.Tap(c.W.List, "low levels");
        Assert.That(c.Take(), Is.EqualTo("onSelectProperLevel(True)"));
        c.Tap(c.W.List, "done ones");
        Assert.That(c.Take(), Is.Empty, "it does not count for the quests one can take");
        Assert.That(c.W.Note.Hidden, Is.False, "and says so");
        c.Tap(c.Categories, "category 1");
        Assert.That(c.Take(), Is.EqualTo("OnChangeTab()"));
        c.Tap(c.W.Bar, "close");
        Assert.That(c.Take(), Is.EqualTo("close"));
    }

    /// <summary>A button's picture has its own colours; only a shape has the colour of the label beside it.</summary>
    [TestCase("a#box@up:all", PhoneKit.White)]
    [TestCase("a#sign@30", PhoneKit.White)]
    [TestCase("a#cross@9:dark", PhoneKit.Ink)]
    [TestCase("back", PhoneKit.Ink)]
    public void AButtonsPictureKeepsItsColours(string icon, uint color)
    {
        var kit = new Win(1).W.Kit;
        Assert.That(kit.Button("b", new PhoneRect(0, 0, 600, 150), "label", null, icon: icon).Icons.Single().Color, Is.EqualTo(color));
        Assert.That(kit.Button("b", new PhoneRect(0, 0, 600, 150), "label", null, why: "no", icon: icon).Icons.Single().Color, Is.Not.EqualTo(PhoneKit.White), "off");
    }

    /// <summary>A new quest carries the dot of new things, and its name ends before it.</summary>
    [Test]
    public void ANewQuestHasADot()
    {
        var c = new Win(3);
        var (seen, fresh) = (Quest(8), Quest(9));
        fresh.IsNew = 1;
        seen.Label = fresh.Label = new string('m', 400);
        c.W.Quests.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, true, seen, fresh) } });
        c.W.Settle();
        PhonePart old = c.W.List.Find("quest 8"), dotted = c.W.List.Find("quest 9");
        Assert.That((old.Dot, dotted.Dot), Is.EqualTo((false, true)));
        Assert.That(dotted.Texts[0].Text.Length, Is.LessThan(old.Texts[0].Text.Length));
    }

    /// <summary>A used button clicks once; a chapter has the sound of its opening and an item's slot none.</summary>
    [Test]
    public void ATapClicksUnlessItHasASoundOfItsOwn()
    {
        var c = new Win();
        int clicks = 0;
        c.W.Click = () => clicks++;
        int Of(PhoneArea area, string name) { clicks = 0; c.Tap(area, name); return clicks; }
        c.W.Quests.SetDetail(Detail(7, buttons: new[] { "gotoNpc" }));
        Assert.That(new[] { Of(c.W.List, "quest 3"), Of(c.W.List, "track 4"), Of(c.W.List, "state 0"), Of(c.Categories, "category 1"), Of(c.W.Detail, "gotoNpc"), Of(c.W.Bar, "close") }, Is.All.EqualTo(1));
        Assert.That(new[] { Of(c.W.List, "chapter 1"), Of(c.W.Detail, "reward 0") }, Is.All.Zero);
    }

    /// <summary>A server's answer while a finger is down can move the list or show another quest: letting go chooses what it was put
    /// on when that is still there, or nothing.</summary>
    [Test]
    public void AHeldFingerIsForWhatItWasPutOn()
    {
        var c = new Win(3);
        (double X, double Y) At(PhoneArea area, string name)
        {
            c.W.Settle();
            var p = area.Find(name);
            var b = area.Parts.Contains(p) ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
            return (b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }
        void Rows(params QuestLogNode[] chapters) => c.W.Quests.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = chapters.ToList() });
        Rows(Chapter(1, false, Quest(1)), Chapter(2, false, Quest(2)), Chapter(3, false, Quest(3)));
        var (x, y) = At(c.W.List, "chapter 2");
        c.W.MouseDown(x, y);
        Rows(Chapter(2, false, Quest(2)), Chapter(3, false, Quest(3)));
        c.W.MouseUp(x, y, false);
        Assert.That(c.Take(), Is.Empty, "another chapter stands there now");
        c.Now++;

        foreach (uint next in new uint[] { 8, 7 })
        {
            c.Now++;
            c.W.Quests.SetDetail(Detail(7, buttons: new[] { "gotoNpc", "giveup" }));
            (x, y) = At(c.W.Detail, "giveup");
            c.W.MouseDown(x, y);
            c.W.Quests.SetDetail(Detail(next, buttons: new[] { "gotoNpc", "giveup" }));
            c.W.MouseUp(x, y, false);
            Assert.That(c.Take(), next == 7 ? Does.EndWith("(7)") : Is.Empty, "quest " + next);
        }
    }

    [Test]
    public void TheCategoriesAreFourWithTheFactions()
    {
        var c = new Win();
        Assert.That(c.Categories.List.Parts, Has.Count.EqualTo(3));
        c.W.Quests.Factions = true;
        Assert.That(c.Drawn(), Is.EqualTo("categories"));
        Assert.That(c.Categories.List.Parts, Has.Count.EqualTo(4));
    }

    [Test]
    public void AQuestsButtonsStandInItsLastRowWithAbandonLast()
    {
        var c = new Win();
        c.W.Quests.SetDetail(Detail(7, buttons: new[] { "giveup", "gotoNpc", "gotoDungeon" }));
        Assert.That(c.Drawn(), Is.EqualTo("quest"));
        var row = c.W.Detail.Parts.Where(p => p.Row == "quest foot").ToList();
        Assert.That(row.Select(p => (p.Name, p.Look)), Is.EqualTo(new[] { ("gotoNpc", PhoneLook.Yellow), ("gotoDungeon", PhoneLook.Grey), ("giveup", PhoneLook.Grey) }));
        c.Tap(c.W.Detail, "giveup");
        c.Tap(c.W.Detail, "gotoDungeon");
        Assert.That(c.Take(), Is.EqualTo("onGiveUpQuest(7) onGotoDungeon(7)"));
        c.W.Quests.SetDetail(Detail(8));
        c.Drawn();
        Assert.That(c.W.Detail.Parts.Any(p => p.Kind == PhoneKind.Button), Is.False);
    }

    /// <summary>The client's files have no picture for the guild's funds: a bare number would not say what it counts.</summary>
    [Test]
    public void TheGuildsFundsAreNamed()
    {
        var c = new Win();
        var d = Detail(7);
        d.Set("reward", Object(("meso", 20L), ("guildFund", 3000L)));
        c.W.Quests.SetDetail(d);
        c.Drawn();
        var amounts = c.W.Detail.List.Parts.Where(p => p.Name.StartsWith("amount ") && p.Kind == PhoneKind.Text).Select(p => p.Label);
        Assert.That(amounts, Is.EqualTo(new[] { "20", "$s_guild_info_fund_name 3,000" }));
        Assert.That(PhoneQuestWindow.Pictures.Any(p => p.Contains("guild_fund")), Is.False);
    }

    [Test]
    public void ALinkHasTheColourOfWhatCanBeTappedAndTwoSpacesAreOne()
    {
        var runs = PhoneMarkup.Plain("go  to <a href='event:map'> the harbour</a> now", 0xffffff).Single().Runs;
        Assert.That(string.Concat(runs.Select(r => r.Text)), Is.EqualTo("go to the harbour now"));
        Assert.That(runs.Where(r => r.Color == PhoneKit.Gold).Select(r => r.Text.Trim()), Is.EqualTo(new[] { "the harbour" }));
    }

    [Test]
    public void ALinkOfTheStoryIsAButtonUnderIt()
    {
        var c = new Win();
        c.W.Quests.SetDetail(Detail(7, story: "go to <a href=\"event:quest,5\">the port</a> and back to <a href=\"event:quest,5\">the port</a>"));
        c.Drawn();
        var link = c.W.Detail.List.Parts.Single(p => p.Kind == PhoneKind.Button);
        Assert.That(link.Label, Is.EqualTo("the port"));
        c.Tap(c.W.Detail, link.Name);
        Assert.That(c.Take(), Is.EqualTo("link event:quest,5"));
    }

    [Test]
    public void TheOptionsStayOpenUntilTheyAreSaved()
    {
        var c = new Win();
        c.W.Quests.SetSettings(true, false, true);
        c.Tap(c.W.Bar, "options");
        c.Tap(c.W.Popup, "option 1");
        Assert.That((c.W.Popup.Hidden, c.W.Quests.Setting(1), c.Take()), Is.EqualTo((false, true, "")));
        c.W.Settle();
        c.W.MouseDown(5, 5); c.W.MouseUp(5, 5, false);
        Assert.That(c.W.Popup.Hidden, "a tap beside it closes it");
        c.Tap(c.W.Bar, "options");
        Assert.That(c.W.Popup.Hidden, Is.False, "and the next one opens it again");
        c.Tap(c.W.Popup, "save options");
        Assert.That((c.W.Popup.Hidden, c.Take()), Is.EqualTo((true, "onOkSetting(True,True,True)")));
    }

    [Test]
    public void TheBoxesOfTheOptionsStandInAColumn()
    {
        var c = new Win();
        c.W.Quests.Translate = k => k == QuestWindowState.SettingLabel(1) ? "a much longer name of an option" : k.Length > 12 ? k[..12] : k;
        c.Tap(c.W.Bar, "options");
        c.W.Settle();
        var options = c.W.Popup.Parts.Where(p => p.Name.StartsWith("option ")).ToList();
        Assert.That(options, Has.Count.EqualTo(3));
        Assert.That(options.Select(p => p.Icons[0].Box.X).Distinct().Count(), Is.EqualTo(1));
        Assert.That(options.Select(p => p.Texts[0].X).Distinct().Count(), Is.EqualTo(1));
    }

    [Test]
    public void OnlyTheRowsNearTheViewAreMade()
    {
        var c = new Win(quests: 900);
        int Made() => c.W.List.List.Parts.Count;
        int first = Made();
        Assert.That(first, Is.LessThan(60));
        c.W.Quests.SelectRow(700);
        c.Drawn();
        Assert.That(Made(), Is.LessThan(90));
        var chosen = c.W.List.Find("quest 700");
        int at = chosen.Box.Y - c.W.List.List.Scroll.Offset;
        Assert.That(at >= 0 && at + chosen.Box.H <= c.W.List.List.View.H, "the picked row is in the view");
        // a swipe over the whole list never shows a place without its row
        for (int y = 0; y < c.W.List.List.Scroll.Max; y += c.W.List.List.View.H / 3)
        {
            c.W.List.List.Scroll.Jump(y);
            int offset = c.W.List.List.Scroll.Offset, view = c.W.List.List.View.H;
            c.W.Advance(0.016);
            c.W.Settle();
            var rows = c.W.List.List.Parts;
            Assert.That(rows.Min(p => p.Box.Y) <= offset && rows.Max(p => p.Box.Bottom) >= Math.Min(offset + view, c.W.List.List.Content), $"at {y}");
        }
    }

    [Test]
    public void NothingIsDrawnWhileNothingChanges()
    {
        var c = new Win();
        c.W.Quests.SetDetail(Detail(7));
        c.Drawn();
        for (int i = 0; i < 5; i++) c.W.Advance(0.016);     // warm
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) c.W.Advance(0.016);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.That((c.Wakes, c.W.Dirty, c.W.Counting), Is.EqualTo((0, false, false)));
        Assert.That(bytes, Is.Zero);
        c.Tap(c.W.List, "quest 3");
        Assert.That(c.Drawn(), Is.EqualTo("title bar list"), "the row's frame");
    }

    /// <summary>With large texts the lines of a story and the goals move apart with them.</summary>
    [Test]
    public void LargeTextsDoNotRunIntoEachOther()
    {
        int Pitch(double text)
        {
            var c = new Win(text: text);
            c.W.Quests.SetDetail(Detail(7, goals: 3, story: "one<br>two<br>three"));
            c.W.Settle();
            var ys = c.W.Detail.List.Parts.SelectMany(p => p.Texts).Where(t => t.Text is "one" or "two" or "three").Select(t => t.Y).ToList();
            Assert.That(ys, Has.Count.EqualTo(3));
            Assert.That(ys[2] - ys[1], Is.EqualTo(ys[1] - ys[0]));
            return ys[1] - ys[0];
        }
        Assert.That(Pitch(1.5) / (double)Pitch(1), Is.EqualTo(1.5).Within(0.03));
    }

    /// <summary>The server's answer turns "track" into "tracked" while a finger is down on it: letting go does not take it back.</summary>
    [Test]
    public void AFingerOnTrackMeansWhatTheButtonSaid()
    {
        var c = new Win(3);
        c.W.Settle();
        var b = c.W.List.Find("track 2").Box.Moved(c.W.List.List.View.X, c.W.List.List.View.Y);
        double x = b.X + b.W / 2.0, y = b.Y + b.H / 2.0;
        c.W.MouseDown(x, y);
        c.W.Quests.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, true, Quest(1), Quest(2, regist: 1), Quest(3)) } });
        c.W.MouseUp(x, y, false);
        Assert.That(c.Take(), Is.Empty);
        c.Now++;
        c.Tap(c.W.List, "track 2");
        Assert.That(c.Take(), Does.StartWith("onRegister(2,False)"));
    }

    /// <summary>A shut chapter hides the chosen quest's row; the sign over its story stays.</summary>
    [Test]
    public void TheChosenQuestKeepsItsSignWithoutItsRow()
    {
        var c = new Win(3);
        string Sign() { c.W.Settle(); return c.W.Detail.Parts.Concat(c.W.Detail.List.Parts).First(p => p.Name == "state picture").Icons.Single().Name; }
        void Rows(bool open)
        {
            var q = Quest(7);
            q.Icon = "satisfied_epic";
            c.W.Quests.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, open, q) } });
        }
        Rows(true);
        c.W.Quests.SetDetail(Detail(7));
        string sign = Sign();
        Rows(false);
        Assert.That(c.W.Quests.RowOf(7), Is.LessThan(0));
        c.W.Quests.SetDetail(Detail(7));     // the client fills it in again
        Assert.That(Sign(), Is.EqualTo(sign));
        c.W.Quests.SetDetail(Detail(8));
        Assert.That(Sign(), Is.Not.EqualTo(sign), "another quest does not take it over");
    }

    /// <summary>An item's details lie over the list as long as their quest is shown.</summary>
    [Test]
    public void AnItemsDetailsGoWithTheirQuest()
    {
        var c = new Win();
        c.W.ItemTooltip = _ => new Dictionary<string, object> { ["name"] = "an item" };
        c.W.Quests.SetDetail(Detail(7));
        c.Tap(c.W.Detail, "reward 0");
        c.W.Settle();
        Assert.That(c.W.PopupName, Is.EqualTo("item"));
        c.W.Quests.SetDetail(Detail(7));
        c.W.Settle();
        Assert.That(c.W.Popup.Hidden, Is.False, "the same quest again");
        c.W.Quests.SetDetail(Detail(8));
        c.W.Settle();
        Assert.That(c.W.Popup.Hidden, Is.True, "another quest");
    }

    /// <summary>A finger that stays on a quest's button or on an option is told what the mouse's tooltip says, and does nothing else.</summary>
    [Test]
    public void AHeldButtonExplainsItself()
    {
        var c = new Win();
        void Hold(PhoneArea area, string name)
        {
            c.W.Settle();
            var b = area.Find(name).Box;
            double x = b.X + b.W / 2.0, y = b.Y + b.H / 2.0;
            c.W.MouseDown(x, y);
            for (int i = 0; i < 40; i++) { c.Now += 0.016; c.W.Advance(0.016); }
            c.W.Settle();
            Assert.That(c.W.Note.Hidden, Is.False, name);
            c.W.MouseUp(x, y, false);
            c.Now++;
            Assert.That(c.Take(), Is.Empty, name);
        }
        c.W.Quests.SetDetail(Detail(7, buttons: new[] { "gotoDungeon", "giveup" }));
        var told = c.W.Quests.Actions.First(a => a.Tooltip != null);
        Hold(c.W.Detail, told.Name);
        for (int i = 0; i < 400; i++) { c.Now += 0.016; c.W.Advance(0.016); }
        Assert.That(c.W.Note.Hidden, Is.True, "the note goes by itself");
        c.Tap(c.W.Bar, "options");
        c.Take();
        bool was = c.W.Quests.Setting(1);
        Hold(c.W.Popup, "option 1");
        Assert.That(c.W.Quests.Setting(1), Is.EqualTo(was));
    }

    /// <summary>Whatever closes the options closes them for the journal too: the next tap opens them.</summary>
    [Test]
    public void TheOptionsAreShutWithTheirMenu()
    {
        var c = new Win();
        c.Tap(c.W.Bar, "options");
        c.W.Settle();
        Assert.That(c.W.Quests.SettingsOpen, Is.True);
        c.W.MouseDown(5, 5); c.W.MouseUp(5, 5, false);
        c.W.Settle();
        Assert.That((c.W.Popup.Hidden, c.W.Quests.SettingsOpen), Is.EqualTo((true, false)));
        c.Now++;
        c.Tap(c.W.Bar, "options");
        Assert.That((c.W.Popup.Hidden, c.W.Quests.SettingsOpen), Is.EqualTo((false, true)));
        c.W.Back();
        c.W.Settle();
        Assert.That(c.W.Quests.SettingsOpen, Is.False);
    }

    /// <summary>A quest chosen while the list still glides is not left behind.</summary>
    [Test]
    public void AGlidingListStopsAtTheChosenQuest()
    {
        var c = new Win(quests: 300);
        var scroll = c.W.List.List.Scroll;
        scroll.MoveTo(scroll.Max);
        c.W.Advance(0.016);
        c.W.Settle();
        Assert.That(scroll.Running, Is.True);
        var row = c.W.List.List.Parts.First(p => p.Name.StartsWith("quest ") && p.Box.Y > scroll.Offset + c.W.List.List.View.H / 2);
        c.W.Quests.SelectRow(int.Parse(row.Name[6..]));
        for (int i = 0; i < 200; i++) c.W.Advance(0.016);
        int at = row.Box.Y - scroll.Offset;
        Assert.That(at >= 0 && at + row.Box.H <= c.W.List.List.View.H, $"the row is at {at}");
    }

    /// <summary>A list that is swiped on makes the rows it lacks and keeps the ones it has.</summary>
    [Test]
    public void ASwipedListKeepsItsRows()
    {
        var c = new Win(quests: 900);
        var l = c.W.List.List;
        int steps = 0, made = 0;
        var had = l.Parts.ToHashSet();
        int before = had.Count;
        for (int y = 0; y < 60 * c.W.M.Foot; y += c.W.M.Foot / 2, steps++)
        {
            l.Scroll.Jump(y);
            c.W.Advance(0.016);
            c.W.Settle();
            made += l.Parts.Count(p => had.Add(p));
            Assert.That(l.Parts.Select(p => p.Name).Distinct().Count(), Is.EqualTo(l.Parts.Count), "no row twice");
            Assert.That(l.Parts.Select(p => p.Box.Y), Is.Ordered);
        }
        // two parts a row, sixty rows on
        Assert.That(made, Is.LessThan(2 * 60 + before));
    }

    /// <summary>A name that is too long for one line of the quest's head has two, never print too small to read; a short one leaves the
    /// kind and the state their own lines.</summary>
    [TestCase("A short name", 1)]
    [TestCase("[Repeatable] Party with the couple and beat them", 2)]
    [TestCase("[Repeatable] Party with the couple and attack all of the monsters together before the sun goes down on the hill", 2)]
    [TestCase("\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341\u4e00\u4e8c\u4e09\u56db\u4e94\u516d", 2)]
    public void ALongNameHasTwoLines(string name, int lines)
    {
        var c = new Win();
        var d = Detail(7);
        d.Set("title", name);
        c.W.Quests.SetDetail(d);
        c.W.Settle();
        var head = Enumerable.Range(0, 3).Select(i => c.W.Detail.Find("head " + i)).ToArray();
        Assert.That(head, Has.None.Null);
        string shown = string.Concat(head.Take(lines).SelectMany(p => p.Texts).Select(t => t.Text));
        Assert.Multiple(() =>
        {
            if (name.Length < 60) Assert.That(shown.Replace(" ", ""), Is.EqualTo(name.Replace(" ", ""))); else Assert.That(shown, Does.EndWith("\u2026"));
            foreach (var t in head.SelectMany(p => p.Texts)) Assert.That(t.Size, Is.GreaterThanOrEqualTo(c.W.M.Small), t.Text);
            foreach (var p in head) Assert.That(c.W.Detail.Box.Has(p.Box), p.Name);
            Assert.That(head[0].Box.Bottom <= head[1].Box.Y && head[1].Box.Bottom <= head[2].Box.Y);
            Assert.That(head[2].Texts, Has.Count.EqualTo(lines), "the state has its own colour");
        });
    }

    /// <summary>A row's name gets smaller down to the small text size, then it is cut.</summary>
    [Test]
    public void ALongRowNameStaysReadable()
    {
        var c = new Win();
        var long1 = Quest(3);
        long1.Label = string.Join(' ', Enumerable.Repeat("words", 40));
        c.W.Quests.SetList(new QuestLogNode { Type = QuestLogTree.TypeOpen, Nodes = new() { Chapter(1, true, long1) } });
        c.W.Settle();
        var row = c.W.List.Find("quest 3");
        Assert.That(row.Texts[0].Size, Is.EqualTo(c.W.M.Small));
        Assert.That(row.Texts[0].Text, Does.EndWith("\u2026"));
    }

    /// <summary>Every part lies in its area, whatever the screen is; the rows of a chapter's quests are as wide as the chapter.</summary>
    [TestCase(3120, 1440, 512, 145)]
    [TestCase(2560, 1600, 276, 0)]
    [TestCase(1280, 720, 220, 40)]
    public void ThePartsStayInTheirAreas(int width, int height, int dpi, int side)
    {
        var c = new Win(screen: new PhoneScreen(width, height, dpi, Left: side));
        c.W.Quests.SetDetail(Detail(7, goals: 3, items: 9, buttons: new[] { "gotoNpc", "giveup" }));
        c.W.Settle();
        Assert.Multiple(() =>
        {
            foreach (var a in c.W.Areas.Where(a => !a.Hidden && a != c.W.Frame))
            {
                foreach (var p in a.Parts) Assert.That(a.Box.Has(p.Box), $"{a.Name} / {p.Name}: {p.Box} in {a.Box}");
                if (a.List == null) continue;
                foreach (var p in a.List.Parts) Assert.That(p.Box.X >= 0 && p.Box.Right <= a.List.View.W, $"{a.Name} / {p.Name}: {p.Box} in {a.List.View}");
            }
            var button = c.W.List.Find("track 3");
            Assert.That(button.Box.Right, Is.EqualTo(c.W.List.Find("chapter 1").Box.Right));
            Assert.That(button.Box.X - c.W.List.Find("quest 3").Box.Right, Is.EqualTo(c.W.M.Gap));
            var (tracked, options, search) = (c.W.Bar.Find("tracked").Box, c.W.Bar.Find("options").Box, c.W.Bar.Find("open search").Box);
            Assert.That((tracked.X, options.X - tracked.Right, search.X - options.Right, search.Right), Is.EqualTo((c.W.List.Box.X, c.W.M.Gap, c.W.M.Gap, c.W.List.Box.Right)), "the title bar's halves are over the list");
        });
    }
}
