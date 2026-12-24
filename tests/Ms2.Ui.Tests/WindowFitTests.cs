using System;
using System.Linq;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The size and place of the windows on a touch screen (<see cref="WindowFit"/>) and which movies are windows
/// (<see cref="WindowMovies"/>).</summary>
public class WindowFitTests
{
    // a 3120 x 1440 phone, 512 dots per inch, 145 px kept free at both short sides
    const float W = 3120f, H = 1440f, Dpi = 512f, Safe = 145f;
    static readonly float Mm = WindowFit.PxPerMm(W, H, Dpi);
    static readonly FitBox Phone = WindowFit.Area(W, H, Safe, 0f, Safe, 0f, Mm);

    static void Inside(FitBox at, FitBox area)
    {
        Assert.That(at.X, Is.GreaterThanOrEqualTo(area.X - 1f));
        Assert.That(at.Y, Is.GreaterThanOrEqualTo(area.Y - 1f));
        Assert.That(at.Right, Is.LessThanOrEqualTo(area.Right + 1f));
        Assert.That(at.Bottom, Is.LessThanOrEqualTo(area.Bottom + 1f));
    }

    [Test]
    public void TheFormFollowsTheOptionAndTheScreen()
    {
        Assert.That(WindowFit.FormOf(TouchOptions.Mode.Auto, false, 70f), Is.EqualTo(WindowForm.Pc));
        Assert.That(WindowFit.FormOf(TouchOptions.Mode.Auto, true, 71f), Is.EqualTo(WindowForm.Phone));
        Assert.That(WindowFit.FormOf(TouchOptions.Mode.Auto, true, 100f), Is.EqualTo(WindowForm.Tablet));
        Assert.That(WindowFit.FormOf(TouchOptions.Mode.Off, true, 71f), Is.EqualTo(WindowForm.Pc));
        Assert.That(WindowFit.FormOf(TouchOptions.Mode.On, false, 300f), Is.EqualTo(WindowForm.Phone));
    }

    /// <summary>The windows, the controls and the chat take the same screens for a phone's, up to the very edge.</summary>
    [TestCase(3120, 1440, 512)]
    [TestCase(1280, 720, 226)]
    [TestCase(2560, 1600, 302)]
    [TestCase(1600, 1000, 254)]
    [TestCase(1600, 999, 254)]
    [TestCase(1920, 1080, 96)]
    public void OneTestTellsAPhone(int w, int h, int dpi)
    {
        float side = MathF.Min(w, h) / WindowFit.PxPerMm(w, h, dpi);
        bool phone = WindowFit.FormOf(TouchOptions.Mode.Auto, true, side) == WindowForm.Phone;
        Assert.That(TouchHudPlaces.IsPhone(w, h, dpi), Is.EqualTo(phone));
        Assert.That(TouchOptions.CompactChat(TouchOptions.Mode.Auto, true, side), Is.EqualTo(phone));
        Assert.That(phone, Is.EqualTo(h is 1440 or 720 or 999));
    }

    /// <summary>A large monitor's low density does not make its windows tiny: it counts as 150 mm high.</summary>
    [Test]
    public void MillimetresComeFromTheDensity()
    {
        Assert.That(Mm, Is.EqualTo(20.157f).Within(0.001f));
        Assert.That(WindowFit.PxPerMm(2560f, 1440f, 96f), Is.EqualTo(9.6f).Within(0.001f));
    }

    [Test]
    public void AWindowFillsTheSafeAreaAndIsInTheMiddle([Values(582f, 1087f, 940f, 1690f)] float w, [Values(284f, 730f, 984f)] float h)
    {
        var box = new FitBox(300f, 40f, w, h);
        var at = WindowFit.One(box, box, Phone, WindowFit.MaxScale(WindowForm.Phone, 1f, Mm)).Of(box);
        Inside(at, Phone);
        Assert.That(at.X + at.Right, Is.EqualTo(W).Within(1.01f));
        Assert.That(at.Y - Phone.Y, Is.EqualTo(Phone.Bottom - at.Bottom).Within(1.01f));
        bool fills = at.W >= Phone.W - 1f || at.H >= Phone.H - 1f, limit = MathF.Abs(at.W / w - Mm * WindowFit.MaxMmPerUnit) < 0.01f;
        Assert.That(fills || limit);
    }

