using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// The npc talk's phone window: a tap has to send what the original window sends for the same page.
public partial class TalkWindowTests
{
    static readonly PhoneScreen Phone = new(3120, 1440, 512, Left: 145), Tablet = new(2560, 1600, 320);

    static (TalkPhoneWindow Window, PhoneKit Kit) NewPhone(PhoneScreen? screen = null, double text = 1)
    {
        var kit = new PhoneKit(new PhoneMetrics(screen ?? Phone, TalkPhoneWindow.ReferenceWidth, text), new PhonePartsTests.Letters());
        return (new TalkPhoneWindow(kit), kit);
    }

    /// <summary>The phone window over a controller, a stage unit a pixel, so that a finger goes the way it goes in the game.</summary>
    static (Talk Talk, TalkPhoneWindow Window) OpenPhone(TalkCinematicController.TalkContent page, int buttons, Action<TalkCinematicController> setup, PhoneScreen? screen = null, double text = 1,
        Func<IReadOnlyList<string>> pick = null)
    {
        var t = new Talk { C = TalkCinematicTests.NewController(page, buttons, pick) };
        var s = screen ?? Phone;
        Listen(t.C, t.Log);
        t.C.UgcSignRandom = () => 1;
        setup(t.C);
        (t.C.ClientWidth, t.C.ClientHeight, t.C.MovieScale) = (s.Width, s.Height, 1);
        var (window, _) = NewPhone(screen, text);
        var host = new TalkPhoneHost(t.C, window);
        t.Player = host.Player;
        t.Host = TalkCinematicTests.NewHost(t.Player, t.C);
        (t.Player.StageW, t.Player.StageH) = (s.Width, s.Height);
        Assert.That(t.Host.Load(), Is.True);
        host.Place(0, 0, 1);
        double now = 0;
        window.Clock = () => now;
        t.Tick = () => { now += 1 / 60.0; host.Advance(1 / 60.0); };
        for (int i = 0; i < 60 && !t.C.IsLoaded; i++) t.Run(1);
        window.Settle();
        return (t, window);
    }

    static void Tap(Talk t, TalkPhoneWindow w, string name)
    {
        w.Settle();
        foreach (var a in w.Areas)
        {
            if (a.Hidden || a.Find(name) is not { } p) continue;
            double x = p.Box.X + p.Box.W / 2.0, y = p.Box.Y + p.Box.H / 2.0;
            if (a.List != null && a.List.Parts.Contains(p))
            {
                a.List.Show(p);
                (x, y) = (x + a.List.View.X, y + a.List.View.Y - a.List.Scroll.Offset);
            }
            t.Player.MouseMove(x, y);
            t.Player.MouseButton(true);
            t.Run(1);
            t.Player.MouseButton(false);
            t.Run(1);
            return;
        }
        t.Log.Add("no " + name);
    }

    /// <summary>Frames after which a tap is one of its own. A sooner one belongs to the tap before it, where the original would act twice.</summary>
    const int Later = 24;

