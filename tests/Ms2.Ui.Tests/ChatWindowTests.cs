using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the mouse does on the natively drawn chat window, by the callbacks its controller gets.</summary>
public class ChatWindowTests
{
    readonly List<string> sent = [];
    ChatWindow w;

    [SetUp]
    public void OpenAWindow()
    {
        w = new ChatWindow
        {
            FromStage = (x, y) => (x - 100, y - 200),
            ToStage = (x, y) => (x + 100, y + 200),
            Report = (name, args) => sent.Add(args.Length == 0 ? name : name + ":" + string.Join(",", args)),
        };
        w.AddTab("Main", false, true);
        w.AddTab("Fight", true, true);
        w.SetAdditive(true);
        w.SetTargets([new(0, null, null, false, 0, 0, "Local", 0xffffffu), new(7, null, null, false, 0, 0, "Party", 0x8cafffu)], () => 0);
        sent.Clear();
    }

    void Click(ChatRect r) => Click(r.X + r.W / 2, r.Y + r.H / 2);
    void Click(double x, double y) { w.MouseDown(x, y); w.MouseUp(x, y); }

    [Test]
    public void ATabIsChosenOnce()
    {
        Click(w.TabRect(1));
        Click(w.TabRect(1));
        Assert.That(sent, Is.EqualTo(new[] {"eventChangeTab:Fight"}));
        Assert.That(w.SelectedTab, Is.EqualTo(1));
    }

    [Test]
    public void TabsStandSideBySideAndAreEquallyWide()
    {
        Assert.That((w.TabRect(0).X, w.TabRect(0).W), Is.EqualTo((29, 62)));
        Assert.That((w.TabRect(1).X, w.TabRect(1).W), Is.EqualTo((92, 62)));
        w.RenameTab(0, "a much longer name");
        Assert.That(w.TabRect(0).W, Is.EqualTo(62));
    }

    [Test]
    public void TheSliderStopsAUnitBeforeBothArrows()
    {
        var scroll = w.Log.Scroll;
        scroll.SetRows(100, 10);
        scroll.MoveTo(0);
        Assert.That(scroll.ThumbY, Is.EqualTo(w.ScrollRect.Y + ChatWindow.ScrollArrow + 1));
        scroll.MoveTo(scroll.Last);
        Assert.That(scroll.ThumbY + scroll.ThumbHeight, Is.EqualTo(w.ScrollRect.Bottom - ChatWindow.ScrollArrow - 1).Within(1e-9));
    }

    [Test]
    public void WithMoreTabsThanTheBarHasRoomForTheSelectedOneIsSeen()
    {
        while (w.TabCount < 12) w.AddTab("more", true, true);
        int room = w.TabsShown;
        Assert.That(room, Is.LessThan(12));
        Assert.That((w.TabRect(room - 1).W, w.TabRect(room).W), Is.EqualTo((62, 0)));
        Assert.That(w.TabRect(room - 1).Right, Is.LessThanOrEqualTo(w.BarRect.Right));
        w.SelectedTab = 11;
        Assert.That((w.TabRect(11).W, w.TabRect(0).W), Is.EqualTo((62, 0)));
        Assert.That(w.TabRect(11).X, Is.EqualTo(w.BarRect.X + (room - 1) * 63));
    }

    [Test]
    public void ATabSavedUnderAKeyShowsTheText()
    {
        w.Translate = key => key == "$tab_main" ? "Everything" : key;
        w.RenameTab(0, "$tab_main");
        Assert.That(w.ShownLabel(0), Is.EqualTo("Everything"));
        Assert.That(w.TabLabel(0), Is.EqualTo("$tab_main"));
    }

    [Test]
    public void TheButtonsReportWhatTheMovieReports()
    {
        Click(w.AdditiveRect);
        Click(w.EmotionRect);
        Click(w.EmoticonRect);
        Assert.That(sent, Is.EqualTo(new[] {"eventAdditiveTab", "eventEmotion", "eventChatEmoticonOpen"}));
        w.EmoticonOffered = false;
        Click(w.EmoticonRect);
        Assert.That(sent, Has.Count.EqualTo(3), "a button that is not there reports nothing");
    }

    [Test]
    public void APressLetGoElsewhereDoesNothing()
    {
        var r = w.EmotionRect;
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseUp(w.EmoticonRect.X + 5, w.EmoticonRect.Y + 5);
        Assert.That(sent, Is.Empty);
        Assert.That(w.Pressing, Is.False);
    }

    [Test]
    public void TheTargetListOpensAndARowIsPicked()
    {
        Click(w.SubjectRect);
        Assert.That(w.TargetsOpen, Is.True);
        Assert.That(w.Popup, Is.EqualTo(w.ListRect));
        Click(w.TargetRect(1));
        Assert.That(w.TargetsOpen, Is.False);
        Assert.That(w.SelectedTarget, Is.EqualTo(1));
        Assert.That(sent, Is.EqualTo(new[] {"eventPressSubjectTab", "eventChangeTalkTarget"}));
    }

