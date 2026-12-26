using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The parts of the windows drawn for fingers: sizes, lists that swipe, and what a tap, a swipe and a long press do.</summary>
public class PhonePartsTests
{
    /// <summary>Letters of 0.6 of the text's size with ink 0.05 inside them, capitals of 0.7, square pictures.</summary>
    public sealed class Letters : IPhoneInk
    {
        public double Cap(int size) => size * 0.7;
        public double Drop(int size) => 0;
        public (double Left, double Right) Ink(string text, int size) => text.Length == 0 ? (0, 0) : ((text.Length - text.TrimStart().Length) * size * 0.6 + size * 0.05, text.Length * size * 0.6 - size * 0.05);
        public double Shape(string icon) => icon == "none" ? 0 : 1;
    }

    public static readonly PhoneScreen Phone = new(3120, 1440, 512, Left: 145);
    const int Width = 2826;

    static PhoneKit Kit(PhoneScreen s, double text = 1) => new(new PhoneMetrics(s, Width, text), new Letters());

    sealed class Window : PhoneWindow
    {
        public readonly PhoneArea Grid, Side;
        public int Taps, Holds, Slots = 60, Chosen = -1;
        public string Why, Key;
        public bool Repeats;
        public int Repeated, Ends;
        public double Now;
        public readonly PhoneSheet Sheet = new();

        public Window(PhoneKit kit, int? top = null, bool dims = true) : base(kit, top, dims)
        {
            Clock = () => Now;
            Grid = AddArea("grid", Inside.X + M.S(1200), M.S(832), list: true);
            Side = AddArea("side", Inside.X, M.S(904), list: true);
            MoneyEdges = Grid.Box;
            CloseEdges = new PhoneRect(Inside.Right - M.S(248), 0, M.S(248), 1);
            SetTitle("Title", "title");
            Sheet.Nothing = true;
            Settle();
        }

        protected override void Build(PhoneArea a)
        {
            if (a == Side) { BuildSheet(a, Sheet); return; }
            Kit.Slots(a.List, ContentOf(a), 4, M.S(188), Slots, i => "slot " + i, i => { Chosen = i; Taps++; });
            foreach (var p in a.List.Parts) p.Hold = () => Holds++;
            var sort = Kit.Button("sort", FootOf(a), "Sort", () => Taps++, why: Why);
            sort.Key = Key;
            if (Repeats) (sort.Repeat, sort.RepeatEnd) = (() => Repeated++, () => Ends++);
            a.Parts.Add(sort);
        }

        /// <summary>A tap on its own, and one at once after the last.</summary>
        public void Tap(double x, double y) { Now += 1; Quick(x, y); }
        public void Quick(double x, double y) { MouseDown(x, y); MouseUp(x, y, false); }
        public void Quick(PhonePart p) => Quick(p.Box.X + p.Box.W / 2.0, p.Box.Y + p.Box.H / 2.0);
        public void Tap(PhonePart p, PhoneArea a = null)
        {
            var b = p.Box;
            if (a != null) b = b.Moved(a.List.View.X, a.List.View.Y - a.List.Scroll.Offset);
            Tap(b.X + b.W / 2.0, b.Y + b.H / 2.0);
        }
        public PhonePart Slot(int i) => Grid.Find("slot " + i);
        public void Rest1() => Rest();
        public void Menu(params PhoneKit.Cell[] cells) => ShowMenu("menu", Grid, cells);
        public void Number(PhoneNumberAsk ask) => AskNumber(ask);
        public void Question(PhoneQuestion q) => AskQuestion(q);
        public void Place(Func<PhoneArea, PhonePart, bool> can, Action<PhoneArea, PhonePart> put) => StartPlacing(null, can, put);
        public void Run(double seconds) { for (double t = 0; t < seconds; t += 0.01) { Now += 0.01; Advance(0.01); } }
    }

    static Window Open(PhoneScreen? s = null, double text = 1) => new(Kit(s ?? Phone, text));

    [Test]
    public void SizesAreTheReferenceOnThePhoneItWasDrawnFor()
    {
        var w = Open();
        var m = w.M;
        Assert.Multiple(() =>
        {
            Assert.That(m.K, Is.EqualTo(1));
            Assert.That((m.SafeLeft, m.SafeRight), Is.EqualTo((145, 2975)));
            Assert.That((m.Gap, m.Button, m.Foot, m.Tap), Is.EqualTo((16, 144, 154, 142)));
            Assert.That(w.Window, Is.EqualTo(new PhoneRect(125, 4, 2870, 1433)));
            Assert.That(w.TitleBar, Is.EqualTo(new PhoneRect(129, 19, 2862, 176)));
            Assert.That((w.Inside.Y, w.Inside.H), Is.EqualTo((215, 1206)));
            Assert.That((w.ContentTop, w.ContentHeight, w.FootTop), Is.EqualTo((231, 1004, 1251)));
        });
    }

    [Test]
    public void AWindowMayLeaveTheUpperPartOfTheScreenFree()
    {
        var w = new Window(Kit(Phone), top: 720, dims: false);
        var whole = new PhoneRect(0, 0, 3120, 1440);
        int changes = 0;
        w.TouchedChanged = () => changes++;
        Assert.Multiple(() =>
        {
            Assert.That(w.Window, Is.EqualTo(new PhoneRect(125, 720, 2870, 717)));
            Assert.That(w.TitleBar.Y, Is.EqualTo(735));
            Assert.That(w.Inside.Bottom, Is.EqualTo(Open().Inside.Bottom));
            Assert.That(w.Frame.Find("behind"), Is.Null);
            Assert.That(w.Touched, Is.EqualTo(w.Window));
            Assert.That(Open().Frame.Find("behind"), Is.Not.Null);
            Assert.That(Open().Touched, Is.EqualTo(whole));
        });
        w.Menu(new PhoneKit.Cell("one", "One", () => { }));
        Assert.That((w.Touched, changes), Is.EqualTo((whole, 1)));   // a tap beside the menu closes it
        w.ClosePopup();
        Assert.That((w.Touched, changes), Is.EqualTo((w.Window, 2)));
        Assert.That(new Window(Kit(Phone), top: -50).Window, Is.EqualTo(Open().Window));   // never above the safe edge
    }