    /// <summary>A tap beside what the player does in the original for the same answer.</summary>
    static readonly (string Name, Action<Talk> Original, Action<Talk, TalkPhoneWindow> Phone)[] Taps =
    {
        ("the yellow button", t => t.Click(1380, 1170), (t, w) => Tap(t, w, "next")),
        ("the yellow button twice", t => { t.Click(1380, 1170); t.Run(Later); t.Click(1380, 1170); }, (t, w) => { Tap(t, w, "next"); t.Run(Later); Tap(t, w, "next"); }),
        ("the grey button", t => t.Click(1200, 1170), (t, w) => Tap(t, w, "end")),
        ("the next key", t => t.C.Key(TalkCinematicController.TalkKey.Next), (t, _) => t.C.Key(TalkCinematicController.TalkKey.Next)),
        ("the end key", t => t.C.Key(TalkCinematicController.TalkKey.End), (t, _) => t.C.Key(TalkCinematicController.TalkKey.End)),
        ("the second number key", t => t.C.ChoiceKey(2), (t, _) => t.C.ChoiceKey(2)),
        ("down and next", t => { t.C.Key(TalkCinematicController.TalkKey.Down); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); },
            (t, _) => { t.C.Key(TalkCinematicController.TalkKey.Down); t.Run(1); t.C.Key(TalkCinematicController.TalkKey.Next); }),
        ("the second card", t => t.Click(900, ChoiceY(1)), (t, w) => Tap(t, w, "choice 1")),
        ("the second card twice", t => { t.Click(900, ChoiceY(1)); t.Run(Later); t.Click(900, ChoiceY(1)); }, (t, w) => { Tap(t, w, "choice 1"); t.Run(Later); Tap(t, w, "choice 1"); }),
    };

    [Test]
    [GameData]
    public void EveryTapOnThePhoneSendsWhatTheOriginalSends([ValueSource(nameof(Kinds))] int kind)
    {
        var wrong = new List<string>();
        int sent = 0;
        foreach (var (name, original, phone) in Taps)
        {
            // a tap on a card is what a click is with the one click option
            var movie = Open(false, Page(kind), kind, c => { Setup(c, kind); c.SingleClickChoices = () => true; });
            movie.Run(90);
            var (t, w) = OpenPhone(Page(kind), kind, c => Setup(c, kind));
            t.Run(90);
            // a button the page does not have is no input in either window; on a page of choices the cards are the buttons
            string part = name.StartsWith("the yellow") ? "next" : name.StartsWith("the grey") ? "end" : name.StartsWith("the second card") ? "choice 1" : null;
            bool there = part == null || w.Areas.Any(a => !a.Hidden && a.Find(part) != null);
            bool wanted = part == null || (part == "choice 1" ? w.ChoiceCount > 0 : w.ChoiceCount == 0 && (part == "next" ? w.Stage.NextText : w.Stage.EndText) != null);
            if (there != wanted) { wrong.Add($"{name}: there {there}, wanted {wanted}"); continue; }
            if (!there) continue;
            // the original puts a button that is the only one in the other's place
            if (part == "end" && w.Stage.NextText == null) movie.Click(1380, 1170); else original(movie);
            movie.Run(5);
            phone(t, w);
            t.Run(5);
            sent += t.Log.Count;
            string a1 = string.Join(" ", movie.Log), b1 = string.Join(" ", t.Log);
            if (a1 != b1 || movie.C.Talking != t.C.Talking) wrong.Add($"{name}:\n  original {a1} {movie.C.Talking}\n  phone    {b1} {t.C.Talking}");
        }
        TestContext.WriteLine($"kind {kind}: {sent} sends");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    /// <summary>The cross is the end key; on a page that knows no end it is the page's button, not a cross that does nothing.</summary>
    [Test]
    [GameData]
    public void TheCrossEndsTheTalkAsTheEndKeyDoes([ValueSource(nameof(Kinds))] int kind)
    {
        var movie = Open(false, Page(kind), kind, c => Setup(c, kind));
        movie.Run(90);
        movie.C.Key(kind == 8 ? TalkCinematicController.TalkKey.Next : TalkCinematicController.TalkKey.End);
        var (t, w) = OpenPhone(Page(kind), kind, c => Setup(c, kind));
        Tap(t, w, "close");
        movie.Run(5);
        Assert.That(string.Join(" ", t.Log), Is.EqualTo(string.Join(" ", movie.Log)));
    }

    /// <summary>What the page shows apart from its words comes from the quest's own data; a quest that is not known or gives nothing adds nothing.</summary>
    [Test]
    [GameData]
    public void AQuestPageShowsItsQuestAndWhatItGivesFromTheAcceptOn()
    {
        void Quest(TalkCinematicController c, bool gives)
        {
            Setup(c, 6);
            c.QuestOf = q => new("A Quest", 55, "");
            c.QuestStateString = q => 0x5d9;
            c.QuestRewardOf = q => gives ? new() { Exp = 38000, Meso = 12400 } : null;
        }
        var (_, accept) = OpenPhone(Page(6), 6, c => Quest(c, true));
        Assert.That((accept.Side.Hidden, accept.Stage.Quest?.Name, accept.Stage.Quest?.State, accept.Stage.Values.Count), Is.EqualTo((false, "A Quest", TalkQuestState.Available, 2)));
        Assert.That(accept.Side.Parts.Select(p => p.Name), Does.Contain("reward").And.Contain("quest 0").And.Contain("amount 1").And.Contain("next"));
        var (_, none) = OpenPhone(Page(6), 6, c => Quest(c, false));
        Assert.That(none.Stage.Reward, Is.Null);
        Assert.That(none.Side.Parts.Select(p => p.Name), Does.Contain("state").And.Not.Contain("reward"));
        var (_, unknown) = OpenPhone(Page(6), 6, c => { Quest(c, false); c.QuestOf = _ => null; });
        Assert.That((unknown.Stage.Quest, unknown.Side.Hidden), Is.EqualTo(((TalkQuest)null, true)));
        // the PC windows show what the original shows: nothing of it at the accept
        var pc = Open(true, Page(6), 6, c => Quest(c, true));
        Assert.That((pc.Window.Quest, pc.Window.Reward), Is.EqualTo(((TalkQuest)null, (TalkPageReward)null)));
    }

    [Test]
    [GameData]
    public void ADoneQuestSaysCompleteAndItsLevel()
    {
        var page = new TalkCinematicController.TalkContent { Script = "What now?" };
        var (_, w) = OpenPhone(page, 5, c =>
        {
            c.Flags = 1 | 2 | 4 | 8;
            c.QuestIds.AddRange(new[] { 5, 6 });
            c.QuestOf = q => new("Quest " + q, 50 + q, "");
            c.QuestStateString = q => q == 5 ? 0x5db : 0x5da;
        });
        var cards = w.Cards.List.Parts;
        Assert.That(cards.Count, Is.EqualTo(w.ChoiceCount).And.GreaterThanOrEqualTo(2));
        string[] texts = cards.Select(c => string.Join("|", c.Texts.Select(t => t.Text))).ToArray();
        TestContext.WriteLine(string.Join("\n", texts));
        Assert.That(texts[0], Does.StartWith("Quest 5|").And.Contain("55").And.Contain("\u00b7"));
        Assert.That(cards[0].Texts[^1].Color, Is.EqualTo(PhoneKit.Good));
        Assert.That(cards[1].Texts[^1].Color, Is.EqualTo(PhoneKit.Quiet));
    }

    /// <summary>The areas and buttons at the size they were designed for, and the buttons in one place from page to page.</summary>
    [Test]
    public void ThePagesStandWhereTheDesignHasThem()
    {
        var (w, _) = NewPhone();
        static TalkPage Of(string button, params TalkChoice[] choices) => new() { Npc = "Npc", Script = "One", Button = button, Choices = choices.Length > 0 ? choices : null, Count = 3 };
        // the design's picture is four pixels narrower than the screen between its safe edges
        void Near(PhoneRect at, int x, int y, int width, int height) =>
            Assert.That(Math.Max(Math.Max(Math.Abs(at.X - x), Math.Abs(at.Y - y)), Math.Max(Math.Abs(at.W - width), Math.Abs(at.H - height))), Is.LessThanOrEqualTo(4), $"{at}, designed {x} {y} {width} {height}");
        PhonePart Part(PhoneArea a, string part) { w.Settle(); return a.Find(part); }

        w.SetPage(Of("Next\nSpace|Close\nESC"));
        Assert.That((w.Side.Hidden, w.Cards.Hidden), Is.EqualTo((true, true)));
        Near(w.Words.Box, 145, 971, 2826, 450);
        var (next, end) = (Part(w.Words, "next").Box, Part(w.Words, "end").Box);
        Near(next, 1881, 1251, 529, 154);
        Near(end, 2426, 1251, 529, 154);
        Near(w.Bar.Find("close").Box, 2723, 791, 248, 144);
        int width = w.Words.List.View.W;

        w.SetPage(Of("Close\nESC"));
        var only = Part(w.Words, "end");
        Assert.That((only.Box.X, only.Box.Right, only.Look, w.Words.Find("next")), Is.EqualTo((next.X, end.Right, PhoneLook.Yellow, (PhonePart)null)));

        var quest = Of("Accept\nSpace|Decline\nESC");
        quest.Quest = new TalkQuest("Quest", TalkQuestState.Available, "Available/Lv. 5");
        w.SetPage(quest);
        Assert.That((Part(w.Side, "next").Box, Part(w.Side, "end").Box, w.Words.List.View.W), Is.EqualTo((next, end, width)), "the thumb does not move from page to page");
        Near(w.Words.Box, 145, 971, 1704, 450);
        Near(w.Side.Box, 1865, 971, 1106, 450);

        w.SetPage(Of("Next\nSpace|Close\nESC", new TalkChoice("", "A"), new("", "B"), new("", "C"), new("", "D"), new("", "E")));
        w.Settle();
        Near(w.Words.Box, 145, 971, 904, 450);
        Near(w.Cards.Box, 1065, 971, 1906, 450);
        var cards = w.Cards.List.Parts;
        Assert.That((cards[1].Box.Right, cards[1].Box.Y, cards[2].Box.Y, cards[0].Box.H), Is.EqualTo((w.Cards.List.View.W, 0, 217, 201)));
        Assert.That((w.Words.Find("next"), w.Cards.List.Scroll.Max), Is.EqualTo(((PhonePart)null, 217)));
    }

    /// <summary>A word wider than its card makes the text smaller; it is not broken while a smaller size holds it.</summary>
    [Test]
    public void ALongWordStaysWholeOnItsCard()
    {
        var (w, kit) = NewPhone();
        string word = new('n', 36);
        w.SetPage(new() { Script = "One", Button = "Next", Choices = new TalkChoice[] { new("", "A " + word), new("", "Short") } });
        w.Settle();
        var texts = w.Cards.List.Parts[0].Texts;
        Assert.That(texts.Select(t => t.Text.Trim()), Is.EqualTo(new[] { "A", word }));
        Assert.That(kit.Advance(word, w.Cards.List.Parts[1].Texts[0].Size), Is.GreaterThan(kit.Advance(word, texts[1].Size)), "the word is not too wide for the usual size: the test tests nothing");
    }

    /// <summary>Two long amounts in one column leave the short ones beside them their room; a name's own line break is a space.</summary>
    [Test]
    public void TheAmountsStandInColumnsAsWideAsTheyNeed()
    {
        var (w, kit) = NewPhone();
        var reward = new TalkPageReward { Title = "Quest Reward" };
        foreach (var (gain, amount) in new[] { (TalkGain.Exp, "123,456,789"), (TalkGain.Meso, "9,876,543"), (TalkGain.Karma, "3"), (TalkGain.Lu, "4"), (TalkGain.GuildExp, "1,200") }) reward.Gain(gain, amount);
        w.SetPage(new() { Script = "One", Button = "Next", Quest = new("A long\nname", TalkQuestState.Complete, "Complete/Lv. 5"), Reward = reward });
        for (int i = 0; i < 200; i++) w.Advance(1 / 60.0);
        w.Settle();
        Assert.That(w.Side.Find("quest 0").Texts[0].Text, Is.EqualTo("A long name"));
        var amounts = Enumerable.Range(0, 5).Select(i => w.Side.Find("amount " + i)).ToList();
        var starts = amounts.Select((a, i) => w.Side.Find("sign " + i)?.Box.X ?? a.Box.X).Distinct().OrderBy(x => x).ToList();
        Assert.That(starts, Has.Count.GreaterThan(1));
        for (int c = 0; c < starts.Count - 1; c++)
        {
            int end = amounts.Where((a, i) => (w.Side.Find("sign " + i)?.Box.X ?? a.Box.X) == starts[c]).Max(a => a.Box.Right);
            Assert.That(starts[c + 1] - end, Is.InRange(2 * kit.M.Gap - 2, 2 * kit.M.Gap + 2), "column " + c);
        }
        Assert.That(amounts.Max(a => a.Box.Right), Is.LessThanOrEqualTo(w.Side.Box.Right - 2 * kit.M.Gap));
    }

    /// <summary>Words in several colours keep the space between them.</summary>
    [Test]
    public void ASpaceBesideAColouredWordStays()
    {
        var (w, kit) = NewPhone();
        w.SetPage(new() { Script = "a <font color='#ff8000'>red</font> one", Button = "Next" });
        for (int i = 0; i < 200; i++) w.Advance(1 / 60.0);
        w.Settle();
        var texts = w.Words.List.Parts[0].Texts;
        Assert.That(texts.Select(t => t.Text.Trim()), Is.EqualTo(new[] { "a", "red", "one" }));
        for (int i = 1; i < texts.Count; i++)
        {
            double end = texts[i - 1].X + kit.Width(texts[i - 1].Text.TrimEnd(), texts[i - 1].Size), letter = kit.Advance("n", texts[i].Size);
            Assert.That(texts[i].X - end, Is.InRange(letter * 0.9, letter * 1.3), texts[i].Text);
        }
    }

    /// <summary>Beside five items a small phone has no room for the amounts: they stand over the items, large enough to read.</summary>
    [Test]
    public void TheAmountsAreReadableBesideManyItems()
    {
        var (w, kit) = NewPhone(new(1280, 720, 267));
        var reward = new TalkPageReward { Title = "Quest Reward" };
        for (int i = 0; i < 5; i++) reward.Items.Add("item" + i);
        reward.Gain(TalkGain.Exp, "5,438,652 Experience");
        reward.Gain(TalkGain.Meso, "6,400");
        w.SetPage(new() { Script = "One", Button = "Next", Quest = new("A name", TalkQuestState.Complete, "Complete/Lv. 5"), Reward = reward });
        for (int i = 0; i < 200; i++) w.Advance(1 / 60.0);
        w.Settle();
        int items = w.Side.Find("item 0").Box.Y, name = w.Side.Find("quest 0").Box.Bottom;
        for (int i = 0; i < 2; i++)
        {
            var amount = w.Side.Find("amount " + i);
            Assert.That(amount.LabelSize, Is.GreaterThanOrEqualTo(kit.M.Least), "amount " + i);
            Assert.That(amount.Box.Right, Is.LessThanOrEqualTo(w.Side.Box.Right - 2 * kit.M.Gap));
            Assert.That((amount.Box.Y > name, amount.Box.Bottom < items), Is.EqualTo((true, true)), "between the name and the items");
        }
    }

    /// <summary>Where finger-sized items leave little room over them, a long name takes that room and no more.</summary>
    [TestCase(1280, 720, 267, 0)]
    [TestCase(1280, 720, 267, 5)]
    [TestCase(2400, 1080, 440, 0)]
    [TestCase(2400, 1080, 440, 5)]
    [TestCase(2400, 1080, 393, 5)]
    [TestCase(3120, 1440, 512, 5)]
    public void ALongNameStaysBetweenTheEdgeAndTheItems(int width, int height, int dpi, int items)
    {
        var (w, kit) = NewPhone(new(width, height, dpi, Left: width > 1280 ? 80 : 0, Right: width > 1280 ? 80 : 0));
        foreach (string name in new[] { "The Light on the Rocks", "Mushroom Researcher Rolling Rolling and the Girl", "The Guardian of the Forgotten Sanctuary and the Three Lost Letters of the Queen" })
        {
            var reward = new TalkPageReward { Title = "Quest Reward" };
            for (int i = 0; i < Math.Max(1, items); i++) reward.Items.Add("item" + i);
            reward.Gain(TalkGain.Exp, "5,438,652 Experience");
            reward.Gain(TalkGain.Meso, "6,400");
            w.SetPage(new() { Script = "One", Button = "Next", Quest = new(name, TalkQuestState.Complete, "Complete/Lv. 5"), Reward = reward });
            for (int i = 0; i < 200; i++) w.Advance(1 / 60.0);
            w.Settle();
            int under = w.Side.Find("item 0").Box.Y;
            var amounts = w.Side.Parts.Where(static p => p.Name.StartsWith("amount ")).ToArray();
            var lines = w.Side.Parts.Where(static p => p.Name.StartsWith("quest ")).ToArray();
            Assert.That(string.Join(' ', lines.Select(static p => p.Label)), Is.EqualTo(name), "no word is cut");
            Assert.That(lines[0].Box.Y, Is.GreaterThanOrEqualTo(w.Inside.Y), name);
            foreach (var l in lines) Assert.That((l.LabelSize >= kit.M.Least, l.Box.Bottom <= under - kit.M.Rim), Is.EqualTo((true, true)), name);
            foreach (var a in amounts)
            {
                Assert.That(a.LabelSize, Is.GreaterThanOrEqualTo(kit.M.Least), name + ": " + a.Name);
                if (a.Box.Y < under) Assert.That((a.Box.Y > lines[^1].Box.Bottom, a.Box.Bottom < under), Is.EqualTo((true, true)), name + ": " + a.Name);
            }
        }
    }

    /// <summary>A finger that lies on a button when the page changes does not press the new page's button.</summary>
    [Test]
    public void APageThatComesUnderTheFingerIsNotAnswered()
    {
        var (w, _) = NewPhone();
        var sent = new List<string>();
        w.Stage.Report = (what, _) => sent.Add(what);
        w.SetPage(new() { Script = "One", Button = "Next\nSpace|Close\nESC" });
        sent.Clear();
        w.MouseDown(2000, 1300);
        w.SetPage(new() { Script = "Two", Button = "Accept\nSpace|Decline\nESC" });
        w.MouseUp(2000, 1300, false);
        Assert.That(sent, Has.None.EqualTo("onNext"));
        w.MouseDown(2000, 1300);
        w.MouseUp(2000, 1300, false);
        Assert.That(sent, Has.One.EqualTo("onNext"));
    }

    /// <summary>Quick taps go through the pages as quickly, but one too many does not answer the page that asks.</summary>
    [Test]
    public void QuickTapsTurnThePagesAndAnswerNone()
    {
        var (w, _) = NewPhone();
        const int pages = 3;
        int at = 0, answered = 0;
        double now = 0;
        w.Clock = () => now;
        void Show() => w.SetPage(new() { Script = "Page " + at, Button = at < pages - 1 ? "Next\nSpace|Close\nESC" : "Accept\nSpace|Decline\nESC", At = at, Count = pages, Turns = at < pages - 1 });
        w.Stage.Report = (what, _) => { if (what != "onNext") return; if (at < pages - 1) { at++; Show(); } else answered++; };
        Show();
        void Quick() { w.MouseDown(2000, 1300); w.MouseUp(2000, 1300, false); w.Advance(0.1); now += 0.1; }
        for (int i = 1; i < pages; i++) { Quick(); Assert.That(at, Is.EqualTo(i), "a quick tap turns the page"); }
        Quick();
        Assert.That(answered, Is.Zero, "the tap too many does not answer");
        now += 1;
        Quick();
        Assert.That(answered, Is.EqualTo(1), "a later tap answers");
    }

    /// <summary>A title without a picture keeps two gaps from the bar's edge on every screen, also where the sizes round down.</summary>
    [TestCase(3120, 1440, 512), TestCase(2560, 1600, 276), TestCase(1280, 720, 210)]
    public void TheTitleKeepsItsDistance(int width, int height, int dpi)
    {
        var (w, _) = NewPhone(new PhoneScreen(width, height, dpi, Left: 60));
        w.SetPage(new() { Npc = "Harbour Master", Script = "One", Button = "Next" });
        w.Settle();
        var bar = w.Areas.First(a => a.Find("title") != null);
        Assert.That(bar.Find("title").Texts[0].X - bar.Box.X, Is.GreaterThanOrEqualTo(2 * w.M.Gap));
    }

    /// <summary>A quest's name is never cut: the longest of the data stand on three lines, clear of the items under them.</summary>
    [Test]
    public void TheLongestQuestNamesStandOnThreeLines()
    {
        const string name = "Defeat monsters in Phantoma Cyborg Center or elsewhere by slamming down trucks or by picking up and throwing phone booths";
        var (w, _) = NewPhone();
        w.SetPage(new() { Script = "One", Button = "Accept\nSpace|Decline\nESC", Quest = new(name, TalkQuestState.Available, ""), Reward = new() { Title = "Reward", Items = { "item" } } });
        w.Settle();
        var lines = w.Side.Parts.Where(p => p.Name.StartsWith("quest ")).ToList();
        Assert.That(string.Join(' ', lines.Select(p => p.Label)), Is.EqualTo(name));
        Assert.That((lines.Count, lines[0].LabelSize), Is.EqualTo((3, w.M.Least)));
        Assert.That(lines[0].Box.Y, Is.GreaterThan(w.Side.Box.Y));
        Assert.That(lines[^1].Box.Bottom, Is.LessThan(w.Side.Parts.First(p => p.Row == "items").Box.Y));
    }

    /// <summary>Only a page that does nothing but turn takes the second of two quick taps. An accept can stand on any page of a script,
    /// and what it, a boat ride or the roulette starts is not to be started unread.</summary>
    [Test]
    [GameData]
    public void OnlyAPageThatTurnsTakesQuickTaps([ValueSource(nameof(Kinds))] int kind)
    {
        var page = Page(kind);
        (page.Page, page.Pages) = (1, 3);
        var (_, w) = OpenPhone(page, kind, c => Setup(c, kind));
        w.Settle();
        var next = w.Areas.Select(a => a.Find("next")).FirstOrDefault(p => p != null);
        Assert.That(next?.Again ?? false, Is.EqualTo(kind == 4));
    }

    /// <summary>The time until the controller hears of a reward that stands already draws nothing, and then nobody counts any more.</summary>
    [Test]
    public void AStandingRewardWaitsWithoutBeingDrawn()
    {
        var (w, _) = NewPhone();
        var told = new List<int>();
        int frame = 0, asked = 0;
        w.Stage.Report = (what, _) => { if (what == "onTalkComplete") told.Add(frame); };
        var reward = new TalkPageReward { Title = "Reward" };
        reward.Gain(TalkGain.Meso, "12");
        w.SetPage(new() { Script = "One", Button = "Next\nSpace", Reward = reward });
        w.Settle();
        foreach (var a in w.Areas) a.Dirty = a.Reframed = false;
        w.Stage.TakeDirty();
        w.Changed = () => asked++;
        for (frame = 1; frame < 100; frame++)
        {
            Assert.That(w.Counting, Is.EqualTo(told.Count == 0), "frame " + frame);
            w.Advance(1 / 60.0);
        }
        Assert.That((told.Count, w.Dirty, asked), Is.EqualTo((1, false, 0)));
        Assert.That(told[0], Is.InRange(58, 59));
    }

    /// <summary>Nothing is laid out or drawn while nothing changes, and a frame then allocates nothing.</summary>
    [Test]
    public void AtRestThePhoneWindowDoesNothing()
    {
        var (w, _) = NewPhone();
        w.SetPage(new() { Script = "One", Button = "Next\nSpace", Left = new("a.dds", true) });
        for (int i = 0; i < 60; i++) w.Advance(1 / 60.0);
        w.Settle();
        foreach (var a in w.Areas) a.Dirty = a.Reframed = false;
        w.Stage.TakeDirty();
        int asked = 0;
        w.Changed = () => asked++;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { w.Advance(1 / 60.0); w.Settle(); }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That((w.Dirty, w.Counting, asked, bytes), Is.EqualTo((false, false, 0, 0L)));
    }

    [TestCase("Next\nSpace", "Next")]
    [TestCase("Next\\nSpace", "Next")]
    [TestCase("Quit:ESC", "Quit")]
    [TestCase("Quit\uff1aESC", "Quit")]
    [TestCase("Decline\nESC", "Decline")]
    [TestCase("Yes: now", "Yes: now")]
    public void AButtonSaysWhatItDoesWithoutItsKey(string text, string label) => Assert.That(TalkPhoneWindow.LabelOf(text), Is.EqualTo(label));
}
