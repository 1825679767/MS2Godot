using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The guide balloons' screen fit (a deviation from the client, which has none:
/// uiguideeventarrow.cpp:519-600, guideentity_1b.cpp:350-440). Godot-free and data-free.</summary>
public class GuideBalloonLayoutTests
{
    [TestCase(100, 200, 1920, 0)]          // inside: untouched
    [TestCase(-30, 200, 1920, 30)]         // cut at the left edge: moved right
    [TestCase(1800, 355, 1920, -235)]      // cut at the right edge: moved left until the edge
    [TestCase(10, 3000, 1920, -10)]        // wider than the screen: starts at the edge
    [TestCase(1565, 355, 1920, 0)]         // ends exactly at the edge
    public void ShiftIn(double pos, double size, double screen, double expected) =>
        Assert.That(GuideBalloonLayout.ShiftIn(pos, size, screen), Is.EqualTo(expected).Within(1e-9));

    [Test]
    public void TheShiftAlongTheEdgeStopsWhereTheArrowCanNoLongerFollow()
    {
        // body 355 long, arrow 50 at 152 (centered): moving left by 135 puts the arrow at 287, tip still on the target
        Assert.That(GuideBalloonLayout.ShiftKeepingTip(-135, 152, 355, 50), Is.EqualTo(-135).Within(1e-9));
        // the arrow reaches 305 at most (body end), so the balloon moves left by 153 at most
        Assert.That(GuideBalloonLayout.ShiftKeepingTip(-400, 152, 355, 50), Is.EqualTo(-153).Within(1e-9));
        // and right by 152 at most (arrow at the body's start)
        Assert.That(GuideBalloonLayout.ShiftKeepingTip(400, 152, 355, 50), Is.EqualTo(152).Within(1e-9));
        Assert.That(GuideBalloonLayout.ShiftKeepingTip(0, 152, 355, 50), Is.EqualTo(0).Within(1e-9));
        // an arrow longer than the body: no room to move either way
        Assert.That(GuideBalloonLayout.ShiftKeepingTip(-30, 0, 40, 50), Is.EqualTo(0).Within(1e-9));
    }

    [TestCase(0, 2)]
    [TestCase(2, 0)]
    [TestCase(1, 3)]
    [TestCase(3, 1)]
    public void MirrorSwapsTheSides(int direction, int expected) =>
        Assert.That(GuideBalloonLayout.Mirror(direction), Is.EqualTo(expected));

    [Test]
    public void ABalloonGoesToTheOtherSideOnlyWhenThatSideHasRoom()
    {
        // above its target (box [-116, 20] at target 20, 136 high): no room, the mirror image [20, 156] fits -> flip
        Assert.That(GuideBalloonLayout.ShouldFlip(false, -116, 136, 20, 0, 0, 1080), Is.True);
        // own side fits: stay
        Assert.That(GuideBalloonLayout.ShouldFlip(false, 400, 136, 536, 0, 0, 1080), Is.False);
        // neither side fits (screen 200 high): stay
        Assert.That(GuideBalloonLayout.ShouldFlip(false, -36, 136, 100, 0, 0, 200), Is.False);
        // flipped (own side 136 above the target): back only once the own side fits with the margin
        Assert.That(GuideBalloonLayout.ShouldFlip(true, 20, 136, 140, -136, 136, 1080), Is.False);   // own side [4, 140]
        Assert.That(GuideBalloonLayout.ShouldFlip(true, 20, 136, 150, -136, 136, 1080), Is.True);    // own side [14, 150]
        // a stage not known yet: never flips
        Assert.That(GuideBalloonLayout.ShouldFlip(false, -116, 136, 20, 0, 0, 0), Is.False);
    }
}
