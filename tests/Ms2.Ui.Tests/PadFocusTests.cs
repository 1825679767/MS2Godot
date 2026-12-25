using Ms2.Ui.Pad;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The pad's focus over a window that only notes what it is asked: the way from place to place, the list, the carried item,
/// the question that came by itself, and what a frame costs.</summary>
public class PadFocusTests
{
    const int Tab = 1, Cell = 2, Button = 3;

    /// <summary>Two tabs, a grid of three by three out of ten rows, two buttons below it.</summary>
    sealed class Fake : IPadWindow
    {
        public int First, Rows = 10, LitAt = -1, Buttons = 2, Tabs;
        public bool There = true, All;
        public object Shows;
        public readonly List<string> Did = new();
        public readonly Dictionary<string, long> Items = new() { ["s0"] = 7, ["s4"] = 8 };

        public bool TakesPad => There;
        public bool TakesAll => All;
        public object Page => Shows;
        public void ListPlaces(PadParts into)
        {
            into.Begin();
            for (int i = 0; i < 2; i++) into.Add(Tab, i, i * 60, 0, 50, 20);
            into.Begin(First > 0, First + 3 < Rows);
            for (int i = 0; i < Math.Min(9, (Rows - First) * 3); i++) into.Add(Cell, First * 3 + i, i % 3 * 60, 40 + i / 3 * 60, 50, 50);
            into.Begin();
            for (int i = 0; i < Buttons; i++) into.Add(Button, i, i * 100, 240, 60, 20);
        }
        public (int, int) FirstPlace => (Cell, First * 3);
        public void FocusOn(in PadPart p) => LitAt = p.Kind * 100 + p.Index;
        public void FocusGone() => LitAt = -1;
        public void BringForward() => Did.Add("front");
        public string WordFor(in PadPart p) => p.Is(Button, 1) ? null : "do";
        public void Confirm(in PadPart p, PadMenu menu)
        {
            Did.Add($"confirm {p.Kind}.{p.Index}");
            if (p.Is(Button, 0)) menu.Ask("sure?", "no", "yes", () => Did.Add("yes"));
        }
        public void FillMenu(in PadPart p, PadMenu menu) { if (p.Kind == Cell) menu.Add("use", () => Did.Add("use")).Add("off", () => Did.Add("off"), "not now").Add("more", () => menu.Begin("").Add("deep", () => Did.Add("deep")).Show()); }
        public bool Scroll(in PadPart p, int rows)
        {
            int to = Math.Clamp(First + rows, 0, Rows - 3), was = First;
            First = to;
            return was != to;
        }
        public bool StepTab(int by) { Tabs += by; return true; }
        public bool HasTabs => true;
        public string ItemSlot(in PadPart p) => p.Kind == Cell ? "s" + p.Index : null;
        public string DropSlot(in PadPart p) => ItemSlot(p);
        public long ItemIn(string slot) => Items.GetValueOrDefault(slot);
        public void Lift(string slot) => Did.Add("lift " + (slot ?? "-"));
        public void PutDown(string from, string to) => Did.Add($"put {from} {to}");
        public string[] Take() { var d = Did.ToArray(); Did.Clear(); return d; }
    }

    static (PadFocus F, Fake W) Entered(Action<Fake> with = null)
    {
        var (f, w) = (new PadFocus(), new Fake());
        with?.Invoke(w);
        f.Enter(w);
        f.Tick(0, 0, 0, 0.016);     // nothing is held
        w.Did.Clear();
        return (f, w);
    }
    static (int, int) Place(PadFocus f) => (f.At.Kind, f.At.Index);
    static (int, int) After(PadFocus f, int dx, int dy) { f.Move(dx, dy); return Place(f); }

    [Test]
    public void TheFocusGoesFromPlaceToPlaceAndFromAreaToArea()
    {
        var (f, w) = Entered();
        Assert.That(Place(f), Is.EqualTo((Cell, 0)));
        Assert.That(After(f, 1, 0), Is.EqualTo((Cell, 1)));
        Assert.That(After(f, 0, 1), Is.EqualTo((Cell, 4)));
        Assert.That(w.LitAt, Is.EqualTo(204));
        Assert.That(After(f, 0, -1), Is.EqualTo((Cell, 1)));
        Assert.That(After(f, 0, -1), Is.EqualTo((Tab, 1)), "out of the grid's top");
        Assert.That(After(f, 0, 1), Is.EqualTo((Cell, 1)));
        Assert.That(After(f, -1, 0), Is.EqualTo((Cell, 0)));
        Assert.That(After(f, -1, 0), Is.EqualTo((Cell, 2)), "round, in its own row");
    }

