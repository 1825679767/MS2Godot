using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The client's string folder pick: SetLanguage's g_strLocaleDir2 switch and SetLanguageByCode (localepath.cpp).</summary>
[DataFixture]
public class GameOptionLocaleTests
{
    [TestCase(0, "kr")]
    [TestCase(1, "jp")]
    [TestCase(2, "en")]
    [TestCase(3, "cn")]
    [TestCase(4, "fr")]
    [TestCase(5, "de")]
    [TestCase(6, "pt")]
    [TestCase(7, "es")]
    [TestCase(8, "kr")]
    [TestCase(-1, "kr")]
    public void StringDirectoryFollowsSetLanguage(int language, string folder) =>
        Assert.That(GameOptionLocale.StringDirectory(language), Is.EqualTo(folder));

    [Test]
    public void ASavedLanguageWithoutStringsGivesTheRegionsOwn()
    {
        var gms2 = new HashSet<int> { 2, 5, 6 };   // the GMS2 data holds string/en, de and pt
        Assert.That(GameOptionLocale.LanguageWithStrings(0, 2, gms2.Contains), Is.EqualTo(2), "a KMS2 run's index 0 is string/kr");
        Assert.That(GameOptionLocale.LanguageWithStrings(5, 2, gms2.Contains), Is.EqualTo(5));
        Assert.That(GameOptionLocale.LanguageWithStrings(3, 0, gms2.Contains), Is.EqualTo(0), "no strings: the region's, whatever the saved index");
        Assert.That(GameOptionLocale.LanguageWithStrings(7, 2, _ => false), Is.EqualTo(2), "a data folder with no string folder at all");
    }

    [Test]
    public void ASavedLanguageOutsideTheRegionsLocaleRowFallsBackToTheRegion()
    {
        var krRow = new GameOptionLocale.Row("KR", new[] { "kr" }, new[] { "kr" }, new[] { "kr" });
        var naRow = new GameOptionLocale.Row("NA", new[] { "en", "de", "pt" }, new[] { "na" }, new[] { "en" });
        var kmsFolders = new HashSet<int> { 0, 1, 2, 3, 5, 6 };   // KMS Xml.m2d ships stale string/en/ alongside string/kr/
        var gmsFolders = new HashSet<int> { 2, 5, 6 };

        Assert.That(GameOptionLocale.IsRegionLanguage(krRow, 0), Is.True);
        Assert.That(GameOptionLocale.IsRegionLanguage(krRow, 2), Is.False, "EN is not selectable in the KR locale row");
        Assert.That(GameOptionLocale.LanguageWithStrings(2, 0, krRow, kmsFolders.Contains), Is.EqualTo(0),
            "a GMS2-saved EN index carried to KMS data falls back to KR even though KMS has string/en/korflash.xml");
        Assert.That(GameOptionLocale.LanguageWithStrings(0, 0, krRow, kmsFolders.Contains), Is.EqualTo(0));
        Assert.That(GameOptionLocale.LanguageWithStrings(0, 2, naRow, gmsFolders.Contains), Is.EqualTo(2),
            "a KMS-saved KR index carried to GMS2 data falls back to NA EN");
        Assert.That(GameOptionLocale.LanguageWithStrings(5, 2, naRow, gmsFolders.Contains), Is.EqualTo(5), "DE stays on NA");
        Assert.That(GameOptionLocale.LanguageWithStrings(6, 2, naRow, gmsFolders.Contains), Is.EqualTo(6), "PT stays on NA");
        Assert.That(GameOptionLocale.LanguageWithStrings(2, 0, null, kmsFolders.Contains), Is.EqualTo(2), "missing locale row falls back to string-folder check");

        Assert.That(GameOptionLocale.IsRegionVoice(krRow, 0), Is.True);
        Assert.That(GameOptionLocale.IsRegionVoice(krRow, 2), Is.False, "EN voice is not selectable in the KR locale row");
        Assert.That(GameOptionLocale.VoiceForRegion(2, 0, krRow), Is.EqualTo(0));
        Assert.That(GameOptionLocale.VoiceForRegion(0, 2, naRow), Is.EqualTo(2), "KR voice on NA falls back to NA voice when not in row.Voices");
        Assert.That(GameOptionLocale.VoiceForRegion(2, 2, naRow), Is.EqualTo(2));
        Assert.That(GameOptionLocale.VoiceForRegion(0, 2, null), Is.EqualTo(0), "missing locale row keeps saved voice");
    }

