using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The lines of a chat window without a drawing: each letter group between bars is one row of 20.</summary>
public class ChatLogTests
{
    sealed class Laid(string html) : ILaidText
    {
        public string Text { get; } = html.Replace("|", "");
        public int LineCount { get; } = html.Split('|').Length;
        public float Advance => LineCount * 20;
        public float TopOf(int line) => line * 20;
        public float HeightOf(int line) => 18;
        public int FirstChar(int line) => html.Split('|')[..line].Sum(s => s.Length);
        public int LineAt(float y) => y < 0 || y >= Advance ? -1 : (int)(y / 20);
        public string LinkAt(float x, float y) => x < 50 && html.StartsWith('@') ? "event:" + Text : null;
    }

    static ChatViewLine L(string html, int kind = 0) => new(html, kind);
    static ChatViewLine[] Lines(int from, int count) => [.. Enumerable.Range(from, count).Select(i => L("line" + i))];

    static ChatLog Make(double room = 100, bool byPixel = false)
    {
        var log = new ChatLog { ByPixel = byPixel, Lay = html => new Laid(html) };
        log.Scroll.Place(0, 0, 22, 22, 100);
        log.Room = room;
        return log;
    }

    static string Top(ChatLog log) => log.Count == 0 ? null : log[log.FirstEntry].Text;

    [Test]
    public void FewLinesStartAtTheTop()
    {
        var log = Make();
        log.Set(Lines(0, 3), 17, true);
        Assert.That(Top(log), Is.EqualTo("line0"));
        Assert.That(log.FirstOffset, Is.EqualTo(0));
        Assert.That(log.Scroll.Last, Is.EqualTo(0));
        Assert.That(log.AtEnd, Is.True);
    }

    [Test]
    public void TheNewestLineIsInSight()
    {
        var log = Make();
        log.Set(Lines(0, 10), 17, true);
        Assert.That(Top(log), Is.EqualTo("line5"));        // five rows in 100
        log.Set(Lines(10, 1), 17, false);
        Assert.That(Top(log), Is.EqualTo("line6"));
    }

    [Test]
    public void ARowThatIsNotWholeInSightIsLeftOut()
    {
        var log = Make(110);
        log.Set(Lines(0, 10), 17, true);
        log.Scroll.MoveTo(0);
        Assert.That(log.RowsEnd, Is.EqualTo(98));       // the fifth row ends there, the sixth would need 118
        log.Set(Lines(0, 3), 17, true);
        Assert.That(log.RowsEnd, Is.EqualTo(110), "all rows are in sight, nothing is cut");
    }

    [Test]
    public void AViewOfOlderLinesStaysWhenALineIsAdded()
    {
        var log = Make();
        log.Set(Lines(0, 20), 17, true);
        log.Scroll.Wheel(1);
        string top = Top(log);
        Assert.That(log.AtEnd, Is.False);
        log.Set(Lines(20, 3), 17, false);
        Assert.That(Top(log), Is.EqualTo(top));
        log.ScrollToEnd();
        Assert.That(Top(log), Is.EqualTo("line18"));
    }

    [Test]
    public void AViewStaysOnItsLineWhenOldLinesGo()
    {
        var log = Make();
        log.Set(Lines(0, 40), 17, true);
        log.Scroll.MoveTo(20);
        Assert.That(Top(log), Is.EqualTo("line20"));
        log.Set(Lines(10, 35), 17, true);
        Assert.That(Top(log), Is.EqualTo("line20"));
    }

    [Test]
    public void AViewWhoseLineIsGoneShowsTheEnd()
    {
        var log = Make();
        log.Set(Lines(0, 40), 17, true);
        log.Scroll.MoveTo(2);
        log.Set(Lines(100, 10), 17, true);
        Assert.That(log.AtEnd, Is.True);
        Assert.That(Top(log), Is.EqualTo("line105"));
    }

    [Test]
    public void ALineOfSeveralRowsCanBeginAboveTheTop()
    {
        var log = Make();
        log.Set([L("a|b|c"), L("d"), L("e"), L("f")], 17, true);
        Assert.That(Top(log), Is.EqualTo("abc"));
        Assert.That(log.FirstOffset, Is.EqualTo(-20));
        Assert.That(log.Scroll.First, Is.EqualTo(1));
    }