    [Test]
    public void AGridScrollsAlongUntilItsEndAndThenTheButtonsCome()
    {
        var (f, w) = Entered();
        for (int row = 1; row < 10; row++) Assert.That(After(f, 0, 1), Is.EqualTo((Cell, row * 3)), "row " + row);
        Assert.That(w.First, Is.EqualTo(7));
        Assert.That(After(f, 0, 1), Is.EqualTo((Button, 0)));
        Assert.That(After(f, 0, 1), Is.EqualTo((Tab, 0)), "past the last place the first one comes");
        Assert.That(After(f, 0, -1).Item1, Is.EqualTo(Button), "and back");
    }

    [Test]
    public void TheRightStickMovesTheRowsAndTheFocusStaysInSight()
    {
        var (f, w) = Entered();
        f.Move(1, 0);
        Assert.That(f.Roll(1), Is.True);
        Assert.That((w.First, Place(f)), Is.EqualTo((1, (Cell, 4))));
        f.Roll(-1);
        Assert.That(f.Roll(-1), Is.False, "at the top");
        Assert.That(Place(f), Is.EqualTo((Cell, 1)));
    }

    /// <summary>What was under the focus goes: it takes the nearest place; the same place somewhere else keeps it.</summary>
    [Test]
    public void TheFocusFollowsAWindowThatChanges()
    {
        var (f, w) = Entered();
        for (int i = 0; i < 2; i++) f.Move(0, 1);
        w.Rows = 2;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 3)), "the row below is gone");
        w.Shows = "another";
        f.Tick(0, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 0)), "another page begins at its first place");
    }

    [Test]
    public void AHeldDirectionGoesOnAfterAWaitAndNothingHeldBeforeCounts()
    {
        var (f, w) = (new PadFocus(), new Fake());
        f.Enter(w);
        for (int i = 0; i < 60; i++) f.Tick(1, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 0)), "held since before the window came");
        f.Tick(0, 0, 0, 0.016);
        f.Tick(1, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 1)));
        for (double t = 0; t < FrontEndPad.NavInitialDelay - 0.05; t += 0.016) f.Tick(1, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 1)));
        for (int i = 0; i < 6; i++) f.Tick(1, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo((Cell, 2)));
    }

    /// <summary>The mouse hides the mark at once and drops what was carried; the pad's next press only brings the mark back.</summary>
    [Test]
    public void TheMouseHidesTheMarkAndThePadBringsItBackWhereItWas()
    {
        var (f, w) = Entered();
        f.Act(PadAct.Lift);
        f.Move(1, 0);
        w.Did.Clear();
        f.Hide();
        Assert.That((f.Shown, f.Lifted, w.LitAt), Is.EqualTo((false, (string)null, -1)));
        Assert.That(w.Take(), Is.EqualTo(new[] { "lift -" }));
        Assert.That(f.Show(), Is.True);
        Assert.That((Place(f), w.LitAt), Is.EqualTo(((Cell, 1), 201)));
        Assert.That(f.Show(), Is.False, "it shows already");
    }

    [Test]
    public void AQuestionBeginsOnTheAnswerThatChangesNothing()
    {
        var (f, w) = Entered();
        f.StandOn(Button, 0);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        Assert.That((f.Menu.Open, f.Menu.Title, f.Menu.Lines[f.Menu.At].Label), Is.EqualTo((true, "sure?", "no")));
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, w.Take()), Is.EqualTo((false, new[] { "confirm 3.0" })).Using<(bool, string[])>((a, b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2)));
        f.Act(PadAct.Confirm);
        f.Move(0, 1);
        f.Act(PadAct.Confirm);
        Assert.That(w.Take(), Is.EqualTo(new[] { "confirm 3.0", "yes" }));
        f.Act(PadAct.Confirm);
        Assert.That(f.Act(PadAct.Cancel), Is.True, "cancel closes the question, not the window");
        Assert.That((f.Menu.Open, w.Take().Length), Is.EqualTo((false, 1)));
        Assert.That(f.Act(PadAct.Cancel), Is.False, "now the window is to close");
    }

    [Test]
    public void TheListGoesRoundSkipsNothingAndALineThatIsOffStays()
    {
        var (f, w) = Entered();
        Assert.That(f.Act(PadAct.Menu), Is.True);
        f.Move(0, 1);
        Assert.That(f.Act(PadAct.Confirm), Is.False, "off");
        Assert.That((f.Menu.Open, w.Did.Count), Is.EqualTo((true, 0)));
        f.Move(0, -1); f.Move(0, -1);
        Assert.That(f.Menu.At, Is.EqualTo(2), "round");
        f.Act(PadAct.Confirm);
        Assert.That((f.Menu.Open, f.Menu.Lines.Single().Label), Is.EqualTo((true, "deep")), "a list in a list");
        f.Act(PadAct.Confirm);
        Assert.That(w.Take(), Is.EqualTo(new[] { "deep" }));
        f.StandOn(Tab, 0);
        Assert.That(f.Act(PadAct.Menu), Is.False, "a tab has none");
    }

    [Test]
    public void ALongListShowsTheLineItStandsOn()
    {
        var m = new PadMenu().Begin("");
        for (int i = 0; i < 25; i++) m.Add("l" + i, null);
        m.Show();
        for (int i = 0; i < 60; i++)
        {
            m.Move(i < 30 ? 1 : -1);
            Assert.That(m.At, Is.InRange(m.First, m.First + PadMenu.Shown - 1));
        }
    }

    [Test]
    public void AnItemIsPickedUpCarriedAndPutDown()
    {
        var (f, w) = Entered();
        Assert.That(f.Act(PadAct.Lift), Is.True);
        f.Move(1, 0); f.Move(0, 1);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        Assert.That(w.Take(), Is.EqualTo(new[] { "lift s0", "lift -", "put s0 s4" }));
        Assert.That(f.Lifted, Is.Null);
        f.StandOn(Cell, 1);
        Assert.That(f.Act(PadAct.Lift), Is.False, "an empty slot");
        f.StandOn(Cell, 4);
        f.Act(PadAct.Lift);
        Assert.That(f.Act(PadAct.Cancel), Is.True);
        Assert.That(w.Take(), Is.EqualTo(new[] { "lift s4", "lift -" }), "cancel puts it back");
        f.Act(PadAct.Lift);
        w.Items["s4"] = 99;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Lifted, Is.Null, "another item is there now");
    }

    [Test]
    public void AnItemIsCarriedFromOneWindowToAnother()
    {
        var (f, w) = Entered();
        var other = new Fake();
        f.Act(PadAct.Lift);
        f.Enter(other);
        f.Act(PadAct.Confirm);
        Assert.That(other.Take(), Is.EqualTo(new[] { "front", "put s0 s0" }));
        Assert.That(w.Take(), Is.EqualTo(new[] { "lift s0", "lift -" }));
        f.Enter(w);
        f.Act(PadAct.Lift);
        f.Enter(other);
        w.There = false;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Lifted, Is.Null, "its window closed");
    }

    /// <summary>A question comes while the player presses confirm for something else: that press is not its answer.</summary>
    [Test]
    public void AQuestionThatComesByItselfTakesNoAnswerAtOnce()
    {
        var (f, w) = Entered(q => { q.All = true; q.Shows = "one"; });
        Assert.That(f.Act(PadAct.Confirm), Is.False);
        Assert.That(f.Act(PadAct.Cancel), Is.True, "swallowed");
        for (int i = 0; i < 30; i++) f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        w.Shows = "two";
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Act(PadAct.Confirm), Is.False, "the next one, too");
        Assert.That(w.Take(), Is.EqualTo(new[] { "confirm 2.0" }));
    }

    [Test]
    public void TheLabelsNameWhatTheButtonsDoNow()
    {
        var (f, w) = Entered();
        var l = new List<PadLabel>();
        string Now(int windows = 1) { f.Labels(l, s => s, windows); return string.Join(" ", l.Select(x => x.Sign + "=" + x.Word)); }
        Assert.That(Now(2), Is.EqualTo("Confirm=do Cancel=close Lift=move Tabs=tabs Window=window"));
        f.StandOn(Button, 1);
        Assert.That(Now(), Is.EqualTo("Cancel=close Tabs=tabs"), "nothing to do here");
        f.StandOn(Cell, 0);
        f.Act(PadAct.Lift);
        Assert.That(Now(), Is.EqualTo("Confirm=put Cancel=back Tabs=tabs"));
        f.Act(PadAct.Cancel);
        f.Act(PadAct.Menu);
        Assert.That(Now(), Is.EqualTo("Confirm=choose Cancel=back"));
        f.Hide();
        Assert.That(Now(), Is.Empty);
    }

    [Test]
    public void AWindowWithoutPlacesHasNoFocusUntilOneComes()
    {
        var (f, w) = (new PadFocus(), new Empty());
        f.Enter(w);
        f.Tick(1, 0, 0, 0.016);
        Assert.That((f.On, f.Act(PadAct.Confirm), f.Move(1, 0)), Is.EqualTo((false, false, false)));
        w.Has = true;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.On, Is.True);
        w.Has = false;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.On, Is.False);
    }

    sealed class Empty : IPadWindow
    {
        public bool Has;
        public bool TakesPad => true;
        public void ListPlaces(PadParts into) { if (Has) into.Add(1, 0, 0, 0, 10, 10); }
        public (int, int) FirstPlace => (1, 0);
        public void FocusOn(in PadPart p) { }
        public void FocusGone() { }
        public void BringForward() { }
        public string WordFor(in PadPart p) => "do";
        public void Confirm(in PadPart p, PadMenu menu) { }
    }

    [TestCase("ok"), TestCase("restock"), TestCase("no"), TestCase("close"), TestCase("back"), TestCase("take"), TestCase("track"), TestCase("untrack"), TestCase("boss")]
    [TestCase("portal"), TestCase("type"), TestCase("change"), TestCase("choose"), TestCase("more"), TestCase("move"), TestCase("put"), TestCase("tabs"), TestCase("categories"), TestCase("window")]
    public void EachWordHasItsText(string word) =>
        Assert.That(Ms2.Formats.World.GameStrings.OwnFlashText.GetValueOrDefault(PadWords.Key + word), Is.Not.Null.And.Not.Empty);

    /// <summary>After a question, or the way to another window and back, the focus is where it was; in a window opened anew it is on the first place.</summary>
    [Test]
    public void TheFocusComesBackToItsPlace()
    {
        var (f, bag) = Entered();
        var ask = new Fake { All = true };
        f.StandOn(Cell, 7);
        f.Enter(ask);
        ask.There = false;
        f.Enter(bag);
        Assert.That(Place(f), Is.EqualTo((Cell, 7)), "after a question");
        var shop = new Fake();
        f.Enter(shop);
        f.StandOn(Button, 1);
        f.Enter(bag);
        Assert.That(Place(f), Is.EqualTo((Cell, 7)), "back from the shop");
        f.Enter(shop);
        Assert.That(Place(f), Is.EqualTo((Button, 1)), "and in the shop");
        shop.There = false;
        f.Enter(null);
        shop.There = true;
        f.Enter(shop);
        Assert.That(Place(f), Is.EqualTo((Cell, 0)), "opened anew");
    }

    [Test]
    public void OtherWornItemsShowTheFocusedPlaceAnew()
    {
        var (f, w) = Entered();
        w.LitAt = -1;
        f.Renew();
        Assert.That(w.LitAt, Is.EqualTo(Cell * 100));
        f.Hide();
        f.Renew();
        Assert.That(w.LitAt, Is.EqualTo(-1), "hidden, nothing lights up");
    }

    [Test]
    public void ALineShowsNoMarksOfItsText()
    {
        var menu = new PadMenu().Begin("<b>Taxi</b>").Add("<FONT color='#FFD200' size='15' >Rotors Air Taxi</FONT>", null);
        Assert.That((menu.Title, menu.Lines[0].Label), Is.EqualTo(("Taxi", "Rotors Air Taxi")));
    }

    [Test]
    public void AFrameCostsNoMemory()
    {
        var (f, _) = Entered();
        void Frames() { for (int i = 0; i < 500; i++) f.Tick(0, 0, 0, 0.016); }
        Frames();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