    [Test]
    public void APressBesideClosesTheTargetList()
    {
        Click(w.SubjectRect);
        w.PressedOutside();
        Assert.That(w.TargetsOpen, Is.False);
        Click(w.SubjectRect);
        w.MouseDown(200, 100);
        Assert.That(w.TargetsOpen, Is.False);
    }

    [TestCase(0), TestCase(1)]
    public void ARightClickOnATabOpensItsMenu(int row)
    {
        var r = w.TabRect(1);
        w.RightDown(r.X + 5, r.Y + 5);
        w.RightUp(r.X + 5, r.Y + 5);
        Assert.That((w.MenuTab, w.SelectedTab), Is.EqualTo((1, 1)));
        Assert.That(w.MenuRect.X, Is.EqualTo(w.TabRect(1).X), "the menu stands on its tab, wherever the tab was pressed");
        for (int i = 0; i < ChatWindow.MenuRows; i++)
        {
            var at = w.MenuRowRect(i);
            Assert.That((at.X - w.MenuRect.X, w.MenuRect.Right - at.Right), Is.EqualTo((4.0, 4.0)), "a row stands as far in from both sides of the ground");
            Assert.That(at.Y >= w.MenuRect.Y + 4 && at.Bottom <= w.MenuRect.Bottom - 4, Is.True, "a row reaches over the ground's edge");
        }
        Click(w.MenuRowRect(row));
        Assert.That(w.MenuTab, Is.EqualTo(-1));
        Assert.That(sent, Is.EqualTo(new[] {"eventChangeTab:Fight", "eventTabMenu:" + row}));
    }

    [Test]
    public void ATabDraggedOutBecomesAWindow()
    {
        var r = w.TabRect(1);
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseMove(r.X + 5, r.Y + 100);
        Assert.That(w.TabOut, Is.True);
        w.LetGoBeside(500, 300);
        Assert.That(w.TabOut, Is.False);
        Assert.That(sent, Is.EqualTo(new[] {"eventDetachTab:Fight,600,500,350,270,0"}));
    }

    [Test]
    public void ATabDraggedOntoAnotherWindowIsTakenThere()
    {
        w.TabDropped = (name, x, y) => { sent.Add($"dropped {name} {x} {y}"); return true; };
        var r = w.TabRect(1);
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseMove(r.X + 5, r.Y + 100);
        w.LetGoBeside(500, 300);
        Assert.That(sent, Is.EqualTo(new[] {"dropped Fight 500 300"}));
    }

    [Test]
    public void AMouseThatIsTakenAwayDropsNoTab()
    {
        var r = w.TabRect(1);
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseMove(r.X + 5, r.Y + 100);
        w.MouseGone();
        Assert.That(sent, Is.Empty);
        Assert.That(w.TabOut, Is.False);
        Assert.That(w.Pressing, Is.False);
    }

    [Test]
    public void TheOnlyTabMovesItsWindow()
    {
        w.RemoveTab(1);
        sent.Clear();
        int drags = 0, drops = 0;
        (w.WindowDrag, w.WindowDrop) = (() => drags++, () => drops++);
        var r = w.TabRect(0);
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseMove(r.X + 60, r.Y + 5);
        w.MouseUp(r.X + 60, r.Y + 5);
        Assert.That((drags, drops), Is.EqualTo((1, 1)));
        Assert.That(sent, Is.Empty);
    }

    [Test]
    public void TheHandleMakesTheWindowWiderAndHigherNeverTooSmall()
    {
        var r = w.ResizeRect;
        w.MouseDown(r.X + 5, r.Y + 5);
        w.MouseMove(r.X + 55, r.Y - 35);
        Assert.That((w.Width, w.Height), Is.EqualTo((ChatWindow.BaseWidth + 50, ChatWindow.BaseHeight + 40)));
        w.MouseMove(-1000, 2000);
        Assert.That((w.Width, w.Height), Is.EqualTo((ChatWindow.MinWidth, ChatWindow.MinHeight)));
        w.MouseUp(0, 0);
        Assert.That(sent, Is.EqualTo(new[] {"updateAlignTypeAndOffset"}));
    }

    [Test]
    public void AWhisperMarksItsTabUntilTheTabIsChosen()
    {
        w.MarkWhisper(["Main", "Fight"]);
        Assert.That(w.Blinks(0), Is.False);      // it is the one in sight
        Assert.That(w.Blinks(1), Is.True);
        w.SelectedTab = 1;
        Assert.That(w.Blinks(1), Is.False);
    }