    /// <summary>A screen whose parts reach over the stage's edges covers it; a wide window hanging over one edge does not.</summary>
    [Test]
    public void AScreenIsFullByWhatIsOnTheStage()
    {
        Assert.That(WindowFit.IsFull(new FitBox(-40f, 0f, 2000f, 1080f), 1920f, 1080f));
        Assert.That(WindowFit.IsFull(new FitBox(-600f, 0f, 1920f, 1080f), 1920f, 1080f), Is.False);
        Assert.That(WindowFit.IsFull(new FitBox(0f, 0f, 1920f, 900f), 1920f, 1080f), Is.False);
    }

    [Test]
    public void ABoxLeavesTheAreaOverAnyEdge()
    {
        var area = new FitBox(10f, 10f, 100f, 50f);
        Assert.That(new FitBox(10f, 10f, 100f, 50f).Leaves(area, 1f), Is.False);
        Assert.That(new FitBox(8f, 10f, 10f, 10f).Leaves(area, 1f));
        Assert.That(new FitBox(10f, 8f, 10f, 10f).Leaves(area, 1f));
        Assert.That(new FitBox(105f, 10f, 7f, 10f).Leaves(area, 1f));
        Assert.That(new FitBox(10f, 55f, 10f, 7f).Leaves(area, 1f));
        Assert.That(new FitBox(-5f, 20f, 30f, 10f).Union(area), Is.EqualTo(new FitBox(-5f, 10f, 115f, 50f)));
    }

    [Test]
    public void ASmallBoxStaysSmall()
    {
        var box = new FitBox(0f, 0f, 282f, 200f);
        var at = WindowFit.One(box, box, Phone, WindowFit.MaxScale(WindowForm.Phone, 1f, Mm)).Of(box);
        Assert.That(at.W / Mm, Is.EqualTo(282f * WindowFit.MaxMmPerUnit).Within(0.1f));
    }

    /// <summary>The safe area may be on one side only: the window is in the middle of the screen all the same.</summary>
    [Test]
    public void TheAreaIsEvenWithOneInset()
    {
        var a = WindowFit.Area(W, H, Safe, 0f, 0f, 60f, Mm);
        Assert.That(a.X, Is.EqualTo(W - a.Right).Within(0.01f));
        Assert.That(a.X, Is.GreaterThanOrEqualTo(Safe));
        Assert.That(a.Bottom, Is.LessThanOrEqualTo(H - 60f));
        // the phone turned round
        Assert.That(WindowFit.Area(W, H, 0f, 0f, Safe, 60f, Mm), Is.EqualTo(a));
    }

    [Test]
    public void TwoWindowsStandBesideEachOther()
    {
        FitBox left = new(100f, 200f, 800f, 740f), right = new(1200f, 90f, 582f, 834f);
        float gap = 16f;
        var (l, r) = WindowFit.Pair(left, left, right, right, Phone, 10f, gap);
        FitBox a = l.Of(left), b = r.Of(right);
        Inside(a, Phone);
        Inside(b, Phone);
        Assert.That(l.Scale, Is.EqualTo(r.Scale));
        Assert.That(a.Y, Is.EqualTo(b.Y).Within(0.01f));
        Assert.That(b.X - a.Right, Is.EqualTo(gap).Within(1.01f));
        Assert.That(a.X + b.Right, Is.EqualTo(W).Within(2.01f));
    }