    [TestCase(2560, 1600, 276), TestCase(1280, 720, 210), TestCase(2400, 1080, 400), TestCase(1920, 1080, 96)]
    public void TheWindowFitsEveryScreenAndKeepsItsProportions(int width, int height, double dpi)
    {
        var m = new PhoneMetrics(new PhoneScreen(width, height, dpi), Width);
        Assert.Multiple(() =>
        {
            Assert.That(m.SafeRight - m.SafeLeft, Is.GreaterThanOrEqualTo((int)(Width * m.K) - 1));
            Assert.That(m.K * PhoneMetrics.ReferenceHeight, Is.LessThanOrEqualTo(height + 0.01));
            Assert.That(m.SafeLeft, Is.EqualTo(width - m.SafeRight));
        });
    }

    static readonly PhoneScreen[] FingerScreens = { new(1280, 720, 267), new(2400, 1080, 440), new(2340, 1080, 480, Left: 90), Phone };

    /// <summary>A screen less than 60 mm high has no room for the seven rows of the number pad at 7 mm each: 6.5 mm there.</summary>
    static double LeastFor(PhoneMetrics m) => m.Screen.Height / m.Screen.Dpi * 25.4 < 60 ? m.Tap * 6.5 / PhoneMetrics.TapMm : m.Tap;

    static void AFingerHits(PhoneMetrics m, IEnumerable<PhonePart> parts, string where)
    {
        foreach (var p in parts.Where(p => p.Tap != null || p.Slide != null))
            Assert.That(Math.Min(p.Box.W, p.Box.H), Is.GreaterThanOrEqualTo(LeastFor(m)), $"{where}: {p.Name} {p.Box}");
    }

    /// <summary>The scale follows the pixels, and a small screen's are close together: what is tapped does not shrink below a finger.</summary>
    [TestCaseSource(nameof(FingerScreens))]
    public void AFingerHitsEveryPartOnASmallScreenToo(PhoneScreen s)
    {
        var w = new Window(Kit(s));
        void Check(string where)
        {
            w.Settle();
            foreach (var a in w.Areas.Where(a => !a.Hidden)) AFingerHits(w.M, a.Parts.Concat(a.List?.Parts ?? new()), where + ", " + a.Name);
            Assert.That(w.Popup.Hidden || new PhoneRect(0, w.TitleBar.Y, s.Width, w.Inside.Bottom - w.TitleBar.Y).Has(w.Popup.Box), where + ": the popup is on the screen");
            foreach (var p in w.Popup.Parts) Assert.That(w.Popup.Hidden || w.Popup.Box.Has(p.Box), $"{where}: {p.Name} is in the popup");
        }
        Assert.Multiple(() =>
        {
            Assert.That(Math.Min(w.M.Button, w.M.Foot), Is.GreaterThanOrEqualTo(w.M.Tap));
            Check("window");
            w.Menu(new PhoneKit.Cell("one", "One", () => { }), new PhoneKit.Cell("two", "Two", () => { }));
            Check("menu");
            w.ClosePopup();
            w.Number(new PhoneNumberAsk("How many?", 1, 99, 1, "Yes", "No", _ => { }));
            Check("number");
            w.ClosePopup();
            w.Question(new PhoneQuestion("Sure?", "Really?", "Yes", "No", () => { }));
            Check("question");
        });
    }

    [TestCaseSource(nameof(FingerScreens))]
    public void AFingerHitsEveryPartOfTheSmallWindows(PhoneScreen s)
    {
        var pins = new PinsViewTests.Host();
        for (int i = 0; i < 12; i++) pins.AddHere("Pin " + i);
        Assert.Multiple(() =>
        {
            foreach (SmallWindow v in new SmallWindow[] { new PinsView(pins), new ProfilesView(ProfilesViewTests.With(8)), new NewsView(Ms2.Ui.Launch.WhatsNew.All, false) })
            {
                var kit = new PhoneKit(new PhoneMetrics(s, v.ReferenceWidth), new Letters());
                v.Lay(kit);
                AFingerHits(kit.M, v.Parts, v.GetType().Name);
                Assert.That(v.Box.H, Is.LessThanOrEqualTo(s.Height), v.GetType().Name);
                foreach (var p in v.Parts) Assert.That(v.Box.Has(p.Box), $"{v.GetType().Name}: {p.Name} is in the window");
                if (v is not NewsView) PinsViewTests.RowsStandOneGapApart(v, kit.M.Gap);
                if (v.Find("note") is { } note) Assert.That(note.Box.H, Is.GreaterThan(kit.M.Text(48)), v.GetType().Name + "'s last line has room");
            }
        });
    }

    [Test]
    public void AHeldPartRepeatsUntilTheFingerLeavesIt()
    {
        var w = new Window(Kit(Phone)) { Repeats = true };
        w.Mark(w.Grid);
        w.Settle();
        var b = w.Grid.Find("sort").Box;
        double x = b.X + b.W / 2.0, y = b.Y + b.H / 2.0;
        void Down() { w.Now += 1; w.MouseDown(x, y); }
        Down(); w.Run(0.6); w.MouseUp(x, y, false);
        Assert.That((w.Taps, w.Repeated, w.Ends), Is.EqualTo((1, 0, 0)), "let go before it repeats: one tap");
        Down(); w.Run(1.7); w.MouseUp(x, y, false);
        Assert.That(w.Repeated, Is.InRange(17, 21), "0.7 s, then twenty a second");
        Assert.That((w.Taps, w.Ends), Is.EqualTo((1, 1)), "no tap on top");
        int n = w.Repeated;
        Down(); w.Run(0.8); w.MouseMove(x, y - w.M.Swipe * 2);
        int left = w.Repeated;
        Assert.That((left > n, w.Ends), Is.EqualTo((true, 2)), "the finger slid off");
        w.Run(1); w.MouseMove(x, y); w.Run(1); w.MouseUp(x, y, false);
        Assert.That((w.Repeated, w.Taps, w.Ends), Is.EqualTo((left, 1, 2)), "it does not begin again");
        Down(); w.Run(0.8); w.Lose();
        Assert.That(w.Ends, Is.EqualTo(3), "the finger was taken away");
        n = w.Repeated;
        Down(); w.Run(0.8); w.Why = "none left"; w.Mark(w.Grid); w.Settle();
        left = w.Repeated;
        w.Run(1); w.MouseUp(x, y, false);
        Assert.That((w.Repeated, w.Taps, w.Ends), Is.EqualTo((left, 1, 4)), "it was disabled under the finger");
        Down(); w.Run(2); w.MouseUp(x, y, false);
        Assert.That((w.Repeated, w.Ends), Is.EqualTo((left, 4)), "a disabled one never repeats");
    }

