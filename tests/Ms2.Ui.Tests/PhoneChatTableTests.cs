using System;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class PhoneChatTableTests
{
    static TouchLayout Screen(float width, float height, float dpi, bool leftHanded, float insetLeft, float insetRight)
    {
        var l = new TouchLayout();
        l.Resolve(width, height, dpi, 100, leftHanded, insetLeft, 0, insetRight, 0);
        return l;
    }

    static readonly object[] Screens =
    {
        new object[] { 3120f, 1440f, 512f, 1.5, 145f, 0f }, new object[] { 3120f, 1440f, 512f, 1.5, 0f, 145f },
        new object[] { 2400f, 1080f, 405f, 1.0, 0f, 0f }, new object[] { 2400f, 1080f, 405f, 1.0, 0f, 100f },
    };

    [TestCaseSource(nameof(Screens))]
    public void ThePartsStandInsideTheSafeAreaAndApart(float w, float h, float dpi, double unit, float left, float right)
    {
        foreach (bool leftHanded in (bool[])[false, true])
        {
            var chat = new PhoneChat();
            var p = PhoneChatTable.At(Screen(w, h, dpi, leftHanded, left, right), null, unit, 0, 0);
            chat.Place(p);
            chat.Open();
            double finger = 7 * dpi / 25.4 / unit;
            foreach (var r in (ChatRect[])[p.Line, p.Feed, chat.WindowRect])
            {
                Assert.That(r.X * unit, Is.GreaterThanOrEqualTo(left), "left edge");
                Assert.That(r.Right * unit, Is.LessThanOrEqualTo(w - right), "right edge");
                Assert.That(r.Y >= 0 && r.Bottom * unit <= h, "height");
            }
            Assert.That(chat.BubbleRect.W, Is.EqualTo(finger).Within(0.7), "a finger wide");
            Assert.That(chat.BubbleRect.Right, Is.EqualTo(p.Line.Right).Within(0.01), "at the line's outer end");
            Assert.That(p.Feed.Y, Is.GreaterThan(p.Line.Bottom), "the fading lines are lower");
            // the player's character stands in the middle
            if (!leftHanded) Assert.That(chat.WindowRect.Right * unit, Is.LessThan(w * 0.46), "left of the character");
            else Assert.That(chat.WindowRect.X * unit, Is.GreaterThan(w * 0.54), "right of the character");
            // a tap anywhere on the button closes the chat again
            foreach (var (x, y) in ((double, double)[])[(0.5, 0.5), (0.02, 0.02), (0.98, 0.02), (0.02, 0.98), (0.98, 0.98)])
                Assert.That(chat.HitTest(chat.BubbleRect.X + x * chat.BubbleRect.W, chat.BubbleRect.Y + y * chat.BubbleRect.H).Part,
                    Is.EqualTo(PhoneChatPiece.Bubble), $"the button at {x}, {y}, left-handed {leftHanded}");
        }
    }

    /// <summary>With the touch controls up their table gives the places: the closed line's button is at the line's outer end on
    /// either side of the screen, and the open window leaves it free.</summary>
    [Test]
    public void ThePlacedControlsGiveTheLineItsPlace([ValueSource(typeof(TouchHudPlacesTests), nameof(TouchHudPlacesTests.AlsoLarge))] TouchHudPlacesTests.Screen s,
        [Values] bool leftHanded, [Values] bool byStick, [Values] bool compact)
    {
        var l = TouchHudPlacesTests.Layout(s, leftHanded, byStick);
        if (compact) l.Resolve(s.W, s.H, s.Dpi, s.Size, leftHanded, s.L, 0, s.R, 0, new TouchFloor(s.Unit, byStick, s.Side), true);
        var places = new TouchHudPlaces();
        TouchHudPlacesTests.Round(places, l, s, compact: true);
        PhoneChatTable.Ask(places, l);
        places.Resolve(l, s.Unit);
        double u = s.Unit;
        var p = PhoneChatTable.At(l, places, u, s.Side / u, 0);
        Assert.That((p.Line.X * u + s.Side, p.Line.Y * u), Is.EqualTo(((double)places.X(TouchHudPart.ChatLine), (double)places.Y(TouchHudPart.ChatLine)))
            .Using<(double, double)>((a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 0.01 ? 0 : 1), "where the table has it");
        var chat = new PhoneChat();
        chat.Place(p);
        if (p.Line.W <= 0)
        {
            Assert.That(chat.BubbleDrawn.W + chat.StripRect.W, Is.Zero, "no room, nothing drawn");
            return;
        }
        Assert.That(p.LineOnLeft, Is.EqualTo(places.X(TouchHudPart.ChatLine) + places.Width(TouchHudPart.ChatLine) / 2 < s.W / 2), "its side");
        Assert.That(p.LineOnLeft ? chat.BubbleRect.X - p.Line.X : p.Line.Right - chat.BubbleRect.Right, Is.Zero.Within(0.01), "the outer end");
        Assert.That(p.LineOnLeft ? chat.StripRect.X - chat.BubbleDrawn.Right : chat.BubbleDrawn.X - chat.StripRect.Right, Is.GreaterThan(0), "a gap between");
        Assert.That(chat.StripRect.X >= p.Line.X - 0.01 && chat.StripRect.Right <= p.Line.Right + 0.01, "the strip in the line");
        chat.Open();
        var (w, b) = (chat.WindowRect, chat.BubbleRect);
        Assert.That(w.X * u + s.Side >= s.Left - 0.01 && w.Right * u + s.Side <= s.Right + 0.01 && w.Bottom * u <= s.H, "the window on the screen");
        Assert.That(w.Right <= b.X + 0.01 || w.X >= b.Right - 0.01 || w.Y >= b.Bottom - 0.01 || w.Bottom <= b.Y + 0.01, "the button stays free");
        Assert.That(w.W * u / l.PxPerMm, Is.GreaterThan(30), "wide enough to read");
    }

    [Test]
    public void TheWindowEndsAboveTheKeyboard()
    {
        var chat = new PhoneChat();
        chat.Place(PhoneChatTable.At(Screen(3120, 1440, 512, false, 145, 0), null, 1.5, 0, 0));
        chat.Open();
        double without = chat.WindowRect.Bottom;
        chat.Place(PhoneChatTable.At(Screen(3120, 1440, 512, false, 145, 0), null, 1.5, 0, 660));
        Assert.That(chat.WindowRect.Bottom * 1.5, Is.LessThanOrEqualTo(1440 - 660));
        Assert.That(chat.WindowRect.Bottom, Is.LessThan(without));
        Assert.That(chat.WindowRect.H * 1.5, Is.GreaterThanOrEqualTo(PhoneChatSizes.LeastH - 0.01));
    }

    [Test]
    public void AStageThatStartsFurtherInTakesThePartsAlong()
    {
        var l = Screen(3120, 1440, 512, false, 145, 0);
        var at = PhoneChatTable.At(l, null, 1.5, 0, 0);
        var moved = PhoneChatTable.At(l, null, 1.5, 300, 0);
        Assert.That(moved.Line.X, Is.EqualTo(at.Line.X - 200).Within(0.001));
        Assert.That(moved.Feed.X, Is.EqualTo(at.Feed.X - 200).Within(0.001));
        Assert.That(moved.Room.X, Is.EqualTo(at.Room.X - 200).Within(0.001));
        Assert.That(moved.Line.W, Is.EqualTo(at.Line.W).Within(0.001));
    }
}
