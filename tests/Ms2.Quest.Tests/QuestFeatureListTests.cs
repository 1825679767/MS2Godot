using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>A quest table loaded with the list of the client's enabled features is the one the client's feature check gives.</summary>
[DataFixture]
public class QuestFeatureListTests
{
    [Test]
    [GameData]
    public void EnabledFeatureWhitelistMatchesClientFeatureCheck()
    {
        var packs = new PackSet(DataSets.Dir());
        var languages = new GameStrings(packs, "en").Languages;
        var locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var on = Ms2.Ui.LobbyFeatures.Enabled(packs);
        var byClient = QuestTable.Load(packs, languages, locale, f => Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, f));
        var byList = QuestTable.LoadEnabled(packs, languages, locale, on);
        Assert.That(byList.Quests.Select(q => q.Id), Is.EqualTo(byClient.Quests.Select(q => q.Id)));
        Assert.That(byList.Available(locale, ""), Is.True);
        Assert.That(byList.Available(locale, "QuestCN"), Is.False);
        Assert.That(byList.Available(locale, "UnknownFeatureNotInTable"), Is.False);
        Assert.That(byList.Quest(70000015), Is.Null, "CN-only Lv. 5 quest must not load under KR/NA features");
        var guide = byList.CollectType3QuestsByGuideType(1);
        Assert.That(guide.Count, Is.EqualTo(23));
        Assert.That(guide.Min(q => q.Conditions[0].Target.FirstValue), Is.EqualTo(10));
        // empty enabled set must never turn unknown features on (unlike an empty blacklist)
        var empty = QuestTable.LoadEnabled(packs, languages, locale, Array.Empty<string>());
        Assert.That(empty.Quest(70000015), Is.Null);
        Assert.That(empty.Available(locale, "QuestCN"), Is.False);
        Assert.That(empty.Available(locale, "event"), Is.False);
        var missionsByClient = FieldMissions.Load(packs, languages, locale, f => Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, f), byClient.Words);
        Assert.That(FieldMissions.LoadEnabled(packs, languages, locale, on, byList.Words).QuestCount, Is.EqualTo(missionsByClient.QuestCount));
    }

    /// <summary>The name of a load tells the languages, the locale and the features apart, and does not depend on the features' order.</summary>
    [Test]
    public void TheNameOfALoadTellsLoadsApart()
    {
        string Key(string lang, string locale, params string[] on) => QuestTable.LoadKey(new[] { lang, "kr" }, locale, on);
        Assert.That(Key("en", "KR", "A", "B"), Is.EqualTo(Key("en", "KR", "B", "A")));
        Assert.That(new[] { Key("en", "KR", "A"), Key("de", "KR", "A"), Key("en", "NA", "A"), Key("en", "KR", "B"), Key("en", "KR") }, Is.Unique);
    }
}
