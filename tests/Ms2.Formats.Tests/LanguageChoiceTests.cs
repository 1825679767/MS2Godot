using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The language a data set runs in: what it offers, what the pick starts on, and when it asks (LanguageChoice).</summary>
[DataFixture]
public class LanguageChoiceTests
{
    static readonly GameOptionLocale.Row KrRow = new("KR", new[] { "kr" }, new[] { "kr" }, new[] { "kr" });
    static readonly GameOptionLocale.Row NaRow = new("NA", new[] { "en", "de", "pt" }, new[] { "na" }, new[] { "en" });
    const int Kr = 0, Jp = 1, En = 2, Cn = 3, De = 5, Pt = 6;

    [Test]
    public void OfferedIsTheRowsLanguagesThatHaveStrings()
    {
        Assert.That(LanguageChoice.Offered(NaRow, 2, l => l is En or De or Pt), Is.EqualTo(new[] { En, De, Pt }));
        Assert.That(LanguageChoice.Offered(NaRow, 2, l => l is En or Pt), Is.EqualTo(new[] { En, Pt }), "a language without a string folder is not offered");
        Assert.That(LanguageChoice.Offered(KrRow, 0, l => l is Kr or En), Is.EqualTo(new[] { Kr }), "KMS ships a stale string/en: the KR row does not offer it");
        Assert.That(LanguageChoice.Offered(null, 2, l => l is En or De), Is.EqualTo(new[] { En, De }), "no locale row: every language with strings");
        Assert.That(LanguageChoice.Offered(NaRow, 2, _ => false), Is.EqualTo(new[] { 2 }), "nothing with strings: the region's own");
    }

    [Test]
    public void PreselectIsTheRegionsOwnAndTheSystemLanguageOnNA()
    {
        var na = new[] { En, De, Pt };
        Assert.That(LanguageChoice.Preselect(2, na, 0x409), Is.EqualTo(En), "English system");
        Assert.That(LanguageChoice.Preselect(2, na, 0x407), Is.EqualTo(De), "German system (gameoption.cpp:1840-1844)");
        Assert.That(LanguageChoice.Preselect(2, na, 0x416), Is.EqualTo(Pt), "Brazilian system");
        Assert.That(LanguageChoice.Preselect(2, new[] { En, Pt }, 0x407), Is.EqualTo(En), "a system language the data lacks: first offered");
        Assert.That(LanguageChoice.Preselect(0, new[] { Kr }, 0x407), Is.EqualTo(Kr), "KR data ignores the system language");
    }

    [Test]
    public void ADataSetWithoutAPickAsksAndNeverTakesAnotherRegionsIndex()
    {
        var na = new[] { En, De, Pt };
        // an options file the KMS run wrote (index 0 = Korean) opened on GMS2 data: no pick for NA, so it asks
        var d = LanguageChoice.Decide(na, En, chosen: null, pickFileExists: true, optionsFileSaved: true, saved: Kr);
        Assert.That(d, Is.EqualTo(new LanguageChoice.Decision(En, true, false)));
        // a fresh install
        Assert.That(LanguageChoice.Decide(na, De, null, false, false, Kr), Is.EqualTo(new LanguageChoice.Decision(De, true, false)));
    }

    [Test]
    public void AChosenLanguageSticksWithoutAsking()
    {
        var na = new[] { En, De, Pt };
        Assert.That(LanguageChoice.Decide(na, En, De, true, true, De), Is.EqualTo(new LanguageChoice.Decision(De, false, false)));
        Assert.That(LanguageChoice.Decide(na, En, De, true, true, En).Language, Is.EqualTo(De), "the data set's own pick, not the file's index");
        Assert.That(LanguageChoice.Decide(na, En, Kr, true, true, Kr).Ask, Is.True, "a recorded pick the data no longer offers asks again");
    }

    /// <summary>A global client that also ships string/kr and lists kr in its NA row: the per-index check (LanguageWithStrings) accepts
    /// a Korean index carried over from KMS data, so the language has to come from the data set's own pick.</summary>
    [Test]
    public void AGlobalDataSetShippingKoreanDoesNotTakeTheKmsIndex()
    {
        var naKr = new GameOptionLocale.Row("NA", new[] { "en", "de", "pt", "kr" }, new[] { "na" }, new[] { "en", "kr" });
        bool Has(int l) => l is Kr or En or De or Pt;
        Assert.That(GameOptionLocale.LanguageWithStrings(Kr, 2, naKr, Has), Is.EqualTo(Kr), "the old check keeps the KMS run's Korean index here");
        var offered = LanguageChoice.Offered(naKr, 2, Has);
        Assert.That(offered, Is.EqualTo(new[] { En, De, Pt, Kr }));
        var d = LanguageChoice.Decide(offered, LanguageChoice.Preselect(2, offered, 0x409), chosen: null, pickFileExists: true, optionsFileSaved: true, saved: Kr);
        Assert.That(d, Is.EqualTo(new LanguageChoice.Decision(En, true, false)), "asks, preselecting the system language");
    }