    [Test]
    public void AHeldStepOfTheNumberBoxGoesOn()
    {
        var w = Open();
        long got = -1;
        w.Number(new PhoneNumberAsk("How many", 1, 999, 1, "Yes", "No", v => got = v));
        w.Settle();
        var b = w.Popup.Find("+1").Box;
        double x = b.X + b.W / 2.0, y = b.Y + b.H / 2.0;
        w.Now += 1; w.MouseDown(x, y); w.Run(1.7); w.MouseUp(x, y, false);
        w.Settle();
        w.Tap(w.Popup.Find("yes"));
        Assert.That(got, Is.InRange(18, 22));
    }

    [Test]
    public void AListFollowsTheFingerByThePixel()
    {
        var s = new PhoneScroll();
        s.Size(3000, 1000, 204);
        Assert.That(s.Press(500, 0), Is.False);
        s.Take(460, 0.01);
        Assert.That(s.Offset, Is.EqualTo(0));   // the way that made it a swipe is no jump
        s.Drag(433, 0.02);
        Assert.That(s.Offset, Is.EqualTo(27));
        s.Drag(900, 0.03);
        Assert.That(s.Offset, Is.EqualTo(0));
        s.Drag(-9000, 0.04);
        Assert.That(s.Offset, Is.EqualTo(2000));
    }

    [TestCase(60), TestCase(120), TestCase(30), TestCase(5)]
    public void ASwipeRunsOnAndRestsOnARow(int rate)
    {
        var s = new PhoneScroll();
        s.Size(204 * 40, 1004, 204);
        s.Press(1000, 0);
        for (int i = 1; i <= rate / 5; i++) s.Drag(1000 - 2000.0 * i / rate, (double)i / rate);   // 2000 px/s for 0.2 s
        int let = s.Offset;
        s.Release(0.2);
        Assert.That(s.Running);
        for (int i = 0; i < 3 * rate; i++) s.Advance(1.0 / rate);
        Assert.That(s.Running, Is.False);
        Assert.That(s.Offset % 204, Is.Zero);
        Assert.That(s.Offset - let, Is.InRange(250, 550));   // 2000 px/s glides 400 px, to the nearest row
    }

    [Test]
    public void AFingerThatRestsBeforeItLeavesGivesNoSpeed()
    {
        var s = new PhoneScroll();
        s.Size(204 * 40, 1004, 204);
        s.Press(1000, 0);
        for (int i = 1; i <= 12; i++) s.Drag(1000 - 50 * i, i / 60.0);
        s.Release(1);
        s.Advance(5);
        Assert.That(s.Offset, Is.EqualTo(612));
    }

    /// <summary>A press on a list on its way only stops it; on one that has all but arrived it chooses, and the list still ends on a row.</summary>
    [Test]
    public void AListThatLooksAtRestTakesATap()
    {
        var s = new PhoneScroll();
        s.Size(204 * 10, 204 * 7, 204);
        s.MoveTo(612);
        for (int i = 0; i < 12; i++) s.Advance(1 / 60.0);   // 0.2 s: a third of the way is left
        Assert.That(s.Press(500, 0.2), Is.True);
        s.Release(0.3);
        s.MoveTo(0);
        s.Advance(9);
        s.MoveTo(612);
        for (int i = 0; i < 48; i++) s.Advance(1 / 60.0);   // 0.8 s: 11 of 612 pixels are left
        Assert.That(s.Running);
        Assert.That(s.Press(500, 0.8), Is.False);
        s.Release(0.85);
        s.Advance(9);
        Assert.That(s.Offset, Is.EqualTo(612));
        s.Size(204 * 10, 204 * 7 - 80, 204);   // the end is no whole row: a tap just before it does not send the list back
        s.MoveTo(692);
        for (int i = 0; i < 24; i++) s.Advance(1 / 60.0);
        Assert.That((s.Running, s.Press(500, 1)), Is.EqualTo((true, false)));
        s.Release(1.05);
        s.Advance(9);
        Assert.That(s.Offset, Is.EqualTo(692));
    }

    [Test]
    public void ManyMovesKeepTheSpeedRight()
    {
        var s = new PhoneScroll();
        s.Size(1_000_000, 1000);
        s.Press(0, 0);
        double t = 0;
        for (int i = 1; i <= 40_000; i++) { t += 0.01; s.Drag(-i, t); }   // 100 px/s
        int at = s.Offset;
        s.Release(t);
        for (int i = 0; i < 1000; i++) s.Advance(0.01);
        Assert.That(s.Offset - at, Is.InRange(15, 25));
    }

    [Test]
    public void SwipingAllocatesNothing()
    {
        var w = Open();
        w.MouseDown(1600, 900);
        w.MouseMove(1600, 800); w.MouseMove(1600, 790); w.Advance(0.01);
        // one swipe, its 200 moves cut into 5 parts (the finger goes on from where it was, so a part is not run again)
        long bytes = Alloc.LeastOfParts(5, k => { for (int i = k * 40; i < k * 40 + 40; i++) { w.Now += 0.01; w.MouseMove(1600, 790 - i); w.Advance(0.01); } });
        Assert.That(bytes, Is.Zero);
    }

    [Test]
    public void TheGridMovesInTheMoveItselfAndIsNotLaidOutAgain()
    {
        var w = Open();
        foreach (var a in w.Areas) a.Dirty = false;
        int moved = 0;
        w.ListMoved = a => { Assert.That(a, Is.SameAs(w.Grid)); moved++; };
        w.MouseDown(1600, 900);
        w.MouseMove(1600, 850);
        w.MouseMove(1600, 840);
        Assert.That((moved, w.Grid.List.Scroll.Offset, w.Dirty), Is.EqualTo((2, (int)Math.Round(60 - w.M.Swipe), false)), "all of the way but what made it a swipe");
        w.MouseUp(1600, 840, false);
        Assert.That(w.Taps, Is.Zero);
    }

    [Test]
    public void ATapChoosesWhenTheFingerLeavesNearWhereItCame()
    {
        var w = Open();
        w.MouseDown(1500, 300);
        Assert.That(w.Taps, Is.Zero);
        w.MouseMove(1520, 320);   // less than two millimetres
        w.MouseUp(1520, 320, false);
        Assert.That((w.Taps, w.Chosen), Is.EqualTo((1, 0)));
    }

