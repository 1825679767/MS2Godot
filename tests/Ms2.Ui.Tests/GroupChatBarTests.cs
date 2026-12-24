using System.Collections.Generic;
using System.Linq;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The bar of the group chats' windows and a group window's log, without data.</summary>
public class GroupChatBarTests
{
    readonly List<string> told = new();
    GroupChatBar bar;

    [SetUp]
    public void Bar()
    {
        told.Clear();
        bar = new GroupChatBar { Report = (name, args) => told.Add(string.Join(' ', args.Prepend(name))) };
        bar.Show([new(0, "one", false), new(3, "two", true)]);
    }

    static (double X, double Y) Middle(ChatRect r) => (r.X + r.W / 2, r.Y + r.H / 2);

    void Click(ChatRect r)
    {
        var (x, y) = Middle(r);
        bar.MouseDown(x, y);
        bar.MouseUp(x, y);
    }

    [Test]
    public void AWindowsButtonTogglesItAndTheLastMakesAChat()
    {
        Click(GroupChatBar.ButtonRect(1));
        Click(GroupChatBar.ButtonRect(2));
        Click(GroupChatBar.ButtonRect(0));
        Assert.That(told, Is.EqualTo(new[] { "OnToggleDialog two", "OnCreateDefaultGroupMessenger", "OnToggleDialog one" }));
    }

    [Test]
    public void TheButtonsStandSideBySideInsideTheBar()
    {
        for (int i = 0; i <= 2; i++)
        {
            var r = GroupChatBar.ButtonRect(i);
            Assert.That(r.X + r.W, Is.LessThanOrEqualTo(i < 2 ? GroupChatBar.ButtonRect(i + 1).X : bar.Width));
            Assert.That(r.Y + r.H, Is.LessThanOrEqualTo(GroupChatBar.Height));
            var (x, y) = Middle(r);
            Assert.That(bar.HitTest(x, y), Is.EqualTo(i < 2 ? new GroupBarHit(GroupBarPart.Window, i) : new GroupBarHit(GroupBarPart.New)));
        }
        Assert.That(bar.HitTest(bar.Width + 1, 40).Part, Is.EqualTo(GroupBarPart.None));
    }

    [Test]
    public void OnlyTheStripAboveTheButtonsMovesTheBar()
    {
        int drags = 0, drops = 0;
        (bar.WindowDrag, bar.WindowDrop) = (() => drags++, () => drops++);
        bar.MouseDown(20, 10);
        Assert.That((drags, bar.Pressing), Is.EqualTo((1, true)));
        bar.MouseUp(20, 10);
        Click(GroupChatBar.ButtonRect(0));
        Assert.That((drags, drops, bar.Pressing), Is.EqualTo((1, 1, false)));
        Assert.That(told, Is.EqualTo(new[] { "OnToggleDialog one" }));
    }

    [Test]
    public void AButtonLeftBeforeTheReleaseDoesNothing()
    {
        var (x, y) = Middle(GroupChatBar.ButtonRect(0));
        bar.MouseDown(x, y);
        bar.MouseUp(x + GroupChatBar.ButtonStep, y);
        Assert.That(told, Is.Empty);
    }

    [Test]
    public void GroundAndGripAreSeenOnlyUnderTheMouse()
    {
        Assert.That(bar.Lit, Is.False);
        bar.MouseMove(20, 40);
        Assert.That(bar.Lit, Is.True);
        bar.MouseGone();
        Assert.That(bar.Lit, Is.False);
    }

    [Test]
    public void AnotherNumberOfWindowsMakesTheBarWiderAndForgetsThePress()
    {
        int sized = 0;
        bar.Resized = () => sized++;
        double before = bar.Width;
        var (x, y) = Middle(GroupChatBar.ButtonRect(2));
        bar.MouseDown(x, y);
        bar.Show([new(0, "one", false), new(0, "two", false), new(0, "three", false)]);
        bar.MouseUp(x, y);
        Assert.That(told, Is.Empty, "the press was on another button");
        Assert.That((bar.Width - before, sized), Is.EqualTo((GroupChatBar.ButtonStep, 1)));
        bar.Show([new(1, "one", false), new(0, "two", false), new(0, "three", false)]);
        Assert.That(sized, Is.EqualTo(1), "the same number: only drawn again");
        Assert.That(bar.TakeDirty(), Is.True);
        Assert.That(bar.TakeDirty(), Is.False);
    }

    static LaidTalk Laid(string text, double room) => new(new LaidLine(text), room, 50);

    static GroupTalkLog Log(int lines)
    {
        var log = new GroupTalkLog { Room = 200 };
        for (int i = 0; i < lines; i++) log.Add(new GroupChatLine("other", "line " + i, "", "Al", false));
        return log;
    }

    [Test]
    public void APositionAskedForBeforeTheTextIsLaidIsTakenThen()
    {
        var log = Log(20);
        log.MoveTo(7);
        log.LayWith(Laid);
        Assert.That(log.Scroll.Last, Is.GreaterThan(7));
        Assert.That(log.Scroll.First, Is.EqualTo(7));
        log.LayWith(Laid);
        Assert.That(log.Scroll.First, Is.EqualTo(7), "another font keeps it");
    }

    [Test]
    public void ALineAskedForBeforeTheTextIsLaidIsInSightThen()
    {
        var log = Log(20);
        log.MoveTo(0);
        log.ScrollToEntry(10);
        log.LayWith(Laid);
        var e = log.Entries[10];
        Assert.That(e.Top, Is.GreaterThanOrEqualTo(log.Offset));
        Assert.That(e.Top + e.Height, Is.LessThanOrEqualTo(log.Offset + log.Room));
    }

    [Test]
    public void ANewLineIsSeenAfterAnEarlierPosition()
    {
        var log = Log(20);
        log.MoveTo(2);
        log.Add(new GroupChatLine("other", "new", "", "Al", false));
        log.LayWith(Laid);
        Assert.That(log.Scroll.First, Is.EqualTo(log.Scroll.Last));
        Assert.That(log.Offset + log.Room, Is.EqualTo(log.Length).Within(1e-6));
    }

    /// <summary>The original's balloon keeps one line's height and cuts the rest of a long message; ours shows all of it.</summary>
    [TestCase("other")]
    [TestCase("me")]
    public void ABalloonGrowsWithALongMessage(string frame)
    {
        var log = new GroupTalkLog { Room = 200 };
        log.LayWith((text, room) => new(new LaidLine(text), room, text == "long" ? 90 : 18));
        foreach (string text in new[] { "short", "long", "short" }) log.Add(new GroupChatLine(frame, text, "", "Al", false));
        var (first, tall, next) = (log.Entries[0], log.Entries[1], log.Entries[2]);
        Assert.That(tall.Balloon.H - first.Balloon.H, Is.GreaterThan(60));
        Assert.That(tall.Field.Y + tall.Field.H, Is.LessThanOrEqualTo(tall.Balloon.Y + tall.Balloon.H), "the text stands within");
        Assert.That(next.Top, Is.GreaterThanOrEqualTo(tall.Balloon.Y + tall.Balloon.H), "the next message begins below");
    }
}