    /// <summary>What hangs over a window's edge stays in the area, but the frame is what lies in the middle and in line.</summary>
    [Test]
    public void TheFrameIsInTheMiddleNotItsOrnaments()
    {
        FitBox frame = new(100f, 100f, 400f, 300f), shown = new(90f, 60f, 410f, 340f);
        Assert.That(WindowFit.Frame(frame, shown), Is.EqualTo(frame));
        var one = WindowFit.One(shown, frame, Phone, 2f);
        Inside(one.Of(shown), Phone);
        var at = one.Of(frame);
        Assert.That(at.X + at.Right, Is.EqualTo(Phone.X + Phone.Right).Within(1.01f));
        Assert.That(at.Y + at.Bottom, Is.EqualTo(Phone.Y + Phone.Bottom).Within(1.01f));
        // it fills the height: smaller by the ornament, still in the middle
        one = WindowFit.One(shown, frame, Phone, 100f);
        Inside(one.Of(shown), Phone);
        at = one.Of(frame);
        Assert.That(at.X + at.Right, Is.EqualTo(Phone.X + Phone.Right).Within(1.01f));
        Assert.That(at.Y + at.Bottom, Is.EqualTo(Phone.Y + Phone.Bottom).Within(1.01f));
        // a part that hangs out far does not make the window tiny: all of it stays on the screen, as large as it fits
        FitBox far = new(100f, 0f, 400f, 400f);
        one = WindowFit.One(far, frame, Phone, 100f);
        Inside(one.Of(far), Phone);
        Assert.That(one.Scale, Is.EqualTo(Phone.H / 400f).Within(0.001f));

        FitBox other = new(700f, 20f, 500f, 500f);
        var (l, r) = WindowFit.Pair(shown, frame, other, other, Phone, 100f, 16f);
        Assert.That(l.Of(frame).Y, Is.EqualTo(r.Of(other).Y).Within(0.01f));
        Inside(l.Of(shown), Phone);
        Inside(r.Of(other), Phone);
    }

    /// <summary>A size that counts an empty strip beside the window does not move what is seen out of the middle.</summary>
    [Test]
    public void AnEmptySideOfTheToldSizeIsNoPartOfTheFrame()
    {
        FitBox told = new(100f, 100f, 604f, 780f), shown = new(100f, 80f, 561f, 790f);
        var frame = WindowFit.Frame(told, shown);
        Assert.That(frame, Is.EqualTo(new FitBox(100f, 100f, 561f, 770f)));
        var at = WindowFit.One(shown, frame, Phone, 2f).Of(shown);
        Inside(at, Phone);
        Assert.That(at.X + at.Right, Is.EqualTo(Phone.X + Phone.Right).Within(1.01f));
    }

    /// <summary>A size told right but at another place than the window is drawn at: the drawn place is the frame.</summary>
    [TestCase(80f, 0f)]
    [TestCase(-60f, 30f)]
    [TestCase(3f, -2f)]
    public void ASizeToldBesideTheWindowIsTheFrameWhereItIsDrawn(float dx, float dy)
    {
        FitBox shown = new(300f, 100f, 400f, 300f), told = new(300f + dx, 100f + dy, 400.5f, 299.5f);
        var frame = WindowFit.Frame(told, shown);
        Assert.That((frame.X, frame.W), Is.EqualTo((shown.X, shown.W)));
        var at = WindowFit.One(shown, frame, Phone, 2f).Of(shown);
        Assert.That(at.X + at.Right, Is.EqualTo(Phone.X + Phone.Right).Within(1.01f));
        Assert.That(at.Y + at.Bottom, Is.EqualTo(Phone.Y + Phone.Bottom).Within(2.01f));
    }

    /// <summary>An emblem over the upper edge and a told size that ends a little below the drawn one (the options) are no window that is
    /// drawn elsewhere: the emblem stays out of the frame.</summary>
    [Test]
    public void AnEmblemOverTheEdgeIsNoWindowBesideItsSize()
    {
        FitBox told = new(0f, 0f, 686f, 686f), shown = new(0f, -15f, 686f, 696f);
        Assert.That(WindowFit.Frame(told, shown), Is.EqualTo(new FitBox(0f, 0f, 686f, 681f)));
    }

