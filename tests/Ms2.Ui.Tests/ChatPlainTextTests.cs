using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public class ChatPlainTextTests
{
    [TestCase("", "", 0xFFFFFFu)]
    [TestCase(null, "", 0xFFFFFFu)]
    [TestCase("a < b", "a < b", 0xFFFFFFu)]
    [TestCase("<font color='#50F225'>[Ann]: hi</font>", "[Ann]: hi", 0x50F225u)]
    [TestCase("<FONT COLOR=\"#FFF799\">You got <font color=\"#ff0000\">it</font> twice.</FONT><br/>", "You got it twice.", 0xFFF799u)]
    [TestCase("<img src='x'/> a&amp;b &#44;", "a&b ,", 0xFFFFFFu)]
    [TestCase("Warping to &#39;Tria&#x27; &#128512;", "Warping to 'Tria' \U0001F600", 0xFFFFFFu)]
    [TestCase("a&nbsp;&#160;b", "a b", 0xFFFFFFu)]
    [TestCase("R&D &; &#; &#x; &#0; &#xD800; &#99999999; &who;", "R&D &; &#; &#x; &#0; &#xD800; &#99999999; &who;", 0xFFFFFFu)]
    [TestCase("a<br>b\n  c", "a b c", 0xFFFFFFu)]
    public void ALineLosesItsMarkup(string html, string text, uint color) =>
        Assert.That(ChatPlainText.Read(html), Is.EqualTo((text, color)));

    [TestCase("Settings\\nChange the name", "Settings")]
    [TestCase("Settings<br>Change", "Settings")]
    [TestCase("Exit", "Exit")]
    public void ATooltipsFirstLineIsItsName(string html, string text) => Assert.That(ChatPlainText.FirstLine(html), Is.EqualTo(text));

    [TestCase("&#60;b&#x3e; &#39;x&#39;", "<b> 'x'")]
    [TestCase("&#x1F600;!", "\ud83d\ude00!")]
    [TestCase("&#0; &unknown;", "&#0; &unknown;")]
    public void ANumberedCharacterIsReadAsTheLogReadsIt(string html, string text) => Assert.That(ChatPlainText.Read(html).Text, Is.EqualTo(text));
}
