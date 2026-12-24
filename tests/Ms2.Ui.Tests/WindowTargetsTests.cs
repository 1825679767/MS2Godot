using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What a finger finds in the client's own movies: slots, scroll bars, lists and buttons say themselves what they are.</summary>
[DataFixture]
public class WindowTargetsTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static readonly PerDataSet<MovieSource> movies = new();
    static readonly PerDataSet<GameTables> tables = new();

    static UiHost Open(UiController c)
    {
        packs.Value ??= TestData.Packs(DataSets.Dir());
        movies.Value ??= TestData.Movies(packs.Value);
        tables.Value ??= GameTables.Shared(packs.Value, "en");
        var (rt, p) = movies.Value.Open(c.Movie, r => { r.Budget = 20_000_000; r.FixedWallClock = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc); });
        (p.StageW, p.StageH) = (1920, 1080);
        var h = new UiHost(p, c, new UiModel(tables.Value)) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return h;
    }

    static WindowLook At(UiHost h, AsDisplayObject o)
    {
        var b = o.GetBounds(null);
        return WindowTargets.At(h.Player, (AsDisplayObject)h.Entity, h.Controller.Movie, b.X + b.W / 2, b.Y + b.H / 2);
    }

    static IEnumerable<AsDisplayObject> All(AsDisplayObject o)
    {
        yield return o;
        if (o is AsContainer c) foreach (var k in c.Children.ToList()) foreach (var d in All(k)) yield return d;
    }

    [Test, GameData]
    public void TheBagsScrollBarIsTakenHoldOf()
    {
        var h = Open(new InventoryController());
        var scroll = (AsDisplayObject)h.Child("m_scroll");
        h.Invoke(scroll, "setScrollProperties", 8.0, 0.0, 20.0);
        h.Set(scroll, "enabled", true);
        h.Player.Tick();
        Assert.That(At(h, scroll).Spot, Is.EqualTo(FingerSpot.Handle));
    }

    /// <summary>The plus of the stat points repeats while the mouse holds it, so a finger presses it while it lies there. The other buttons wait for the end of the tap.</summary>
    [Test, GameData]
    public void ThePlusOfTheStatPointsIsHeld()
    {
        var me = UiFixture.Character();
        me.StatPoints.Apply(new AttributePointMessage.Stats(9, new[] { ((byte)0, 0) }));
        var h = Open(new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints });
        var rows = Enumerable.Range(1, 6).Select(i => (AsDisplayObject)h.Child("m_plus", h.Child("m_statPoint" + i))).ToList();
        foreach (var plus in rows) { h.Set(plus, "enabled", true); Assert.That(At(h, plus), Is.EqualTo(new WindowLook(At(h, plus).Hit, FingerSpot.Handle, At(h, plus).Row)), plus.Parent.name); }
        Assert.That(rows.Select(o => At(h, o).Hit), Has.None.EqualTo(FingerHit.None));
        var others = All((AsDisplayObject)h.Entity).Where(o => UiScrollPolicy.HasClass(o, "Button") && !rows.Contains(o) && o.Parent is not null && !UiScrollPolicy.IsScrollBar(o.Parent) && At(h, o).Hit != FingerHit.None).ToList();
        Assert.That(others.Select(o => At(h, o).Spot), Has.Some.EqualTo(FingerSpot.Plain));
    }

    /// <summary>A panel says how far one wheel step moves it, and a finger that drags it goes by that: 32 in the fame board's log.</summary>
    [Test, GameData]
    public void APanelMovesByTheStepItNames()
    {
        var h = Open(new FamePointBoardController());
        var panel = All((AsDisplayObject)h.Entity).First(o => o.name == "m_fameLog");
        double step = Convert.ToDouble(h.Get(panel, "wheelMoveSize"));
        Assert.That(step, Is.EqualTo(32));
        var b = panel.GetBounds(null);
        var rows = new HashSet<double>();
        for (double y = b.Y + 2; y < b.Y + b.H; y += 8)
            for (double x = b.X + 2; x < b.X + b.W; x += 8)
                rows.Add(Math.Round(WindowTargets.At(h.Player, (AsDisplayObject)h.Entity, h.Controller.Movie, x, y).Row, 3));
        var m = panel.ToGlobalMatrix();
        Assert.That(rows, Does.Contain(Math.Round(m.Apply(0, step).Item2 - m.Apply(0, 0).Item2, 3)), string.Join(", ", rows));
    }

    /// <summary>The picture of a figure is turned; the buttons on it stay buttons.</summary>
    [Test, GameData]
    public void AFigureIsTurned()
    {
        var me = UiFixture.Character();
        packs.Value ??= TestData.Packs(DataSets.Dir());
        tables.Value ??= GameTables.Shared(packs.Value, "en");
        // without an item the preview closes itself before its figure is made
        var model = new UiModel(tables.Value) { HasLocalPlayer = true };
        var preview = new ItemPreviewController { Notice = _ => { }, Now = () => 1000 };
        Assert.That(ItemFunctionSweepTests.ItemIds(packs.Value).Any(id => tables.Value.Items.Get(id) is { IsEquip: true, DoNotPreview: 0 }
            && Item.Create(tables.Value.Items, id, 1) is { } item && preview.Open(model, item, 1) && preview.Avatar == ItemPreviewController.AvatarKind.Pc), Is.True, "no item to preview");
        foreach (var c in new UiController[] { new MyInfoController { Record = () => me.ToPcInfo(0), StatPoints = me.StatPoints }, preview, new UgcItemEditDialogController(new UgcManager(null, tables.Value)) { Gender = () => 0 } })
        {
            var h = Open(c);
            // the design window makes its figure once a model is chosen
            if (c is UgcItemEditDialogController)
            {
                c.OnCallback("onChangeModel", new object[] { 1 });
                for (int i = 0; i < 10; i++) h.Player.Tick();
            }
            var area = All((AsDisplayObject)h.Entity).FirstOrDefault(o => o.name == "m_mouseArea");
            Assert.That(area, Is.Not.Null, c.Movie);
            var b = area.GetBounds(null);
            var seen = new Dictionary<FingerSpot, int>();
            int buttons = 0;
            for (double y = b.Y + 4; y < b.Y + b.H; y += 8)
                for (double x = b.X + 4; x < b.X + b.W; x += 8)
                {
                    var look = WindowTargets.At(h.Player, (AsDisplayObject)h.Entity, c.Movie, x, y);
                    seen[look.Spot] = seen.GetValueOrDefault(look.Spot) + 1;
                    if (look.Hit != FingerHit.None) buttons++;
                    if (look.Spot is FingerSpot.Turn or FingerSpot.TurnMove) Assert.That((look.Hit, look.Row), Is.EqualTo((FingerHit.None, 0d)), c.Movie);
                }
            var want = c is UgcItemEditDialogController ? FingerSpot.TurnMove : FingerSpot.Turn;
            TestContext.WriteLine($"{c.Movie}: {string.Join(", ", seen)}, on a button {buttons}");
            Assert.That(seen.GetValueOrDefault(want), Is.GreaterThan(seen.Values.Sum() / 2), c.Movie);
        }
    }

    /// <summary>A button of the bag is found in its middle. Disabled, nothing is pressed there, and the finger is still that button's.</summary>
    [Test, GameData]
    public void ADisabledButtonPressesNothingAndIsStillFound()
    {
        var h = Open(new InventoryController());
        var button = (AsInteractiveObject)All((AsDisplayObject)h.Entity).First(o => o is AsSprite { mouseEnabled: true } && UiScrollPolicy.HasClass(o, "Button") && At(h, o).Hit != FingerHit.None
            && WindowTargets.TargetAt(h.Player, (AsDisplayObject)h.Entity, o.GetBounds(null).X + o.GetBounds(null).W / 2, o.GetBounds(null).Y + o.GetBounds(null).H / 2) == o);
        Assert.That(WindowTargets.IsTarget(button), Is.True);
        Assert.That(At(h, button).Off, Is.False);
        h.Set(button, "enabled", false);
        Assert.That(WindowTargets.IsTarget(button), Is.False);
        Assert.That(At(h, button), Is.EqualTo(new WindowLook(FingerHit.None, FingerSpot.Plain, At(h, button).Row, Off: true)));
        button.visible = false;
        Assert.That(At(h, button).Off, Is.False, "a hidden one is not there");
    }

    /// <summary>Every CLIK button listens for a double click, only to take a fast second click. It gets no menu for that.</summary>
    [Test, GameData]
    public void APlainButtonHasNoDoubleClick()
    {
        var h = Open(new InventoryController());
        var buttons = All((AsDisplayObject)h.Entity).Where(o => UiScrollPolicy.HasClass(o, "Button") && o.hasEventListener("doubleClick")).ToList();
        foreach (var o in buttons.SelectMany(All).OfType<AsInteractiveObject>()) o.doubleClickEnabled = true;
        var looks = buttons.Select(o => At(h, o))
            .Where(l => l is { Hit: FingerHit.Target, Spot: FingerSpot.Plain }).ToList();
        Assert.That(looks, Is.Not.Empty);
        Assert.That(looks.Where(l => l.Double), Is.Empty);
    }

    /// <summary>Beside the window's movie there is nothing.</summary>
    [Test, GameData]
    public void OutsideTheWindowThereIsNothing()
    {
        var h = Open(new InventoryController());
        Assert.That(WindowTargets.At(h.Player, (AsDisplayObject)h.Entity, h.Controller.Movie, 1915, 1075), Is.EqualTo(default(WindowLook)));
    }

    /// <summary>What a window shows is what its fit is made from: hidden parts and what a scroll rectangle cuts off do not count, and
    /// looking costs no memory.</summary>
    [Test, GameData]
    public void TheShownPartLeavesOutWhatIsHidden()
    {
        var h = Open(new InventoryController());
        var window = (AsDisplayObject)h.Entity;
        var all = WindowBounds.Shown(window);
        var own = h.Controller.DialogBounds();
        Assert.That(all.W, Is.EqualTo(own.Width).Within(60.0));
        Assert.That(all.H, Is.EqualTo(own.Height).Within(60.0));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++) WindowBounds.Shown(window);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(2000));
        window.ScrollRect = new RectD(20, 30, 100, 50);
        var cut = WindowBounds.Shown(window);
        var (x, y) = window.ToGlobalMatrix().Apply(0, 0);
        Assert.That((cut.X, cut.Y, cut.W, cut.H), Is.EqualTo((x, y, 100.0, 50.0)));
        window.ScrollRect = null;
        window.IsVisible = false;
        Assert.That(WindowBounds.Shown(window).IsEmpty);
    }

    /// <summary>A movie with an empty first frame tells no width of its own: what it shows is its size.</summary>
    [Test, GameData]
    public void AWindowWithoutASizeOfItsOwnIsMeasuredByWhatItShows()
    {
        var h = Open(new InviteMentoringDialogController());
        Assert.That(h.Controller.DialogBounds().Width, Is.EqualTo(0f), "the movie tells its width now");
        var b = h.Controller.ShownBounds();
        Assert.That(b.Height, Is.InRange(300f, 900f));
        Assert.That(b.Width, Is.InRange(300f, 900f));
    }

    /// <summary>A modal window lays a cover over the whole stage behind it; what counts is its content.</summary>
    [Test, GameData]
    public void TheCoverBehindAModalWindowIsNotItsContent()
    {
        var h = Open(new InventoryController());
        var window = (AsContainer)h.Entity;
        var content = WindowBounds.Shown(window, 1920, 1080);
        var cover = (AsSprite)h.Player.RT.GetClass("flash.display.Sprite").Construct();
        cover.graphics.beginFill(0);
        var (x, y) = window.ToGlobalMatrix().Apply(0, 0);
        cover.graphics.drawRect(-x, -y, 1920, 1080);
        window.addChildAt(cover, 0);
        var all = WindowBounds.Shown(window);
        Assert.That(new[] { all.X, all.Y, all.W, all.H }, Is.EqualTo(new[] { 0.0, 0.0, 1920.0, 1080.0 }).Within(0.1));
        Assert.That(WindowBounds.Shown(window, 1920, 1080), Is.EqualTo(content));
        foreach (var k in window.Children.ToList()) if (k != cover) k.IsVisible = false;
        Assert.That(WindowBounds.Shown(window, 1920, 1080).IsEmpty, "nothing but the cover is shown");
    }
}