    [Test]
    public void ASingleLanguageDataSetNeverAsks()
    {
        var d = LanguageChoice.Decide(new[] { Kr }, Kr, null, false, false, Kr);
        Assert.That(d, Is.EqualTo(new LanguageChoice.Decision(Kr, false, true)), "taken and recorded");
    }

    [Test]
    public void AnInstallFromBeforePicksKeepsOnlyWhatTheDataWouldPick()
    {
        var na = new[] { En, De, Pt };
        Assert.That(LanguageChoice.Decide(na, En, null, pickFileExists: false, optionsFileSaved: true, saved: En),
            Is.EqualTo(new LanguageChoice.Decision(En, false, true)), "the data's own pick: adopted silently");
        Assert.That(LanguageChoice.Decide(na, En, null, false, true, De),
            Is.EqualTo(new LanguageChoice.Decision(De, true, false)), "another offered language: asked once, starting on it");
        Assert.That(LanguageChoice.Decide(na, En, null, false, true, Kr),
            Is.EqualTo(new LanguageChoice.Decision(En, true, false)), "a saved index the data does not offer: asked, starting on the data's pick");
    }

    /// <summary>The reporter's upgrade: a global copy shipping Korean, the options file of the KMS run (Korean), and no pick file yet.</summary>
    [Test]
    public void UpgradeOnAKoreanOfferingGlobalCopyDoesNotKeepKorean()
    {
        var offered = new[] { En, De, Pt, Kr };
        var d = LanguageChoice.Decide(offered, En, chosen: null, pickFileExists: false, optionsFileSaved: true, saved: Kr);
        Assert.That(d, Is.EqualTo(new LanguageChoice.Decision(En, true, false)), "asked, starting on English, nothing recorded");
    }

    [Test]
    public void PicksRoundTrip()
    {
        var d = new Dictionary<string, int> { ["NA"] = De, ["KR"] = Kr };
        var text = LanguageChoice.Format(d);
        Assert.That(text, Is.EqualTo("KR=0\nNA=5\n"));
        Assert.That(LanguageChoice.Parse(text), Is.EqualTo(d));
        Assert.That(LanguageChoice.Parse("junk\nNA=x\n=3\nna=6\n"), Is.EqualTo(new Dictionary<string, int> { ["NA"] = Pt }), "bad lines skipped, region code case-insensitive");
    }

    [Test]
    public void EveryLanguageHasANativeName() =>
        Assert.That(Enumerable.Range(0, 8).Select(LanguageChoice.NativeName).Distinct().Count(), Is.EqualTo(8));

    /// <summary>The data sets' own rows: KMS offers Korean only, GMS2 English, German and Portuguese (the later Steam build adds Korean, Japanese and Chinese).</summary>
    [Test]
    [GameData]
    public void OfferedOnRealData()
    {
        using var packs = new PackSet(DataSets.Dir());
        int region = Ms2.Ui.LobbyFeatures.RegionOf(packs);
        var entry = TablePath.Resolve(packs, "gameoptionlocale.xml");
        var row = GameOptionLocale.Parse(PackXml.Parse(packs.Read("Xml", entry))).GetLocaleData(region, debugMode: false);
        bool HasStr(int l) => packs.Exists("Xml", "string/" + GameOptionLocale.StringDirectory(l) + "/korflash.xml");
        var offered = LanguageChoice.Offered(row, region, HasStr);
        Assert.That(offered, Is.Not.Empty, DataSets.Name);
        Assert.That(offered, Has.All.Matches<int>(HasStr), $"{DataSets.Name}: every offered language has strings");
        Assert.That(offered, Contains.Item(LanguageChoice.Preselect(region, offered, 0x409)), DataSets.Name);
        if (region == 0) Assert.That(offered, Is.EqualTo(new[] { Kr }), "KMS");
        else if (region == 3) Assert.That(offered, Is.EqualTo(new[] { Cn }), "CMS");
        else if (DataSets.IsLaterGms2Build(packs)) Assert.That(offered, Is.EqualTo(new[] { En, Kr, Jp, Cn, De, Pt }), "the later GMS2 build: English, Korean, Japanese, Chinese, German, Portuguese");
        else Assert.That(offered, Is.EqualTo(new[] { En, De, Pt }), "GMS2");
        Assert.That(LanguageChoice.Preselect(region, offered, 0x407), Is.EqualTo(region == 0 ? Kr : region == 3 ? Cn : De), DataSets.Name);
    }
}
