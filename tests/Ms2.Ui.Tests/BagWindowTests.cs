using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag window without a movie (<see cref="BagWindow"/>): where its parts are, what the mouse does to them, and what is drawn again.</summary>
[TestFixture]
public class BagWindowTests
{
    sealed class Bag
    {
        public readonly BagWindow W = new();
        public IBagWindow I => W;
        public readonly List<string> Sent = new();
        public readonly HashSet<int> Items = new();
        public long Now = 1000;
        public int Wakes;

        public Bag(int slots = 48, int tabs = 3)
        {
            W.Clock = () => Now;
            W.Report = (name, args) => Sent.Add(name + "(" + string.Join(",", args) + ")");
            W.TabSelected = i => Sent.Add("tab " + i);
            W.SlotDrag = i => Sent.Add("drag " + i);
            W.WindowDrag = () => Sent.Add("bar down");
            W.WindowDrop = () => Sent.Add("bar up");
            W.CloseAsked = () => Sent.Add("close");
            W.SearchFocus = on => Sent.Add("focus " + on);
            W.SlotMembers = (slot, list) => { if (!Items.Contains(slot)) return false; list.Add(("itemID", 1)); list.Add(("iconPath", "a.png")); return true; };
            W.Changed = () => Wakes++;
            I.SetTabs(Enumerable.Range(0, tabs).Select(i => new BagTab("tab" + i, "tip" + i, i)).ToArray());
            I.SetSlots(slots);
            I.Start(0, false);
            Drawn();
            Sent.Clear();
        }

        /// <summary>Takes every mark, as the canvas does when it draws, and says what was marked.</summary>
        public (BagDirty Parts, int[] Slots) Drawn()
        {
            var parts = W.TakeDirty();
            ulong bits = W.TakeSlots();
            var slots = Enumerable.Range(0, BagWindow.ShownSlots).Where(i => (bits & 1UL << i) != 0).ToArray();
            foreach (int s in slots) W.ReadSlot(s);
            return (parts, slots);
        }

        public (double X, double Y) Mid(int shown) { var (x, y) = W.SlotPlace(shown); return (x + 30, y + 30); }
        public void Click(double x, double y, bool shift = false) { W.MouseDown(x, y); W.MouseUp(x, y, shift); }
        public void ClickSlot(int shown, bool shift = false) { var (x, y) = Mid(shown); Click(x, y, shift); }
        public string[] Take() { var s = Sent.ToArray(); Sent.Clear(); return s; }
    }

    const double BarX = BagWindow.ScrollX + 12;

    /// <summary>A part looks pressed until the held mouse has left it once; back on it, it is a part under the mouse again, with its tooltip.</summary>
    [Test]
    public void AHeldPartLooksPressedOnlyUntilTheMouseLeavesIt()
    {
        var b = new Bag();
        b.W.MouseMove(20, 70);
        b.W.MouseDown(20, 70);
        Assert.That((b.W.Down, b.W.TooltipWaits), Is.EqualTo((b.W.Hover, true)));
        b.W.MouseMove(300, 20);
        Assert.That((b.W.Down, b.W.TooltipWaits), Is.EqualTo((BagHit.None, true)), "away");
        b.W.MouseMove(20, 70);
        Assert.That((b.W.Down, b.W.TooltipWaits), Is.EqualTo((BagHit.None, false)), "back");
        Assert.That(b.W.Pressed, Is.EqualTo(b.W.Hover), "letting go is still its click");
        b.W.MouseUp(20, 70, false);
        b.W.MouseDown(20, 70);
        Assert.That(b.W.Down, Is.EqualTo(b.W.Hover), "a new press");
    }

