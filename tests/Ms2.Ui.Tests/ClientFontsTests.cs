using System.Text;
using Ms2.Formats.Pack;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The font each text class draws with: the font library's own, for the Chinese files the font config's.</summary>
[DataFixture]
public class ClientFontsTests
{
    static readonly string[] Classes = { "$Font_SD_Neo_1", "$Font_SD_Neo_3" };

    static byte[] Movie(PackSet packs, string key) => packs.Read("Resource/Gfx", packs.FindByFileName("Resource/Gfx", key + ".gfx"));

    [Test]
    [GameData]
    public void EveryLetterOfTheClientsTextsHasAGlyph()
    {
        using var packs = new PackSet(DataSets.Dir());
        var config = ClientFonts.Of(packs);
        Assert.That(config != null, Is.EqualTo(DataSets.Name == "cms2"), "only the Chinese files take their font config");
        if (config == null) return;
        var used = new HashSet<int>();
        foreach (var e in packs.List("Xml").Where(n => n.StartsWith("string/cn/")))
            foreach (var r in Encoding.UTF8.GetString(packs.Read("Xml", e)).EnumerateRunes())
                if (r.Value is >= 0x4e00 and < 0xa000) used.Add(r.Value);
        var file = Movie(packs, config.Library);
        var light = SwfMovie.ParseLight(file);
        foreach (var c in Classes)
        {
            var font = TtfWriter.Find(light, c, config.FontOf(c));
            Assert.That(font?.Font, Is.Not.Null, c);
            Assert.That(font.Font.HasLayout && font.Font.Ascent > 0, c + ": its own line metrics");
            var drawn = SwfMovie.ParseLight(file, font.Id).Characters[font.Id].Font.Glyphs.Where(g => g.Contours.Count > 0).Select(g => (int)g.Code).ToHashSet();
            Assert.That(used.Where(u => !drawn.Contains(u)).Select(u => u.ToString("x")), Is.Empty, c);
        }
        Assert.That(used, Has.Count.GreaterThan(3000));
        TestContext.Out.WriteLine(string.Join("; ", Classes.Select(c => { var t = System.Diagnostics.Stopwatch.StartNew(); var b = TtfWriter.BuildClass(light, () => file, c, config.FontOf(c));
            var f = TtfWriter.Find(light, c, config.FontOf(c)).Font; return $"{c}: ttf {b.Length} bytes in {t.ElapsedMilliseconds} ms, em {f.EmSquare} ascent {f.Ascent} descent {f.Descent} leading {f.Leading}"; })) + $"; movie {file.Length} bytes");
    }
}
