using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The storage window without a movie (<see cref="StoreWindow"/>): where its parts are, what the mouse does to them, and what is drawn again.</summary>
[TestFixture]
public class StoreWindowTests
{
    sealed class Store
    {
        public readonly StoreWindow W = new();
        public IStoreWindow I => W;
        public readonly List<string> Sent = new();
        /// <summary>The item (uid) of each filled slot.</summary>
        public readonly Dictionary<int, long> Items = new();
        public readonly Dictionary<int, (float Remain, float Total)> Clocks = new();

        public Store(int slots = 60, StoreForm form = StoreForm.Bank, int items = 0)
        {
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.SlotName = i => "s" + i;
            W.ItemAt = i => Items.GetValueOrDefault(i);
            W.SlotMembers = Members;
            W.SlotDrag = i => Sent.Add("drag " + i);
            W.WindowDrag = () => Sent.Add("bar down");
            W.WindowDrop = () => Sent.Add("bar up");
            W.CloseAsked = () => Sent.Add("close");
            W.SearchFocus = on => { Sent.Add("focus " + on); W.SearchFocusChanged(on); };
            W.SearchTextSet = text => Sent.Add("text '" + text + "'");
            for (int i = 0; i < items; i++) Items[i] = 100 + i;
            I.Open(null, form, slots / StoreWindow.Columns);
            I.SetSlots(slots);
            Drawn();
            Sent.Clear();
        }

        bool Members(int slot, List<(string, object)> into)
        {
            if (!Items.TryGetValue(slot, out long uid)) return false;
            into.Add(("iconPath", uid + ".png"));
            if (Clocks.TryGetValue(slot, out var c)) { into.Add(("remainTime", c.Remain)); into.Add(("totalTime", c.Total)); }
            return true;
        }

        /// <summary>What a canvas would draw now; it reads the slots it draws.</summary>
        public (StoreDirty Parts, int[] Slots) Drawn()
        {
            var parts = W.TakeDirty();
            ulong bits = W.TakeSlots();
            var slots = Enumerable.Range(0, W.ShownSlots).Where(i => (bits & 1UL << i) != 0).ToArray();
            foreach (int i in slots) W.ReadSlot(i);
            return (parts, slots);
        }
        public (double X, double Y) At(int shown) { var (x, y) = W.SlotPlace(shown); return (x + 30, y + 30); }
        public void Down((double X, double Y) at) => W.MouseDown(at.X, at.Y);
        public void Up((double X, double Y) at, bool shift = false) => W.MouseUp(at.X, at.Y, shift);
        public void Click((double X, double Y) at, bool shift = false) { Down(at); Up(at, shift); }
        public void Click(double x, double y) => Click((x, y));
        public void RightClick((double X, double Y) at) { W.RightDown(at.X, at.Y); W.RightUp(at.X, at.Y); }
        public string[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
        public StoreHit Hit((double X, double Y) p) => W.HitTest(p.X, p.Y);
    }

    static readonly (double X, double Y) SearchMiddle = (200, 83);

    // ---- places

    [Test]
    public void EveryPartOfTheBankIsFoundAtItsPlace()
    {
        var s = new Store();
        Assert.That(s.Hit((405, 26)).Part, Is.EqualTo(StorePart.Close));
        Assert.That(s.Hit((200, 26)).Part, Is.EqualTo(StorePart.DragBar));
        Assert.That(s.Hit(SearchMiddle).Part, Is.EqualTo(StorePart.Search));
        Assert.That(s.Hit((406, 83)).Part, Is.EqualTo(StorePart.SearchGo));
        Assert.That(s.Hit((60, 500)).Part, Is.EqualTo(StorePart.Count));
        for (int i = 0; i < 36; i++) Assert.That(s.Hit(s.At(i)), Is.EqualTo(new StoreHit(StorePart.Slot, i)));
        for (int i = 0; i < 4; i++)
        {
            double x = s.W.Buttons[i].X;
            Assert.That(s.Hit((x + 14, 550)), Is.EqualTo(new StoreHit(StorePart.Button, i)), "the icon");
            Assert.That(s.Hit((x - 30, 575)), Is.EqualTo(new StoreHit(StorePart.Button, i)), "its text");
            Assert.That(s.Hit((x - 30, 550)).Part, Is.EqualTo(StorePart.Body), "beside the icon");
        }
        Assert.That(s.Hit((409, 110)).Part, Is.EqualTo(StorePart.ScrollUp));
        Assert.That(s.Hit((409, 103 + 378 - 5)).Part, Is.EqualTo(StorePart.ScrollDown));
        Assert.That(s.Hit((409, 140)).Part, Is.EqualTo(StorePart.Thumb));
        Assert.That(s.Hit((409, 440)).Part, Is.EqualTo(StorePart.Track));
        Assert.That(s.Hit((17 + 61, 130)).Part, Is.EqualTo(StorePart.Body), "the gap between two slots");
        Assert.That(new[] { s.Hit((-1, 5)), s.Hit((436, 5)), s.Hit((5, 610)) }, Is.All.EqualTo(StoreHit.None));
    }

