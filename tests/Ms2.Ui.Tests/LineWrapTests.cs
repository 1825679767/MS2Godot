using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The client's own line breaks (ParagraphFormatter::CheckWordWrap), every char 10 units wide.</summary>
public class LineWrapTests
{
    static string[] Wrap(string t, double room, Func<char, float> wide = null, Func<char, float> last = null)
    {
        wide ??= _ => 10;
        var lines = new List<(int Start, int End)>();
        LineWrap.Lines(t.Select(c => c == '\uFFFC' ? 0 : (int)c).ToArray(), t.Select(wide).ToArray(), t.Select(last ?? wide).ToArray(), room, lines);
        return lines.Select(l => t[l.Start..l.End]).ToArray();
    }

    /// <summary>The client's sum of whole twips has no remainder, ours of parts of a pixel has one in either direction.</summary>
    [Test]
    public void ALineMayFillItsPlaceToTheLastTwip()
    {
        Assert.That(Wrap("aaaaa bbbb", 1, _ => 0.1f), Is.EqualTo(new[] { "aaaaa bbbb" }), "ten times 0.1f is a little over 1");
        Assert.That(Wrap("aaaaa bbbb", 0.95, _ => 0.1f), Is.EqualTo(new[] { "aaaaa", "bbbb" }), "a twip too many");
    }

    [Test]
    public void AWordGoesToTheNextLineWhole()
    {
        Assert.That(Wrap("aaa bbb cc", 70), Is.EqualTo(new[] { "aaa bbb", "cc" }), "the space after a line's last word hangs past the edge");
        Assert.That(Wrap("aaa bbb", 69.9), Is.EqualTo(new[] { "aaa", "bbb" }), "the room is not rounded");
        Assert.That(Wrap("aaa bbb", 70), Is.EqualTo(new[] { "aaa bbb" }));
        Assert.That(Wrap("aaa   bbb", 50), Is.EqualTo(new[] { "aaa", "bbb" }), "every space before the break hangs");
        Assert.That(Wrap("", 50), Is.EqualTo(new[] { "" }));
    }

    [Test]
    public void AHyphenBreaksASlashDoesNot()
    {
        Assert.That(Wrap("aa bb/cc", 60), Is.EqualTo(new[] { "aa", "bb/cc" }));
        Assert.That(Wrap("aa b-cc", 50), Is.EqualTo(new[] { "aa b-", "cc" }));
    }

    [Test]
    public void AWordWiderThanTheRoomBreaksInside()
    {
        Assert.That(Wrap("abcdefgh", 30), Is.EqualTo(new[] { "abc", "def", "gh" }));
        Assert.That(Wrap("a bcdefgh", 30), Is.EqualTo(new[] { "a", "bcd", "efg", "h" }));
        Assert.That(Wrap("ab", 5), Is.EqualTo(new[] { "a", "b" }), "a char a line at least");
    }

    [Test]
    public void KoreanBreaksBetweenWordsOtherAsianTextAnywhere()
    {
        Assert.That(Wrap("\uAC00\uAC01 \uAC02\uAC03", 40), Is.EqualTo(new[] { "\uAC00\uAC01", "\uAC02\uAC03" }));
        Assert.That(Wrap("\u4E00\u4E01\u4E02\u4E03", 30), Is.EqualTo(new[] { "\u4E00\u4E01\u4E02", "\u4E03" }));
        Assert.That(Wrap("\u4E00\u4E01\u4E02\u3002", 30), Is.EqualTo(new[] { "\u4E00\u4E01", "\u4E02\u3002" }), "a full stop starts no line");
        Assert.That(Wrap("\u4E00\u4E01\u300C\u4E02", 30), Is.EqualTo(new[] { "\u4E00\u4E01", "\u300C\u4E02" }), "an open bracket ends no line");
    }

    [Test]
    public void APictureNeedsOnlyItsOwnWidthAtTheEdge()
    {
        float Wide(char c) => c == '\uFFFC' ? 12 : 10;
        float Last(char c) => 10;
        Assert.That(Wrap("aa \uFFFC", 40, Wide, Last), Is.EqualTo(new[] { "aa \uFFFC" }));
        Assert.That(Wrap("aa \uFFFC", 39, Wide, Last), Is.EqualTo(new[] { "aa", "\uFFFC" }));
        Assert.That(Wrap("a\uFFFCbb", 30, Wide, Last), Is.EqualTo(new[] { "a\uFFFC", "bb" }));
    }
}