    [Test]
    public void TheEmoticonInThePreviewIsSentMarkedOrLeft()
    {
        w.OpenEmoticonPreview([new(42, "a.png", 55, 55, false)]);
        Click(w.PreviewFavorite);
        Click(w.PreviewPush);
        Assert.That(w.EmoticonPreviewOpen, Is.False);
        w.OpenEmoticonPreview([new(42, "a.png", 55, 55, false)]);
        Click(w.PreviewClose);
        Assert.That(w.EmoticonPreviewOpen, Is.False);
        Assert.That(sent, Is.EqualTo(new[] {"eventChatEmoticonFavorite:42,True", "eventChatEmoticonPush:42"}));
    }

    [TestCase(1, 0, 0), TestCase(0, 1, 0), TestCase(1, 1, 0)]
    public void RemovingATabKeepsTheChosenOneOrTakesTheOneBefore(int chosen, int removed, int after)
    {
        w.SelectedTab = chosen;
        w.RemoveTab(removed);
        Assert.That(w.TabCount, Is.EqualTo(1));
        Assert.That(w.SelectedTab, Is.EqualTo(after));
    }

    [Test]
    public void ThePressOnTheTextTheGroundAndTheBarTakesTheWindow()
    {
        int taken = 0;
        w.WindowDrag = () => taken++;
        Click(w.LogRect);
        Assert.That(taken, Is.EqualTo(1));
        Click(w.LogRect.X + 5, w.LogRect.Bottom + 2);
        Assert.That(taken, Is.EqualTo(2));
        Click(w.EmotionRect);
        Assert.That(taken, Is.EqualTo(2), "a button does not");
    }

    [TestCase(0, 0, 1), TestCase(1, 1, 1), TestCase(40, 0, 0), TestCase(0, -40, 0)]
    public void ALinkIsPressedUnlessTheWindowWentWithTheMouse(double byX, double byY, int pressed)
    {
        List<string> links = [];
        w.LinkPressed = (link, _) => links.Add(link);
        w.Log.Lay = html => new LaidLine(html);
        w.Log.Set([new ChatViewLine("<a href='event:item,1'>[Sword]</a>", 0)], 12, false);
        var (x, y) = (w.LogRect.X + 10, w.LogRect.Y + 10);
        Assert.That(w.LinkAt(x, y), Is.EqualTo("item,1"));
        w.MouseDown(x, y);
        w.ToStage = (a, b) => (a + 100 + byX, b + 200 + byY);
        w.MouseUp(x, y);
        Assert.That(links, Has.Count.EqualTo(pressed));
    }

    [Test]
    public void AButtonHasAPressSound() =>
        Assert.That(w.PressSound(w.EmotionRect.X + 5, w.EmotionRect.Y + 5), Is.Not.Null);

    [Test]
    public void NothingIsDrawnAgainWhileTheMouseStaysOnAPart()
    {
        w.MouseMove(w.EmotionRect.X + 5, w.EmotionRect.Y + 5);
        w.TakeDirty();
        w.MouseMove(w.EmotionRect.X + 6, w.EmotionRect.Y + 6);
        Assert.That(w.Dirty, Is.False);
        w.MouseMove(w.EmoticonRect.X + 5, w.EmoticonRect.Y + 5);
        Assert.That(w.TakeDirty(), Is.EqualTo(ChatDirty.Buttons));
    }

    /// <summary>The place of a tab that was closed goes to the next one: it is in sight and marks nothing any more.</summary>
    [Test]
    public void ATabThatTakesTheClosedOnesPlaceIsSeen()
    {
        w.MarkWhisper(["Fight"]);
        w.RemoveTab(0);
        Assert.That((w.TabLabel(w.SelectedTab), w.Blinks(0)), Is.EqualTo(("Fight", false)));
        w.AddTab("Third", true, true);
        w.MarkWhisper(["Third"]);
        w.AddTab("Fourth", true, true);
        w.RemoveTab(2);
        Assert.That(w.Blinks(1), Is.True, "another tab's mark stays");
    }

    [Test]
    public void FillingTheLogDrawsItsLinesOnce()
    {
        w.Log.Lay = html => new LaidLine(html);
        w.ShowLines([.. Enumerable.Range(0, 100).Select(i => new ChatViewLine("line" + i, 0))], 17, true);
        Assert.That(w.TakeDirty() & ChatDirty.Log, Is.EqualTo(ChatDirty.Log));
        int frames = 0;
        for (; w.Log.Pending; frames++)
        {
            w.Advance(0.02);
            Assert.That(w.TakeDirty(), Is.EqualTo(ChatDirty.Scroll), $"frame {frames}");
        }
        Assert.That(frames, Is.GreaterThan(5));
    }
}