    [Test]
    public void TheCubesWindowIsAsHighAsItsRowsAndHasNoBankParts()
    {
        var s = new Store(24, StoreForm.Cube);
        Assert.That((s.W.Height, s.W.ShownRows), Is.EqualTo((185 + 4 * 63.0, 4)));
        for (int i = 0; i < 24; i++) Assert.That(s.Hit(s.At(i)), Is.EqualTo(new StoreHit(StorePart.Slot, i)));
        var parts = new HashSet<StorePart>();
        for (double y = 0; y < s.W.Height; y += 4) for (double x = 0; x < StoreWindow.Width; x += 4) parts.Add(s.W.HitTest(x, y).Part);
        Assert.That(parts, Is.EquivalentTo(new[] { StorePart.Close, StorePart.DragBar, StorePart.Slot, StorePart.Body, StorePart.ScrollUp, StorePart.ScrollDown, StorePart.Track, StorePart.Grip }));
        s.Click(SearchMiddle);
        Assert.That(s.Take(), Is.Empty);
    }

    [Test]
    public void ThePartsStandInRowsAndColumnsInsideTheWindow([Values] StoreForm form)
    {
        var s = new Store(form == StoreForm.Bank ? 60 : 24, form);
        var places = Enumerable.Range(0, s.W.ShownSlots).Select(s.W.SlotPlace).ToArray();
        for (int i = 0; i < places.Length; i++)
            Assert.That(places[i], Is.EqualTo((places[i % 6].X, places[i / 6 * 6].Y)), "one height in a row, one edge in a column");
        double right = places[5].X + StoreWindow.SlotSize, left = StoreWindow.SearchX, edge = StoreWindow.SearchX + StoreWindow.SearchWidth;
        Assert.That(right, Is.LessThan(StoreWindow.ScrollX), "the scroll bar stands beside the slots");
        Assert.That(StoreWindow.ScrollX + StoreWindow.ScrollWidth, Is.EqualTo(edge), "the search box and the scroll bar end on one edge");
        Assert.That(StoreWindow.Width - edge, Is.EqualTo(left), "as far from the right as from the left");
        double bottom = places[^1].Y + StoreWindow.SlotSize;
        Assert.That(bottom, Is.LessThan(form == StoreForm.Bank ? StoreWindow.CountY : s.W.Height - 8));
        foreach (var b in s.W.Buttons)
        {
            Assert.That(b.X + StoreWindow.LabelX + StoreWindow.LabelWidth / 2, Is.EqualTo(b.X + StoreWindow.IconSize / 2), "the text is centred under its icon");
            Assert.That(b.X + StoreWindow.LabelX, Is.GreaterThanOrEqualTo(left));
            Assert.That(b.X + StoreWindow.LabelX + StoreWindow.LabelWidth, Is.LessThanOrEqualTo(edge));
        }
        for (int i = 1; i < 4; i++) Assert.That(s.W.Buttons[i].X - s.W.Buttons[i - 1].X, Is.GreaterThanOrEqualTo(StoreWindow.LabelWidth - 2), "no text reaches into the next one");
        Assert.That(StoreWindow.ButtonY + StoreWindow.LabelY + StoreWindow.LabelHeight, Is.LessThan(610 - 8));
    }

