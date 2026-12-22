using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>The global escape and URI functions write what the client writes (Formatter::EscapeWithMask @0x1425e3a50, Unescape @0x1425e4e30).</summary>
public class UriTextTests
{
    static object Call(Runtime rt, string fn, params object[] a) => ((AsFunction)rt.GetProperty(rt.FindDefinition(Name.Public(fn)), Name.Public(fn))).Call(null, a);
    static object Call(string fn, params object[] a) => Call(new Runtime(), fn, a);

    [TestCase("abc XYZ", "abc%20XYZ")]
    [TestCase("\uAC00\uB098", "%uAC00%uB098")]
    [TestCase("\u00E9", "%E9")]
    [TestCase("a@b*c_d+e-f.g/h", "a@b*c_d+e-f.g/h")]
    [TestCase("~!'()%", "%7E%21%27%28%29%25")]
    [TestCase("\U0001F600", "%uF600")]
    [TestCase("", "")]
    public void Escape(string text, string want) => Assert.That(Call("escape", text), Is.EqualTo(want));

    [Test]
    public void EncodeUriKeepsTheClientsOwnSets()
    {
        const string marks = " !\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~\uAC00";
        Assert.Multiple(() =>
        {
            Assert.That(Call("encodeURI", marks), Is.EqualTo("%20!%22#$%25&'()*+,-./:;%3C=%3E?@%5B%5C%5D%5E_%60%7B%7C%7D~%uAC00"));
            Assert.That(Call("encodeURIComponent", marks), Is.EqualTo("%20!%22%23%24%25%26'()*%2B%2C-.%2F%3A%3B%3C%3D%3E%3F%40%5B%5C%5D%5E_%60%7B%7C%7D~%uAC00"));
        });
    }

    [TestCase("a%20b%e9", "a b\u00E9")]
    [TestCase("plain", "plain")]
    [TestCase("%uAC00", "")]
    [TestCase("100%", "")]
    [TestCase("a%4", "")]
    public void Unescape(string text, string want) => Assert.That(Call("unescape", text), Is.EqualTo(want));

    [TestCase("decodeURI"), TestCase("decodeURIComponent")]
    public void ABadUriThrows(string fn)
    {
        Assert.That(Call(fn, "a%2Fb"), Is.EqualTo("a/b"));
        var e = Assert.Catch(() => Call(fn, "100%"));
        Assert.That(e, Is.TypeOf<AsThrow>());
    }

    [Test]
    public void NoArgumentAndNullAreWords()
    {
        foreach (var fn in new[] { "escape", "unescape" })
        {
            Assert.That(Call(fn), Is.EqualTo("undefined"), fn);
            Assert.That(Call(fn, Rt.Undef), Is.EqualTo("null"), fn);
        }
    }
}

/// <summary>The use the movies have for escape: a name's width, two for a character past U+00FF.</summary>
[DataFixture]
public class NameWidthTests
{
    [Test, GameData]
    public void WideCharactersCountTwo()
    {
        var packs = new PackSet(DataSets.Dir());
        var src = new MovieSource(k => packs.FindByFileName("Resource/Gfx", k + ".gfx") is { } e ? packs.Read("Resource/Gfx", e) : null);
        var (rt, p) = src.Open("uiinventorydialog", r => r.Budget = 20_000_000);
        p.External = (n, a) => null;
        p.Start();
        var c = rt.GetClass("scaleform.ms2.common.CommonTextField");
        double Width(string s) => Rt.ToNumber(((AsFunction)rt.GetProperty(c, Name.Public("getStringLength"))).Call(c, [s]));
        Assert.That(new[] { Width("abc"), Width("\uAC00\uB098\uB2E4"), Width("a\uAC00") }, Is.EqualTo(new double[] { 3, 6, 3 }));
    }
}