    /// <summary>A size the movie tells wrongly (a screen's width for a box in its middle, or an origin in the middle) is not the frame.</summary>
    [Test]
    public void AFrameThatIsNotShownIsNone()
    {
        FitBox shown = new(700f, 300f, 400f, 300f);
        Assert.That(WindowFit.Frame(new(0f, 0f, 1920f, 1080f), shown), Is.EqualTo(shown));
        Assert.That(WindowFit.Frame(new(900f, 450f, 400f, 300f), shown), Is.EqualTo(shown));
    }

    /// <summary>A tablet's slot is 7 mm, and a window at a PC's edge stays at the edge of the area.</summary>
    [Test]
    public void ATabletKeepsThePlaceAndMakesASlotLargeEnough()
    {
        float mm = WindowFit.PxPerMm(2560f, 1600f, 300f);
        var area = WindowFit.Area(2560f, 1600f, 0f, 0f, 0f, 0f, mm);
        float max = WindowFit.MaxScale(WindowForm.Tablet, 1f, mm);
        var pc = new FitPlace(1f, 0f, 0f);
        var corner = new FitBox(2560f - 582f, 0f, 582f, 834f);
        var fit = WindowFit.Placed(corner, pc, 2560f, 1600f, area, max);
        Assert.That(fit.Scale * WindowFit.SlotUnits / mm, Is.EqualTo(WindowFit.SlotMm).Within(0.01f));
        var at = fit.Of(corner);
        Assert.That(at.Right, Is.EqualTo(area.Right).Within(1f));
        Assert.That(at.Y, Is.EqualTo(area.Y).Within(1f));
        var middle = new FitBox(989f, 383f, 582f, 834f);
        at = WindowFit.Placed(middle, pc, 2560f, 1600f, area, max).Of(middle);
        Assert.That(at.X + at.Right, Is.EqualTo(2560f).Within(1.01f));
    }

    [Test]
    public void AMovedWindowStaysInside()
    {
        var box = new FitBox(50f, 60f, 582f, 834f);
        var from = WindowFit.One(box, box, Phone, 1.2f);
        foreach (var (dx, dy) in new[] { (9999f, 9999f), (-9999f, -9999f), (10f, 5f) })
            Inside(WindowFit.Moved(box, from, dx, dy, Phone).Of(box), Phone);
        var a = from.Of(box);
        var b = WindowFit.Moved(box, from, 10f, 5f, Phone).Of(box);
        Assert.That((b.X - a.X, b.Y - a.Y), Is.EqualTo((10f, 5f)));
    }

    /// <summary>A full screen keeps the stage its parts need, and is never drawn smaller than on a PC.</summary>
    [Test]
    public void AFullScreenKeepsItsStage()
    {
        float s = WindowFit.FullScale(WindowForm.Phone, 1f, Mm, W, H);
        Assert.That(s, Is.EqualTo(2f).Within(0.001f));
        Assert.That(H / s, Is.GreaterThanOrEqualTo(WindowFit.FullShort - 0.01f));
        Assert.That(WindowFit.FullScale(WindowForm.Phone, 1.2f, 4f, 1280f, 720f), Is.EqualTo(1.2f));
    }

    /// <summary>A window with bars along the screen's edges gets the stage its content has room on, on every screen.</summary>
    [Test]
    public void AWindowSpreadOverTheStageKeepsRoomForItsParts()
    {
        foreach (var (c, stageW, stageH) in new (UiController, float, float)[] { (new AllianceQuestDialogController(), 1780f, 980f), (new SurvivalGameResultDialogController(null), 1024f, 720f) })
        {
            Assert.That(WindowMovies.OnWholeStage(c.Movie), c.Movie);
            foreach (var (w, h, dpi) in new[] { (W, H, Dpi), (2560f, 1600f, 276f), (2048f, 1536f, 264f), (1280f, 720f, 226f) })
            {
                float s = WindowMovies.StageScale(c.Movie, WindowForm.Phone, 0.7f, WindowFit.PxPerMm(w, h, dpi), w, h);
                Assert.That(s, Is.GreaterThan(0.7f));
                Assert.That(w / s, Is.GreaterThanOrEqualTo(stageW - 0.1f), $"{c.Movie} on {w} x {h}");
                Assert.That(h / s, Is.GreaterThanOrEqualTo(stageH - 0.1f), $"{c.Movie} on {w} x {h}");
                s = WindowMovies.StageScale(c.Movie, WindowForm.Phone, 0.7f, WindowFit.PxPerMm(w, h, dpi), w, h, 60f);
                Assert.That((w - 120f) / s, Is.GreaterThanOrEqualTo(stageW - 0.1f), $"{c.Movie} on {w} x {h} between safe edges");
            }
        }
    }

