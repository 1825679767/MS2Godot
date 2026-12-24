using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Accessibility;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The original talk window with larger texts: the movie measures the words at the size they are drawn in and places what
/// follows below them (needs MS2_DATA).</summary>
[DataFixture]
public class TalkTextSizeTests
{
    const string Words = "You have come at the right time. The road to the harbour is closed,\nand nobody has heard from the lighthouse <font color='#ff0000'>since the storm</font>.";

    static (AsTextField Text, double Lines, double FirstChoice, UiHost Host, TalkCinematicController C, Player Player) Open(int percent, string words = Words)
    {
        var page = new TalkCinematicController.TalkContent { Script = words, QuestId = 5 };
        page.Distractors.Add(("Yes", true));
        var (h, c, p, _) = TalkCinematicTests.Load(page, 9, x => x.TextPercent = () => percent);
        for (int i = 0; i < 300 && !c.IsTalkComplete; i++) p.Tick();
        Assert.That(c.IsTalkComplete, Is.True, "the typing ends");
        var text = (AsTextField)h.Get(h.FindNamed("typingText"), "textField");
        return (text, text.numLines, Down((AsDisplayObject)h.FindNamed("distractor0"), 0) - Down(text, 0), h, c, p);
    }

    static double Down(AsDisplayObject o, double y) => o.LocalToGlobal(0, y).Item2;
    /// <summary>The last line's end below the field's begin, on the stage; the last few units of a line are empty.</summary>
    static double End(AsTextField t) => Down(t, t.textHeight - 5) - Down(t, 0);

    static double SizeAt(AsTextField t, int at) => Rt.ToNumber(((AsTextFormat)t.getTextFormat(at, at + 1)).size);

    [Test]
    [GameData]
    public void TheChoicesStandBelowTheLargerWords()
    {
        var small = Open(100);
        var large = Open(150);
        Assert.That(small.Text.HasChosenSize, Is.False);
        Assert.That(large.Text.HasChosenSize, Is.True, "the view does not enlarge the words again");
        Assert.That(large.Text.text, Is.EqualTo(small.Text.text), "the same words");
        double from = SizeAt(small.Text, 0);
        Assert.That(SizeAt(large.Text, 0), Is.EqualTo(Math.Round(from * 1.5)), "from the size the movie gives them itself");
        Assert.That(SizeAt(large.Text, large.Text.text.IndexOf("since")), Is.EqualTo(Math.Round(from * 1.5)), "the coloured words too");
        TestContext.Out.WriteLine($"size {from}, {small.Lines} and {large.Lines} lines, the choice at {small.FirstChoice} and {large.FirstChoice}, the words end at {End(small.Text)} and {End(large.Text)}");
        Assert.That(small.FirstChoice, Is.GreaterThanOrEqualTo(End(small.Text)));
        Assert.That(large.FirstChoice, Is.GreaterThanOrEqualTo(End(large.Text)));
    }

    [Test]
    [GameData]
    public void ANewTextOfThePageAndTheOptionAtTheNextPageCount()
    {
        int percent = 150;
        var t = Open(100);
        t.C.TextPercent = () => percent;
        Assert.That(t.C.ModifyScript("Two", null), Is.True);
        Assert.That((SizeAt(t.Text, 0) > SizeAt(Open(100).Text, 0), t.Text.HasChosenSize, t.Text.text), Is.EqualTo((true, true, "Two")));
        percent = 100;
        for (int i = 0; i < 300 && !t.C.IsTalkComplete; i++) t.Player.Tick();
        t.C.OnServerPage(new() { Script = "Three", QuestId = 5 }, 4);
        for (int i = 0; i < 300 && !t.C.IsTalkComplete; i++) t.Player.Tick();
        var text = (AsTextField)t.Host.Get(t.Host.FindNamed("typingText"), "textField");
        Assert.That((SizeAt(text, 0), text.HasChosenSize, text.text), Is.EqualTo((SizeAt(Open(100).Text, 0), false, "Three")));
    }

    [Test]
    public void WhatFollowsInTheNativeWindowBeginsBelowATextThatIsHigherThanItsRows()
    {
        var w = new TalkWindow { Measure = _ => (1, 5) };
        var page = new TalkPage { Script = "One", Choices = new TalkChoice[] { new(null, "Yes"), new(null, "No") } };
        w.SetPage(page);
        Assert.That((w.Lines, w.TextHeight, w.ChoiceY(1) - w.ChoiceY(0)), Is.EqualTo((1, TalkWindow.RowHeight + 5, TalkWindow.RowHeight)));
        Assert.That(w.ChoiceY(0), Is.EqualTo(TalkWindow.ViewY + TalkWindow.RowHeight + 5));
        w.Measure = _ => (3, -20);
        w.Remeasure();
        Assert.That(w.TextHeight, Is.EqualTo(3 * TalkWindow.RowHeight), "a text lower than its rows keeps them");
    }

    /// <summary>The words a text gives a size of their own keep it in the original window, once the page is complete.</summary>
    [Test]
    [GameData]
    public void TheSizesATextNamesCount()
    {
        const string words = "aa <font color='#ff0000' size='12'>bb</font> <font size=\"48\">cc</font> dd";
        double own = SizeAt(Open(100).Text, 0);
        foreach (int percent in new[] { 100, 150 })
        {
            var text = Open(percent, words).Text;
            Assert.That(new[] { "aa", "bb", "cc", "dd" }.Select(w => SizeAt(text, text.text.IndexOf(w))),
                Is.EqualTo(new[] { own, 12, 48, own }.Select(x => Math.Round(x * percent / 100))), $"{percent}%");
        }
    }

    [Test]
    public void TheSizesATextNamesGrowWithIt()
    {
        Assert.That(TextSizePolicy.Enlarge("a <font color='#fff' size='40'>b</font> <FONT SIZE=20>c</FONT> size='9'", 150, 25),
            Is.EqualTo("<font size='38'>a <font color='#fff' size='60'>b</font> <FONT SIZE=30>c</FONT> size='9'</font>"));
        Assert.That(TextSizePolicy.Enlarge("a", 100, 25), Is.EqualTo("a"));
        Assert.That(TextSizePolicy.Enlarge("", 150, 25), Is.EqualTo(""));
        Assert.That(TextSizePolicy.Enlarge(null, 150, 25), Is.Null);
    }
}
