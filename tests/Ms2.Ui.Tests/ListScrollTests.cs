using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The scroll bar of a native window's list (<see cref="ListScroll"/>).</summary>
[TestFixture]
public class ListScrollTests
{
    static ListScroll Bar(int rows, int speed = 1)
    {
        var s = new ListScroll { ScrollSpeed = () => speed };
        s.Place(768, 98, 24, 25, 524);
        s.SetRows(rows, 3);
        return s;
    }

    [Test]
    public void ThumbIsTheShownShareAndStandsOnWholePixels()
    {
        var s = Bar(8);
        Assert.That((s.Last, s.ThumbHeight, s.ThumbY), Is.EqualTo((5, 196.5, 123.0)));
        s.MoveTo(1);
        Assert.That(s.ThumbY, Is.EqualTo(123 + Math.Round(327.5 / 5)));
        s.MoveTo(99);
        Assert.That((s.First, s.ThumbY), Is.EqualTo((5, 123 + 327.5)));   // the end is exact
        s = Bar(3);
        Assert.That((s.Last, s.ThumbHeight), Is.EqualTo((0, 0.0)));
        s = Bar(4);
        Assert.That(s.ThumbHeight, Is.EqualTo(393));
        s.MaxThumb = 300;
        s.MoveTo(1);
        Assert.That((s.ThumbHeight, s.ThumbY), Is.EqualTo((300.0, 123.0 + 224)), "a limited thumb still reaches the end of the track");
        Assert.That(s.PartAt(770, 130), Is.EqualTo(ScrollPart.Track));
    }

    [TestCase(4)]
    [TestCase(40)]
    [TestCase(300)]
    public void ThumbCanHaveOneLengthForEveryList(int rows)
    {
        var s = Bar(rows);
        s.MinThumb = s.MaxThumb = 40;
        s.MoveTo(rows);
        Assert.That((s.ThumbHeight, s.ThumbY), Is.EqualTo((40.0, 123.0 + 524 - 40)));
        Assert.That(s.PartAt(780, 640), Is.EqualTo(ScrollPart.Thumb));
        s.Press(ScrollPart.Thumb, 640);
        s.Drag(640 - 484);
        Assert.That(s.First, Is.Zero, "the thumb's way is the track without the thumb");
        s.SetRows(3, 3);
        Assert.That(s.ThumbHeight, Is.Zero);
    }

    [Test]
    public void PartsFollowTheThumb()
    {
        var s = Bar(8);
        Assert.That(s.PartAt(767, 100), Is.EqualTo(ScrollPart.None));
        Assert.That(s.PartAt(768, 98), Is.EqualTo(ScrollPart.Up));
        Assert.That(s.PartAt(780, 123), Is.EqualTo(ScrollPart.Thumb));
        Assert.That(s.PartAt(780, 123 + 196.5), Is.EqualTo(ScrollPart.Track));
        Assert.That(s.PartAt(780, 647), Is.EqualTo(ScrollPart.Down));
        Assert.That(s.PartAt(780, 672), Is.EqualTo(ScrollPart.None));
    }

    [Test]
    public void ArrowStepsAtOnceThenRepeatsWhileTheMouseIsOverIt()
    {
        var s = Bar(20);
        int moved = 0;
        s.Moved = () => moved++;
        s.Press(ScrollPart.Down, 650);
        Assert.That(s.First, Is.EqualTo(1));
        s.Advance(0.49, true);
        Assert.That(s.First, Is.EqualTo(1));
        s.Advance(0.02, true);
        Assert.That(s.First, Is.EqualTo(2));
        s.Advance(0.4, false);
        Assert.That(s.First, Is.EqualTo(2));
        s.Advance(0.2, true);
        Assert.That(s.First, Is.EqualTo(3));
        s.Release();
        s.Advance(5, true);
        Assert.That((s.First, moved, s.Repeating), Is.EqualTo((3, 3, false)));
    }

    [Test]
    public void ThumbDragTrackPressAndWheelMoveRows()
    {
        var s = Bar(8);
        s.Press(ScrollPart.Thumb, 133);
        s.Drag(133 + 327.5 * 2 / 5);
        Assert.That((s.First, s.Dragging), Is.EqualTo((2, true)));
        s.Drag(5000);
        Assert.That(s.First, Is.EqualTo(5));
        s.Release();
        s.Drag(0);
        Assert.That(s.First, Is.EqualTo(5));
        s.Press(ScrollPart.Track, 130);
        Assert.That(s.First, Is.EqualTo(4));
        s.Release();
        s.Wheel(1);
        Assert.That(s.First, Is.EqualTo(3));
        s.ScrollSpeed = () => 3;      // the notch was already made into so many steps before it came here
        s.Wheel(-1);
        Assert.That(s.First, Is.EqualTo(4));
    }

    [Test]
    public void AShorterListPullsTheFirstRowBack()
    {
        var s = Bar(8);
        s.MoveTo(5);
        s.SetRows(6, 3);
        Assert.That(s.First, Is.EqualTo(3));
        s.SetRows(10, 3);
        Assert.That(s.First, Is.EqualTo(3));
    }
}
