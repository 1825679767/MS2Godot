using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class PhoneChatTableTests
{
    static TouchLayout Screen(float width, float height, float dpi, bool leftHanded, float insetLeft, float insetRight)
    {
        var l = new TouchLayout();
        l.Resolve(width, height, dpi, 100, leftHanded, insetLeft, 0, insetRight, 0, 0);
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
            var p = PhoneChatTable.At(Screen(w, h, dpi, leftHanded, left, right), unit, 0, 0);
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

    [Test]
    public void TheWindowEndsAboveTheKeyboard()
    {
        var chat = new PhoneChat();
        chat.Place(PhoneChatTable.At(Screen(3120, 1440, 512, false, 145, 0), 1.5, 0, 0));
        chat.Open();
        double without = chat.WindowRect.Bottom;
        chat.Place(PhoneChatTable.At(Screen(3120, 1440, 512, false, 145, 0), 1.5, 0, 660));
        Assert.That(chat.WindowRect.Bottom * 1.5, Is.LessThanOrEqualTo(1440 - 660));
        Assert.That(chat.WindowRect.Bottom, Is.LessThan(without));
        Assert.That(chat.WindowRect.H * 1.5, Is.GreaterThanOrEqualTo(PhoneChatSizes.LeastH - 0.01));
    }

    [Test]
    public void AStageThatStartsFurtherInTakesThePartsAlong()
    {
        var l = Screen(3120, 1440, 512, false, 145, 0);
        var at = PhoneChatTable.At(l, 1.5, 0, 0);
        var moved = PhoneChatTable.At(l, 1.5, 300, 0);
        Assert.That(moved.Line.X, Is.EqualTo(at.Line.X - 200).Within(0.001));
        Assert.That(moved.Feed.X, Is.EqualTo(at.Feed.X - 200).Within(0.001));
        Assert.That(moved.Room.X, Is.EqualTo(at.Room.X - 200).Within(0.001));
        Assert.That(moved.Line.W, Is.EqualTo(at.Line.W).Within(0.001));
    }
}
