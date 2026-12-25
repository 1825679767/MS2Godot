using NUnit.Framework;

namespace Ms2.Swf.Tests;

public class FontConfigTests
{
    const string Text = """
        [FontConfig "AA"]
        fontlib "one.gfx"
        map "$Text"	= "First"

        [FontConfig "BB"]
        fontlib "sub/two.gfx"

        map "$Text"	= "Second Font"
        map "$Title" 	= "Third" 0.95
        """;

    [Test]
    public void TheSectionOfTheLanguageIsRead()
    {
        var c = FontConfig.Parse(Text, "bb");
        Assert.That((c.Library, c.FontOf("$Text"), c.FontOf("$title"), c.FontOf("$Other"), c.FontOf(null)), Is.EqualTo(("two", "Second Font", "Third", (string)null, (string)null)));
        Assert.That(FontConfig.Parse("\uFEFF" + Text, "AA").FontOf("$Text"), Is.EqualTo("First"));
        Assert.That(FontConfig.Parse(Text, "CC"), Is.Null);
        Assert.That(FontConfig.Parse("[FontConfig \"CC\"]\nmap \"$Text\" = \"First\"", "CC"), Is.Null, "no library");
        Assert.That(FontConfig.Parse(null, "CC"), Is.Null);
    }
}
