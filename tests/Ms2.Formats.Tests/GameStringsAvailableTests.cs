using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// CScriptTable::Load (client/ms2/scripttable.cpp:83) and CLoadingDescriptionTable::LoadXml (via FUN_14028faa0) skip every row
/// where IsElementAvailable (@0x14028f710) returns false. The KMS string tables hold rows of another locale (the script texts
/// 2449+ NA rows) and rows of a feature the data lacks (loading tips), which must not load.
/// </summary>
[DataFixture]
public class GameStringsAvailableTests
{
    /// <summary>
    /// What the script table serves, by id. 116132907012729 is held only by a row of locale NA: a KR data set gets no text for
    /// it (CScriptTable::GetScript returns L"" for an absent key), a GMS2 data set keeps it. 118003418003018 has a default
    /// Event row and an NA Event row with the same text; every data set serves it.
    /// </summary>
    [Test]
    [GameData]
    public void ScriptTableServesOnlyTheRowsThisLocaleAccepts()
    {
        using var packs = new PackSet(DataSets.Dir());
        var table = new NpcScriptTable(packs, new GameStrings(packs, "en"));
        string locale = LobbyFeatures.LocaleOf(packs);

        bool naOnly = table.TryScriptText(116132907012729, out string naText);
        if (locale != "NA") Assert.That(naOnly, Is.False, "an NA-only script text must not load on other data");
        else Assert.That(naText, Does.StartWith("Hey, do you need a Valentine chocolate box"));

        // a row of the overseas event quests: the Chinese files do not hold it
        Assert.That(table.TryScriptText(118003418003018, out string both), Is.EqualTo(locale != "CN"));
        if (locale != "CN") Assert.That(both, Does.StartWith("$MyPCName$, have you heard?! Mendel"));
    }

    [Test]
    [GameData]
    public void LoadingTipsSkipFeatureGatedRows()
    {
        using var packs = new PackSet(DataSets.Dir());
        var text = new GameStrings(packs, "kr");
        string locale = LobbyFeatures.LocaleOf(packs);
        var expect = new HashSet<string>();
        int n = 0;
        foreach (var t in text.Rows("loadingdescription", "tip"))
        {
            var loc = (string)t.Attribute("locale");
            if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, locale, StringComparison.OrdinalIgnoreCase)) continue;
            if (!FeatureElements.IsAvailable(packs, t)) continue;
            var id = (string)t.Attribute("id");
            if (id != null && expect.Add(id) && !string.IsNullOrEmpty((string)t.Attribute("text"))) n++;
        }
        Assert.That(new LoadingTipTable(packs, text, null, locale).Count, Is.EqualTo(n));
    }

    /// <summary>
    /// Each loadingdescription file is folded by id with FUN_14028faa0 (client/ms2/loadingdescription.cpp:182): of two available
    /// rows an own-locale row beats an empty one. Tip 51 holds a default "F1 - F12 keys" row and an NA "F1 - F5 keys" row; the
    /// NA data shows the NA text, the KR data (where the NA row is unavailable) the default one.
    /// </summary>
    [Test]
    [GameData("kms", "gms2")]     // it looks for the English words
    public void LoadingTipFoldsRowsByIdAsTheClientDoes()
    {
        using var packs = new PackSet(DataSets.Dir());
        string locale = LobbyFeatures.LocaleOf(packs);
        var shown = new LoadingTipTable(packs, new GameStrings(packs, "en"), null, locale).Candidates(new DateTime(2026, 12, 8)).ToList();
        const string f12 = "Express yourself by performing an emote with the F1 - F12 keys.";
        const string f5 = "Express yourself by performing an emote with the F1 - F5 keys.";
        if (locale == "NA")
        {
            Assert.That(shown, Does.Contain(f5));
            Assert.That(shown, Does.Not.Contain(f12));
        }
        else
        {
            Assert.That(shown, Does.Contain(f12));
            Assert.That(shown, Does.Not.Contain(f5));
        }
    }
}
