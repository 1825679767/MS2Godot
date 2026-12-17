using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The system cursor option's logic (<see cref="SystemCursorShapes"/>): the cursor mode for each window state, the
/// cut of a drawn shape, and the controller's revision the shown type is read on.</summary>
[NonParallelizable]
[DataFixture]
public class SystemCursorShapesTests
{
    [TearDown]
    public void Clear() => UiHost.MouseCursor = null;

    [Test]
    public void WithoutTheOptionTheMovieDrawsTheCursor()
    {
        Assert.That(SystemCursorShapes.Mode(true, true, false, false, 0), Is.EqualTo((true, true, false)), "active: the movie, OS cursor hidden");
        Assert.That(SystemCursorShapes.Mode(false, true, false, false, 0), Is.EqualTo((false, false, false)), "inactive: the OS arrow");
        Assert.That(SystemCursorShapes.Mode(true, true, true, false, 0), Is.EqualTo((false, false, false)), "under a Godot window");
        Assert.That(SystemCursorShapes.Mode(true, false, false, false, 0), Is.EqualTo((false, false, false)), "before the clip is known");
    }

    [Test]
    public void WithTheOptionTheOsDrawsEveryShape()
    {
        for (int t = 0; t < SystemCursorShapes.Count; t++)
        {
            bool hint = t is 9 or 11;
            Assert.That(SystemCursorShapes.Mode(true, true, false, true, t), Is.EqualTo((hint, false, true)), $"type {t}");
            Assert.That(SystemCursorShapes.Mode(false, true, false, true, t), Is.EqualTo((false, false, false)), $"type {t} inactive");
            Assert.That(SystemCursorShapes.Mode(true, true, true, true, t), Is.EqualTo((false, false, false)), $"type {t} under a window");
        }
    }

    /// <summary>GFxMovieMouseCursor::vfunc_5 (gfxmoviemousecursor.cpp:128-135): the hide-UI key hides the cursor movie too.</summary>
    [Test]
    public void TheHideKeyHidesTheCursorInEitherMode()
    {
        Assert.That(SystemCursorShapes.Mode(true, true, false, false, 0, hidden: true), Is.EqualTo((false, true, false)), "movie mode");
        for (int t = 0; t < SystemCursorShapes.Count; t++)
            Assert.That(SystemCursorShapes.Mode(true, true, false, true, t, hidden: true), Is.EqualTo((false, true, false)), $"type {t}");
        Assert.That(SystemCursorShapes.Mode(false, true, false, false, 0, hidden: true), Is.EqualTo((false, false, false)), "inactive: the OS arrow");
        Assert.That(SystemCursorShapes.Mode(true, true, true, false, 0, hidden: true), Is.EqualTo((false, false, false)), "under a Godot window");
    }

    [Test]
    public void OnlyTalkAndInteractKeepTheMovie()
    {
        for (int t = 0; t < SystemCursorShapes.Count; t++)
            Assert.That(SystemCursorShapes.KeepsMovie(t), Is.EqualTo(t == SystemCursorShapes.Talk || t == MouseCursorController.Interact), $"type {t}");
    }

    [Test]
    public void TheCutHoldsTheArtAndTheHotspot()
    {
        // the hand: art from (-10,-7) past the hotspot at stage scale 1, drawn with the hotspot at (320,320)
        Assert.That(SystemCursorShapes.Crop(310, 313, 359, 363, 320, 320), Is.EqualTo((310, 313, 50, 51, 10, 7)));
        // art wholly right of and below the hotspot: the cut starts at the hotspot
        Assert.That(SystemCursorShapes.Crop(330, 340, 349, 359, 320, 320), Is.EqualTo((320, 320, 30, 40, 0, 0)));
        // nothing drawn: the hotspot pixel alone
        Assert.That(SystemCursorShapes.Crop(640, 640, -1, -1, 320, 320), Is.EqualTo((320, 320, 1, 1, 0, 0)));
    }

    [Test]
    public void ATooLargeShapeIsCutTo256KeepingTheHotspot()
    {
        var c = SystemCursorShapes.Crop(0, 100, 600, 300, 320, 320);
        Assert.That(c.W, Is.EqualTo(SystemCursorShapes.MaxSize));
        Assert.That(c.H, Is.EqualTo(221));
        Assert.That(c.HotX, Is.InRange(0, c.W - 1));
        Assert.That(c.X + c.HotX, Is.EqualTo(320));
        Assert.That(c.X, Is.EqualTo(320 - 0), "the art after the hotspot is kept");
        var left = SystemCursorShapes.Crop(0, 0, 330, 330, 320, 320);
        Assert.That(left.W, Is.EqualTo(SystemCursorShapes.MaxSize));
        Assert.That(left.X + left.HotX, Is.EqualTo(320));
        Assert.That(left.X + left.W - 1, Is.EqualTo(330), "all the art after the hotspot, the rest before it");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryCallThatCanChangeTheTypeMovesTheRevision(string env)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var c = new MouseCursorController();
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en"))).Load();
        for (int i = 0; i < 5 && !c.Ready; i++) p.Tick();
        Assert.That(c.Ready, Is.True);
        int r = c.Revision;
        c.GetCursorType();
        Assert.That(c.Revision, Is.EqualTo(r), "reading the type is no change");
        c.ChangeType(MouseCursorController.Interact);
        Assert.That(c.Revision, Is.GreaterThan(r)); r = c.Revision;
        c.Call("fireCursorEvent", new object[] { (uint)2 });
        Assert.That(c.Revision, Is.GreaterThan(r)); r = c.Revision;
        c.MouseDown();
        Assert.That(c.Revision, Is.GreaterThan(r)); r = c.Revision;
        c.MouseUp();
        Assert.That(c.Revision, Is.GreaterThan(r)); r = c.Revision;
        c.SetText("hint");
        Assert.That(c.Revision, Is.GreaterThan(r)); r = c.Revision;
        c.Unlock();
        Assert.That(c.Revision, Is.GreaterThan(r));
        // each type the movie names shows (the shapes the option draws)
        for (int t = 0; t < SystemCursorShapes.Count; t++)
        {
            c.ChangeType(t);
            Assert.That(c.GetCursorType(), Is.EqualTo(t), $"type {t}");
        }
    }
}