    /// <summary>A window whose picture of a fixed size covers a small screen keeps the PC's scale: on a smaller stage its button
    /// would be cut off with it.</summary>
    [Test]
    public void AWindowWithAFixedPictureKeepsItsStage()
    {
        foreach (string movie in new[] { new ChangeJobDialogController().Movie, "uishopdialog", null })
        {
            Assert.That(WindowMovies.OnWholeStage(movie), Is.False, movie);
            Assert.That(WindowMovies.StageScale(movie, WindowForm.Phone, 0.7f, WindowFit.PxPerMm(1280f, 720f, 226f), 1280f, 720f), Is.Zero, movie);
        }
    }

    /// <summary>A talk has the screen between the safe edges, in the middle, and never past 2:1: there the movie changes to a
    /// smaller layout.</summary>
    [Test]
    public void ATalkHasTheScreenBetweenTheSafeEdges()
    {
        Assert.That(WindowFit.TalkPart(new FitBox(145f, 0f, 2830f, 1440f), 1440f), Is.EqualTo((145f, 2830f)));
        Assert.That(WindowFit.TalkPart(new FitBox(0f, 0f, 1280f, 720f), 720f), Is.EqualTo((0f, 1280f)));
        var (x, w) = WindowFit.TalkPart(new FitBox(0f, 0f, 3120f, 1440f), 1440f);
        Assert.That(1440f / w, Is.GreaterThan(0.5f));
        Assert.That(w, Is.GreaterThan(2800f));
        Assert.That(x + w / 2f, Is.EqualTo(1560f).Within(0.01f));
    }

    [Test]
    public void TheWindowsAreKnownByLayerAndName()
    {
        static WindowKind Kind(string movie, int layer = CommonDepth.Dialog, bool dialog = true, bool overlay = false, bool standing = false) =>
            WindowMovies.KindOf(movie, layer, dialog, overlay, standing);
        Assert.That(Kind("uishopdialog"), Is.EqualTo(WindowKind.Window));
        Assert.That(Kind("uishopdialog", overlay: true), Is.EqualTo(WindowKind.None));
        Assert.That(Kind("uitooltip", CommonDepth.Tooltip), Is.EqualTo(WindowKind.None));
        Assert.That(Kind("uitimerdialog"), Is.EqualTo(WindowKind.None));
        Assert.That(Kind("uiminimapdialog", CommonDepth.BuiltinDialog), Is.EqualTo(WindowKind.None));
        Assert.That(Kind("UISystemMenuDialog", CommonDepth.BuiltinDialog, standing: true), Is.EqualTo(WindowKind.Window));
        Assert.That(Kind("uimessagebox", CommonDepth.SystemText, false, true), Is.EqualTo(WindowKind.Window));
        Assert.That(Kind("uiglobalportaldialog", standing: true), Is.EqualTo(WindowKind.Side));
        Assert.That(Kind(null), Is.EqualTo(WindowKind.None));
        var talk = new TalkCinematicController();
        Assert.That(Kind(talk.Movie, talk.LoadLayer, talk.IsDialogEntity, talk.FullViewportOverlay), Is.EqualTo(WindowKind.Screen));
    }

