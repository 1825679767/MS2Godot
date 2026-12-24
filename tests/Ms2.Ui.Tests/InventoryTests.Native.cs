using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bag in its window without a movie: the same controller, the same callbacks (<see cref="BagWindowHost"/>).</summary>
public partial class InventoryTests
{
    static ItemBook NativeBook()
    {
        var b = new ItemBook { TabOf = id => id >= 30000000 ? 3 : 0, BaseSlots = _ => 48 };
        b.Apply(new ItemMessage.LoadTab(0, new[] { new EquipItem { Id = 11400001, Uid = 1, InventorySlot = 0, Amount = 1, Rarity = 1 }, new EquipItem { Id = 13000001, Uid = 2, InventorySlot = 5, Amount = 1, Rarity = 1 } }));
        b.Apply(new ItemMessage.LoadTab(3, new[] { new EquipItem { Id = 30000001, Uid = 3, InventorySlot = 0, Amount = 7 } }));
        b.Apply(new ItemMessage.ExpandCount(3, 60));
        return b;
    }

    static (BagWindowHost N, UiHost H, InventoryController C) LoadNative(UiModel model = null, ItemBook book = null)
    {
        if (model == null) { model = NewModel(); model.HasLocalPlayer = true; }
        model.Player.Mesos = 1234567;
        var c = new InventoryController { View = new InventoryView(book ?? NativeBook()) };
        var n = new BagWindowHost(c);
        n.Player.StageW = 1280; n.Player.StageH = 720;
        n.Player.Translate = k => k.TrimStart('$');
        var h = new UiHost(n.Player, c, model);
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 60 && n.Running; i++) n.Advance(0.05);
        n.Player.Tick(); c.Process();
        Assert.That(n.Player.RT.Errors, Is.Empty);
        return (n, h, c);
    }

    static (double X, double Y) SlotOnStage(BagWindowHost n, int shown)
    {
        var (x, y) = n.Window.SlotPlace(shown);
        return n.Entity.LocalToGlobal(x + 30, y + 30);
    }

    static void ClickAt(BagWindowHost n, double lx, double ly)
    {
        var (x, y) = n.Entity.LocalToGlobal(lx, ly);
        n.Player.MouseMove(x, y);
        n.Player.MouseButton(true);
        n.Player.MouseButton(false);
    }

    [Test, GameData]
    public void TheNativeBagShowsWhatTheMoviesBagShows()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, movie, _) = Load(model, NativeBook());
        var (n, _, c) = LoadNative(model);
        var w = n.Window;
        Assert.That(w.Tabs.Select(t => t.Tab), Is.EqualTo(movie.Tabs.Select(t => t.Tab)));
        Assert.That(c.View.Tab, Is.EqualTo(movie.View.Tab), "opens on the same tab");
        Assert.That(w.SelectedTab, Is.EqualTo((int)Rt.ToNumber(h.Get(h.Child("m_tab"), "selectedIndex"))));
        Assert.That(w.SlotCount, Is.EqualTo(movie.View.Capacity(movie.View.Tab)));
        Assert.That(w.Mesos, Is.EqualTo(h.Get(h.Child("m_meso"), "text")));
        Assert.That(w.Expand, Is.EqualTo(h.Get(h.Child("m_expand"), "text")));
        foreach (var b in w.Buttons)
        {
            if (h.Child(b.Name) is not AsDisplayObject shown || !shown.visible) { Assert.That(b.Hidden, Is.True, b.Name + " is not in the movie's window"); continue; }
            Assert.That(b.Hidden, Is.False, b.Name);
            Assert.That(b.Enabled, Is.EqualTo(Rt.ToBoolean(h.Get(shown, "enabled"))), b.Name + " enabled");
            var (x, y) = w.ButtonPlace(b);
            Assert.That((x, y), Is.EqualTo((shown.x, shown.y)), b.Name + " place");
        }
    }

    [Test, GameData]
    public void TheNativeBagsPartsLieWhereTheMoviesAre()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (h, _, _) = Load(model, NativeBook());
        (double X, double Y) Place(string child) => h.Child(child) is AsDisplayObject o ? (Math.Round(o.x, 1), Math.Round(o.y, 1)) : (double.NaN, 0);
        Assert.Multiple(() =>
        {
            Assert.That(Place("m_close"), Is.EqualTo((BagWindow.CloseX, BagWindow.CloseY)));
            Assert.That(Place("m_scroll"), Is.EqualTo((BagWindow.ScrollX, BagWindow.ScrollY)));
            Assert.That(Place("m_inputSearch"), Is.EqualTo((BagWindow.SearchX, BagWindow.SearchY)));
            Assert.That(Place("m_search"), Is.EqualTo((BagWindow.GoX, BagWindow.GoY)));
            Assert.That(Place("m_tab"), Is.EqualTo((BagWindow.TabX, BagWindow.TabY)));
            // the GMS2 movie makes its slots inside m_itemBag, one pixel to the right of the first
            if (h.Child("m_item1") == null) { Assert.That(Place("m_itemBag"), Is.EqualTo((BagWindow.SlotX + 1.0, BagWindow.SlotY + 1.0))); return; }
            Assert.That(Place("m_item1"), Is.EqualTo((BagWindow.SlotX, BagWindow.SlotY)));
            Assert.That(Place("m_item48"), Is.EqualTo((BagWindow.SlotX + 5 * BagWindow.SlotStep, BagWindow.SlotY + 7 * BagWindow.SlotStep)));
        });
    }

    [Test, GameData]
    public void TheNativeBagOpensWhereTheMovieOpens([Values(1280, 1920)] int width)
    {
        Packs();
        int height = width * 9 / 16;
        var model = NewModel();
        model.HasLocalPlayer = true;
        (double, double) Settled(Player p, UiHost h, InventoryController c, Action step)
        {
            p.StageW = width; p.StageH = height;
            p.Translate = k => k.TrimStart('$');
            Assert.That(h.Load(), Is.True);
            for (int i = 0; i < 60; i++) { p.Tick(); c.Process(); step(); }
            var e = (AsDisplayObject)h.Entity;
            return (Math.Round(e.x, 1), Math.Round(e.y, 1));
        }
        var mc = new InventoryController { View = new InventoryView(NativeBook()) };
        var (_, mp) = src.Open(mc.Movie, r => r.Budget = 20_000_000);
        var movie = Settled(mp, new UiHost(mp, mc, model), mc, () => { });
        var nc = new InventoryController { View = new InventoryView(NativeBook()) };
        var n = new BagWindowHost(nc);
        var native = Settled(n.Player, new UiHost(n.Player, nc, model), nc, () => n.Advance(0.016));
        Assert.That(native, Is.EqualTo(movie));
    }

    [Test, GameData]
    public void TheNativeBagFillsOncePerOpenAndOncePerTab()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var c = new InventoryController { View = new InventoryView(NativeBook()) };
        var n = new BagWindowHost(c);
        n.Player.StageW = 1280; n.Player.StageH = 720;
        var read = n.Window.SlotMembers;
        int reads = 0;
        n.Window.SlotMembers = (slot, list) => { reads++; return read(slot, list); };
        Assert.That(new UiHost(n.Player, c, model).Load(), Is.True);
        void Draw() { n.Window.TakeDirty(); ulong bits = n.Window.TakeSlots(); for (int i = 0; i < BagWindow.ShownSlots; i++) if ((bits & 1UL << i) != 0) n.Window.ReadSlot(i); }
        c.Process();
        Draw();
        Assert.That(reads, Is.EqualTo(48), "each shown slot is read once");
        for (int i = 0; i < 30; i++) { n.Player.Tick(); c.Process(); n.Advance(0.05); Draw(); }
        Assert.That(reads, Is.EqualTo(48), "and not again while nothing changes");
        int tab = c.Tabs.ToList().FindIndex(t => t.Tab == 3);
        ClickAt(n, 20, BagWindow.TabY + tab * BagWindow.TabStep + 5);
        Assert.That(c.View.Tab, Is.EqualTo(3));
        c.Process();
        Draw();
        Assert.That(reads, Is.EqualTo(96));
        Assert.That(n.Window.Look(0).Over.Any(l => l.Text == "7"), Is.True, "the stack's count");
        Assert.That(n.Window.Look(1).Empty, Is.True);
    }

    [Test, GameData]
    public void TheNativeBagsClicksUseItsSlots()
    {
        Packs();
        var (n, _, c) = LoadNative();
        var log = new List<string>();
        c.Diag += s => { if (s.Contains("slot use")) log.Add(s); };
        var (x, y) = SlotOnStage(n, 0);
        n.Player.MouseMove(x, y);
        n.Player.MouseButton(true); n.Player.MouseButton(false);
        Assert.That(log, Is.Empty);
        n.Player.MouseButton(true); n.Player.MouseButton(false);
        Assert.That(log, Has.Count.EqualTo(1), "a double click");
        n.Player.MouseButton(true, Player.RightButton); n.Player.MouseButton(false, Player.RightButton);
        Assert.That(log, Has.Count.EqualTo(2), "a right click");
        Assert.That(log[0], Does.Contain("button 0"));
        Assert.That(log[1], Does.Contain("button 1"));
    }

    [Test, GameData]
    public void AnItemDraggedInTheNativeBagMovesToTheSlotItIsDroppedOn()
    {
        Packs();
        var (n, h, c) = LoadNative();
        var stage = new UiStage();
        stage.Add(h, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        n.Join(stage);
        var sent = new List<(long, short)>();
        c.View.RequestMove = (uid, slot) => sent.Add((uid, slot));
        Assert.That(c.View.Tab, Is.Zero);
        var (x, y) = SlotOnStage(n, 0);
        var (tx, ty) = SlotOnStage(n, 9);
        n.Player.MouseMove(x, y);
        n.Player.MouseButton(true);
        n.Player.MouseMove(x + 6, y);
        Assert.That(n.DragSlot, Is.Zero);
        Assert.That(n.Window.Dragged, Is.Zero, "its icon is dimmed");
        n.Player.MouseMove(tx, ty);
        n.Player.MouseButton(false);
        Assert.That((n.DragSlot, n.DragSprite, n.Window.Dragged), Is.EqualTo((-1, (AsSprite)null, -1)));
        Assert.That(sent, Is.EqualTo(new[] { (1L, (short)9) }));
        Assert.That(n.Player.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void AWindowThatTakesDropsHearsWhichSlotWasDroppedOnIt()
    {
        Packs();
        var (n, h, _) = LoadNative();
        var (other, otherHost, _) = LoadNative();
        bool otherInFront = true;
        var stage = new UiStage();
        stage.Add(h, () => (n.Player.MouseX, n.Player.MouseY), () => 0);
        stage.Add(otherHost, () => (n.Player.MouseX, n.Player.MouseY), () => otherInFront ? 1 : -1);
        n.Join(stage);
        var heard = new List<string>();
        stage.SetNativeDrops(n.Player, b => heard.Add("own " + b));
        stage.SetNativeDrops(other.Player, heard.Add);
        var (x, y) = SlotOnStage(n, 0);
        void DragBy(double dx, double dy)
        {
            n.Player.MouseMove(x, y);
            n.Player.MouseButton(true);
            n.Player.MouseMove(x + 6, y);
            n.Player.MouseMove(x + dx, y + dy);
            n.Player.MouseButton(false);
        }
        DragBy(-30, -60);
        Assert.That(heard, Is.EqualTo(new[] { "InventoryDialog.0" }), "a place that is no slot counts as well");
        heard.Clear();
        otherInFront = false;
        DragBy(-30, -60);
        Assert.That(heard, Is.Empty, "a window behind the frontmost one hears nothing, nor does the window the drag came from");
        otherInFront = true;
        DragBy(-2000, 0);
        Assert.That(heard, Is.Empty, "let go beside every window");
    }

    // the window's objects stay in this frame: the test keeps only the controller and weak references
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static (InventoryController C, WeakReference Window, WeakReference Player, WeakReference Runtime) ClosedNative(UiModel model)
    {
        var (n, h, c) = LoadNative(model);
        n.Reset();
        h.Unload();
        h.Release();
        n.Release();
        return (c, new WeakReference(n), new WeakReference(n.Player), new WeakReference(n.Player.RT));
    }

    [Test, GameData]
    public void AClosedNativeBagsControllerKeepsNoWindow()
    {
        Packs();
        var model = NewModel();
        model.HasLocalPlayer = true;
        var (c, window, player, runtime) = ClosedNative(model);
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.Multiple(() =>
        {
            Assert.That(window.IsAlive, Is.False, "the window");
            Assert.That(player.IsAlive, Is.False, "its player");
            Assert.That(runtime.IsAlive, Is.False, "and its runtime");
            // what the game still tells a closed bag's controller
            Assert.That(c.View.Tab, Is.Zero, "the last tab");
            Assert.That(() => c.SetMesos(5), Throws.Nothing);
            Assert.That(() => c.OnCooldownStarted(1), Throws.Nothing);
            Assert.That(() => c.OnCooldownEnded(1), Throws.Nothing);
            Assert.That(() => c.PlayExpandEffect(), Throws.Nothing);
            Assert.That(() => c.OnQuestChanged(), Throws.Nothing);
            Assert.That(() => c.View.SelectTab(3), Throws.Nothing);
            Assert.That(() => c.Process(), Throws.Nothing);
        });
    }
}