    [Test]
    public void AButtonClicksWhenItIsUsedAndOnlyThen()
    {
        var w = Open();
        int clicks = 0;
        w.Click = () => clicks++;
        w.Tap(1500, 300);
        Assert.That((w.Taps, clicks), Is.EqualTo((1, 0)), "an item");
        var b = w.Grid.Find("sort").Box;
        w.MouseDown(b.X + 20, b.Y + 20);
        Assert.That(clicks, Is.Zero, "the press may become a swipe");
        w.MouseMove(b.X + 400, b.Y + 20);
        w.MouseUp(b.X + 400, b.Y + 20, false);
        Assert.That(clicks, Is.Zero, "a swipe");
        w.Tap(w.Grid.Find("sort"));
        Assert.That((w.Taps, clicks), Is.EqualTo((2, 1)), "a used button");
        w.Why = "no";
        w.MarkAll(); w.Settle();
        w.Tap(w.Grid.Find("sort"));
        Assert.That((w.Taps, clicks), Is.EqualTo((2, 1)), "a button that cannot be used");
    }

    [Test]
    public void ATapOnAMovingListOnlyStopsIt()
    {
        var w = Open();
        w.Grid.List.Scroll.MoveTo(1000);
        w.Run(0.05);
        w.Tap(1500, 600);
        Assert.That(w.Taps, Is.Zero);
        w.Run(2);
        Assert.That(w.Grid.List.Scroll.Offset % w.Grid.List.Row, Is.Zero);
        w.Tap(1500, 600);
        Assert.That(w.Taps, Is.EqualTo(1));
    }

    /// <summary>What the finger was put down on is what the release acts on: a button that is another thing's by then, one that could not
    /// be used, one that moved away and one that something opened over do nothing.</summary>
    [Test]
    public void AReleaseActsOnlyOnWhatThePressWasOn()
    {
        var w = Open();
        var b = w.Grid.Find("sort").Box;
        double x = b.X + b.W / 2.0, y = b.Y + b.H / 2.0;
        int Release(Action between, double toX = 0)
        {
            int before = w.Taps;
            w.Now += 1;
            w.MouseDown(x, y);
            between();
            w.Mark(w.Grid);
            w.Settle();
            w.MouseUp(x + toX, y, false);
            return w.Taps - before;
        }
        Assert.That(Release(() => { }), Is.EqualTo(1), "only drawn anew");
        Assert.That(Release(() => w.Key = "another item"), Is.Zero, "it is for another item now");
        Assert.That(Release(() => { }), Is.EqualTo(1), "the next tap is for that one");
        w.Why = "no";
        w.Mark(w.Grid); w.Settle();
        Assert.That(Release(() => w.Why = null), Is.Zero, "it could not be used when it was pressed");
        Assert.That(Release(() => { }, b.W), Is.Zero, "the finger left it without a move being told");
        Assert.That(Release(() => w.Question(new("T", "text", "Yes", "No", null))), Is.Zero, "a question opened under the finger");
        Assert.That(w.Popup.Hidden, Is.False);
        Assert.That(Release(() => w.ClosePopup()), Is.Zero, "the question closed under the finger");
    }

    [Test]
    public void AReleaseDoesNotChooseWhatAListMovedUnderTheFinger()
    {
        var w = Open();
        w.MouseDown(1500, 300);
        w.Grid.List.Scroll.Jump(w.Grid.List.Row);
        w.MouseUp(1500, 300, false);
        Assert.That((w.Taps, w.Chosen), Is.EqualTo((0, -1)));
    }

    /// <summary>Two quick taps are one: the second would act on what the first one brought there.</summary>
    [Test]
    public void TheSecondOfTwoQuickTapsActsOnNothing()
    {
        var w = Open();
        var b = w.Grid.Find("sort");
        w.Tap(b);
        w.Quick(b);
        Assert.That(w.Taps, Is.EqualTo(1), "the same button");
        w.Tap(b);
        Assert.That(w.Taps, Is.EqualTo(2), "a second later");
        int hit = 0;
        w.Menu(new PhoneKit.Cell("a", "A", () => hit++));
        w.Settle();
        var a = w.Popup.Find("a");
        w.Tap(a);
        w.Quick(a);
        Assert.That((hit, w.Taps), Is.EqualTo((1, 2)), "what lay under a menu that closed");
        w.Menu(new PhoneKit.Cell("a", "A", () => hit++));
        w.Settle();
        w.Tap(1500, 300);
        w.Quick(1500, 300);
        Assert.That((w.Popup.Hidden, w.Taps), Is.EqualTo((true, 2)), "the list under a menu that was closed beside it");
        w.Tap(1500, 300);
        w.Quick(w.Grid.Find("sort"));
        Assert.That(w.Taps, Is.EqualTo(4), "quick taps at two places both count");
    }

    [Test]
    public void EveryQuickTapOnADigitOrAStepCounts()
    {
        var w = Open();
        w.Number(new("How many", 1, 9999, 1, "OK", "Cancel", _ => { }));
        void Quick(string n) { w.Settle(); w.Quick(w.Popup.Find(n)); }
        for (int i = 0; i < 3; i++) Quick("7");
        w.Settle();
        Assert.That(w.Popup.Find("value").Label, Is.EqualTo("777"));
        Quick("+1"); Quick("+1");
        w.Settle();
        Assert.That(w.Popup.Find("value").Label, Is.EqualTo("779"));
        Quick("back"); Quick("back");
        w.Settle();
        Assert.That(w.Popup.Find("value").Label, Is.EqualTo("7"));
    }

    /// <summary>A reason that is told while a box is open stands beside the box, on the screen.</summary>
    [Test]
    public void ANoteDoesNotLieOverAnOpenBox([Values("menu", "number", "question")] string box, [Values(1, 1.5)] double text)
    {
        foreach (var screen in new[] { Phone, new PhoneScreen(1280, 720, 210, Left: 60), new PhoneScreen(2560, 1600, 276) })
        {
            var w = Open(screen, text);
            if (box == "menu") w.Menu(Enumerable.Range(0, 4).Select(i => new PhoneKit.Cell("c" + i, "C" + i, null)).ToArray());
            else if (box == "number") w.Number(new("How many", 1, 250, 1, "OK", "Cancel", _ => { }));
            else w.Question(new("Title", "A text that is as long as those of the questions are.", "Yes", "No", null));
            w.Say("This cannot be done with an item that is locked, bound or in use.");
            w.Settle();
            Assert.That(w.Note.Box.Meets(w.Popup.Box), Is.False, $"{screen}: {w.Note.Box} over {w.Popup.Box}");
            var safe = new PhoneRect(w.M.SafeLeft, w.M.SafeTop, w.M.SafeRight - w.M.SafeLeft, w.M.SafeBottom - w.M.SafeTop);
            Assert.That(safe.Has(w.Note.Box), $"{screen}: {w.Note.Box} in {safe}");
        }
    }