    /// <summary>No tooltip comes while a button is held; the part the button is let go on shows its own.</summary>
    [Test]
    public void ThePartAPressEndsOnIsHoveredAgain()
    {
        var b = new Bag();
        b.Items.Add(1);
        var told = new List<string>();
        b.W.Hovered = (from, to) => told.Add($"{from.Part} {from.Index} > {to.Part} {to.Index} {(b.W.Pressing ? "held" : "free")}");
        b.W.MouseMove(20, 70);
        b.W.MouseDown(20, 70);
        b.W.MouseMove(b.Mid(1).X, b.Mid(1).Y);
        b.W.MouseUp(b.Mid(1).X, b.Mid(1).Y, false);
        Assert.That(told, Is.EqualTo(new[] { "None 0 > Tab 0 free", "Tab 0 > Slot 1 held", "Slot 1 > Slot 1 free" }));
        Assert.That(b.Take(), Is.Empty);
        told.Clear();
        b.ClickSlot(1);
        Assert.That(told, Is.Empty, "a click where the mouse rests");
    }

    [Test]
    public void EveryPartIsFoundAtItsPlace()
    {
        var b = new Bag(60);
        Assert.Multiple(() =>
        {
            Assert.That(b.W.HitTest(-1, 10).Part, Is.EqualTo(BagPart.None));
            Assert.That(b.W.HitTest(300, 20).Part, Is.EqualTo(BagPart.DragBar));
            Assert.That(b.W.HitTest(555, 30).Part, Is.EqualTo(BagPart.Close), "the close button lies over the title bar");
            Assert.That(b.W.HitTest(20, 64 + 31 * 2 + 1), Is.EqualTo(new BagHit(BagPart.Tab, 2)));
            Assert.That(b.W.HitTest(20, 64 + 31 * 3 + 1).Part, Is.EqualTo(BagPart.Body), "no fourth tab");
            Assert.That(b.W.HitTest(300, 80).Part, Is.EqualTo(BagPart.Search));
            Assert.That(b.W.HitTest(548, 80).Part, Is.EqualTo(BagPart.SearchGo));
            Assert.That(b.W.HitTest(161, 100), Is.EqualTo(new BagHit(BagPart.Slot, 0)));
            Assert.That(b.W.HitTest(161 + 61, 100).Part, Is.EqualTo(BagPart.Body), "between two slots");
            Assert.That(b.W.HitTest(161 + 63 * 5, 100 + 63 * 7), Is.EqualTo(new BagHit(BagPart.Slot, 47)));
            Assert.That(b.W.HitTest(BarX, 101).Part, Is.EqualTo(BagPart.ScrollUp));
            Assert.That(b.W.HitTest(BarX, 602).Part, Is.EqualTo(BagPart.ScrollDown));
            Assert.That(b.W.HitTest(BarX, 130).Part, Is.EqualTo(BagPart.Thumb));
            Assert.That(b.W.HitTest(BarX, 570).Part, Is.EqualTo(BagPart.Track));
            Assert.That(b.W.HitTest(180, 620).Part, Is.EqualTo(BagPart.Count));
            Assert.That(b.W.HitTest(24, 664), Is.EqualTo(new BagHit(BagPart.Button, 0)));
        });
        var small = new Bag(20);
        Assert.That(small.W.HitTest(161 + 63 * 2, 100 + 63 * 3).Part, Is.EqualTo(BagPart.Body), "past the bag's last slot");
    }

    [Test]
    public void AButtonOnTheReleaseIsAClickAndOneLeftBeforeIsNone()
    {
        var b = new Bag();
        b.Click(24, 664);
        Assert.That(b.Take(), Is.EqualTo(new[] { "onClickItemEnchant()" }));
        b.W.MouseDown(24, 664);
        b.W.MouseUp(300, 640, false);
        Assert.That(b.Take(), Is.Empty, "released beside it");
        b.I.SetButtons(new Ms2.Net.Packets.InventoryButtonState(false, false, false, "", false, false, false, false, "", false, ""));
        b.Click(24, 664);
        Assert.That(b.Take(), Is.Empty, "a disabled button");
        b.Click(396, 664);
        Assert.That(b.Take(), Is.EqualTo(new[] { "onClickSlotExpand(tab0)" }), "the expansion goes out with its tab");
    }