    [Test]
    public void ASlotPastTheStoresEndIsNone()
    {
        var s = new Store(40);
        s.W.Scroll.MoveTo(99);
        Assert.That(s.W.Scroll.First, Is.EqualTo(1));
        Assert.That(s.Hit(s.At(33)), Is.EqualTo(new StoreHit(StorePart.Slot, 39)));
        Assert.That(s.Hit(s.At(34)).Part, Is.EqualTo(StorePart.Body));
        Assert.That((s.W.SlotAt(34), s.W.ShownOf(40), s.W.ShownOf(5)), Is.EqualTo((-1, -1, -1)));
    }

    // ---- clicks

    [Test]
    public void ClicksReachTheControllerByTheMoviesNames()
    {
        var s = new Store(items: 3);
        s.Click(70, 550); s.Click(170, 550); s.Click(268, 550); s.Click(368, 550);
        s.Click(405, 26);
        Assert.That(s.Take(), Is.EqualTo(new[] { "onClickDeposit()", "onClickWithDraw()", "onClickSort()", "onClickExpandSlot()", "close" }));
        s.Click(s.At(1));
        s.Click(s.At(1));
        Assert.That(s.Take(), Is.Empty, "a left click and a double click do nothing");
        s.Click(s.At(1), shift: true);
        Assert.That(s.Take(), Is.EqualTo(new[] { "notifySlotShiftClick(s1)" }));
    }

    [Test]
    public void EveryRightClickTakesFromTheSlot()
    {
        var s = new Store(items: 3);
        s.RightClick(s.At(2)); s.RightClick(s.At(2));
        Assert.That(s.Take(), Is.EqualTo(new[] { "notifySlotUse(s2,1)", "notifySlotUse(s2,1)" }));
        s.W.RightDown(s.At(1).X, s.At(1).Y); s.W.RightUp(s.At(2).X, s.At(2).Y);
        s.W.RightDown(s.At(1).X, s.At(1).Y); s.W.RightUp(-1, -1);
        s.W.RightDown(s.At(1).X, s.At(1).Y); s.W.MouseGone(); s.W.RightUp(s.At(1).X, s.At(1).Y);
        s.W.RightDown(s.At(1).X, s.At(1).Y); s.Items[1] = 999; s.W.RightUp(s.At(1).X, s.At(1).Y);
        Assert.That(s.Take(), Is.Empty, "let go on another slot, beside the window, after the window was left, on another item");
    }

    [Test]
    public void APressIsForTheItemItBeganOn()
    {
        var s = new Store(items: 3);
        s.Down(s.At(0));
        s.Items[0] = 999;
        s.I.SlotChanged(0);
        s.Up(s.At(0), shift: true);
        s.Down(s.At(1));
        s.Items[1] = 998;
        s.I.SlotChanged(1);
        s.W.MouseMove(s.At(1).X + 20, s.At(1).Y);
        s.Up(s.At(1));
        Assert.That(s.Take(), Is.Empty, "neither the click nor the drag takes the item that came into the slot");
    }

    [Test]
    public void AClickCountsOnlyWhereItBegan()
    {
        var s = new Store();
        s.Down((70, 550)); s.Up((170, 550));
        s.Down((70, 550)); s.W.MouseGone(); s.Up((70, 550));
        Assert.That(s.Take(), Is.Empty);
        Assert.That(s.W.Pressed, Is.EqualTo(StoreHit.None));
    }