    [Test]
    public void ADeviceTurnedUpsideDownKeepsItsLayoutAndAnotherEdgeDoesNot()
    {
        var s = Phone;
        Assert.That(new PhoneScreen(s.Width, s.Height, 400, Right: s.Left).Layout, Is.EqualTo(s.Layout));
        Assert.That(new PhoneMetrics(s with { Left = 0, Right = s.Left }, Width).K, Is.EqualTo(new PhoneMetrics(s, Width).K));
        Assert.That((s with { Bottom = 60 }).Layout, Is.Not.EqualTo(s.Layout));
        Assert.That((s with { Left = 0 }).Layout, Is.Not.EqualTo(s.Layout));
    }

    [Test]
    public void AnUnusableButtonSaysWhy()
    {
        var w = Open();
        w.Why = "Not now";
        w.Mark(w.Grid);
        w.Settle();
        w.Tap(w.Grid.Find("sort"));
        w.Settle();
        Assert.That(w.Taps, Is.Zero);
        Assert.That(w.Note.Hidden, Is.False);
        Assert.That(w.Note.Parts[0].Label, Is.EqualTo("Not now"));
        w.Run(3.1);
        Assert.That(w.Note.Hidden);
        Assert.That(w.Counting, Is.False);
    }

    [Test]
    public void ALongPressActsOnceAndIsNoTap()
    {
        var w = Open();
        w.MouseDown(1500, 300);
        w.Run(1);
        w.MouseUp(1500, 300, false);
        Assert.That((w.Holds, w.Taps), Is.EqualTo((1, 0)));
    }

    /// <summary>What draws the window lets no time pass while it rests, so a press has to tell it, on a list as on a button.</summary>
    [Test]
    public void APressWakesAWindowAtRest()
    {
        var w = Open();
        int woken = 0;
        w.Changed += () => woken++;
        w.MouseDown(1500, 300);
        Assert.That((woken > 0, w.Counting), Is.EqualTo((true, true)));
    }

    [Test]
    public void AMenuTakesEveryTapUntilItCloses()
    {
        var w = Open();
        int hit = 0;
        w.Menu(new("a", "A", () => hit = 1), new("b", "B", () => hit = 2, Why: "Never"));
        w.Settle();
        Assert.That(w.Popup.Box.Bottom, Is.EqualTo(w.FootTop - 16));
        w.Tap(1500, 300);
        Assert.That((w.Popup.Hidden, w.Taps), Is.EqualTo((true, 0)));
        w.Menu(new("a", "A", () => hit = 1), new("b", "B", () => hit = 2, Why: "Never"));
        w.Settle();
        w.Tap(w.Popup.Find("b"));
        Assert.That((hit, w.Popup.Hidden), Is.EqualTo((0, false)));
        w.Tap(w.Popup.Find("a"));
        Assert.That((hit, w.Popup.Hidden), Is.EqualTo((1, true)));
    }

    [Test]
    public void ALongMenuSwipes()
    {
        var w = Open();
        var cells = Enumerable.Range(0, 12).Select(i => new PhoneKit.Cell("c" + i, "C" + i, () => { })).ToArray();
        w.Menu(cells);
        w.Settle();
        Assert.That(w.Popup.List.Parts, Has.Count.EqualTo(12));
        Assert.That(w.Popup.List.Scroll.Max, Is.GreaterThan(0));
        Assert.That(w.Inside.Has(w.Popup.Box));
    }

    [Test]
    public void ANumberComesFromStepsDigitsAndTheSlider()
    {
        var w = Open();
        long got = -1;
        void Press(string n) { w.Settle(); w.Tap(w.Popup.Find(n)); }
        void Ask() => w.Number(new("How many", 1, 250, 1, "OK", "Cancel", v => got = v));
        Ask();
        Press("+10"); Press("+1"); Press("+1"); Press("-1");
        w.Settle();
        Assert.That(w.Popup.Find("value").Label, Is.EqualTo("12"));
        Press("4"); Press("2");
        Press("yes");
        Assert.That((got, w.Popup.Hidden), Is.EqualTo((42L, true)));
        Ask();
        Press("9"); Press("9"); Press("9"); Press("yes");
        Assert.That(got, Is.EqualTo(250));
        Ask();
        w.Settle();
        var s = w.Popup.Find("slider").Box;
        w.MouseDown(s.X, s.Y + 10);
        w.MouseMove(s.Right + 40, s.Y + 10);
        w.MouseUp(s.Right + 40, s.Y + 10, false);
        w.Settle();
        Assert.That(w.Popup.Find("value").Label, Is.EqualTo("250"));
        Ask();
        Press("back"); Press("yes");   // nothing typed is below the least
        Assert.That((got, w.Popup.Hidden), Is.EqualTo((250L, false)));
    }

    [Test]
    public void ADangerousAnswerIsNeverUnderTheLastTap([Values] bool danger)
    {
        var w = Open();
        w.Question(new("T", "text", "Yes", "No", null));
        w.Settle();
        var yes = w.Popup.Find("yes").Box;
        w.Tap(w.Popup.Find("yes"));
        int done = 0;
        w.Question(new("T", "text", "Yes", "No", () => done++, danger));
        w.Settle();
        Assert.That(w.Popup.Find("yes").Box == yes, Is.EqualTo(!danger));
        Assert.That(Math.Abs(w.Popup.Find("yes").Box.X - w.Popup.Find("no").Box.X), Is.GreaterThan(yes.W + 100));
        w.Tap(w.Popup.Find("yes"));
        Assert.That(done, Is.EqualTo(1));
    }