    [Test]
    public void OnlyTheLinesInSightAreLaidOutAtOnce()
    {
        int laid = 0;
        var log = new ChatLog { Lay = html => { laid++; return new Laid(html); } };
        log.Scroll.Place(0, 0, 22, 22, 100);
        log.Room = 100;
        log.Set(Lines(0, 500), 17, true);
        Assert.That(laid, Is.InRange(5, 7));
        Assert.That(log.Pending, Is.True);
        int steps = 0;
        while (log.Pending) { log.Advance(); steps++; }
        Assert.That(laid, Is.EqualTo(500));
        Assert.That(steps, Is.InRange(60, 63));
        Assert.That(Top(log), Is.EqualTo("line495"));
    }

    /// <summary>The wheel goes up row by row through lines of several rows that were never in sight before.</summary>
    [Test]
    public void TheWheelGoesUpByRowsThroughLinesNotSeenYet()
    {
        var log = Make();
        log.Set([.. Enumerable.Range(0, 30).Select(i => L(i % 4 == 3 ? $"a{i}|b{i}|c{i}" : "line" + i))], 17, true);
        var rows = new List<string>();
        for (int i = 0; i < 30; i++) rows.AddRange(i % 4 == 3 ? [$"{i}.0", $"{i}.1", $"{i}.2"] : [$"{i}.0"]);
        string First() => $"{log.FirstEntry}.{Math.Abs(log.FirstOffset) / 20:0}";
        Assert.That(First(), Is.EqualTo(rows[^5]));
        for (int up = 1; up <= rows.Count - 5; up++)
        {
            log.Scroll.Wheel(1);
            Assert.That(First(), Is.EqualTo(rows[^(5 + up)]), $"{up} rows up");
        }
        log.Scroll.Wheel(1);
        Assert.That((log.FirstEntry, log.FirstOffset, log.Scroll.First), Is.EqualTo((0, 0.0, 0)));
    }

    [Test]
    public void TheLastBreakOfALineIsNoRow()
    {
        string seen = null;
        var log = new ChatLog { Lay = html => { seen = html; return new Laid(html); } };
        log.Room = 100;
        log.Set([L("one<BR>two<br>")], 17, true);
        Assert.That(seen, Is.EqualTo("one<BR>two"));
    }

    [Test]
    public void AnotherTextSizeLaysEveryLineOutAgainAndKeepsThePlace()
    {
        var log = Make();
        log.Set(Lines(0, 40), 17, true);
        log.Scroll.MoveTo(12);
        log.Again();
        Assert.That(Top(log), Is.EqualTo("line12"));
        log.Set(Lines(0, 40), 20, true);
        Assert.That(Top(log), Is.EqualTo("line12"));
    }

    [Test]
    public void AFingerMovesTheLinesByThePixel()
    {
        var log = Make(byPixel: true);
        log.Set(Lines(0, 10), 17, true);
        Assert.That((log.FirstEntry, log.FirstOffset), Is.EqualTo((5, 0d)));
        Assert.That(log.ScrollBy(30), Is.True);
        Assert.That((log.FirstEntry, log.FirstOffset), Is.EqualTo((3, -10d)));
        Assert.That(log.ScrollBy(500), Is.True);
        Assert.That((log.FirstEntry, log.FirstOffset), Is.EqualTo((0, 0d)));
        Assert.That(log.ScrollBy(1), Is.False);
        log.ScrollBy(-1000);
        Assert.That(log.AtEnd, Is.True);
    }

    [Test]
    public void AFingersViewStaysWhenALineIsAdded()
    {
        var log = Make(byPixel: true);
        log.Set(Lines(0, 10), 17, true);
        log.ScrollBy(40);
        string top = Top(log);
        log.Set(Lines(10, 1), 17, false);
        Assert.That(Top(log), Is.EqualTo(top));
    }

    [Test]
    public void ThePlaceGivesTheLinkAndTheParagraph()
    {
        var log = Make();
        log.Set([L("@item"), L("plain|more")], 17, true);
        Assert.That(log.LinkAt(10, 5), Is.EqualTo("event:@item"));
        Assert.That(log.LinkAt(60, 5), Is.Null);
        Assert.That(log.LinkAt(10, 25), Is.Null);
        Assert.That(log.ParagraphAt(45), Is.EqualTo("plainmore"));
        Assert.That(log.ParagraphAt(90), Is.Null);
    }