    [Test]
    public void HiddenButtonsCloseTheirGapAndTheBlockStaysCentred()
    {
        var b = new Bag();
        b.I.HideButton("m_itemRemakeOption");
        b.I.LayoutButtons();
        Assert.That(b.W.ButtonPlace(b.W.Buttons[2]), Is.EqualTo((23.0, 703.0)), "the third moves to the second row");
        Assert.That(b.W.ButtonPlace(b.W.Buttons[4]).Y, Is.EqualTo(663), "two columns still have four rows");
        b.I.HideButton("m_itemLock"); b.I.HideButton("m_range");
        b.I.LayoutButtons();
        Assert.That(b.W.ButtonPlace(b.W.Buttons[0]).Y, Is.EqualTo(683), "three rows: half a row lower");
        Assert.That(b.W.HitTest(24, 684), Is.EqualTo(new BagHit(BagPart.Button, 0)));
    }

    [Test]
    public void ATabIsSelectedOnTheReleaseAndTheBagStartsAtItsTop()
    {
        var b = new Bag(120);
        b.W.ScrollToRow(3);
        b.W.MouseDown(20, 64 + 31 + 5);
        Assert.That(b.Take(), Is.Empty);
        b.W.MouseUp(20, 64 + 31 + 5, false);
        Assert.That(b.Take(), Is.EqualTo(new[] { "tab 1" }));
        Assert.That((b.W.SelectedTab, b.W.FirstRow), Is.EqualTo((1, 0)));
        b.Click(20, 64 + 31 + 5);
        Assert.That(b.Take(), Is.Empty, "the selected tab again");
    }

    [Test]
    public void SlotClicksReachTheControllerAsTheMovieSendsThem()
    {
        var b = new Bag();
        b.ClickSlot(4);
        Assert.That(b.Take(), Is.Empty, "one click");
        b.Now += 200; b.ClickSlot(4);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotUse(InventoryDialog.4,0)" }), "a double click, also on an empty slot");
        b.Now += 100; b.ClickSlot(4);
        Assert.That(b.Take(), Is.Empty, "the third click starts a new pair");
        b.Now += 1000; b.ClickSlot(4); b.Now += 301; b.ClickSlot(4);
        Assert.That(b.Take(), Is.Empty, "too slow");
        b.Now += 1000; b.ClickSlot(4); b.Now += 50; b.ClickSlot(5);
        Assert.That(b.Take(), Is.Empty, "two slots");
        b.Now += 1000; b.ClickSlot(6, shift: true);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotShiftClick(InventoryDialog.6)" }));
        b.Now += 50; b.ClickSlot(6, shift: true);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotUse(InventoryDialog.6,0)" }), "a double click with shift");
    }