    [Test]
    public void APlaceIsChosenByATapAndAnotherTapGivesUp()
    {
        var w = Open();
        int put = -1;
        w.Place((_, p) => p.Slot is 3 or 4, (_, p) => put = p.Slot);
        Assert.That((w.Slot(3).Lit, w.Slot(5).Lit), Is.EqualTo((true, false)));
        w.Mark(w.Grid);   // laid out again, still waiting
        w.Settle();
        Assert.That(w.Slot(3).Lit);
        w.Tap(w.Slot(4), w.Grid);
        Assert.That((put, w.IsPlacing, w.Slot(3).Lit, w.Taps), Is.EqualTo((4, false, false, 0)));
        w.Place((_, p) => p.Slot is 3 or 4, (_, p) => put = p.Slot);
        w.Tap(w.Slot(5), w.Grid);
        Assert.That((put, w.IsPlacing, w.Taps), Is.EqualTo((4, false, 0)));
    }

    [Test]
    public void BackClosesOneThingAfterTheOther()
    {
        var w = Open();
        int closed = 0;
        w.CloseAsked = () => closed++;
        w.Menu(new PhoneKit.Cell("a", "A", null));
        w.Back();
        Assert.That((w.Popup.Hidden, closed), Is.EqualTo((true, 0)));
        w.Place((_, _) => true, (_, _) => { });
        w.Back();
        Assert.That((w.IsPlacing, closed), Is.EqualTo((false, 0)));
        w.Back();
        Assert.That(closed, Is.EqualTo(1));
    }

    /// <summary>A round part takes the finger only inside its circle.</summary>
    [Test]
    public void ARoundPartHasNoCorners()
    {
        var p = new PhonePart { Box = new PhoneRect(100, 100, 200, 200), Round = true };
        Assert.That((p.Takes(200, 200), p.Takes(105, 200), p.Takes(110, 110), p.Takes(290, 290)), Is.EqualTo((true, true, false, false)));
        p.Round = false;
        Assert.That(p.Takes(110, 110), Is.True);
    }

    /// <summary>A part that leads to more places works while a place is waited for, and the wait goes on.</summary>
    [Test]
    public void ATapOnAPartThatKeepsDoesNotEndThePlacing()
    {
        var w = new Window(Kit(Phone));
        w.Settle();
        int put = 0;
        w.Place((a, p) => a == w.Grid && p.Slot == 4, (_, p) => put = p.Slot);
        w.Slot(3).Keeps = true;
        var view = w.Grid.List.View;
        void Tap(int slot) { var b = w.Slot(slot).Box; w.MouseDown(view.X + b.X + 5, view.Y + b.Y + 5); w.MouseUp(view.X + b.X + 5, view.Y + b.Y + 5, false); }
        Tap(3);
        Assert.That((w.IsPlacing, w.Taps, put), Is.EqualTo((true, 1, 0)));
        Tap(4);
        Assert.That((w.IsPlacing, w.Taps, put), Is.EqualTo((false, 1, 4)));
    }

    [Test]
    public void ABoxThatOpensEndsThePlacingAndItsNote()
    {
        var w = Open();
        w.Place((_, _) => true, (_, _) => { });
        w.Say("Tap a place");
        w.Settle();
        Assert.That((w.IsPlacing, w.Note.Hidden), Is.EqualTo((true, false)));
        w.Menu(new PhoneKit.Cell("a", "A", null));
        w.Settle();
        Assert.That((w.IsPlacing, w.Note.Hidden, w.Popup.Hidden), Is.EqualTo((false, true, false)));
        Assert.That(w.Grid.Parts.Concat(w.Grid.List.Parts).Any(p => p.Lit), Is.False);
    }

    [Test]
    public void AnythingOfTheMomentIsGoneAfterARest()
    {
        var w = Open();
        w.Place((_, _) => true, (_, _) => { });
        w.Say("x");
        w.MouseDown(1600, 900);
        w.MouseMove(1600, 700);
        w.MouseMove(1600, 690);
        w.Rest1();
        w.Run(2);
        Assert.That((w.Pressing, w.IsPlacing, w.Popup.Hidden, w.Note.Hidden, w.Counting), Is.EqualTo((false, false, true, true, false)));
    }

    [TestCase("Sort", 1), TestCase("Change Attributes", 2), TestCase("Donaudampfschifffahrtsgesellschaftskapit\u00e4n", 1)]
    public void ALabelStaysInsideItsButton(string label, int lines)
    {
        var kit = Kit(Phone);
        var p = kit.Button("b", new PhoneRect(100, 200, 260, 144), label, null);
        Assert.That(p.Texts, Has.Count.EqualTo(lines));
        foreach (var t in p.Texts) Assert.That(kit.Width(t.Text, t.Size), Is.LessThanOrEqualTo(260 - 40));
        Assert.That((p.Texts[0].Y + p.Texts[^1].Y) / 2.0, Is.EqualTo(272).Within(1));
        Assert.That(p.Texts[0].X, Is.EqualTo(230));
    }

    /// <summary>A text is 1.6 mm at least. What does not fit then is cut, on two lines where there is room for them.</summary>
    [TestCase("Gegenstandsverbesserung zur\u00fccksetzen", 144, 2), TestCase("Gegenstandsverbesserung zur\u00fccksetzen", 70, 1), TestCase("Gegenstandsverbesserungen", 144, 1)]
    public void ALabelIsCutBeforeItIsTooSmallToRead(string label, int height, int lines)
    {
        var kit = Kit(Phone);
        var p = kit.Button("b", new PhoneRect(0, 0, 200, height), label, null);
        Assert.That(p.Texts, Has.Count.EqualTo(lines));
        Assert.That(p.LabelSize, Is.EqualTo(kit.M.Least));
        Assert.That(p.Texts[0].Text, Does.EndWith("\u2026"));
        foreach (var t in p.Texts) Assert.That(kit.Width(t.Text, t.Size), Is.LessThanOrEqualTo(200 - 40));
    }

    [Test]
    public void LabelsOfARowAreEquallyLarge()
    {
        var kit = Kit(Phone);
        var row = new List<PhonePart>();
        kit.ButtonRow(row, "r", new PhoneRect(0, 0, 700, 144), new PhoneKit.Cell[] { new("a", "Ok", null), new("b", "Unbreakablewordhere", null), new("c", "Go on", null) }, 48);
        Assert.That(row.Select(p => p.LabelSize).Distinct().Count(), Is.EqualTo(1));
        Assert.That((row[0].Box.X, row[^1].Box.Right), Is.EqualTo((0, 700)));
        Assert.That(row[1].Box.X - row[0].Box.Right, Is.EqualTo(16));
    }