    [Test]
    public void FewLinesStandAtTheBottomOfAPhonesLog()
    {
        var log = new ChatLog { ByPixel = true, FromBottom = true, Lay = html => new Laid(html), Room = 100 };
        log.Set(Lines(0, 2), 17, true);
        Assert.That((log.FirstEntry, log.FirstOffset, log.Extent), Is.EqualTo((0, 60d, 40d)));
        Assert.That(log.ScrollBy(10), Is.False);
        log.Set(Lines(2, 8), 17, false);
        Assert.That((log.FirstEntry, log.FirstOffset, log.Extent), Is.EqualTo((5, 0d, 200d)));
    }

    [Test]
    public void ALineIsBroughtIntoSightAsTheLast()
    {
        var log = new ChatLog { ByPixel = true, FromBottom = true, Lay = html => new Laid(html), Room = 100 };
        log.Set(Lines(0, 20), 17, true);
        log.ScrollToEntry(9);
        Assert.That((Top(log), log.FromEnd), Is.EqualTo(("line5", 200d)));
        log.ScrollToEntry(19);
        Assert.That(log.AtEnd, Is.True);
    }

    static ChatLog Scrolled(double up)
    {
        var log = new ChatLog { ByPixel = true, FromBottom = true, Lay = html => new Laid(html), Room = 100 };
        log.Set(Lines(0, 20), 17, true);
        log.ScrollBy(up);
        return log;
    }

    /// <summary>The log is written again when ten lines came in one frame: what a finger scrolled to stays under it.</summary>
    [Test]
    public void AFingersViewStaysWhenTheLogIsWrittenAgain()
    {
        var log = Scrolled(70);
        var before = (Top(log), log.FirstOffset);
        Assert.That(before, Is.EqualTo(("line11", -10d)));
        log.Set(Lines(5, 25), 17, true);
        Assert.That((Top(log), log.FirstOffset), Is.EqualTo(before));
        log.ScrollToEnd();
        Assert.That(Top(log), Is.EqualTo("line25"));
    }

    [Test]
    public void AFingersViewStaysWhenLinesComeWhileThePageIsHidden()
    {
        var log = Scrolled(70);
        var before = (Top(log), log.FirstOffset);
        var lay = log.Lay;
        log.Lay = null;
        log.Set(Lines(20, 3), 17, false);
        log.Set(Lines(5, 30), 17, true);
        log.Lay = lay;
        log.Refresh();
        Assert.That((Top(log), log.FirstOffset), Is.EqualTo(before));
    }

    [Test]
    public void AFingersViewStaysOnItsLineWhenTheLettersGrow()
    {
        var log = Scrolled(70);
        log.Lay = html => new Laid(html + "|more");
        log.Again(34);
        Assert.That((Top(log), log.FirstOffset), Is.EqualTo(("line11more", -10d)));
    }

    /// <summary>The oldest lines leave a full log: a view of them goes on at the oldest one that is left, not at the end.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void AViewWhoseLineIsGoneGoesOnAtTheNextOneLeft(bool byPixel)
    {
        var log = Make(byPixel: byPixel);
        log.Set(Lines(0, 40), 17, true);
        if (byPixel) log.ScrollBy(10000); else log.Scroll.MoveTo(2);
        log.Set(Lines(10, 40), 17, true);
        Assert.That((log.AtEnd, Top(log), log.FirstOffset), Is.EqualTo((false, "line10", 0d)));
    }

    [Test]
    public void ALineWithoutTextIsNoRow()
    {
        var log = Make();
        log.Set([L("a"), L(""), L("b")], 17, true);
        log.Set([L(""), L("c")], 17, false);
        Assert.That(Enumerable.Range(0, log.Count).Select(i => log[i].Text), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public void LinesLaidOutAboveTheViewChangeOnlyTheBar()
    {
        var log = Make();
        log.Set(Lines(0, 100), 17, true);
        int all = 0, bar = 0;
        (log.Changed, log.BarChanged) = (() => all++, () => bar++);
        while (log.Pending) log.Advance();
        Assert.That((all, bar), Is.EqualTo((0, 12)));
    }
}
