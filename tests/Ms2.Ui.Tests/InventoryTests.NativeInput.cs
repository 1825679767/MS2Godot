using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The native bag's input on its own stage: search field, tooltips, motion, resets, and what an idle one costs.</summary>
public partial class InventoryTests
{
    static (BagWindowHost N, InventoryController C, UiModel M, List<string> Out) NativeDragBag(int slots, Func<UiModel, EquipItem[]> items)
    {
        var model = NewModel();
        model.HasLocalPlayer = true;
        var book = new ItemBook { TabOf = i => i / 10000000, BaseSlots = _ => slots };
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
        n.Reset();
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
