using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Quest.Tests;

/// <summary>A quest table read back from its cache file is the parsed one: every field, and the functions wired over them.</summary>
[DataFixture]
public class QuestCacheTests
{
    [Test]
    [GameData]
    public void CachedTableEqualsTheParsedOne()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var languages = new GameStrings(packs, "en").Languages;
        var off = new HashSet<string> { "LapentaFrontierQuest" };
        var dir = Path.Combine(Path.GetTempPath(), "ms2-questcache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            var parsed = QuestTable.Load(packs, languages, "KR", off, null, out _);     // the same load, without the cache
            Assert.That(QuestTable.BuildCache(packs, languages, "KR", off, store), Is.True);
            var cached = QuestTable.Load(packs, languages, "KR", off, store, out var outcome);
            Assert.That(outcome.Source, Is.EqualTo("cache"));
            Assert.That(Snapshot.Diff(parsed, cached), Is.Null);
            Assert.That(cached.Quests.Count(), Is.EqualTo(parsed.Quests.Count()).And.GreaterThan(1000));
            foreach (var q in parsed.Quests.Take(500))
                Assert.That(cached.QuestName(q.Id), Is.EqualTo(parsed.QuestName(q.Id)), $"quest {q.Id}");
            Assert.That(cached.Available("KR", "LapentaFrontierQuest"), Is.False);
            Assert.That(cached.Available("KR", "SomethingElse"), Is.EqualTo(parsed.Available("KR", "SomethingElse")));
            Assert.That(cached.Common("s_quest_ui_accept"), Is.EqualTo(parsed.Common("s_quest_ui_accept")));
            Assert.That(QuestTable.BuildCache(packs, languages, "KR", off, store), Is.False, "built once");
            // another language is another file, not this one read
            QuestTable.Load(packs, new GameStrings(packs, "kr").Languages, "KR", off, store, out var other);
            Assert.That(other.Source, Is.EqualTo("parse"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    /// <summary>
    /// The connected server's numbers (the server extension BalanceTables) are the session's: a table parsed while a server
    /// sent some writes the same file as without, and a table read from the file gives them as a parsed one does.
    /// </summary>
    [Test]
    [GameData]
    public void ACachedTableFollowsTheConnectedServersNumbers()
    {
        var packs = new PackSet(DataSets.Dir());
        var languages = new GameStrings(packs, "en").Languages;
        var locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var on = Ms2.Ui.LobbyFeatures.Enabled(packs);
        var set = new Ms2Godot.Tests.BalanceBytes().Row(BalanceSection.NextExp, 2, 777)
            .Row(BalanceSection.Factor, QuestRewards.MultiQuestRewardMeso * 1000 + 4, BitConverter.SingleToInt32Bits(0.25f)).Set();
        var overlay = BalanceOverlay.Of(packs);
        var dir = Path.Combine(Path.GetTempPath(), "ms2-questcache-bal-" + Guid.NewGuid().ToString("N"));
        (long, float) Numbers(QuestTable t) => (t.Rewards.GetNextExp(2), t.Rewards.GetMultiControlFactor(QuestRewards.MultiQuestRewardMeso, 4));
        try
        {
            var parsed = QuestTable.LoadEnabled(packs, languages, locale, on, null, out _);
            var own = Numbers(parsed);
            Assert.That(own.Item1, Is.Not.EqualTo(777));
            Assert.That(own.Item2, Is.Not.EqualTo(0.25f));
            var store = new CacheStore(dir);
            overlay.Set(set);
            Assert.That(QuestTable.BuildCacheEnabled(packs, languages, locale, on, store), Is.True);
            var cached = QuestTable.LoadEnabled(packs, languages, locale, on, store, out var outcome);
            Assert.That(outcome.Source, Is.EqualTo("cache"));
            Assert.That(Numbers(cached), Is.EqualTo((777L, 0.25f)));
            Assert.That(Numbers(parsed), Is.EqualTo((777L, 0.25f)));
            overlay.Clear();
            Assert.That(Numbers(cached), Is.EqualTo(own), "the file holds the client's own numbers");
            Assert.That(Snapshot.Diff(parsed, cached), Is.Null);
            // read without a pack set: the table's own numbers
            Assert.That(Numbers(QuestTable.FromSnapshot(Snapshot.Write(parsed), _ => true)), Is.EqualTo(own));
        }
        finally
        {
            overlay.Clear();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>The field meta table, its map graph and the field missions read back from their files are the parsed ones.</summary>
    [Test]
    [GameData]
    public void CachedFieldTablesEqualTheParsedOnes()
    {
        var data = DataSets.Dir();
        var parsedPacks = new PackSet(data);
        var languages = new GameStrings(parsedPacks, "en").Languages;
        var off = new HashSet<string> { "LapentaFrontierQuest" };
        var dir = Path.Combine(Path.GetTempPath(), "ms2-fieldcache-" + Guid.NewGuid().ToString("N"));
        var cachedPacks = new PackSet(data);
        var store = new CacheStore(dir);
        var outcomes = new List<CacheStore.Outcome>();
        var (of, logged) = (CacheStore.Of, CacheStore.Logged);
        try
        {
            // the parse: no store for this pack set
            var (meta, graph) = QuestMapGraph.Shared(parsedPacks);
            var words = new ReservedWords();
            var missions = FieldMissions.Load(parsedPacks, languages, "KR", off, words);

            Assert.That(QuestMapGraph.BuildCache(cachedPacks, store), Is.EqualTo(new[] { "fieldmeta", "questmap" }));
            Assert.That(FieldMissions.BuildCache(cachedPacks, languages, "KR", off, store), Is.True);
            Assert.That(QuestMapGraph.BuildCache(cachedPacks, store), Is.Empty, "built once");
            CacheStore.Of = p => ReferenceEquals(p, cachedPacks) ? store : null;
            CacheStore.Logged = outcomes.Add;
            var (cmeta, cgraph) = QuestMapGraph.Shared(cachedPacks);
            var cmissions = FieldMissions.Load(cachedPacks, languages, "KR", off, words);
            Assert.That(outcomes.Select(o => (o.Piece, o.Source)), Is.EqualTo(new[] { ("fieldmeta", "cache"), ("questmap", "cache"), ("missions", "cache") }));

            Assert.That(Snapshot.Diff(meta, cmeta), Is.Null);
            Assert.That(Snapshot.Diff(graph, cgraph), Is.Null);
            Assert.That(Snapshot.Diff(missions, cmissions), Is.Null);
            Assert.That(cgraph.Count, Is.EqualTo(graph.Count).And.GreaterThan(100));
            var fields = meta.PortalFields.Take(40).ToList();
            foreach (var a in fields)
                foreach (var b in fields)
                    Assert.That(cgraph.FindMapPath(a, b), Is.EqualTo(graph.FindMapPath(a, b)), $"path {a} -> {b}");
            foreach (var f in meta.ParentFields.Keys.Take(300).Concat(meta.PortalFields.Take(300)))
                Assert.That(cmissions.Goals(f), Is.EqualTo(missions.Goals(f)), $"field {f}");
        }
        finally
        {
            (CacheStore.Of, CacheStore.Logged) = (of, logged);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Whitelist feature filtering (CFeatureManager::IsFeatureEnabledByName, featuremanager.cpp:832): any feature name
    /// absent from table/feature.xml (or above the Live server level) is off. Loading with LobbyFeatures.Enabled matches
    /// LobbyFeatures.IsEnabledByName on every quest, excludes unknown features (such as QuestCN on data that omits it and
    /// unconfigured event tags), and keeps the level-up guide list free of the CN-only Lv. 5 quest 70000015.
    /// </summary>
    [Test]
    [GameData]
    public void EnabledFeatureWhitelistMatchesClientFeatureCheck()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var languages = new GameStrings(packs, "en").Languages;
        var locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var on = Ms2.Ui.LobbyFeatures.Enabled(packs);
        var dir = Path.Combine(Path.GetTempPath(), "ms2-questcache-on-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            var byClient = QuestTable.Load(packs, languages, locale, f => Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, f));
            var parsed = QuestTable.LoadEnabled(packs, languages, locale, on, null, out _);
            Assert.That(parsed.Quests.Select(q => q.Id), Is.EqualTo(byClient.Quests.Select(q => q.Id)));
            Assert.That(QuestTable.BuildCacheEnabled(packs, languages, locale, on, store), Is.True);
            var cached = QuestTable.LoadEnabled(packs, languages, locale, on, store, out var outcome);
            Assert.That(outcome.Source, Is.EqualTo("cache"));
            Assert.That(Snapshot.Diff(parsed, cached), Is.Null);
            Assert.That(cached.Available(locale, ""), Is.True);
            Assert.That(cached.Available(locale, "QuestCN"), Is.EqualTo(locale == "CN"));
            Assert.That(cached.Available(locale, "UnknownFeatureNotInTable"), Is.False);
            Assert.That(cached.Quest(70000015) != null, Is.EqualTo(locale == "CN"), "the CN-only Lv. 5 quest loads under the CN features alone");
            var guide = cached.CollectType3QuestsByGuideType(1);
            Assert.That(guide.Count, Is.EqualTo(locale == "CN" ? 24 : 23));
            Assert.That(guide.Min(q => q.Conditions[0].Target.FirstValue), Is.EqualTo(locale == "CN" ? 5 : 10));
            // empty enabled set must never turn unknown features on (unlike an empty blacklist)
            var empty = QuestTable.LoadEnabled(packs, languages, locale, Array.Empty<string>(), null, out _);
            Assert.That(empty.Quest(70000015), Is.Null);
            Assert.That(empty.Available(locale, "QuestCN"), Is.False);
            Assert.That(empty.Available(locale, "event"), Is.False);
            // FieldMissions whitelist build & cache round-trip matches client feature check
            var missionsByClient = FieldMissions.Load(packs, languages, locale, f => Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, f), byClient.Words);
            Assert.That(FieldMissions.BuildCacheEnabled(packs, languages, locale, on, store), Is.True);
            var (of, logged) = (CacheStore.Of, CacheStore.Logged);
            try
            {
                CacheStore.Of = p => ReferenceEquals(p, packs) ? store : null;
                CacheStore.Logged = null;
                var missionsCached = FieldMissions.LoadEnabled(packs, languages, locale, on, cached.Words);
                Assert.That(missionsCached.QuestCount, Is.EqualTo(missionsByClient.QuestCount));
            }
            finally { (CacheStore.Of, CacheStore.Logged) = (of, logged); }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    /// <summary>
    /// CacheConfigEnabled hashes the enabled feature list so the full CacheStore.Key stays well below CacheFile.KeyOf's
    /// 4096-byte header cap; writing a second language's quest and mission caches must keep the first language's files.
    /// </summary>
    [Test]
    [GameData]
    public void EnabledCacheKeysFitHeaderCapAndPreserveSiblingLanguages()
    {
        var data = DataSets.Dir();
        var packs = new PackSet(data);
        var locale = Ms2.Ui.LobbyFeatures.LocaleOf(packs);
        var on = Ms2.Ui.LobbyFeatures.Enabled(packs);
        var langsA = new GameStrings(packs, "en").Languages;
        var langsB = new[] { "kr" };
        var dir = Path.Combine(Path.GetTempPath(), "ms2-questcache-keylen-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CacheStore(dir);
            Assert.That(QuestTable.BuildCacheEnabled(packs, langsA, locale, on, store), Is.True);
            Assert.That(FieldMissions.BuildCacheEnabled(packs, langsA, locale, on, store), Is.True);

            var cfgA = QuestTable.CacheConfigEnabled(langsA, locale, on);
            var questsKeyA = CacheStore.Key("quests", cfgA, QuestTable.CacheBuild);
            var missionsKeyA = CacheStore.Key("missions", cfgA, QuestTable.CacheBuild);
            Assert.That(System.Text.Encoding.UTF8.GetByteCount(questsKeyA), Is.LessThanOrEqualTo(4096));
            Assert.That(CacheFile.KeyOf(store.PathOf("quests", questsKeyA)), Is.EqualTo(questsKeyA));
            Assert.That(CacheFile.KeyOf(store.PathOf("missions", missionsKeyA)), Is.EqualTo(missionsKeyA));

            // Writing a second language's cache in the same store must preserve the first language's same-build files
            Assert.That(QuestTable.BuildCacheEnabled(packs, langsB, locale, on, store), Is.True);
            Assert.That(FieldMissions.BuildCacheEnabled(packs, langsB, locale, on, store), Is.True);
            Assert.That(store.Has("quests", questsKeyA), Is.True, "sibling-language quests cache must stay");
            Assert.That(store.Has("missions", missionsKeyA), Is.True, "sibling-language missions cache must stay");

            QuestTable.LoadEnabled(packs, langsA, locale, on, store, out var hitA);
            Assert.That(hitA.Source, Is.EqualTo("cache"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