    [Test]
    public void ARightClickUsesTheSlotOnceAndOnlyWhereItWasPressed()
    {
        var b = new Bag();
        var (x, y) = b.Mid(3);
        b.W.RightDown(x, y); b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotUse(InventoryDialog.3,1)" }));
        b.Now += 100; b.W.RightDown(x, y); b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.Empty, "the second of two fast ones");
        b.Now += 1000; b.W.RightDown(x, y); b.W.RightUp(x + 63, y);
        Assert.That(b.Take(), Is.Empty, "released on the next slot");
        b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.Empty, "a release without its press");
        b.W.RightDown(x, y); b.W.MouseGone(); b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.Empty, "the window was left in between");
    }

    /// <summary>The bag changes while the mouse is busy on a slot (a packet, a sort, another tab): what now lies there is not the
    /// item the player clicked, so it is neither used nor picked up.</summary>
    [Test]
    public void AnItemThatTookTheSlotDuringAClickIsNotUsed()
    {
        var b = new Bag();
        long item = 10;
        b.W.ItemAt = slot => slot == 2 ? item : 0;
        b.Items.Add(2);
        b.I.SlotChanged(2);
        var (x, y) = b.Mid(2);

        b.ClickSlot(2); item = 11; b.Now += 100; b.ClickSlot(2);
        Assert.That(b.Take(), Is.Empty, "between the two clicks of a double click");
        b.Now += 100; b.ClickSlot(2);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotUse(InventoryDialog.2,0)" }), "two clicks on the new item are for it");

        b.Now += 1000; b.ClickSlot(2); b.Now += 100;
        b.W.MouseDown(x, y); item = 12; b.W.MouseUp(x, y, false);
        Assert.That(b.Take(), Is.Empty, "between the press and the release of the second click");
        b.Now += 1000; b.W.MouseDown(x, y); item = 13; b.W.MouseUp(x, y, true);
        Assert.That(b.Take(), Is.Empty, "a click with shift");

        b.W.RightDown(x, y); item = 14; b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.Empty, "a right click");
        b.W.RightDown(x, y); b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.EqualTo(new[] { "notifySlotUse(InventoryDialog.2,1)" }));
        item = 15; b.Now += 100; b.W.RightDown(x, y); item = 0; b.W.RightUp(x, y);
        Assert.That(b.Take(), Is.Empty, "a stack that is used up");

        item = 16; b.Now += 1000; b.W.MouseDown(x, y); item = 17; b.W.MouseMove(x + 10, y); b.W.MouseUp(x + 10, y, false);
        Assert.That(b.Take(), Is.Empty, "between the press and the start of a drag");
        b.W.MouseDown(x, y); b.W.MouseMove(x + 10, y);
        Assert.That(b.Take(), Is.EqualTo(new[] { "drag 2" }));
    }

    [Test]
    public void AnItemIsPickedUpAfterFourPixelsAndAnEmptySlotNever()
    {
        var b = new Bag();
        b.Items.Add(2);
        b.I.SlotChanged(2);
        var (x, y) = b.Mid(2);
        b.W.MouseDown(x, y); b.W.MouseMove(x + 3, y + 3);
        Assert.That(b.Take(), Is.Empty);
        b.W.MouseMove(x + 4, y);
        Assert.That(b.Take(), Is.EqualTo(new[] { "drag 2" }));
        b.W.MouseUp(x + 4, y, false);
        (x, y) = b.Mid(3);
        b.W.MouseDown(x, y); b.W.MouseMove(x + 20, y); b.W.MouseUp(x + 20, y, false);
        Assert.That(b.Take(), Is.Empty);
    }

    [Test]
    public void TheTitleBarDragsTheWindowUnlessItIsHeldInPlace()
    {
        var b = new Bag();
        b.Click(200, 20);
        Assert.That(b.Take(), Is.EqualTo(new[] { "bar down", "bar up" }));
        b.W.MouseDown(200, 20); b.W.MouseGone();
        Assert.That(b.Take(), Is.EqualTo(new[] { "bar down", "bar up" }), "a window that is taken away lets go");
        b.I.SetCanDrag(false);
        b.Click(200, 20);
        Assert.That(b.Take(), Is.Empty);
        b.Click(555, 30);
        Assert.That(b.Take(), Is.EqualTo(new[] { "close" }));
    }

    [Test]
    public void TheBarTheWheelAndTheThumbScrollByRows()
    {
        var b = new Bag(120);   // 20 rows, 8 shown
        int speed = UiScrollOptions.DefaultStep;
        b.W.ScrollSpeed = () => speed;
        Assert.That(b.W.LastRow, Is.EqualTo(12));
        b.Click(BarX, 595);
        Assert.That(b.W.FirstRow, Is.EqualTo(1), "the lower arrow");
        b.Click(BarX, 105);
        Assert.That(b.W.FirstRow, Is.EqualTo(0), "the upper arrow");
        b.Click(BarX, 560);
        Assert.That(b.W.FirstRow, Is.EqualTo(1), "the track under the thumb");
        Assert.That(b.W.Wheel(300, 300, -1), Is.True);
        Assert.That(b.W.FirstRow, Is.EqualTo(2));
        speed = 3;
        b.W.Wheel(300, 300, -1);
        Assert.That(b.W.FirstRow, Is.EqualTo(3), "one row a step: the scroll speed option is in the number of steps");
        b.W.Wheel(300, 300, 9);
        Assert.That(b.W.FirstRow, Is.EqualTo(0), "stops at the top");
        Assert.That(b.W.Wheel(30, 80, -1), Is.False, "not over the tabs");

        double top = b.W.ThumbY;
        b.W.MouseDown(BarX, top + 10);
        b.W.MouseMove(BarX, 2000);
        Assert.That(b.W.FirstRow, Is.EqualTo(12), "the thumb pulled to the end");
        b.W.MouseMove(BarX, top + 10);
        Assert.That(b.W.FirstRow, Is.EqualTo(0), "and back");
        b.W.MouseUp(BarX, top + 10, false);
        b.W.MouseMove(BarX, 500);
        Assert.That(b.W.FirstRow, Is.EqualTo(0), "let go");
    }

    [Test]
    public void AHeldArrowRepeatsAfterItsWaitAndStopsWithTheButton()
    {
        var b = new Bag(240);
        b.W.ScrollSpeed = () => UiScrollOptions.DefaultStep;
        b.W.MouseDown(BarX, 595);
        Assert.That((b.W.FirstRow, b.W.Counting), Is.EqualTo((1, true)));
        b.W.Advance(0.49);
        Assert.That(b.W.FirstRow, Is.EqualTo(1));
        b.W.Advance(0.02);
        Assert.That(b.W.FirstRow, Is.EqualTo(2));
        b.W.Advance(0.2);
        Assert.That(b.W.FirstRow, Is.EqualTo(3));
        b.W.MouseMove(300, 300);
        b.W.Advance(1);
        Assert.That(b.W.FirstRow, Is.EqualTo(3), "the mouse is off the arrow");
        b.W.MouseUp(300, 300, false);
        b.W.Advance(1);
        Assert.That((b.W.FirstRow, b.W.Counting), Is.EqualTo((3, false)));
        b.W.MouseDown(BarX, 595);
        b.W.MouseGone();
        b.W.Advance(5);
        Assert.That((b.W.FirstRow, b.W.Counting), Is.EqualTo((4, false)), "a window that is taken away stops too");
    }

    [Test]
    public void TheCandidateListPicksANameAndScrolls()
    {
        var b = new Bag();
        b.W.SearchChanged("a");
        b.W.SearchFocusChanged(true);
        b.I.SetCandidates(Enumerable.Range(0, 7).Select(i => "name" + i).ToArray());
        Assert.That((b.W.CandidateRows, b.W.LastCandidate), Is.EqualTo((5, 2)));
        Assert.That(b.W.HitTest(200, 99 + 26), Is.EqualTo(new BagHit(BagPart.Candidate, 1)), "it lies over the slots");
        b.W.Wheel(200, 110, -1);
        Assert.That(b.W.FirstCandidate, Is.EqualTo(1));
        b.Click(BagWindow.CandidateBarX + 5, 99 + 5);
        Assert.That(b.W.FirstCandidate, Is.EqualTo(0), "the list's own upper arrow");
        b.W.Wheel(200, 110, -5);
        Assert.That(b.W.FirstCandidate, Is.EqualTo(2));
        Assert.That(b.Take(), Is.Empty);

        b.Click(200, 99 + 26 + 5);
        Assert.That(b.Take(), Is.EqualTo(new[] { "focus False", "onSelected(name3)" }));
        Assert.That((b.W.SearchText, b.W.Candidates.Count), Is.EqualTo(("name3", 0)));
        b.Click(BagWindow.GoX + 5, BagWindow.GoY + 5);
        Assert.That(b.Take(), Is.EqualTo(new[] { "onItemSearch(name3)" }));

        b.I.SetCandidates(new[] { "x" });
        b.W.SearchFocusChanged(false);
        Assert.That(b.W.Candidates, Is.Empty, "the focus goes: the list closes");
    }

    [Test]
    public void TheSearchBoxsEdgeTakesTheCursorToo()
    {
        var b = new Bag();
        b.W.MouseDown(BagWindow.SearchX + 3, BagWindow.SearchY + 3);
        Assert.That(b.Sent, Does.Contain("focus True"));
        b.W.MouseUp(BagWindow.SearchX + 3, BagWindow.SearchY + 3, false);
        b.W.SearchFocusChanged(true);
        b.Sent.Clear();
        b.W.MouseDown(BagWindow.SearchX + 3, BagWindow.SearchY + 3);
        Assert.That(b.Sent, Is.Empty, "it has the cursor already");
    }

    /// <summary>A press on the list's scroll bar takes the focus from the field and leaves the list open: the next press beside it
    /// closes it, on the window or not, and so does a field that is emptied.</summary>
    [Test]
    public void ACandidateListNeverStaysOpen([Values("window", "outside", "emptied", "reopened", "searched")] string how)
    {
        var b = new Bag();
        b.W.SearchChanged("a");
        b.W.SearchFocusChanged(true);
        b.I.SetCandidates(Enumerable.Range(0, 7).Select(i => "name" + i).ToArray());
        if (how == "emptied") { b.W.SearchChanged(""); Assert.That(b.W.Candidates, Is.Empty); return; }
        b.W.MouseMove(BagWindow.CandidateBarX + 5, 99 + 5);
        b.W.SearchFocusChanged(false);
        b.Click(BagWindow.CandidateBarX + 5, 99 + 5);
        Assert.That(b.W.Candidates.Count, Is.EqualTo(7), "its own scroll bar keeps it");
        if (how == "window") b.W.MouseDown(BagWindow.CountX + 5, BagWindow.CountY + 5);
        else if (how == "outside") b.W.PressedOutside();
        else if (how == "searched") b.I.FocusWindow(true);   // the enter key's search, the mouse still on the list
        else b.I.ClearSearch();
        Assert.That(b.W.Candidates, Is.Empty);
    }

    /// <summary>The hint stands in an empty field without the focus, so a text that comes or goes then draws the field again.</summary>
    [Test]
    public void ATextSetWithoutTheFocusDrawsTheSearchField()
    {
        var b = new Bag();
        b.W.SearchChanged("a");
        Assert.That(b.Drawn().Parts, Is.EqualTo(BagDirty.Search));
        b.I.ClearSearch();
        Assert.That(b.Drawn().Parts, Is.EqualTo(BagDirty.Search));
        b.I.ClearSearch();
        Assert.That(b.W.Dirty, Is.False, "it was empty");
    }

    [Test]
    public void AScrollToAFoundRowBringsTheMouseToAnotherSlot()
    {
        var b = new Bag(120);
        var (x, y) = b.Mid(3);
        b.W.MouseMove(x, y);
        Assert.That(b.W.Hover, Is.EqualTo(new BagHit(BagPart.Slot, 3)));
        b.W.ScrollToRow(5);
        Assert.That(b.W.Hover, Is.EqualTo(new BagHit(BagPart.Slot, 3 + 5 * BagWindow.Columns)));
    }

    [Test]
    public void TheCandidateListsThumbKeepsItsSize([Values(6, 7, 300)] int names)
    {
        var b = new Bag();
        b.W.SearchFocusChanged(true);
        b.I.SetCandidates(Enumerable.Range(0, names).Select(i => "name" + i).ToArray());
        Assert.That((b.W.CandidateThumbHeight, b.W.CandidateThumbY), Is.EqualTo((40.0, BagWindow.ArrowHeight)));
        b.W.Wheel(200, 110, -names);
        Assert.That(b.W.CandidateThumbY + b.W.CandidateThumbHeight, Is.EqualTo(b.W.CandidateDownY), "the last name: it stands on the lower arrow");
        b.I.SetCandidates(new[] { "x" });
        Assert.That(b.W.CandidateThumbHeight, Is.Zero);
    }

    static BagSlotLook LookOf(params (string, object)[] members)
    {
        var look = new BagSlotLook();
        look.Read(members.ToList());
        return look;
    }

    [Test]
    public void APetsFramesLeaveItsIconLessRoom()
    {
        (double, double) Icon(params (string, object)[] more) => LookOf(more.Prepend(("iconPath", "a.png")).ToArray()) is var l ? (l.IconAt, l.IconSize) : default;
        Assert.Multiple(() =>
        {
            Assert.That(Icon(), Is.EqualTo((0.0, 60.0)));
            Assert.That(Icon(("itemPet", true)), Is.EqualTo((0.0, 60.0)), "the paw alone takes no room");
            Assert.That(Icon(("itemPetRank", 3)), Is.EqualTo((2.0, 56.0)));
            Assert.That(Icon(("itemPetSkin", true)), Is.EqualTo((11.0, 38.0)));
        });
        var again = LookOf(("iconPath", "a.png"), ("itemPetRank", 3));
        again.Read(new() { ("iconPath", "b.png") });
        Assert.That((again.IconAt, again.IconSize), Is.EqualTo((0.0, 60.0)), "the slot's next item");
    }

    [Test]
    public void OnlyThePetSkinFrameWaitsForTheIcon()
    {
        var look = LookOf(("iconPath", "a.png"), ("itemPetSkin", true), ("itemPetRank", 2), ("itemEquip", true), ("itemLock", true), ("itemCount", "7"), ("itemPet", true));
        Assert.That(look.Over.Where(l => l.NeedsIcon).Select(l => l.Symbol), Is.EqualTo(new[] { "export_slot_pet_skin_frame" }));
    }

    /// <summary>A window that prepares <see cref="BagSlotLook.Symbols"/> has every picture of every slot before it opens: one that is
    /// first made when it is drawn costs that frame, and is not in the check that decides whether the window can open.</summary>
    [Test]
    public void EveryPictureASlotCanShowIsOneTheWindowPrepares()
    {
        var shown = new HashSet<string>();
        void Read(params (string, object)[] members) { var l = LookOf(members); foreach (var layer in l.Under.Concat(l.Over)) shown.Add(layer.Symbol); }
        for (int i = 0; i <= 8; i++)
        {
            Read(("itemGrade", i));
            Read(("itemPetRank", i));
            Read(("ugctag", i));
        }
        foreach (string flag in new[] { "itemPet", "itemCash", "itemSkin", "questProgress", "questBeginAble", "itemPcBang", "itemVIP", "itemWedding", "itemIconLock",
            "itemIconUnLock", "itemPiece", "itemLock", "itemConditionLock", "disable", "itemSeal", "itemNew", "itemEquip", "itemSummon", "itemEvent", "updateIconSearchOn", "itemPetSkin" })
            Read((flag, true));
        Read(("unlimited", 3), ("enchant", 12), ("itemCount", "7"), ("itemSeason", "2"));
        Assert.That(shown, Is.EquivalentTo(BagSlotLook.Symbols));
    }

    [Test]
    public void TheSlotsAreHitWhereTheLayoutPutsThem()
    {
        var b = new Bag();
        b.W.PlaceSlots(162, 101);
        Assert.That(b.W.SlotPlace(7), Is.EqualTo((162.0 + 63, 101.0 + 63)));
        Assert.That(b.W.HitTest(161.5, 110).Part, Is.EqualTo(BagPart.Body));
        Assert.That(b.W.HitTest(162 + 59.5, 101 + 59.5), Is.EqualTo(new BagHit(BagPart.Slot, 0)));
        Assert.That(b.W.HitTest(162 + 63 * 5 + 59.5, 101 + 63 * 7 + 59.5), Is.EqualTo(new BagHit(BagPart.Slot, 47)));

        b.W.PlaceSlots(162, 101, 1);
        Assert.That(b.W.SlotPlace(0), Is.EqualTo((162.0, 102.0)), "every row shows");
        Assert.That(b.W.HitTest(170, 101.5).Part, Is.EqualTo(BagPart.Body));
        b.I.SetSlots(60);
        Assert.That(b.W.SlotPlace(0), Is.EqualTo((162.0, 101.0)), "it scrolls");
    }

    [Test]
    public void OnlyWhatChangedIsDrawnAgain()
    {
        var b = new Bag(120);
        Assert.That(b.W.Dirty, Is.False);
        b.I.SlotChanged(7);
        var (parts, slots) = b.Drawn();
        Assert.That(parts, Is.EqualTo(BagDirty.None));
        Assert.That(slots, Is.EqualTo(new[] { 7 }));
        b.I.SlotChanged(100);
        Assert.That(b.W.Dirty, Is.False, "a slot that is scrolled away");
        b.W.ScrollToRow(12);
        (parts, slots) = b.Drawn();
        Assert.That((parts, slots.Length), Is.EqualTo((BagDirty.Scroll, 48)));
        b.I.SlotChanged(100);
        Assert.That(b.Drawn().Slots, Is.EqualTo(new[] { 100 - 72 }));
        b.I.SetMesos("5");
        Assert.That(b.Drawn(), Is.EqualTo((BagDirty.Texts, Array.Empty<int>())).Using<(BagDirty, int[])>((a, c) => a.Item1 == c.Item1 && a.Item2.SequenceEqual(c.Item2)));
        b.I.SetMesos("5");
        Assert.That(b.W.Dirty, Is.False, "the same amount");
        b.W.MouseMove(20, 70); b.Drawn(); b.W.MouseMove(21, 71);
        Assert.That(b.W.Dirty, Is.False, "a move inside a part");
        b.W.SetDragged(75);
        Assert.That(b.Drawn().Slots, Is.EqualTo(new[] { 3 }));
        b.W.SetDragged(-1);
        Assert.That(b.Drawn().Slots, Is.EqualTo(new[] { 3 }), "its icon is bright again");
    }

    [Test]
    public void TheCanvasIsWokenOnceUntilItDraws()
    {
        var b = new Bag();
        b.Wakes = 0;
        b.I.SetMesos("1"); b.I.SetExpandText("2"); b.I.SlotChanged(3); b.I.SlotChanged(4);
        Assert.That(b.Wakes, Is.EqualTo(1));
        b.Drawn();
        b.I.SlotChanged(4);
        Assert.That(b.Wakes, Is.EqualTo(2));
    }

    [Test]
    public void ACooldownDrawsItsSlotOnlyAtItsSteps()
    {
        var b = new Bag();
        b.I.CooldownStart(5, 60, 120);
        Assert.That(b.W.Counting, Is.True);
        b.Drawn();
        b.W.Advance(0.25);
        int draws = 0;
        b.Drawn();
        for (int i = 0; i < 100; i++) { b.W.Advance(0.01); var (parts, slots) = b.Drawn(); Assert.That(slots, Is.Empty, "the slot itself stays as it is"); if ((parts & BagDirty.Clocks) != 0) draws++; }
        Assert.That(draws, Is.InRange(1, 2), "one second of a two minute cooldown");
        b.W.Advance(100);
        Assert.That(b.Drawn().Slots, Is.EqualTo(new[] { 5 }), "its end is drawn");
        Assert.That((b.W.Counting, b.W.Cooldown(5)), Is.EqualTo((false, (0f, 0f))));
        b.I.CooldownStart(5, 10, 10);
        b.I.SetSlots(48);
        Assert.That(b.W.Counting, Is.False, "another tab's slots");
    }

    [Test]
    public void AnIdleBagAllocatesNothing()
    {
        var b = new Bag();
        b.I.CooldownStart(5, 6000, 6000);
        b.Drawn();
        var (x, y) = b.Mid(9);
        void Turn(int n) { for (int i = 0; i < n; i++) { b.W.Advance(0.0001); b.W.MouseMove(x + i % 3, y); } }
        Turn(50); b.Drawn();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Turn(1000);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        Assert.That(b.W.Dirty, Is.False);
    }
}