    /// <summary>Real data (KMS and GMS2): a saved language or voice outside the region's table/gameoptionlocale.xml row
    /// resets to this data's region default, while every selectable entry in the row is kept.</summary>
    [Test]
    [GameData]
    public void RegionLocaleRowRejectsCrossRegionLanguageOnRealData()
    {
        using var packs = new PackSet(DataSets.Dir());
        int region = Ms2.Ui.LobbyFeatures.RegionOf(packs);
        var entry = TablePath.Resolve(packs, "gameoptionlocale.xml");
        Assert.That(entry, Is.Not.Null);
        var row = GameOptionLocale.Parse(PackXml.Parse(packs.Read("Xml", entry))).GetLocaleData(region, debugMode: false);
        Assert.That(row, Is.Not.Null);
        bool Has(int l) => packs.Exists("Xml", "string/" + GameOptionLocale.StringDirectory(l) + "/korflash.xml");

        // EN (2) on KMS, KR (0) on GMS2; the later GMS2 build's NA row offers KR, EN, JP, CN, DE and PT, so the first index the row lacks
        var offered = row.Languages.Select(c => GameOptionLocale.LanguageByCode(c, -1)).ToList();
        int otherRegion = region == 0 ? 2 : 0;
        if (offered.Contains(otherRegion)) otherRegion = Enumerable.Range(0, 8).First(l => l != region && !offered.Contains(l));
        Assert.That(GameOptionLocale.LanguageWithStrings(otherRegion, region, row, Has), Is.EqualTo(region),
            $"{DataSets.Name}: cross-region saved language {otherRegion} must reset to {region}");
        foreach (var code in row.Languages)
        {
            int lang = GameOptionLocale.LanguageByCode(code, -1);
            Assert.That(lang, Is.GreaterThanOrEqualTo(0), code);
            if (Has(lang))
                Assert.That(GameOptionLocale.LanguageWithStrings(lang, region, row, Has), Is.EqualTo(lang), $"{DataSets.Name}: {code}");
        }

        var allowedVoices = new HashSet<int>();
        foreach (var code in row.Voices)
        {
            int v = GameOptionLocale.LanguageByCode(code, -1);
            Assert.That(v, Is.GreaterThanOrEqualTo(0), code);
            allowedVoices.Add(v);
            Assert.That(GameOptionLocale.VoiceForRegion(v, region, row), Is.EqualTo(v), $"{DataSets.Name}: voice {code}");
        }
        int disallowedVoice = Enumerable.Range(0, 8).First(v => !allowedVoices.Contains(v));
        Assert.That(GameOptionLocale.VoiceForRegion(disallowedVoice, region, row), Is.EqualTo(region),
            $"{DataSets.Name}: out-of-region voice {disallowedVoice} must reset to {region}");
    }

    [Test]
    public void LanguageByCodeUpperCasesAndKeepsUnknown()
    {
        Assert.That(GameOptionLocale.LanguageByCode("en", 0), Is.EqualTo(2));
        Assert.That(GameOptionLocale.LanguageByCode("DE", 0), Is.EqualTo(5));
        Assert.That(GameOptionLocale.LanguageByCode("fr", 0), Is.EqualTo(4));
        Assert.That(GameOptionLocale.LanguageByCode("xx", 3), Is.EqualTo(3));
        Assert.That(GameOptionLocale.LanguageByCode(null, 1), Is.EqualTo(1));
    }

    /// <summary>The option rows' index of a language is the language's own, for each of the eight.</summary>
    [Test]
    public void EveryLanguageCodeHasItsOwnIndex()
    {
        Assert.That(Enumerable.Range(0, 8).Select(l => GameOptionLocale.GetLanguageId(GameOptionLocale.LanguageCode(l))), Is.EqualTo(Enumerable.Range(0, 8)));
        Assert.That((GameOptionLocale.GetLanguageId("fr"), GameOptionLocale.GetLanguageId("xx")), Is.EqualTo((4, 0)));
    }

    [Test]
    public void RegionDefaultIsKoreanFolder()
    {
        // the Unk_LgState reset: language = region index; KR (0) -> "kr"
        Assert.That(GameOptionLocale.StringDirectory(new GameOption.Language(0).LanguageIndex), Is.EqualTo("kr"));
    }

    [Test]
    public void TheNaRegionPicksItsLanguageFromTheUiLanguage()
    {
        Assert.That(GameOptionLocale.LanguageFromLangId(0x407), Is.EqualTo(5));
        Assert.That(GameOptionLocale.LanguageFromLangId(0x416), Is.EqualTo(6));
        Assert.That(GameOptionLocale.LanguageFromLangId(0x409), Is.EqualTo(2));
        Assert.That(GameOptionLocale.LanguageFromLangId(0x412), Is.EqualTo(2));
        Assert.That(GameOptionLocale.WindowsLangId("de_DE.UTF-8"), Is.EqualTo(0x407));
        Assert.That(GameOptionLocale.WindowsLangId("pt-BR"), Is.EqualTo(0x416));
        Assert.That(GameOptionLocale.WindowsLangId("ko_KR"), Is.Zero);
        Assert.That(GameOptionLocale.WindowsLangId(null), Is.Zero);
    }
}
