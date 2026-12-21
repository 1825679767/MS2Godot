using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The cursor size option (<see cref="CursorSizeOptions"/>, <see cref="MouseCursorController.Scale"/>): the stored size parses
/// to one of 1x, 1.5x and 2x, the default leaves the cursor clip as the movie made it, and another size scales the clip (and so
/// every cursor type's art and hotspot) about its origin, also when set before the movie gives the clip.
/// </summary>
[NonParallelizable]
[DataFixture]
public class CursorSizeTests
{
    [Test]
    public void TheStoredSizeParsesToAListedSize()
    {
        Assert.That(CursorSizeOptions.Parse("150", out bool k1), Is.EqualTo(150)); Assert.That(k1, Is.True);
        Assert.That(CursorSizeOptions.Parse(" 200 % ", out bool k2), Is.EqualTo(200)); Assert.That(k2, Is.True);
        Assert.That(CursorSizeOptions.Parse("1.5x", out bool k3), Is.EqualTo(150)); Assert.That(k3, Is.True);
        Assert.That(CursorSizeOptions.Parse("2X", out bool k4), Is.EqualTo(200)); Assert.That(k4, Is.True);
        Assert.That(CursorSizeOptions.Parse("", out bool k5), Is.EqualTo(100)); Assert.That(k5, Is.True);
        Assert.That(CursorSizeOptions.Parse("175", out bool k6), Is.EqualTo(100)); Assert.That(k6, Is.False);
        Assert.That(CursorSizeOptions.Parse("big", out bool k7), Is.EqualTo(100)); Assert.That(k7, Is.False);
        Assert.That(CursorSizeOptions.Factor(100), Is.EqualTo(1f));
        Assert.That(CursorSizeOptions.Factor(150), Is.EqualTo(1.5f));
        Assert.That(CursorSizeOptions.Factor(200), Is.EqualTo(2f));
        Assert.That(CursorSizeOptions.Factor(120), Is.EqualTo(1f), "an unlisted size is the default");
        Assert.That(CursorSizeOptions.Percents, Has.Length.EqualTo(CursorSizeOptions.Labels.Length));
    }

    static (MouseCursorController c, Player p) Open(string env, float scale)
    {
        var packs = TestData.Packs(RcGap.Data(env));
        var c = new MouseCursorController { Scale = scale };
        var (_, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(GameTables.Shared(packs, "en")));
        h.Load();
        for (int i = 0; i < 5 && !c.Ready; i++) p.Tick();
        Assert.That(c.Ready, Is.True, "initializeClass(root, cursor)");
        return (c, p);
    }

    static AsMovieClip Find(AsDisplayObject o, string name)
    {
        if (o.name == name && o is AsMovieClip mc) return mc;
        if (o is AsContainer dc)
            for (int i = 0; i < dc.numChildren; i++)
                if (Find(dc.getChildAt(i), name) is { } f) return f;
        return null;
    }

    /// <summary>The hand's scale on the stage: its own and every parent's.</summary>
    static double StageScale(AsDisplayObject o)
    {
        double s = 1;
        for (var d = o; d != null; d = d.parent) s *= d.scaleX;
        return s;
    }

    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void TheDefaultLeavesTheClipAndAnotherSizeScalesIt(string env)
    {
        var (c, p) = Open(env, 1f);
        var hand = Find(p.Stage, "m_hand");
        Assert.That(hand, Is.Not.Null, "the hand frame's clip");
        double movie = StageScale(hand);
        int rev = c.Revision;
        c.Scale = 1f;
        Assert.That(c.Revision, Is.EqualTo(rev), "the default sets nothing on the clip");

        c.Scale = 2f;
        Assert.That(StageScale(hand), Is.EqualTo(movie * 2).Within(1e-9));
        Assert.That(c.Revision, Is.GreaterThan(rev), "a reader of the shown cursor (the system cursor option) draws again");
        c.Scale = 1.5f;
        Assert.That(StageScale(hand), Is.EqualTo(movie * 1.5).Within(1e-9));
        c.ChangeType(MouseCursorController.Interact);
        p.Tick();
        c.ChangeType(MouseCursorController.Hand);
        p.Tick();
        Assert.That(StageScale(Find(p.Stage, "m_hand")), Is.EqualTo(movie * 1.5).Within(1e-9), "kept across cursor types");
        c.Scale = 1f;
        Assert.That(StageScale(hand), Is.EqualTo(movie).Within(1e-9), "back to the movie's own scale");
    }

    [GameData]
    [DataCase("MS2_DATA")]
    public void ASizeSetBeforeTheClipIsKnownAppliesWhenItComes(string env)
    {
        var (_, p0) = Open(env, 1f);
        double movie = StageScale(Find(p0.Stage, "m_hand"));
        var (c, p) = Open(env, 2f);
        Assert.That(c.Scale, Is.EqualTo(2f));
        Assert.That(StageScale(Find(p.Stage, "m_hand")), Is.EqualTo(movie * 2).Within(1e-9));
    }
}