    [Test]
    public void WrappedTextKeepsItsLettersAndColoursAndFits()
    {
        var kit = Kit(Phone);
        var lines = kit.Wrap(new PhoneRun[] { new("One two ", 1), new("three four five", 2), new(" \u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341", 3) }, 40, 200);
        Assert.That(lines, Has.Count.GreaterThan(3));
        foreach (var l in lines) Assert.That(l.Sum(r => kit.Advance(r.Text, 40)), Is.LessThanOrEqualTo(200.5));
        Assert.That(string.Concat(lines.SelectMany(l => l).Select(r => r.Text)).Replace(" ", ""), Is.EqualTo("Onetwothreefourfive\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341"));
        Assert.That(lines.SelectMany(l => l).Select(r => r.Color).Distinct(), Is.EquivalentTo(new uint[] { 1, 2, 3 }));
    }

    [Test]
    public void ASheetHoldsWholeLinesBetweenItsHeadAndButtons([Values(1, 1.5, 2)] double text)
    {
        var w = Open(text: text);
        w.Sheet.Nothing = false;
        w.Sheet.Name = "A very long name of a thing that needs two lines at least";
        w.Sheet.Under = "Kind";
        for (int i = 0; i < 20; i++) w.Sheet.Lines.Add(new PhoneLine(i % 5 == 0 ? PhoneLineKind.Head : PhoneLineKind.Main, "Line " + i, 0xffffff, "+" + i));
        w.Sheet.Row.Add(new("r", "Change", null));
        w.Sheet.Small.Add(new("s", "Lock", null, Icon: "lock"));
        w.Sheet.Main = new("m", "Equip", null);
        w.Mark(w.Side);
        w.Settle();
        var list = w.Side.List;
        Assert.That(list.View.H % list.Row, Is.Zero);
        Assert.That(list.Content, Is.EqualTo(20 * list.Row));
        Assert.That(list.View.Bottom, Is.LessThanOrEqualTo(w.Side.Find("r").Box.Y));
        Assert.That(w.Side.Find("m").Box.X, Is.EqualTo(w.Side.Box.X + 16));
        Assert.That(w.Side.Find("s").Box.Right, Is.EqualTo(w.Side.Box.Right - 16));
        foreach (var p in w.Side.Parts) Assert.That(w.Side.Box.Has(p.Box), p.Name);
    }

    [TestCase("Name", "Kind", true)]
    [TestCase("A very long name of a thing that needs two lines at least", "", true)]
    [TestCase("A very long name of a thing that needs two lines at least", "Kind", false)]
    public void ALimitIsSaidWhateverTheNamesLength(string name, string under, bool head)
    {
        var w = Open();
        (w.Sheet.Nothing, w.Sheet.Name, w.Sheet.Under, w.Sheet.Limit) = (false, name, under, "Bound");
        w.Sheet.Lines.Add(new PhoneLine(PhoneLineKind.Main, "Line", 0xffffff));
        w.Mark(w.Side);
        w.Settle();
        Assert.That(w.Side.Parts.Count(p => p.Label == "Bound"), Is.EqualTo(head ? 1 : 0));
        Assert.That(w.Side.List.Parts.Select(p => p.Label), Is.EqualTo(head ? new[] { "Line" } : new[] { "Bound", "Line" }));
        foreach (var p in w.Side.Parts) Assert.That(w.Side.Box.Has(p.Box), p.Name);
    }

