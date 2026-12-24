using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The native bag's input on its own stage: search field, tooltips, motion, resets, and what an idle one costs.</summary>
public partial class InventoryTests
{
    static (BagWindowHost N, InventoryController C, UiModel M, List<string> Out) NativeDragBag(int slots, Func<UiModel, EquipItem[]> items, ItemBook book = null)
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        book ??= new ItemBook();
        (book.TabOf, book.BaseSlots) = (i => i / 10000000, _ => slots);
        book.Apply(new ItemMessage.LoadTab(2, items(model)));
        var (n, _, c) = LoadNative(model, book);
        Assert.That(c.ShowTab(2), Is.True);
        c.Process();
        var o = new List<string>();
        var ext = n.Player.External;
        n.Player.External = (id, args) => { o.Add(id == "Tooltip" ? (string)args[0] : args[0] as string ?? id); return ext(id, args); };
        return (n, c, model, o);
    }

    static (double X, double Y) OnStage(BagWindowHost n, double x, double y) => n.Entity.LocalToGlobal(x, y);
    static void MoveTo(BagWindowHost n, double lx, double ly) { var (x, y) = OnStage(n, lx, ly); n.Player.MouseMove(x, y); }
    static void MoveToSlot(BagWindowHost n, int shown) { var (x, y) = n.Window.SlotPlace(shown); MoveTo(n, x + 30, y + 30); }

    /// <summary>What a finger finds in the native bag: an item with its double click, an empty slot without, the bar and the ground.</summary>
    [Test, GameData]
    public void AFingerFindsTheNativeBagsParts()
    {
        Packs();
        var (n, _, _, _) = NativeDragBag(96, m => Named(m, 1) is { Length: > 0 } ids ? new[] { Bag(ids[0], 60, 0, 1) } : Array.Empty<EquipItem>());
        WindowLook At(double x, double y) { var (sx, sy) = OnStage(n, x, y); return n.Look(sx, sy); }
        var (ax, ay) = n.Window.SlotPlace(0);
        var item = At(ax + 30, ay + 30);
        Assert.That((item.Hit, item.Spot, item.Row, item.Double, item.Right), Is.EqualTo((FingerHit.Target, FingerSpot.Slot, BagWindow.SlotStep, true, true)));
        var (bx, by) = n.Window.SlotPlace(1);
        Assert.That((At(bx + 30, by + 30).Hit, At(bx + 30, by + 30).Double), Is.EqualTo((FingerHit.Target, false)));
        Assert.That(At(BagWindow.ScrollX + 12, BagWindow.ScrollY + BagWindow.ArrowHeight + 5).Spot, Is.EqualTo(FingerSpot.Handle));
        Assert.That(At(BagWindow.CloseX + 13, BagWindow.CloseY + 13).Hit, Is.EqualTo(FingerHit.Target));
        Assert.That(At(-20, -20).Hit, Is.EqualTo(FingerHit.None));
    }

    /// <summary>A notch moves the bag by the lines of the scroll speed option, once and not by their square.</summary>
    [Test, GameData]
    public void AWheelNotchMovesTheNativeBagByTheLinesOfTheOption()
    {
        Packs();
        var (n, _, model, _) = NativeDragBag(96, _ => Array.Empty<EquipItem>());
        model.UiScrollSpeed = () => 3;
        Assert.That(n.Window.LastRow, Is.GreaterThan(6));
        MoveToSlot(n, 0); n.Player.Tick();
        Assert.That(UiScrollPolicy.DispatchWheel(n.Player, -1, 3), Is.EqualTo(3));
        n.Player.Tick();
        Assert.That(n.Window.FirstRow, Is.EqualTo(3));
        n.Player.Wheel(-1); n.Player.Tick();
        Assert.That(n.Window.FirstRow, Is.EqualTo(4), "a finger's step");
    }

    /// <summary>The same in the client's own movie: a slot says it is one, and the list under it scrolls by its rows.</summary>
    [Test, GameData]
    public void AFingerFindsTheMovieBagsSlot()
    {
        Packs();
        var (h, c, _) = Load();
        AsDisplayObject Find(AsDisplayObject o)
        {
            if (o != h.Player.Stage && Rt.ToString(h.Get(o, "binding")) == "InventoryDialog.0") return o;
            if (o is AsContainer k) foreach (var d in k.Children.ToList()) if (Find(d) is { } found) return found;
            return null;
        }
        var b = Find((AsDisplayObject)h.Entity).GetBounds(null);
        var look = WindowTargets.At(h.Player, (AsDisplayObject)h.Entity, c.Movie, b.X + b.W / 2, b.Y + b.H / 2);
        Assert.That((look.Hit, look.Spot, look.Double, look.Right), Is.EqualTo((FingerHit.Target, FingerSpot.Slot, true, true)));
        Assert.That(look.Row, Is.InRange(20, 200));
    }

    [Test, GameData]
    public void ANameTypedIntoTheNativeBagIsListedPickedAndFound()
    {
        Packs();
        int[] ids = null;
        var (n, c, model, _) = NativeDragBag(96, m =>
        {
            ids = Named(m, 2);
            return ids.Length < 2 ? Array.Empty<EquipItem>() : new[] { Bag(ids[1], 60, 0, 1), Bag(ids[0], 61, 73, 1), Bag(ids[0], 62, 61, 1) };
        });
        if (ids.Length < 2) Assert.Ignore("too few named items in this data");
        var boxes = new List<MessageBoxData>(); c.ShowBox = boxes.Add;
        string name = Name(model, c, 61);
        ClickAt(n, BagWindow.SearchX + 40, BagWindow.SearchY + 15);
        Assert.That(n.Player.Focus, Is.SameAs(n.Search));
        Assert.That(n.Window.SearchFocused, Is.True);
        n.Player.TypeText(name);
        Assert.That(n.Window.SearchText, Is.EqualTo(n.Search.text));
        Assert.That(n.Window.Candidates, Does.Contain(name));
        int row = n.Window.Candidates.ToList().IndexOf(name);
        n.Player.TypeText("");
        ClickAt(n, BagWindow.CandidateX + 40, BagWindow.CandidateY + (row + 0.5) * BagWindow.CandidateHeight);
        Assert.That((n.Search.text, n.Window.Candidates.Count), Is.EqualTo((name, 0)), "the pick fills the field and closes the list");
        Assert.That(c.SearchText, Is.Empty, "it does not search yet");
        ClickAt(n, BagWindow.GoX + 5, BagWindow.GoY + 5);
        Assert.That(boxes, Is.Empty);
        Assert.That(n.Window.FirstRow, Is.EqualTo(n.Window.LastRow), "slot 61's row, as far as the bag scrolls");
        ulong marked = 0;
        for (int i = 0; i < BagWindow.ShownSlots; i++) if (n.Window.ReadSlot(i).Over.Any(l => l.Symbol == "export_slot_search_on")) marked |= 1UL << i;
        int first = n.Window.FirstRow * BagWindow.Columns;
        Assert.That(marked, Is.EqualTo(1UL << 61 - first | 1UL << 73 - first), "both of the name are marked");
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AClickBesideTheNativeSearchFieldClosesItsList()
    {
        Packs();
        int[] ids = null;
        var (n, c, model, _) = NativeDragBag(48, m => (ids = Named(m, 1)).Select(id => Bag(id, 60, 0, 1)).ToArray());
        if (ids.Length < 1) Assert.Ignore("no named item in this data");
        ClickAt(n, BagWindow.SearchX + 40, BagWindow.SearchY + 15);
        n.Player.TypeText(Name(model, c, 60));
        Assert.That(n.Window.Candidates, Is.Not.Empty);
        ClickAt(n, 100, 400);
        Assert.That((n.Window.SearchFocused, n.Window.Candidates.Count), Is.EqualTo((false, 0)));
    }

    [Test, GameData]
    public void TheNativeBagsTooltipsFollowTheMouse()
    {
        Packs();
        var (n, _, _, o) = NativeDragBag(48, m => Named(m, 1).SelectMany(i => new[] { Bag(i, 60, 0, 1), Bag(i, 61, 1, 1) }).ToArray());
        void Expect(string why, params string[] calls) { Assert.That(o.Where(s => s.EndsWith("Tooltip")), Is.EqualTo(calls), why); o.Clear(); }
        MoveToSlot(n, 0);
        Expect("an item", "createTooltip");
        MoveToSlot(n, 0);
        Expect("the mouse stays on it");
        MoveToSlot(n, 1);
        Expect("the next item", "destroyTooltip", "createTooltip");
        MoveToSlot(n, 9);
        Expect("an empty slot", "destroyTooltip");
        MoveTo(n, BagWindow.CountX + 5, BagWindow.CountY + 5);
        Expect("the slot count's text", "createTooltip");
        n.Player.MouseMove(1, 1);
        Expect("outside the window", "destroyTooltip");
        MoveToSlot(n, 0);
        n.Player.MouseButton(true);
        Expect("a press", "createTooltip", "destroyTooltip");
        n.Player.MouseButton(false);
    }

    /// <summary>Opens the bag as the movie or as the native window and says, step by step, whether an item's tooltip is up.</summary>
    static List<string> TooltipSteps(bool native)
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var ids = Named(model, 3);
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => 48 };
        book.Apply(new ItemMessage.LoadTab(2, new[] { Bag(ids[0], 60, 0, 5), Bag(ids[1], 61, 1, 5), Bag(ids[2], 62, 2, 1) }));
        Player p; AsDisplayObject e; InventoryController c; BagWindowHost n = null;
        if (native) { (n, _, c) = LoadNative(model, book); p = n.Player; e = n.Entity; }
        else { (var h, c, _) = Load(model, book); p = h.Player; e = (AsDisplayObject)h.Entity; }
        c.ShowTab(2);
        void Tick(int k) { for (int i = 0; i < k; i++) { p.Tick(); c.Process(); n?.Advance(0.033); } }
        Tick(30);
        string shown = "none"; int made = 0;
        var ext = p.External;
        p.External = (id, args) =>
        {
            if (id == "Tooltip") { shown = (string)args[0] == "createTooltip" ? "shown" : "none"; if (shown == "shown") made++; }
            return ext(id, args);
        };
        var steps = new List<string>();
        void On(int s) { var (x, y) = new BagWindow().SlotPlace(s); var (gx, gy) = e.LocalToGlobal(x + 30, y + 30); p.MouseMove(gx, gy); }
        void Say(string what) { Tick(15); steps.Add($"{what}: {shown}, made {(made > 0 ? "again" : "not")}"); made = 0; }
        void Anew(int s) { On(20); Tick(5); made = 0; On(s); }
        void Click() { p.MouseButton(true); p.MouseButton(false); }
        On(0); Say("on an item");
        book.Apply(new ItemMessage.Amount(60, 4)); Say("its count changes");
        book.Apply(new ItemMessage.Amount(60, 3)); Say("its count changes again");
        Click(); Say("a click");
        book.Apply(new ItemMessage.Amount(60, 2)); Say("the count changes after the click");
        book.Apply(new ItemMessage.Amount(60, 1)); Say("and again");
        Anew(0); Say("on it anew");
        Click(); Click(); Say("a double click");
        book.Apply(new ItemMessage.Amount(60, 2)); Say("the count changes after the double click");
        Anew(0); Say("on it anew");
        book.Apply(new ItemMessage.Move(60, 1, 61, 0)); Say("another item takes its place");
        book.Apply(new ItemMessage.Amount(61, 4)); Say("the count of that one changes");
        book.Apply(new ItemMessage.Amount(61, 3)); Say("once more");
        Click(); Say("a click on it");
        book.Apply(new ItemMessage.Amount(61, 2)); Say("the count changes after that click");
        On(1); Say("the next item");
        book.Apply(new ItemMessage.Remove(60)); Say("it is gone");
        book.Apply(new ItemMessage.Add(Bag(ids[1], 65, 1, 1))); Say("another one comes");
        On(2); Say("the last item");
        book.Apply(new ItemMessage.Remove(62));
        book.Apply(new ItemMessage.Add(Bag(ids[0], 63, 2, 1))); Say("replaced at once");
        On(3); Say("an empty slot");
        book.Apply(new ItemMessage.Add(Bag(ids[0], 64, 3, 1))); Say("filled under the mouse");
        Click(); Say("a click on it");
        book.Apply(new ItemMessage.Remove(64)); Say("it goes after the click");
        book.Apply(new ItemMessage.Add(Bag(ids[0], 66, 3, 1))); Say("filled again");
        return steps;
    }

    [Test, GameData]
    public void TheNativeBagsTooltipFollowsTheSlotUnderTheMouseAsTheMoviesDoes()
    {
        Packs();
        Assert.That(TooltipSteps(true), Is.EqualTo(TooltipSteps(false)));
    }

    [Test, GameData]
    public void TheNativeBagsExpandButtonNamesTheOpenTab()
    {
        Packs();
        var (n, c, _, o) = NativeDragBag(48, _ => Array.Empty<EquipItem>());
        n.Player.Translate = k => k switch { "$s_inventory_slot_expand" => "More {0} room", _ => "T:" + k };
        var b = n.Window.Buttons.First(x => x.Name == "m_slotExpand");
        n.Window.TakeDirty();
        for (int i = 0; i < 3; i++)
        {
            var (x, y) = (BagWindow.TabX + 20, BagWindow.TabY + i * BagWindow.TabStep + 10);
            ClickAt(n, x, y);
            if (n.Window.SelectedTab != i) continue;
            Assert.That(n.Window.ButtonText(b), Is.EqualTo("More T:" + n.Window.Tabs[i].Label + " room"));
            Assert.That(n.Window.TakeDirty() & BagDirty.Buttons, Is.Not.EqualTo(BagDirty.None), "drawn again with the tab's name");
        }
        object[] sent = null;
        var ext = n.Player.External;
        n.Player.External = (id, args) => { if (args.Length > 1 && args[0] as string == "onClickSlotExpand") sent = args; return ext(id, args); };
        var (bx, by) = n.Window.ButtonPlace(b);
        ClickAt(n, bx + 10, by + 10);
        Assert.That(sent?[1], Is.EqualTo("T:" + n.Window.Tabs[n.Window.SelectedTab].Label), "the question names the tab as the player reads it");
    }

    [Test, GameData]
    public void TheNativeBagClosesAfterItsMotion()
    {
        Packs();
        var (n, c, _, o) = NativeDragBag(48, _ => Array.Empty<EquipItem>());
        double y = n.Entity.y;
        ClickAt(n, BagWindow.CloseX + 5, BagWindow.CloseY + 5);
        Assert.That(o, Does.Contain("onCloseDialog"));
        Assert.That(n.Running, Is.True);
        n.Advance(0.05);
        Assert.That(n.Entity.alpha, Is.InRange(0.01, 0.99));
        Assert.That(n.Entity.y, Is.GreaterThan(y));
        Assert.That(o, Does.Not.Contain("OnEndClose"));
        for (int i = 0; i < 10; i++) n.Advance(0.05);
        Assert.That(o.Count(s => s == "OnEndClose"), Is.EqualTo(1));
        Assert.That((n.Running, c.IsClosed), Is.EqualTo((false, true)));
    }

    /// <summary>The picked up item left its slot, or another one took its place: no picture, nothing dimmed, nothing moved.
    /// A changed count alone leaves the drag as it is.</summary>
    [Test, GameData]
    public void ADragInTheNativeBagFollowsItsItem([Values("removed", "replaced", "count")] string what)
    {
        Packs();
        int id = 0;
        var book = new ItemBook();
        var (n, c, _, _) = NativeDragBag(48, m => Named(m, 1).Select(i => Bag(id = i, 60, 0, 5)).ToArray(), book);
        if (id == 0) Assert.Ignore("no named item in this data");
        var stage = new UiStage();
        stage.Add(c.Host, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        n.Join(stage);
        var sent = new List<string>();
        c.View.RequestMove = (uid, slot) => sent.Add($"{uid} to {slot}");
        MoveToSlot(n, 0);
        n.Player.MouseButton(true);
        MoveToSlot(n, 1);
        MoveToSlot(n, 9);
        Assert.That((n.DragSprite?.visible, n.Window.Dragged), Is.EqualTo((true, 0)));
        Assert.That(n.Window.Hover, Is.EqualTo(new BagHit(BagPart.Slot, 9)), "the slot under the dragged item is lit");
        if (what == "count") book.Apply(new ItemMessage.Amount(60, 3));
        else book.Apply(new ItemMessage.Remove(60));
        if (what == "replaced") book.Apply(new ItemMessage.Add(Bag(id, 61, 0, 1)));
        c.Process();
        bool kept = what == "count";
        Assert.That((n.DragSprite?.visible, n.Window.Dragged), Is.EqualTo((kept, kept ? 0 : -1)));
        n.Player.MouseButton(false);
        Assert.That(sent, Is.EqualTo(kept ? new[] { "60 to 9" } : Array.Empty<string>()));
        Assert.That((n.DragSprite, n.Window.Dragged), Is.EqualTo(((AsSprite)null, -1)));
    }

    /// <summary>The window's view is hidden by its layer (a field change, a cut scene, the interface switched off), it is closed or
    /// it leaves the screen: each ends in <see cref="BagWindowHost.Reset"/>.</summary>
    [Test, GameData]
    public void AHiddenNativeBagKeepsNoDragPressOrTooltip()
    {
        Packs();
        var (n, c, _, o) = NativeDragBag(48, m => Named(m, 1).Select(i => Bag(i, 60, 0, 1)).ToArray());
        var stage = new UiStage();
        stage.Add(n.Player is var p ? c.Host : null, () => (p.MouseX, p.MouseY), () => 0);
        n.Join(stage);
        var sent = new List<string>();
        c.View.RequestMove = (uid, slot) => sent.Add("move");
        MoveToSlot(n, 0);
        n.Reset();
        Assert.That(o.Last(), Is.EqualTo("destroyTooltip"));
        Assert.That(n.Window.Hover, Is.EqualTo(BagHit.None));

        MoveToSlot(n, 0);
        n.Player.MouseButton(true);
        var (x, y) = n.Window.SlotPlace(0);
        MoveTo(n, x + 40, y + 30);
        Assert.That(n.DragSlot, Is.Zero);
        int ended = 0;
        c.ItemDragEnded += () => ended++;
        n.Reset();
        Assert.That(ended, Is.EqualTo(1), "who shows where the dragged item fits hears that it is over");
        Assert.That((n.DragSlot, n.DragSprite, n.Window.Dragged, n.Player.Dragging, n.Player.DrawnOnTop), Is.EqualTo((-1, (AsSprite)null, -1, false, (AsDisplayObject)null)));
        MoveToSlot(n, 9);
        n.Player.MouseButton(false);
        Assert.That(sent, Is.Empty, "the release after it moves nothing");
        Assert.That(n.Window.Pressed.Part, Is.EqualTo(BagPart.None));

        // and a new drag works as before
        MoveToSlot(n, 0);
        n.Player.MouseButton(true);
        MoveToSlot(n, 9);
        n.Player.MouseButton(false);
        Assert.That(sent, Is.EqualTo(new[] { "move" }));
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    /// <summary>What uses an item needs the whole click on the bag itself: a button let go over a window that covers the slot, the other
    /// button during a drag and a click on a bag that fades out use nothing.</summary>
    [Test, GameData]
    public void OnlyAWholeClickOnTheOpenBagUsesAnItem([Values("open", "covered", "dragged", "closing")] string how)
    {
        Packs();
        var (n, c, _, o) = NativeDragBag(48, m => Named(m, 1).SelectMany(i => new[] { Bag(i, 60, 0, 1), Bag(i, 61, 1, 1) }).ToArray());
        var stage = new UiStage();
        stage.Add(c.Host, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        n.Join(stage);
        if (how == "dragged")
        {
            MoveToSlot(n, 0);
            n.Player.MouseButton(true);
            MoveToSlot(n, 1);
            Assert.That(n.DragSlot, Is.Zero);
        }
        else MoveToSlot(n, 1);
        if (how == "closing") { c.Host.Invoke("startClose"); Assert.That(n.Running, Is.True); }
        n.Player.MouseButton(true, Player.RightButton);
        n.Player.MouseButton(false, Player.RightButton, covered: how == "covered");
        Assert.That(o.Count(s => s == "notifySlotUse"), Is.EqualTo(how == "open" ? 1 : 0), "the right button");
        if (how == "dragged") return;
        for (int i = 0; i < 2; i++) { n.Player.MouseButton(true); n.Player.MouseButton(false, covered: how == "covered"); }
        Assert.That(o.Count(s => s == "notifySlotUse"), Is.EqualTo(how == "open" ? 2 : 0), "the double click");
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    /// <summary>An item is dragged and the bag changes before it is let go: the drop callbacks name the slot, so they would drop,
    /// destroy, sell or move the item that lies there by then.</summary>
    [Test, GameData]
    public void ADragDropsOnlyTheItemItPickedUp([Values("same", "swapped", "gone", "tab")] string change, [Values] bool onAnotherSlot)
    {
        Packs();
        var book = new ItemBook();
        int[] ids = null;
        var (n, c, _, _) = NativeDragBag(48, m => (ids = Named(m, 2)).Select((id, i) => Bag(id, 60 + i, (short)i, 1)).ToArray(), book);
        if (ids.Length < 2) Assert.Ignore("too few named items in this data");
        var stage = new UiStage();
        stage.Add(c.Host, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        stage.DragSlots.Add(c);
        n.Join(stage);
        var sent = new List<string>();
        int ended = 0;
        c.ItemDragEnded += () => ended++;
        c.CursorOverUi = () => false;
        c.ShowBox = b => sent.Add("box");
        c.View.RequestMove = (uid, slot) => sent.Add("move " + uid);
        c.View.RequestDrop = (uid, count) => sent.Add("drop " + uid);

        MoveToSlot(n, 0);
        n.Player.MouseButton(true);
        MoveToSlot(n, 9);
        Assert.That(n.DragSlot, Is.Zero);
        switch (change)
        {
            case "swapped": book.Apply(new ItemMessage.Move(60, 1, 61, 0)); break;
            case "gone": book.Apply(new ItemMessage.Remove(60)); break;
            case "tab": c.ShowTab(3); break;
        }
        if (!onAnotherSlot) n.Player.MouseMove(1, 1);
        n.Player.MouseButton(false);
        if (change == "same") Assert.That(sent, onAnotherSlot ? Is.EqualTo(new[] { "move 60" }) : Has.Count.EqualTo(1).And.None.StartsWith("move"));
        else Assert.That(sent, Is.Empty);
        Assert.That((ended, n.DragSlot, n.Player.Dragging, n.Player.DrawnOnTop), Is.EqualTo((1, -1, false, (AsDisplayObject)null)), "the drag is over for its listeners too");
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheGuideFindsTheNativeBagsTabsWhereTheMovieHasThem()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, movie, _) = Load(model, NativeBook());
        var bar = h.Child("m_tab");
        Assert.That((Rt.ToNumber(h.Get(bar, "x")), Rt.ToNumber(h.Get(bar, "y"))), Is.EqualTo((BagWindow.TabX, BagWindow.TabY)));
        for (int i = 0; i < movie.Tabs.Count; i++)
        {
            var b = h.Invoke(bar, "getButtonAt", i);
            Assert.That((Rt.ToNumber(h.Get(b, "x")), Rt.ToNumber(h.Get(b, "y"))), Is.EqualTo((0.0, i * BagWindow.TabStep)), "tab " + i);
        }
    }

    [Test, GameData]
    public void AnIdleNativeBagsFrameAllocatesNothing()
    {
        Packs();
        var (n, c, _, _) = NativeDragBag(48, m => Named(m, 1).Select(i => Bag(i, 60, 0, 1)).ToArray());
        void Frames(int k) { for (int i = 0; i < k; i++) { if (n.Running) n.Advance(0.016); c.Process(); } }
        Frames(200);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Frames(1000);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
