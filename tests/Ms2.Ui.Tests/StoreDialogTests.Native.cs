using System.Runtime.CompilerServices;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The same bank with the window the engine draws in the place of its movie (<see cref="StoreWindowHost"/>).</summary>
public partial class StoreDialogTests
{
    static (UiHost H, StoreWindowHost N) LoadNative(StoreDialogController c, UiModel model, double stageW = 1280, double stageH = 720)
    {
        var n = new StoreWindowHost(c);
        n.Player.StageW = stageW; n.Player.StageH = stageH;
        n.Player.Translate = k => k.TrimStart('$');
        var h = new UiHost(n.Player, c, model);
        Assert.That(h.Load(), Is.True);
        for (int i = 0; i < 10; i++) { n.Player.Tick(); n.Advance(1 / 30.0); c.Process(); }
        Assert.That(n.Player.RT.Errors, Is.Empty);
        return (h, n);
    }

    /// <summary>The stage point of a place in the window.</summary>
    static (double X, double Y) On(UiHost h, double x, double y) => ((AsDisplayObject)h.Entity).LocalToGlobal(x, y);

    [Test]
    [GameData]
    public void NativeWindow_IsFilledFromTheStore()
    {
        var w = Rig(1234567);
        int id = RealId(w.Model);
        w.Book.Apply(new StorageMessage.Extend(6));
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 1, 0)));
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 2, 5)));
        var n = LoadNative(w.C, w.Model).N.Window;
        Assert.That((n.Form, n.Mesos, n.Count, n.SlotCount, n.Rows), Is.EqualTo((StoreForm.Bank, "1,234,567", "2/42", 42, 7)));
        Assert.That(Enumerable.Range(0, 36).Where(i => !n.LookOf(i).Empty), Is.EqualTo(new[] { 0, 5 }));

        n.TakeDirty(); n.TakeSlots();
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 3, 9)));
        w.C.Process();
        Assert.That((n.Count, n.LookOf(9).Empty), Is.EqualTo(("3/42", false)));
        w.Book.Apply(new StorageMessage.Remove(0, 1));
        w.Book.Apply(new StorageMessage.Currency(77));
        w.C.Process();
        Assert.That((n.Count, n.Mesos, n.LookOf(0).Empty), Is.EqualTo(("2/42", "77", true)));

        int plays = n.ExpandPlays;
        w.Book.Apply(new StorageMessage.Extend(12));
        w.Book.Apply(new StorageMessage.Close());
        w.C.Process();
        Assert.That((n.SlotCount, n.Count, n.ExpandPlays), Is.EqualTo((48, "2/48", plays + 1)));
    }

    /// <summary>The original bag that replaces a native one stands where that one stood or was about to come to rest.</summary>
    [Test]
    [GameData]
    public void TheWindowThatReplacesAnotherTakesItsPlace([Values] bool stillOpening)
    {
        const double sw = 1922, sh = 1082;
        var w = Rig();
        (InventoryController, UiHost, Action) Bag(bool native)
        {
            var (view, _) = BagWith();
            var bag = new InventoryController { View = view };
            var drawn = native ? new BagWindowHost(bag) : null;
            var player = drawn?.Player ?? TestData.Movies(Packs()).Open(bag.Movie, r => r.Budget = 20_000_000).Item2;
            player.StageW = sw; player.StageH = sh; player.Translate = k => k.TrimStart('$');
            var h = new UiHost(player, bag, w.Model);
            Assert.That(h.Load(), Is.True);
            return (bag, h, () => { for (int i = 0; i < 60; i++) { player.Tick(); drawn?.Advance(1 / 30.0); } });
        }
        var (first, _, pass) = Bag(true);
        first.TakePlace((640, 206));
        if (!stillOpening) pass();
        var place = first.RestPosition();
        Assert.That(place, Is.EqualTo((640f, 206f)));

        var (second, shown, passSecond) = Bag(false);
        second.TakePlace(place);
        passSecond();
        Assert.That((Rt.ToNumber(shown.Get(shown.Entity, "x")), Rt.ToNumber(shown.Get(shown.Entity, "y"))), Is.EqualTo((640.0, 206.0)));
        Assert.That(Rt.ToNumber(shown.Get(shown.Entity, "alpha")), Is.EqualTo(1));
        Assert.That(second.OpenPosition(), Is.EqualTo((640f, 206f)));
    }

    /// <summary>A bag that is opened for the store is placed while its opening motion runs, and stands beside the store when the
    /// motion is over; one that already stands there does not play its opening again.</summary>
    [Test]
    [GameData]
    public void TheBagOpenedForTheStoreComesToRestBesideIt([Values] bool nativeStore, [Values] bool nativeBag)
    {
        const double sw = 1922, sh = 1082;
        var w = Rig();
        UiHost store;
        if (nativeStore) store = LoadNative(w.C, w.Model, sw, sh).H;
        else
        {
            var (_, p) = TestData.Movies(Packs()).Open(w.C.Movie, r => r.Budget = 20_000_000);
            p.StageW = sw; p.StageH = sh; p.Translate = k => k.TrimStart('$');
            store = new UiHost(p, w.C, w.Model);
            Assert.That(store.Load(), Is.True);
            for (int i = 0; i < 60; i++) p.Tick();
        }

        var (view, _) = BagWith();
        var bag = new InventoryController { View = view };
        BagWindowHost native = null;
        Player player;
        if (nativeBag) player = (native = new BagWindowHost(bag)).Player;
        else (_, player) = TestData.Movies(Packs()).Open(bag.Movie, r => r.Budget = 20_000_000);
        player.StageW = sw; player.StageH = sh; player.Translate = k => k.TrimStart('$');
        var h = new UiHost(player, bag, w.Model);
        Assert.That(h.Load(), Is.True);
        w.C.OpenInventory = () => bag;
        void Pass() { for (int i = 0; i < 60; i++) { player.Tick(); native?.Advance(1 / 30.0); } }

        w.C.PlaceBesideOpenedInventory();
        double alpha = Rt.ToNumber(h.Get(h.Entity, "alpha"));
        Pass();
        Assert.That(alpha, Is.LessThan(1), "the opening still runs");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "alpha")), Is.EqualTo(1));
        double y = Rt.ToNumber(store.Get(store.Entity, "y"));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(y).Within(0.06), "the bag's top is the store's");

        w.C.PlaceBesideInventory();
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "alpha")), Is.EqualTo(1), "a bag at rest only moves");
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(y).Within(0.06));
    }

    /// <summary>The game's window is resized while the bag opens: the opening ends, and the bag keeps the place it was given.</summary>
    [Test]
    [GameData]
    public void ABagResizedWhileItOpensKeepsItsPlace([Values] bool nativeBag)
    {
        var w = Rig();
        var (view, _) = BagWith();
        var bag = new InventoryController { View = view };
        BagWindowHost native = null;
        Player player;
        if (nativeBag) player = (native = new BagWindowHost(bag)).Player;
        else (_, player) = TestData.Movies(Packs()).Open(bag.Movie, r => r.Budget = 20_000_000);
        player.StageW = 1922; player.StageH = 1082; player.Translate = k => k.TrimStart('$');
        var h = new UiHost(player, bag, w.Model);
        Assert.That(h.Load(), Is.True);
        player.Tick(); native?.Advance(1 / 30.0);
        player.StageW = 1602; player.StageH = 902;
        bag.Resize(1922, 1082, 1602, 902);
        double y = Rt.ToNumber(h.Get(h.Entity, "y"));
        for (int i = 0; i < 60; i++) { player.Tick(); native?.Advance(1 / 30.0); }
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "y")), Is.EqualTo(y).Within(0.06));
        Assert.That(Rt.ToNumber(h.Get(h.Entity, "alpha")), Is.EqualTo(1));
    }

    /// <summary>The window opened once more with the same controller (a part of its pictures was missing) hears the store once, and
    /// no more after its close.</summary>
    [Test]
    [GameData]
    public void OpenedOnceMore_ItHearsTheStoreOnce()
    {
        var w = Rig();
        var (first, _) = LoadNative(w.C, w.Model);
        first.Unload();
        w.C.Native = null;
        LoadNative(w.C, w.Model);
        var pushed = new List<string>();
        w.C.SlotPushed += pushed.Add;
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 3, 9)));
        Assert.That(pushed, Is.EqualTo(new[] { w.C.SlotOf(9) }));
        w.C.Close();
        pushed.Clear();
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 4, 10)));
        Assert.That(pushed, Is.Empty);
    }

    /// <summary>It opens at the movie's place, and counts as the movie's size for the windows beside it.</summary>
    [Test]
    [GameData]
    public void NativeWindow_StandsWhereTheMovieDoes([Values(0, 30)] int items)
    {
        Wire Filled() { var w = Rig(); w.Book.Apply(new StorageMessage.Extend(24)); for (int i = 0; i < items; i++) w.Book.Apply(new StorageMessage.Add(0, Item(20000001, i + 1, (short)i))); return w; }
        foreach (var (sw, sh) in new[] { (1280.0, 720.0), (1922, 1082) })
        {
            var movie = Filled(); var native = Filled();
            var (_, p) = TestData.Movies(Packs()).Open(movie.C.Movie, r => r.Budget = 20_000_000);
            p.StageW = sw; p.StageH = sh; p.Translate = k => k.TrimStart('$');
            Assert.That(new UiHost(p, movie.C, movie.Model).Load(), Is.True);
            for (int i = 0; i < 60; i++) p.Tick();   // past the opening's motion
            var (_, n) = LoadNative(native.C, native.Model, sw, sh);
            Assert.That(native.C.DialogBounds(), Is.EqualTo(movie.C.DialogBounds()), "stage {0}x{1}", sw, sh);
        }
    }

    [Test]
    [GameData]
    public void NativeClicks_AskAsTheMoviesCallbacksDo()
    {
        var (bag, _) = BagWith(Item(20000002, 60, 0, 1));
        var w = Rig();
        w.Book.Apply(new StorageMessage.Add(0, Item(20000001, 50, 2)));
        w.Sender.CanMove = _ => true;
        w.C.InventoryBag = () => bag;
        w.C.OpenInventory = () => w.C;
        int notes = 0;
        w.C.ShowBox = (_, _) => notes++;
        var (h, n) = LoadNative(w.C, w.Model);
        var win = n.Window;
        w.Sent.Clear();
        var p = h.Player;
        void At(double x, double y) { var (gx, gy) = On(h, x, y); p.MouseMove(gx, gy); p.Tick(); }
        void Click(double x, double y) { At(x, y); p.MouseButton(true); p.Tick(); p.MouseButton(false); p.Tick(); }

        var (sx, sy) = win.SlotPlace(2);
        win.RightDown(sx + 30, sy + 30);
        win.RightUp(sx + 30, sy + 30);
        var wd = (StorageWithdrawRequest)w.Sent.Single();
        Assert.That((wd.Uid, wd.Slot, wd.Count), Is.EqualTo((50L, (short)1, 1)));
        w.Sent.Clear();

        Click(win.Buttons[2].X + 14, 550);
        Assert.That(w.Sent.Single(), Is.InstanceOf<StorageCloseRequest>());
        w.Sent.Clear();
        Click(win.Buttons[0].X + 14, 550);
        Click(win.Buttons[1].X + 14, 550);
        Click(win.Buttons[3].X + 14, 550);
        Assert.That((w.Boxes.Count + notes, w.Sent.Count), Is.EqualTo((3, 0)), "deposit, withdraw and expand ask first");
    }

    [Test]
    [GameData]
    public void NativeSearch_KeepsAFoundNameAndEmptiesAnotherOne()
    {
        var w = Rig();
        int id = RealId(w.Model);
        w.Book.Apply(new StorageMessage.Extend(24));
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 1, 57)));
        var (h, n) = LoadNative(w.C, w.Model);
        var p = h.Player;
        void Click(double x, double y) { var (gx, gy) = On(h, x, y); p.MouseMove(gx, gy); p.Tick(); p.MouseButton(true); p.Tick(); p.MouseButton(false); p.Tick(); }

        Click(200, 69);   // the box's edge, over the text field
        Assert.That((n.Window.SearchFocused, p.Focus), Is.EqualTo((true, (object)n.Search)));
        string name = w.Model.Tables.ItemName(id);
        n.Search.text = name; n.Window.SearchChanged(name);
        Click(406, 83);
        Assert.That((n.Search.text, n.Window.Scroll.First, w.Boxes.Count), Is.EqualTo((name, 4, 0)));
        Assert.That(n.Window.LookOf(57).Over.Select(o => o.Symbol), Does.Contain("export_slot_search_on"));

        n.Search.text = "no such name"; n.Window.SearchChanged("no such name");
        Click(406, 83);
        Assert.That((n.Search.text, n.Window.SearchText, w.Boxes.Count), Is.EqualTo(("", "", 1)));
        Assert.That(n.Window.LookOf(57).Over.Select(o => o.Symbol), Does.Not.Contain("export_slot_search_on"), "no mark of an earlier search stays");
    }

    /// <summary>A name typed into the field is offered under it; a click on the offer searches it, a click beside closes the list.</summary>
    [Test]
    [GameData]
    public void NativeSearch_OffersTheStoresNamesUnderTheField([Values] bool pick)
    {
        var w = Rig();
        int id = RealId(w.Model);
        w.Book.Apply(new StorageMessage.Extend(24));
        w.Book.Apply(new StorageMessage.Add(0, Item(id, 1, 57)));
        var (h, n) = LoadNative(w.C, w.Model);
        var p = h.Player;
        void Click(double x, double y) { var (gx, gy) = On(h, x, y); p.MouseMove(gx, gy); p.Tick(); p.MouseButton(true); p.Tick(); p.MouseButton(false); p.Tick(); }

        Click(200, 83);
        string name = w.Model.Tables.ItemName(id);
        p.TypeText(name);
        p.Tick();
        Assert.That(n.Window.Candidates, Is.EqualTo(new[] { name }));
        if (pick) Click(200, StoreWindow.CandidateY + 13); else Click(150, 520);
        Assert.That((n.Search.text, n.Window.Candidates.Count, n.Window.SearchFocused, w.Boxes.Count), Is.EqualTo((name, 0, false, 0)));
        Click(406, 83);
        Assert.That(n.Window.Scroll.First, Is.EqualTo(4));
        Assert.That(n.Window.LookOf(57).Over.Select(o => o.Symbol), Does.Contain("export_slot_search_on"));
        Assert.That(p.RT.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void NativeHover_ShowsTheItemsTooltipAndBringsItBack()
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 1, 7)));
        var (h, n) = LoadNative(w.C, w.Model);
        var p = h.Player;
        int tips = 0, gone = 0;
        var ext = p.External;
        p.External = (id, args) => { if (id == "Tooltip") { if ("createTooltip".Equals(args[0])) tips++; else gone++; } return ext(id, args); };
        void At(double x, double y) { var (gx, gy) = On(h, x, y); p.MouseMove(gx, gy); p.Tick(); }
        var (sx, sy) = n.Window.SlotPlace(7);
        At(sx + 30, sy + 30); Assert.That((tips, gone), Is.EqualTo((1, 0)));
        At(sx + 40, sy + 30); Assert.That((tips, gone), Is.EqualTo((1, 0)), "once for a slot");
        p.MouseRetest(true); p.Tick(); Assert.That(gone, Is.EqualTo(1), "another window covers it");
        p.MouseRetest(false); p.Tick(); Assert.That(tips, Is.EqualTo(2), "that window closed");
        At(sx + 30 + 63, sy + 30); Assert.That((tips, gone), Is.EqualTo((2, 2)), "an empty slot has none");
        At(60, 500); Assert.That(tips, Is.EqualTo(3), "the count's");
    }

    /// <summary>A bank that is closing takes no item that is let go on a slot, and gives none that was picked up before.</summary>
    [Test]
    [GameData]
    public void AClosingNativeBankTakesAndGivesNoItem([Values] bool pickedUpBefore)
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Extend(24));
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 50, 2)));
        w.Sender.CanMove = _ => true;
        var (h, n) = LoadNative(w.C, w.Model);
        var p = n.Player;
        var stage = new UiStage();
        stage.Add(h, () => (p.MouseX, p.MouseY), () => 0);
        n.Join(stage);
        void At(int slot) { var (sx, sy) = n.Window.SlotPlace(slot); var (x, y) = On(h, sx + 30, sy + 30); p.MouseMove(x, y); p.Tick(); }
        void PickUp() { At(2); p.MouseButton(true); p.Tick(); At(3); At(4); }
        void LetGo() { p.MouseButton(false); p.Tick(); }
        w.Sent.Clear();
        PickUp(); LetGo();
        Assert.That(w.Sent.Count(m => m is StorageMoveRequest), Is.EqualTo(1), "an open bank moves it");
        w.Sent.Clear();
        if (pickedUpBefore) PickUp();
        w.C.Close();
        Assert.That(n.Running, "it still fades");
        w.Sent.Clear();
        if (pickedUpBefore) LetGo();
        else
        {
            At(4);
            var sprite = (AsSprite)p.RT.GetClass("flash.display.Sprite").Construct();
            stage.StartNativeDrag(p, sprite, StoreDialogController.SlotName(2));
            stage.EndNativeDrag(p, sprite);
        }
        Assert.That(w.Sent, Is.Empty);
    }

    /// <summary>The picked up item left its slot, or another one took its place: no picture, nothing dimmed, nothing moved.
    /// A changed count alone leaves the drag as it is.</summary>
    [Test]
    [GameData]
    public void ADragInTheNativeBankFollowsItsItem([Values("removed", "replaced", "count")] string what)
    {
        var w = Rig();
        w.Book.Apply(new StorageMessage.Extend(24));
        w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 50, 2, 9)));
        w.Sender.CanMove = _ => true;
        var (h, n) = LoadNative(w.C, w.Model);
        var p = n.Player;
        var stage = new UiStage();
        stage.Add(h, () => (p.MouseX, p.MouseY), () => 0);
        n.Join(stage);
        void At(int slot) { var (sx, sy) = n.Window.SlotPlace(slot); var (x, y) = On(h, sx + 30, sy + 30); p.MouseMove(x, y); p.Tick(); }
        At(2); p.MouseButton(true); p.Tick(); At(3); At(4);
        Assert.That((n.DragSprite?.visible, n.Window.Dragged), Is.EqualTo((true, 2)));
        w.Sent.Clear();
        if (what == "count") w.Book.Apply(new StorageMessage.CountSet(0, 50, 4));
        else w.Book.Apply(new StorageMessage.Remove(0, 50));
        if (what == "replaced") w.Book.Apply(new StorageMessage.Add(0, Item(RealId(w.Model), 51, 2)));
        w.C.Process();
        p.Tick();
        bool kept = what == "count";
        Assert.That((n.DragSprite?.visible, n.Window.Dragged), Is.EqualTo((kept, kept ? 2 : -1)));
        p.MouseButton(false); p.Tick();
        Assert.That(w.Sent.Count(m => m is StorageMoveRequest), Is.EqualTo(kept ? 1 : 0));
        Assert.That((n.DragSprite, n.Window.Dragged), Is.EqualTo(((AsSprite)null, -1)));
    }

    // the window's objects stay in this frame: the test keeps only the controller and weak references
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (Wire W, WeakReference Window, WeakReference Player, WeakReference Runtime) ClosedNative()
    {
        var w = Rig(5);
        w.Book.Apply(new StorageMessage.Add(0, Item(20000001, 1, 0)));
        var (h, n) = LoadNative(w.C, w.Model);
        n.Reset();
        h.Unload();
        h.Release();
        n.Release();
        return (w, new WeakReference(n.Window), new WeakReference(n.Player), new WeakReference(n.Player.RT));
    }

    [Test]
    [GameData]
    public void AClosedNativeBanksControllerKeepsNoWindow()
    {
        var (w, window, player, runtime) = ClosedNative();
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.Multiple(() =>
        {
            Assert.That(window.IsAlive, Is.False, "the window");
            Assert.That(player.IsAlive, Is.False, "its player");
            Assert.That(runtime.IsAlive, Is.False, "and its runtime");
            // what the game still tells a closed bank's controller
            Assert.That(() => w.Book.Apply(new StorageMessage.Add(0, Item(20000001, 2, 3))), Throws.Nothing);
            Assert.That(() => w.Book.Apply(new StorageMessage.Currency(9)), Throws.Nothing);
            Assert.That(() => w.Book.Apply(new StorageMessage.Extend(6)), Throws.Nothing);
            Assert.That(() => w.Book.Apply(new StorageMessage.Close()), Throws.Nothing);
            Assert.That(() => w.C.OnCallback("OnItemSearch", new object[] { "x" }), Throws.Nothing);
            Assert.That(() => w.C.Process(), Throws.Nothing);
        });
    }
}
