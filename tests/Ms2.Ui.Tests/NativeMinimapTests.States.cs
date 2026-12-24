using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// The native minimap when something changes under it: a list built again, a mark that walks from under the mouse, another form.
public partial class HudTests
{
    static MinimapMarker MarkOf(MapRig r, int i) => (MinimapMarker)r.C.Marks[i].Clip;

    static (double X, double Y) OnStage(MapRig r, MinimapMarker m)
    {
        var (x, y) = r.C.Native.PlaceIn(m);
        return (r.E.x + x, r.E.y + r.C.Native.PanelTop + y);
    }

    /// <summary>An answer to the list's own opening builds its rows again: the row under the mouse stays lit, and a click that began
    /// before it still counts.</summary>
    [Test, GameData]
    public void AChannelListBuiltAgainKeepsTheRowUnderTheMouseAndItsClick()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        r.Click(40, 15);
        r.Run(30);
        r.Move(60, 46 + 26 * 2);
        r.Run(2);
        Assert.That(n.Hovered, Is.SameAs(n.ChannelRows[2]));
        r.H.Player.MouseButton(true);
        r.C.Notify(keepListOpen: true);
        r.Run(2);
        Assert.That(n.Hovered, Is.SameAs(n.ChannelRows[2]), "the row of the new list under the mouse");
        Assert.That(n.Held, Is.SameAs(n.ChannelRows[2]), "the row of the new list that is held");
        r.Asked.Clear();
        r.H.Player.MouseButton(false);
        r.Run(2);
        Assert.That(r.Asked.Count(a => a.EndsWith("OnChangeChannel")), Is.EqualTo(1));
        Assert.That(n.Open, Is.Null);
    }

    /// <summary>The words of the channel's button, after a row was chosen and after the server's word.</summary>
    [Test, GameData]
    public void TheChannelButtonOfTheNativeMinimapSaysWhatTheMovieSays()
    {
        var both = new[] { new MapRig(false), new MapRig(true) };
        void Same(string after) => Assert.That(both[1].Channel, Is.EqualTo(both[0].Channel), after);
        Same("at the start");
        foreach (var r in both) { r.Click(40, 15); r.Run(30); r.Click(60, 46 + 26 * 2); r.Run(30); }
        Same("a chosen row");
        foreach (var r in both) { r.H.Model.Field.Channel = 1; r.C.ApplySelectedChannel(); r.Run(5); }
        Same("the server's channel");
        foreach (var r in both) { r.C.Notify(); r.Run(5); }
        Same("the list built again");
    }

    /// <summary>A boss's tooltip is the shared one: it goes when the mark walks from under a mouse that stands still, or is hidden,
    /// and comes when it walks under it.</summary>
    [Test, GameData]
    public void ABossTooltipFollowsTheMarkUnderAStillMouse()
    {
        var at = new Vec3(100, 100, 0);
        var r = new MapRig(true, (c, _) => c.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "", true, false), Position = () => at, Moves = true }));
        r.Move(100, 200);
        r.Run(40);
        var m = MarkOf(r, 2);
        m.UserFunction = new AsPlainFunction(r.H.RT, new NativeMethod("boss", (_, _) => r.H.Obj(("npcID", 1))));
        var (x, y) = OnStage(r, m);
        r.Asked.Clear();
        r.H.Player.MouseMove(x, y);
        r.Run(2);
        Assert.That(r.C.Native.Hovered, Is.SameAs(m));
        (int, string) Tips() => (r.Asked.Count(a => a == "Tooltip createTooltip"), r.Asked.Last(a => a.StartsWith("Tooltip ")));
        Assert.That(Tips(), Is.EqualTo((1, "Tooltip createTooltip")), "the mouse on the boss");
        at = new Vec3(50, 150, 0);
        r.Run(20);
        Assert.That(Tips(), Is.EqualTo((1, "Tooltip destroyTooltip")), "the boss walked away");
        at = new Vec3(100, 100, 0);
        r.Run(20);
        Assert.That(Tips(), Is.EqualTo((2, "Tooltip createTooltip")), "the boss came back");
        m.Visible = false;
        r.C.Native.Advance(r.Now += 16);
        Assert.That(Tips(), Is.EqualTo((2, "Tooltip destroyTooltip")), "the boss is hidden");
    }

    /// <summary>A view from outside that shows the large map: what is saved is still the minimap's own size.</summary>
    [Test, GameData]
    public void TheLargeMapOfAViewFromOutsideIsNotSaved()
    {
        var r = new MapRig(true);
        string own = r.Saved();
        r.C.Native.Show(new MinimapView(100, 50, 180, 140, Bare: true));
        Assert.That(r.Saved(), Is.EqualTo(own), "the view");
        r.C.OnTabKeyDown();
        Assert.That(r.Saved(), Is.EqualTo(own), "its large map");
        r.C.OnTabKeyUp();
        r.C.Native.Show(null);
        Assert.That(r.Saved(), Is.EqualTo(own), "the own place again");
    }

    /// <summary>The stage shrinks under a view from outside: the minimap that comes back fits it.</summary>
    [Test, GameData]
    public void AMinimapBehindAViewFitsAStageThatShrank()
    {
        double Height(bool view)
        {
            var r = new MapRig(true);
            r.Move(100, 200);
            r.Run(2);
            for (int i = 0; i < 30; i++) r.H.Player.Wheel(3);
            var n = r.C.Native;
            if (view) n.Show(new MinimapView(100, 50, 180, 140, Bare: true));
            (r.H.Player.StageW, r.H.Player.StageH) = (1280, 500);
            r.H.Invoke("changeStageSize");
            if (view) n.Show(null);
            return n.Height;
        }
        Assert.That(Height(true), Is.EqualTo(Height(false)).Within(.01));
    }

    /// <summary>The window's data comes again (the report button comes, an import) while the key holds the large map.</summary>
    [Test, GameData]
    public void NewDataUnderTheLargeMapLeavesTheMinimapAsTheMovie([Values] bool held)
    {
        var both = new[] { new MapRig(false), new MapRig(true) };
        foreach (var r in both)
        {
            r.Move(100, 200);
            r.H.Player.Wheel(3);
            r.Run(30);
            r.C.OnTabKeyDown();
            r.Run(30);
            r.C.SetReportVisible(true);
            r.Run(30);
            if (!held) { r.C.OnTabKeyUp(); r.Run(30); }
            r.Away();
            r.Run(30);
        }
        SameMinimap(both[0], both[1], held ? "with the key held" : "after the key");
    }

    /// <summary>Another form while the key holds the large map: the small one stands where it stood.</summary>
    [Test, GameData]
    public void AnotherFormUnderTheLargeMapPutsTheSmallOneBack([Values] bool native, [Values] bool dragged)
    {
        var r = new MapRig(native);
        if (dragged) r.Drag(100, 31, -300, 200);
        r.Away();
        r.Run(30);
        var (saved, parts) = (r.Saved(), r.Parts().ToArray());
        r.C.OnTabKeyDown();
        r.Run(10);
        r.Switch();
        Assert.That(r.Saved(), Is.EqualTo(saved));
        foreach (var ((what, a), (_, b)) in parts.Zip(r.Parts())) Assert.That((b.X, b.Y), Is.EqualTo((a.X, a.Y)).Within(1.1), what);
        Assert.That(r.H.RT.Errors, Is.Empty);
    }

    /// <summary>A ping and the whole map are there in the other form too, whichever it is.</summary>
    [Test, GameData]
    public void PingsAndTheWholeMapStayInTheOtherForm([Values] bool native, [Values] bool whole)
    {
        var r = new MapRig(native);
        if (whole)
        {
            r.Move(r.Wide - 20, 200);
            r.Run(30);
            for (int i = 0; i < 2; i++) { r.ClickFromRight(20, RowBottom + 208); r.Run(30); }
            Assert.That(r.C.FullMap, Is.True);
        }
        r.C.AddPing(77, 1, new Vec3(120, 60, 0));
        r.Run(10);
        Assert.That(r.C.TryGetPing(77, out var first, out _) && first != null, Is.True, "the ping");
        for (int turn = 0; turn < 2; turn++)
        {
            r.Switch();
            Assert.That(r.C.TryGetPing(77, out var clip, out _) && clip != null, Is.True, $"switch {turn}");
            Assert.That(r.C.FullMap, Is.EqualTo(whole), $"switch {turn}: the whole map");
        }
    }

    /// <summary>A name that is switched on for a mark that stands still is placed by it.</summary>
    [Test, GameData]
    public void ANameThatComesToAStandingMarkIsPlaced()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        n.ChangesTaken();
        var m = MarkOf(r, 0);
        m.TakeChanges();
        r.H.Invoke("changeEntityData", m, r.H.Obj(("showtext", true), ("name", "Here")));
        Assert.That(n.Labels, Does.Contain(m));
        Assert.That(m.TakeChanges() & (MinimapMarker.Changes.Place | MinimapMarker.Changes.Text), Is.EqualTo(MinimapMarker.Changes.Place | MinimapMarker.Changes.Text));
    }

    /// <summary>changeEntityData without another picture: the marks of a layer lie on each other as the movie's do.</summary>
    [Test, GameData]
    public void AMarkThatGetsNewDataLiesWhereTheMovieHasIt()
    {
        static string Order(MapRig r, AsObject[] marks)
        {
            object[] all = marks[0] is MinimapMarker k ? r.C.Native.LayerMarks[k.Layer].ToArray<object>() : ((AsDisplayObject)marks[0]).Parent.Children.ToArray<object>();
            return string.Join(" ", marks.Select((m, i) => (i, At: Array.IndexOf(all, m))).OrderBy(o => o.At).Select(o => o.i));
        }
        var orders = new[] { false, true }.Select(native =>
        {
            var r = new MapRig(native, (c, _) => { for (int i = 0; i < 2; i++) { int at = i; c.Marks.Add(new() { Entity = new MinimapIcons.Entity("portal", "", "portal", "", true, false), Position = () => new Vec3(at * 40, 90, 0), HasPortal = true, PortalId = 5 + i }); } });
            var marks = r.C.Marks.Select(m => m.Clip).ToArray();
            string first = Order(r, marks);
            marks[1] = (AsObject)r.H.Invoke("changeEntityData", marks[1], r.H.Obj(("frame", "disabled")));
            string same = Order(r, marks);
            marks[0] = (AsObject)r.H.Invoke("changeEntityData", marks[0], r.H.Obj(("name", "x"), ("layer", "portal")));
            return $"{first}, {same}, {Order(r, marks)}";
        }).ToArray();
        Assert.That(orders[1], Is.EqualTo(orders[0]));
    }

    /// <summary>The words of the icon list are measured when it is built, not with every move over it.</summary>
    [Test, GameData]
    public void TheIconListIsMeasuredOnce()
    {
        var r = new MapRig(true);
        var n = r.C.Native;
        int measured = 0;
        n.RowWordsWide = s => { measured++; return s.Length * 7; };
        r.ClickFromRight(37, 15);
        r.Run(30);
        Assert.That(n.Open, Is.SameAs(NativeMinimap.Search));
        Assert.That(measured, Is.GreaterThan(0));
        measured = 0;
        for (int i = 0; i < 20; i++) { r.Move(r.Wide - 60, 45 + 5 * i); r.Run(1); }
        Assert.That(measured, Is.Zero);
        n.RowWordsWide = s => 300;
        Assert.That(n.ListPlace.W, Is.EqualTo(367), "another measure counts at once");
    }

    /// <summary>The window at the stage's left edge: the words of a mark beside it do not begin off the stage.</summary>
    [Test, GameData]
    public void AMarksWordsStayOnTheStageAtItsLeftEdge()
    {
        var r = new MapRig(true);
        r.Drag(100, 31, -3000, 100);
        r.Run(5);
        var n = r.C.Native;
        Assert.That(r.E.x, Is.EqualTo(0).Within(.01));
        var m = MarkOf(r, 0);
        m.UserFunction = new AsPlainFunction(r.H.RT, new NativeMethod("words", (_, _) => r.H.Obj(("text", "a long name"))));
        var (x, y) = OnStage(r, m);
        r.H.Player.MouseMove(x, y);
        r.Run(2);
        Assert.That(n.Tip, Is.SameAs(m));
        Assert.That(n.TipPlace(400, 30).X, Is.EqualTo(0).Within(.01));
    }

    /// <summary>A ping that fails does not leave the finger's point for the next question.</summary>
    [Test, GameData]
    public void AFailedPingForgetsItsPoint()
    {
        var r = new MapRig(true);
        r.C.Send = _ => throw new InvalidOperationException("no connection");
        Assert.That(r.HasMouse, Is.False);
        Assert.Throws<InvalidOperationException>(() => r.C.Native.Ping(100, 200, blue: false));
        Assert.That(r.HasMouse, Is.False);
    }
}