    /// <summary>What the client keeps open by itself is a mark of the HUD, not a window: a score, a boss's bar, the mail notice. The
    /// revival box and the system menu are windows all the same.</summary>
    [Test]
    public void WhatStandsByItselfIsNoWindow()
    {
        static WindowKind Kind(UiController c) =>
            WindowMovies.KindOf(c.Movie, CommonDepth.Dialog, c.IsDialogEntity, c.FullViewportOverlay, c.AlwaysOn || c.NotClosable);
        foreach (UiController c in new UiController[] { new StormBarController(), new PvPKillLogController(), new SystemMailNotifyDialogController() })
            Assert.That(Kind(c), Is.EqualTo(WindowKind.None), c.Movie);
        foreach (UiController c in new UiController[] { new RevivalDialogController(), new SystemMenuController() })
            Assert.That(Kind(c), Is.EqualTo(WindowKind.Window), c.Movie);
    }

    /// <summary>What the client opens again with every field is there all the time: as a window it would darken the game for good.</summary>
    [Test]
    public void NothingTheFieldBringsIsAWindow()
    {
        int seen = 0;
        foreach (var t in typeof(UiController).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(UiController).IsAssignableFrom(t)
                     && t.GetConstructor(Type.EmptyTypes) != null))
        {
            var c = (UiController)Activator.CreateInstance(t);
            if (!c.ReopenedAtFieldEnter) continue;
            seen++;
            Assert.That(WindowMovies.KindOf(c.Movie, TouchRoute.LayerOf(c.LoadLayer, c.AlwaysOn), c.IsDialogEntity, c.FullViewportOverlay,
                c.AlwaysOn || c.NotClosable), Is.EqualTo(WindowKind.None), t.Name);
        }
        Assert.That(seen, Is.GreaterThan(10));
    }

    /// <summary>A panel about the character or the house beside it keeps its edge of the screen.</summary>
    [Test]
    public void ASidePanelIsLargeAtItsOwnEdge()
    {
        Assert.That(WindowMovies.KindOf("uibeautyshopdialog", CommonDepth.Dialog, true, false, true), Is.EqualTo(WindowKind.Side));
        var box = new FitBox(2652f, 368f, 459f, 593f);
        var at = WindowFit.Placed(box, new FitPlace(1f, 0f, 0f), W, H, Phone, WindowFit.MaxScale(WindowForm.Side, 1f, Mm)).Of(box);
        Inside(at, Phone);
        Assert.That(at.H, Is.GreaterThan(0.95f * Phone.H));
        Assert.That(Phone.Right - at.Right, Is.LessThan(2f * Mm));
        Assert.That(at.X, Is.GreaterThan(W * 0.55f), "the character is covered");
    }

    /// <summary>A popup menu's corner lies at the finger; at the screen's edge it moves in, a long one gets smaller.</summary>
    [Test]
    public void AMenuOpensAtTheFinger()
    {
        var box = new FitBox(700f, 90f, 160f, 240f);
        float max = WindowFit.MaxScale(WindowForm.Phone, 1f, Mm);
        var at = WindowFit.Anchored(box, 1000f, 200f, Phone, max).Of(box);
        Assert.That((at.X, at.Y), Is.EqualTo((1000f, 200f)));
        Assert.That(at.W, Is.EqualTo(160f * max).Within(0.1f));
        foreach (var (x, y) in new[] { (0f, 0f), (W, H), (W, 0f), (0f, H) })
            Inside(WindowFit.Anchored(box, x, y, Phone, max).Of(box), Phone);
        var tall = box with { H = 2000f };
        Inside(WindowFit.Anchored(tall, 1500f, 700f, Phone, max).Of(tall), Phone);
    }

    /// <summary>A field the keyboard would cover goes up to its edge, never over the screen's upper edge; a free one stays.</summary>
    [Test]
    public void AFieldGoesUpOverTheKeyboard()
    {
        Assert.That(WindowFit.Lift(300f, 380f, 16f, 700f), Is.Zero);
        Assert.That(WindowFit.Lift(900f, 980f, 16f, 700f), Is.EqualTo(280f));
        Assert.That(WindowFit.Lift(100f, 1000f, 16f, 700f), Is.EqualTo(84f));
        Assert.That(WindowFit.Lift(0f, 1000f, 16f, 700f), Is.Zero);
    }
}