    [Test]
    public void AFilledSlotIsDraggedAfterAFewPixels()
    {
        var s = new Store(items: 3);
        s.Down(s.At(1));
        s.W.MouseMove(s.At(1).X + 1, s.At(1).Y);
        Assert.That(s.Take(), Is.Empty);
        s.W.MouseMove(s.At(1).X + BagWindow.DragDistance, s.At(1).Y);
        Assert.That(s.Take(), Is.EqualTo(new[] { "drag 1" }));
        s.W.MouseMove(s.At(5).X, s.At(5).Y);
        s.Down(s.At(9)); s.W.MouseMove(s.At(10).X, s.At(10).Y);
        Assert.That(s.Take(), Is.Empty, "once for a drag, and never for an empty slot");
        s.Drawn();
        s.W.SetDragged(1);
        Assert.That(s.Drawn().Slots, Is.EqualTo(new[] { 1 }));
        s.W.SetDragged(-1);
        Assert.That(s.Drawn().Slots, Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void TheTitleBarMovesTheWindowUntilItIsLetGo()
    {
        var s = new Store();
        s.Down((200, 20)); s.Up((210, 25));
        s.Down((200, 20)); s.W.MouseGone(); s.W.MouseGone();
        Assert.That(s.Take(), Is.EqualTo(new[] { "bar down", "bar up", "bar down", "bar up" }));
    }

    // ---- the search

    [Test]
    public void AClickAnywhereInTheSearchBoxTakesTheCursor()
    {
        foreach (var at in new[] { (16.0, 69.0), (200.0, 68.5), (200.0, 97.0), (390.0, 83.0) })
        {
            var s = new Store();
            s.Click(at);
            s.Click(at);
            Assert.That(s.Take(), Is.EqualTo(new[] { "focus True" }), "at {0}, once", at);
        }
    }

    [Test]
    public void TheSearchButtonAsksForTheFieldsText()
    {
        var s = new Store(items: 60);
        s.W.SearchChanged("shield");
        s.Click(406, 83);
        Assert.That(s.Take(), Is.EqualTo(new[] { "onItemSearch(shield)" }));
        s.I.ShowFound(3);
        Assert.That(s.W.SearchText, Is.EqualTo("shield"), "a found item's name stays");
        s.I.ClearSearch();
        Assert.That((s.W.SearchText, s.Take()), Is.EqualTo(("", new[] { "text ''" })));
        Assert.That(s.Drawn().Slots, Has.Length.EqualTo(36), "the marks of the search before leave");
    }

    [TestCase(0, 20, 0, Description = "in sight: nothing moves")]
    [TestCase(0, 47, 3)]
    [TestCase(4, 2, 0)]
    [TestCase(0, 59, 4, Description = "not past the end")]
    [TestCase(2, 47, 2, Description = "the last shown row")]
    public void AFoundSlotShows(int first, int slot, int then)
    {
        var s = new Store();
        s.W.Scroll.MoveTo(first);
        s.Drawn();
        s.I.ShowFound(slot);
        Assert.That(s.W.Scroll.First, Is.EqualTo(then));
        Assert.That(s.W.ShownOf(slot), Is.Not.Negative);
        Assert.That(s.Drawn().Slots, Has.Length.EqualTo(36));
    }

    [Test]
    public void TheBoxLooksTheSameUnderTheMouse()
    {
        var s = new Store();
        s.W.MouseMove(200, 60);
        s.W.MouseMove(SearchMiddle.X, SearchMiddle.Y);
        Assert.That((s.W.Hover.Part, s.W.Dirty), Is.EqualTo((StorePart.Search, false)));
        s.W.MouseMove(406, 83);
        Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Search), "its button lights up");
        s.W.SearchFocusChanged(true);
        Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Search));
        s.W.SearchChanged("a");
        Assert.That(s.W.Dirty, Is.False, "the field draws its own text; no hint stands in a field with the cursor");
        s.W.SearchFocusChanged(false);
        s.Drawn();
        s.W.SearchChanged("");
        Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Search), "the hint comes back");
    }

    // ---- scrolling

    [Test]
    public void TheWheelMovesARowForEachNotch()
    {
        var s = new Store();
        Assert.That(s.W.Wheel(100, 200, -1), Is.True);
        Assert.That(s.W.Scroll.First, Is.EqualTo(1));
        Assert.That(s.W.Wheel(409, 300, -99), Is.True);
        Assert.That(s.W.Scroll.First, Is.EqualTo(4));
        Assert.That(new[] { s.W.Wheel(200, 26, 1), s.W.Wheel(200, 83, 1), s.W.Wheel(-5, 0, 1) }, Is.All.False);
        Assert.That(s.W.Scroll.First, Is.EqualTo(4));
    }

    [Test]
    public void TheSlotUnderAScrolledPageIsTheHoveredOne()
    {
        var s = new Store(items: 60);
        var hovers = new List<StoreHit>();
        s.W.Hovered = (_, to) => hovers.Add(to);
        s.W.MouseMove(s.At(3).X, s.At(3).Y);
        s.W.Wheel(s.At(3).X, s.At(3).Y, -1);
        Assert.That(hovers, Is.EqualTo(new StoreHit[] { new(StorePart.Slot, 3), new(StorePart.Slot, 9) }));
        s.I.ShowFound(59);
        Assert.That(s.W.Hover, Is.EqualTo(new StoreHit(StorePart.Slot, 27)), "also after a jump the mouse did not make");
        s.RightClick(s.At(3));
        Assert.That(s.Take(), Is.EqualTo(new[] { "notifySlotUse(s27,1)" }));
    }

    [Test]
    public void TheThumbAndTheArrowsScroll()
    {
        var s = new Store();
        s.Down((409, 140));
        s.W.MouseMove(300, 700);
        Assert.That((s.W.Scroll.First, s.W.Pressing), Is.EqualTo((4, true)), "the held thumb follows the mouse beside the bar");
        s.Up((409, 440));
        s.Click(409, 110);
        Assert.That(s.W.Scroll.First, Is.EqualTo(3));
        s.Click(409, 103 + 370);
        Assert.That(s.W.Scroll.First, Is.EqualTo(4));
        s.Click(409, 130);
        Assert.That(s.W.Scroll.First, Is.EqualTo(3), "the track above the thumb");
    }

    [Test]
    public void AStoreThatFitsDoesNotScroll()
    {
        var s = new Store(36);
        s.W.Wheel(100, 200, -3);
        s.Click(409, 103 + 370);
        Assert.That((s.W.Scroll.First, s.W.Scroll.Last, s.W.Scroll.ThumbHeight), Is.EqualTo((0, 0, 0.0)));
    }

    // ---- what is drawn again

    [Test]
    public void OnlyWhatChangedIsDrawnAgain()
    {
        var s = new Store(items: 60);
        s.W.MouseMove(s.At(3).X, s.At(3).Y);
        Assert.That(s.Drawn(), Is.EqualTo((StoreDirty.Motion, Array.Empty<int>())), "the frame of the slot under the mouse");
        s.I.SlotChanged(7);
        Assert.That(s.Drawn(), Is.EqualTo((StoreDirty.None, new[] { 7 })));
        s.I.SlotChanged(50);
        Assert.That(s.W.Dirty, Is.False, "a slot that is scrolled out");
        s.I.SetMesos("12"); Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Texts));
        s.I.SetMesos("12"); Assert.That(s.W.Dirty, Is.False);
        s.I.SetCount("1/60"); Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Texts));
        s.I.SetCount("1/60"); Assert.That(s.W.Dirty, Is.False);
        s.W.Scroll.MoveTo(1);
        var (parts, slots) = s.Drawn();
        Assert.That((parts, slots.Length), Is.EqualTo((StoreDirty.Scroll | StoreDirty.Motion, 36)));
        s.W.Advance(1);
        Assert.That((s.W.Dirty, s.W.Counting), Is.EqualTo((false, false)), "nothing runs in a still window");
        int plays = s.W.ExpandPlays;
        s.I.PlayExpandEffect();
        Assert.That((s.W.ExpandPlays, s.Drawn().Parts), Is.EqualTo((plays + 1, StoreDirty.Motion)));
    }

    [Test]
    public void MovingTheMouseAllocatesNothing()
    {
        var s = new Store(items: 60);
        void Around() { for (int i = 0; i < 36; i++) s.W.MouseMove(s.At(i).X, s.At(i).Y); s.W.MouseMove(200, 83); s.W.MouseMove(70, 550); s.W.TakeDirty(); }
        for (int i = 0; i < 50; i++) Around();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 20; i++) Around();
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }

    [Test]
    public void ASlotsClockRunsAndItsEndDrawsTheSlot()
    {
        var s = new Store(items: 3);
        s.Clocks[1] = (1f, 2f);
        s.I.SlotChanged(1);
        s.Drawn();
        Assert.That((s.W.Counting, s.W.Cooldown(1)), Is.EqualTo((true, (1f, 2f))));
        s.W.Advance(0.5);
        Assert.That(s.Drawn(), Is.EqualTo((StoreDirty.Clocks, Array.Empty<int>())));
        s.W.Advance(0.6);
        Assert.That(s.W.TakeSlots(), Is.EqualTo(2UL));
        Assert.That((s.W.Counting, s.W.Cooldown(1)), Is.EqualTo((false, (0f, 0f))));
    }

    [Test]
    public void ThePartUnderTheMouseIsToldAgainWhenItsSlotIsFilledAgain()
    {
        var s = new Store(items: 3);
        s.W.MouseMove(s.At(1).X, s.At(1).Y);
        int told = 0;
        s.W.Hovered = (from, to) => { if (from == to) told++; };
        s.I.SlotChanged(1); s.I.SlotChanged(2);
        Assert.That(told, Is.EqualTo(1));
        s.I.SetSlots(66);
        Assert.That(told, Is.EqualTo(2));
    }

    /// <summary>A part looks pressed until the held mouse has left it once; back on it, it is a part under the mouse again, with its tooltip.</summary>
    [Test]
    public void AHeldPartLooksPressedOnlyUntilTheMouseLeavesIt()
    {
        var s = new Store(items: 3);
        double x = s.W.Buttons[0].X + 14;
        s.W.MouseMove(x, 550);
        s.W.MouseDown(x, 550);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((s.W.Hover, true)));
        s.W.MouseMove(200, 20);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((StoreHit.None, true)), "away");
        s.W.MouseMove(x, 550);
        Assert.That((s.W.Down, s.W.TooltipWaits), Is.EqualTo((StoreHit.None, false)), "back");
        Assert.That(s.W.Pressed, Is.EqualTo(s.W.Hover), "letting go is still its click");
        s.W.MouseUp(x, 550, false);
        s.W.MouseDown(x, 550);
        Assert.That(s.W.Down, Is.EqualTo(s.W.Hover), "a new press");
    }

    /// <summary>No tooltip comes while a button is held; the part the button is let go on shows its own.</summary>
    [Test]
    public void ThePartAPressEndsOnIsHoveredAgain()
    {
        var s = new Store(items: 3);
        var told = new List<string>();
        s.W.Hovered = (from, to) => told.Add($"{from.Part} {from.Index} > {to.Part} {to.Index} {(s.W.Pressing ? "held" : "free")}");
        s.W.MouseMove(s.W.Buttons[0].X + 14, 550);
        s.Down((s.W.Buttons[0].X + 14, 550));
        s.W.MouseMove(s.At(1).X, s.At(1).Y);
        s.Up(s.At(1));
        Assert.That(told, Is.EqualTo(new[] { "None 0 > Button 0 free", "Button 0 > Slot 1 held", "Slot 1 > Slot 1 free" }));
        Assert.That(s.Take(), Is.Empty);
        told.Clear();
        s.Click(s.At(1));
        Assert.That(told, Is.Empty, "a click where the mouse rests");
    }

    [Test]
    public void OnlyTheCountHasATextTooltip()
    {
        var s = new Store();
        Assert.That(s.W.TextTooltip(new(StorePart.Count))?.Text, Is.EqualTo("$s_inventory_slot_count"));
        foreach (var part in Enum.GetValues<StorePart>())
            if (part != StorePart.Count) Assert.That(s.W.TextTooltip(new(part)), Is.Null);
    }

    // ---- the names under the search field

    static Store Offering(int names)
    {
        var s = new Store(120, items: 48);
        s.W.SearchChanged("a");
        s.W.SearchFocusChanged(true);
        s.Drawn();
        s.I.SetCandidates(Enumerable.Range(0, names).Select(i => "name" + i).ToArray());
        return s;
    }
    static readonly (double X, double Y) ListUp = (StoreWindow.CandidateBarX + 5, StoreWindow.CandidateY + 5);
    static (double X, double Y) Row(int i) => (200, StoreWindow.CandidateY + (i + 0.5) * StoreWindow.CandidateHeight);

    [Test]
    public void TheCandidateListPicksANameAndScrolls()
    {
        var s = Offering(7);
        Assert.That((s.W.CandidateRows, s.W.List.Last), Is.EqualTo((5, 2)));
        Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Candidates));
        Assert.That(s.Hit(Row(1)), Is.EqualTo(new StoreHit(StorePart.Candidate, 1)), "it lies over the slots");
        Assert.That(s.W.Wheel(200, 110, -1));
        Assert.That((s.W.List.First, s.W.Scroll.First), Is.EqualTo((1, 0)), "the store under it stays");
        s.Click(ListUp);
        Assert.That(s.W.List.First, Is.Zero, "the list's own upper arrow");
        s.W.Wheel(200, 110, -5);
        Assert.That(s.W.List.First, Is.EqualTo(2));
        Assert.That(s.Take(), Is.Empty);

        s.Click(Row(1));
        Assert.That(s.Take(), Is.EqualTo(new[] { "text 'name3'", "focus False", "onSelected(name3)" }));
        Assert.That((s.W.SearchText, s.W.Candidates.Count), Is.EqualTo(("name3", 0)));
        Assert.That(s.Hit(Row(1)).Part, Is.Not.EqualTo(StorePart.Candidate), "the slots are free again");

        s.I.SetCandidates(new[] { "x" });
        s.W.SearchFocusChanged(true);
        s.W.SearchFocusChanged(false);
        Assert.That(s.W.Candidates, Is.Empty, "the focus goes: the list closes");
    }

    /// <summary>A press on the list's scroll bar takes the focus from the field and leaves the list open: the next press beside it
    /// closes it, on the window or not, and so do a field that is emptied and a search made with the enter key.</summary>
    [Test]
    public void ACandidateListNeverStaysOpen([Values("window", "outside", "emptied", "reopened", "searched")] string how)
    {
        var s = Offering(7);
        if (how == "emptied") { s.W.SearchChanged(""); Assert.That(s.W.Candidates, Is.Empty); return; }
        s.W.MouseMove(ListUp.X, ListUp.Y);
        s.W.SearchFocusChanged(false);
        s.Click(ListUp);
        Assert.That(s.W.Candidates.Count, Is.EqualTo(7), "its own scroll bar keeps it");
        if (how == "window") s.Down((StoreWindow.CountX + 5, StoreWindow.CountY + 5));
        else if (how == "outside") s.W.PressedOutside();
        else if (how == "searched") s.I.FocusWindow(true);
        else s.I.ClearSearch();
        Assert.That(s.W.Candidates, Is.Empty);
    }

    [Test]
    public void TheCandidateListsThumbKeepsItsSizeAndIsDragged([Values(6, 7, 300)] int names)
    {
        var s = Offering(names);
        var list = s.W.List;
        double top = StoreWindow.CandidateY + StoreWindow.ArrowHeight, end = StoreWindow.CandidateY + 5 * StoreWindow.CandidateHeight - StoreWindow.ArrowHeight;
        Assert.That((list.ThumbHeight, list.ThumbY), Is.EqualTo((40.0, top)));
        double x = StoreWindow.CandidateBarX + 12;
        Assert.That(s.Hit((x, top + 5)).Part, Is.EqualTo(StorePart.CandidateThumb));
        s.Down((x, top + 5));
        s.W.MouseMove(x - 200, 700);
        Assert.That((list.First, s.W.Scroll.First), Is.EqualTo((names - 5, 0)), "also with the mouse beside the bar");
        Assert.That(list.ThumbY + list.ThumbHeight, Is.EqualTo(end).Within(0.001), "the last name: it stands on the lower arrow");
        s.Up((x - 200, 700));
        s.W.MouseMove(x, top + 5);
        Assert.That(list.First, Is.EqualTo(names - 5), "let go");
        s.I.SetCandidates(new[] { "x" });
        Assert.That((list.ThumbHeight, list.First), Is.EqualTo((0.0, 0)));
    }

    /// <summary>The mouse over the list, and the list closing under it, bring the part that is there to the window's owner.</summary>
    [Test]
    public void TheSlotUnderAClosedListIsTheHoveredOne()
    {
        var s = Offering(3);
        s.W.MouseMove(Row(1).X, Row(1).Y);
        s.Drawn();
        s.W.MouseMove(Row(2).X, Row(2).Y);
        Assert.That(s.Drawn().Parts, Is.EqualTo(StoreDirty.Candidates), "the lit row changes");
        s.I.SetCandidates(Array.Empty<string>());
        Assert.That(s.W.Hover.Part, Is.EqualTo(StorePart.Slot));
        s.Drawn();
        s.I.SetCandidates(Array.Empty<string>());
        Assert.That(s.W.Dirty, Is.False, "it was closed");
    }
}
