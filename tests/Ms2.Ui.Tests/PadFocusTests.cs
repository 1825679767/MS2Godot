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
        public bool There = true, All, Moves;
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
        public (int, int) FirstPlace => Rows > 0 ? (Cell, First * 3) : (Tab, 0);
        public void FocusOn(in PadPart p) => LitAt = p.Kind * 100 + p.Index;
        public void FocusGone() => LitAt = -1;
        public void BringForward() => Did.Add("front");
        public bool Waits;
        public int Drawings { get; set; }
        public string WordFor(in PadPart p) => Waits || p.Is(Button, 1) ? null : "do";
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
        public Action Tabbed;
        public bool StepTab(int by) { Tabs += by; Tabbed?.Invoke(); return true; }
        public bool HasTabs => true;
        public string ItemSlot(in PadPart p) => p.Kind == Cell ? Slots[p.Index] : null;
        static readonly string[] Slots = Enumerable.Range(0, 60).Select(i => "s" + i).ToArray();
        public string DropSlot(in PadPart p) => ItemSlot(p);
        public long ThingAt(in PadPart p) => ItemIn(ItemSlot(p));
        public int PlaceOf(int kind, long thing)
        {
            if (Moves) foreach (var (slot, item) in Items) if (item == thing) return int.Parse(slot[1..]);
            return -1;
        }
        public long ItemIn(string slot) => Items.GetValueOrDefault(slot ?? "");
        public void Lift(string slot) => Did.Add("lift " + (slot ?? "-"));
        public void PutDown(string from, string to) => Did.Add($"put {from} {to}");
        public string[] Take() { var d = Did.ToArray(); Did.Clear(); return d; }
    }

    static (PadFocus F, Fake W) Entered(Action<Fake> with = null)
    {
        var (f, w) = (new PadFocus(), new Fake());
        with?.Invoke(w);
        f.Enter(w);
        PadWalk.Rest(f);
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

    /// <summary>The last item of a list goes: the focus goes to the item before it, though a button lies closer.</summary>
    [Test]
    public void APlaceThatIsGoneLeavesTheFocusToOneOfItsKind()
    {
        var p = new PadParts();
        p.Add(Button, 0, 100, 30, 50, 20);
        p.Begin();
        p.Add(Cell, 0, 0, 60, 50, 50);
        Assert.That(p[p.InsteadOf(new(Cell, 1, 100, 60, 50, 50, 1))].Kind, Is.EqualTo(Cell));
        Assert.That(p[p.InsteadOf(new(Tab, 1, 100, 60, 50, 50, 1))].Kind, Is.EqualTo(Button), "none of its kind is left: the nearest");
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
        f.Enter(other, asked: true);
        f.Act(PadAct.Confirm);
        Assert.That(other.Take(), Is.EqualTo(new[] { "front", "put s0 s0" }));
        Assert.That(w.Take(), Is.EqualTo(new[] { "lift s0", "lift -" }));
        f.Enter(w, asked: true);
        f.Act(PadAct.Lift);
        f.Enter(other);
        w.There = false;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Lifted, Is.Null, "its window closed");
    }

    /// <summary>Another item in the focused slot, or its row gone and the focus on the neighbour: the press of that moment is for neither.</summary>
    [Test]
    public void APressIsForWhatThePlayerSaw([Values] bool gone, [Values] bool sameFrame)
    {
        var (f, w) = Entered(q => q.Items["s3"] = 9);
        f.StandOn(Cell, gone ? 3 : 0);
        if (gone) w.Rows = 1; else w.Items["s0"] = 70;
        if (!sameFrame) f.Tick(0, 0, 0, 0.016);
        Assert.That((f.Act(PadAct.Confirm), f.Act(PadAct.Lift), w.Did.Count), Is.EqualTo((false, false, 0)));
        f.Tick(0, 0, 0, 5);
        Assert.That(f.Act(PadAct.Confirm), Is.False, "one long frame shows nothing");
        PadWalk.Rest(f);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        Assert.That(w.Take(), Is.EqualTo(new[] { "confirm 2.0" }));
    }

    /// <summary>The player's own step, tab and roll show another thing at once and take the next press.</summary>
    /// <summary>What a window shows may come after it: the focus goes there, unless the player has done something meanwhile.</summary>
    [Test]
    public void TheFocusGoesToWhatComesAfterTheWindow([Values] bool moved)
    {
        var (f, w) = Entered(x => x.Rows = 0);
        Assert.That(Place(f), Is.EqualTo((Tab, 0)));
        if (moved) f.Move(1, 0);
        w.Rows = 10;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(Place(f), Is.EqualTo(moved ? (Tab, 1) : (Cell, 0)));
        if (moved) return;
        Assert.That(f.Act(PadAct.Confirm), Is.False, "the press was meant for the tab");
        PadWalk.Rest(f);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
    }

    /// <summary>What the player puts down is picked up again at once, also when the slot is empty for a moment in between.</summary>
    [Test]
    public void WhatThePlayerPutDownIsNoSurprise([Values(0, 8)] int before, [Values] bool emptied)
    {
        var (f, w) = Entered(x => x.Items["s1"] = before);
        f.Act(PadAct.Lift);
        f.Move(1, 0);
        f.Act(PadAct.Confirm);
        Assert.That(w.Take(), Does.Contain("put s0 s1"));
        if (emptied) { w.Items["s1"] = 0; f.Refresh(); }
        (w.Items["s0"], w.Items["s1"]) = (before, 7);
        f.Refresh();
        Assert.That(f.Act(PadAct.Lift), Is.True);
        Assert.That(f.Lifted, Is.EqualTo("s1"));
        f.Act(PadAct.Cancel);
        w.Items["s1"] = 9;
        f.Refresh();
        Assert.That(f.Act(PadAct.Lift), Is.False, "another thing is");
    }

    [Test]
    public void TheWayToAnotherThingWaitsForNothing()
    {
        var (f, w) = Entered(q => q.Items["s1"] = 9);
        f.Move(1, 0);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        w.Tabbed = () => w.Items["s1"] = 10;
        f.Act(PadAct.TabAfter);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        f.Roll(1);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
    }

    /// <summary>A row came in over the focused one: the focus goes down with its quest or letter and the press is still for it.</summary>
    [Test]
    public void TheFocusGoesAlongWithARowThatMoves()
    {
        var (f, w) = Entered(q => { q.Moves = true; q.Items.Clear(); q.Items["s0"] = 7; });
        w.Items.Clear();
        (w.Items["s0"], w.Items["s3"]) = (6, 7);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
        Assert.That((Place(f), w.Take()[0]), Is.EqualTo(((Cell, 3), "confirm 2.3")));
    }

    [Test]
    public void AWindowThatComesByItselfTakesNoConfirmAtOnce([Values] bool asked)
    {
        var (f, _) = Entered();
        var other = new Fake();
        f.Enter(other, asked: asked);
        Assert.That(f.Act(PadAct.Confirm), Is.EqualTo(asked));
        PadWalk.Rest(f);
        Assert.That(f.Act(PadAct.Confirm), Is.True);
    }

    /// <summary>A question comes while an item is carried: the item is back and the question takes its answer.</summary>
    [Test]
    public void AQuestionIsAnsweredWithEmptyHands()
    {
        var (f, w) = Entered();
        f.Act(PadAct.Lift);
        var ask = new Fake { All = true };
        f.Enter(ask);
        Assert.That((f.Lifted, w.Take()), Is.EqualTo(((string)null, new[] { "lift s0", "lift -" })).Using<(string, string[])>((a, b) => a.Item1 == b.Item1 && a.Item2.SequenceEqual(b.Item2)));
        PadWalk.Rest(f);
        f.Act(PadAct.Confirm);
        Assert.That(ask.Take(), Is.EqualTo(new[] { "front", "confirm 2.0" }));
    }

    /// <summary>A question comes while the player presses confirm for something else: that press is not its answer.</summary>
    [Test]
    public void AQuestionThatComesByItselfTakesNoAnswerAtOnce()
    {
        var (f, w) = (new PadFocus(), new Fake { All = true, Shows = "one" });
        f.Enter(w);
        w.Did.Clear();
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
    public void AButtonThatWorksAgainHasItsLabelBack()
    {
        var (f, w) = Entered();
        List<PadLabel> labels = new();
        int version = f.Version;
        // as the view does it: the labels are asked for only with another version
        bool Confirm(bool waits)
        {
            (w.Waits, w.Drawings) = (waits, w.Drawings + 1);
            f.Tick(0, 0, 0, 0.016);
            if (f.Version != version) f.Labels(labels, s => s, 1);
            version = f.Version;
            return labels.Any(l => l.Sign == PadSign.Confirm);
        }
        f.Labels(labels, s => s, 1);
        Assert.That(labels.Any(l => l.Sign == PadSign.Confirm));
        Assert.That(Confirm(true), Is.False, "the window waits for an answer");
        Assert.That(Confirm(false), Is.True, "the answer is there");
        int now = f.Version;
        w.Drawings++;
        f.Tick(0, 0, 0, 0.016);
        Assert.That(f.Version, Is.EqualTo(now), "a drawing that changes no word leaves the labels");
    }

    [Test]
    public void AFrameCostsNoMemory()
    {
        var (f, _) = Entered();
        void Frames() { for (int i = 0; i < 500; i++) f.Tick(0, 0, 0, 0.016); }
        Assert.That(Alloc.Least(Frames), Is.Zero);
    }
}