    [Test]
    public void ALongNumberInTheMoneyFieldStaysInside()
    {
        var w = Open();
        typeof(PhoneWindow).GetMethod("SetMoney", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(w, new object[] { new PhoneMoney[] { new("a", "a", "9,999,999,999"), new("b", "b", "9,999,999,999", () => { }) } });
        w.Settle();
        var f = w.Bar.Find("money");
        double left = f.Icons[0].Box.X - f.Box.X, right = f.Box.Right - (f.Texts[1].X + w.Kit.Width(f.Texts[1].Text, f.Texts[1].Size));
        Assert.That(left, Is.EqualTo(right).Within(1.5));
        Assert.That(left, Is.GreaterThanOrEqualTo(16));
        Assert.That(w.Bar.Find("b").Box.Right, Is.EqualTo(f.Box.Right));
    }

    [Test]
    public void APictureInsideATextStandsInTheLineAndOneBeforeItIsTheLinesOwn()
    {
        var inside = PhoneMarkup.Plain("Price : <img src='coin' vspace=-6> 12", 0xffffff).Single();
        Assert.That(inside.Icon, Is.Null);
        Assert.That(inside.Runs.Select(r => r.Icon ?? r.Text.Trim()), Is.EqualTo(new[] { "Price :", "coin", "12" }));
        var before = PhoneMarkup.Plain("<img src='socket'> empty", 0xffffff).Single();
        Assert.That((before.Icon, before.Runs.Count(r => r.Icon != null)), Is.EqualTo(("socket", 0)));
    }

    static PhoneArea Column(PhoneKit kit, int count)
    {
        var a = new PhoneArea("kinds", list: true) { Box = new PhoneRect(2000, 215, 248, kit.M.S(1206)) };
        kit.Column(a, "kinds", a.Box.Less(kit.M.CellGap), kit.M.S(204), Enumerable.Range(0, count).Select(i => new PhoneKit.Cell("kind " + i, "Kind", () => { })).ToList(), 0);
        return a;
    }

    [Test]
    public void AColumnShowsWholeCellsAndItsLastOneGoesOn([Values(6, 7, 11, 16)] int count)
    {
        var a = Column(Kit(Phone), count);
        var next = a.Find("kinds next");
        Assert.That(next, Is.Not.Null);
        Assert.That(next.Box.Bottom, Is.EqualTo(a.Box.Bottom - 3), "the column is filled");
        Assert.That(next.Box.H, Is.GreaterThanOrEqualTo(Kit(Phone).M.Tap));
        Assert.That(next.Box.Y - a.List.View.Bottom, Is.EqualTo(2));
        var seen = new HashSet<string>();
        for (int page = 0; page < 10; page++)
        {
            int offset = a.List.Scroll.Offset;
            var shown = a.List.Parts.Where(p => p.Box.Bottom > offset && p.Box.Y < offset + a.List.View.H).ToList();
            Assert.That(shown.All(p => p.Box.Y >= offset && p.Box.Bottom <= offset + a.List.View.H), Is.True, $"a cell is cut at {offset}");
            seen.UnionWith(shown.Select(p => p.Name));
            next.Tap();
            a.List.Scroll.Advance(5);
            if (a.List.Scroll.Offset == 0) break;
        }
        Assert.That(seen, Has.Count.EqualTo(count), "every cell is reached, then the first again");
        Assert.That(a.List.Scroll.Offset, Is.Zero);
    }

    [Test]
    public void AColumnThatFitsHasNoCellThatGoesOn()
    {
        var a = Column(Kit(Phone), 5);
        Assert.That(a.Find("kinds next"), Is.Null);
        Assert.That(a.List.Scroll.Max, Is.Zero);
    }

    [Test]
    public void TheFrameOfASlotUnderTheListsEdgeStaysHidden([Values(1, 0.5, 0.7)] double scale)
    {
        var kit = Kit(new PhoneScreen((int)(3120 * scale), (int)(1440 * scale), 512 * scale, Left: (int)(145 * scale)));
        var list = new PhoneList();
        kit.Slots(list, new PhoneRect(0, 0, 4 * kit.M.S(204), 2 * (kit.M.S(188) + kit.M.Gap) - kit.M.Gap), 4, kit.M.S(188), 40, i => "slot " + i, _ => { });
        var under = list.Parts.First(p => p.Box.Y >= list.View.H);
        Assert.That(under.Box.Y - kit.M.Rim, Is.GreaterThanOrEqualTo(list.View.H + list.Rim));
    }

    [TestCase("Hat", false), TestCase("A very long name of a thing that needs two lines at least", true)]
    public void ALimitWithoutRoomInTheHeadBeginsTheList(string name, bool listed)
    {
        var w = Open();
        w.Sheet.Nothing = false;
        w.Sheet.Name = name;
        w.Sheet.Under = "Kind";
        w.Sheet.Limit = "Bound";
        w.Sheet.LimitColor = 0xff0000;
        w.Sheet.Lines.Clear();
        w.Sheet.Lines.Add(new PhoneLine(PhoneLineKind.Main, "Defense", 0xffffff, "+1"));
        for (int i = 0; i < 2; i++)
        {
            w.Mark(w.Side);
            w.Settle();
            var list = w.Side.List.Parts.SelectMany(p => p.Texts).Select(t => t.Text).ToList();
            Assert.That(list.Count(t => t == "Bound"), Is.EqualTo(listed ? 1 : 0));
            Assert.That(w.Side.Parts.SelectMany(p => p.Texts).Count(t => t.Text == "Bound"), Is.EqualTo(listed ? 0 : 1));
            if (listed) Assert.That(list[0], Is.EqualTo("Bound"));
        }
        Assert.That(w.Sheet.Lines, Has.Count.EqualTo(1), "a build does not change the sheet");
    }

    [Test]
    public void ASpaceBetweenTwoColoursIsSeen()
    {
        var kit = Kit(Phone);
        var w = new Window(kit);
        w.Sheet.Nothing = false;
        w.Sheet.Lines.Clear();
        w.Sheet.Lines.AddRange(PhoneMarkup.Plain("restore <font color='#00a8ff'>50%</font> of", 0xffffff));
        w.MarkAll(); w.Settle();
        var texts = w.Side.List.Parts.Single(p => p.Texts.Count == 3).Texts;
        double size = texts[0].Size, letter = size * 0.6;
        Assert.That(texts.Select(t => t.Text.Trim()), Is.EqualTo(new[] { "restore", "50%", "of" }));
        Assert.That(texts[1].X - texts[0].X, Is.EqualTo("restore ".Length * letter).Within(1));
        Assert.That(texts[2].X - texts[1].X, Is.EqualTo("50% ".Length * letter).Within(1), "the first letter of a text that begins with a space");
    }

    [TestCase(3, 60, 3), TestCase(3.4, 60, 3), TestCase(3.9, 60, 3), TestCase(3.4, 4, 3.4)]
    public void AListOfSlotsShowsWholeRows(double rows, int count, double shown)
    {
        var kit = Kit(Phone);
        int cell = kit.M.S(188), pitch = cell + kit.M.Gap;
        var list = new PhoneList();
        kit.Slots(list, new PhoneRect(0, 0, 4 * pitch, (int)(rows * pitch) - kit.M.Gap), 4, cell, count, i => "slot " + i, _ => { });
        Assert.That(list.View.H, Is.EqualTo((int)(shown * pitch) - kit.M.Gap));
    }

    /// <summary>A font whose letters end on whole pixels: a line is longer than its words measured one by one.</summary>
    sealed class WholePixels : IPhoneInk
    {
        public double Cap(int size) => size * 0.7;
        public double Drop(int size) => 0;
        public (double Left, double Right) Ink(string text, int size) => (0, Math.Floor(text.Length * size * 0.519));
        public double Shape(string icon) => 1;
    }

    [Test]
    public void AWrappedLineIsNotLongerThanItsRoomWhenItsWordsAreShorterThanIt()
    {
        var kit = new PhoneKit(new PhoneMetrics(Phone, Width), new WholePixels());
        string text = string.Concat(Enumerable.Repeat("An orb that grants wisdom to the dolls. SP cost is reduced by ", 3));
        for (int width = 300; width < 700; width++)
            foreach (var line in kit.Wrap(new PhoneRun[] { new(text, 1) }, 36, width))
                Assert.That(kit.Advance(line.Single().Text, 36), Is.LessThanOrEqualTo(width), $"{width}: {line.Single().Text}");
    }

    [Test]
    public void APictureInALineWrapsAsAWord()
    {
        var kit = Kit(Phone);
        var runs = new[] { new PhoneRun("aa ", 1), new PhoneRun("", 1, "coin"), new PhoneRun(" bb", 1) };
        double all = kit.Advance("aa ", 40) + kit.SignWidth("coin", 40) + 2 * PhoneKit.SignGap(40) + kit.Advance(" bb", 40);
        Assert.That(kit.Wrap(runs, 40, all + 1), Has.Count.EqualTo(1));
        var cut = kit.Wrap(runs, 40, kit.Advance("aa ", 40) + 1);
        Assert.That(cut.Count, Is.GreaterThan(1));
        Assert.That(cut.SelectMany(l => l).Count(r => r.Icon == "coin"), Is.EqualTo(1), "it is neither lost nor doubled");
    }
}
