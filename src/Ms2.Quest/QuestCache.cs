using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2.Quest;

public sealed partial class QuestTable
{
    /// <summary>The cache configuration of a load: the string languages in order, the locale, the features turned off.</summary>
    public static string CacheConfig(string[] languages, string locale, IEnumerable<string> featuresOff) =>
        $"{string.Join(",", languages)}|{locale}|{string.Join(",", featuresOff.OrderBy(f => f, StringComparer.Ordinal))}";

    /// <summary>
    /// The cache configuration of an enabled-feature load: the string languages in order, the locale, and a hash of the
    /// features turned on (the whitelist CFeatureManager::IsFeatureEnabledByName uses, featuremanager.cpp:832). Hashing keeps
    /// the key well under CacheFile.KeyOf's 4096-byte header limit so sibling-language caches are preserved on write.
    /// </summary>
    public static string CacheConfigEnabled(string[] languages, string locale, IEnumerable<string> featuresOn)
    {
        var joined = string.Join(",", featuresOn.OrderBy(f => f, StringComparer.Ordinal));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
        return $"{string.Join(",", languages)}|{locale}|on:{hash}";
    }

    public static string CacheBuild => CacheStore.Build(typeof(QuestTable).Assembly);

    /// <summary>
    /// <see cref="Load(PackSet, string[], string, Func{string, bool})"/> with the features named in
    /// <paramref name="featuresOff"/> off, from the install's cache when it holds this load (else parsed, and cached).
    /// </summary>
    public static QuestTable Load(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOff,
                                  CacheStore cache, out CacheStore.Outcome outcome)
    {
        var featureOn = FeatureOn(featuresOff);
        if (cache == null) { outcome = null; return Load(packs, languages, locale, featureOn); }
        return cache.Get("quests", CacheConfig(languages, locale, featuresOff), CacheBuild,
                         () => Load(packs, languages, locale, featureOn), t => t.Wire(featureOn, BalanceOverlay.Of(packs)), out outcome);
    }

    /// <summary>
    /// <see cref="Load(PackSet, string[], string, Func{string, bool})"/> with only the features named in
    /// <paramref name="featuresOn"/> on (CFeatureManager::IsFeatureEnabledByName, featuremanager.cpp:832: any name absent
    /// from table/feature.xml is off), from the install's cache when it holds this load (else parsed, and cached).
    /// </summary>
    public static QuestTable LoadEnabled(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOn,
                                         CacheStore cache, out CacheStore.Outcome outcome)
    {
        var featureOn = FeatureIn(featuresOn);
        if (cache == null) { outcome = null; return Load(packs, languages, locale, featureOn); }
        return cache.Get("quests", CacheConfigEnabled(languages, locale, featuresOn), CacheBuild,
                         () => Load(packs, languages, locale, featureOn), t => t.Wire(featureOn, BalanceOverlay.Of(packs)), out outcome);
    }

    /// <summary>Writes the cache file of this load when it is missing (the setup step).</summary>
    public static bool BuildCache(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOff, CacheStore cache) =>
        cache.Ensure("quests", CacheConfig(languages, locale, featuresOff), CacheBuild,
                     () => Load(packs, languages, locale, FeatureOn(featuresOff)));

    /// <summary>Writes the cache file of an enabled-feature load when it is missing (the setup step).</summary>
    public static bool BuildCacheEnabled(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOn, CacheStore cache) =>
        cache.Ensure("quests", CacheConfigEnabled(languages, locale, featuresOn), CacheBuild,
                     () => Load(packs, languages, locale, FeatureIn(featuresOn)));

    // its own method, so the closure holds the feature set only (not the load's other arguments)
    internal static Func<string, bool> FeatureOn(IReadOnlyCollection<string> featuresOff) => f => !featuresOff.Contains(f);

    // its own method, so the closure holds the enabled feature set only (IsFeatureEnabledByName: empty is on, unknown is off)
    internal static Func<string, bool> FeatureIn(IReadOnlyCollection<string> featuresOn) => f => string.IsNullOrEmpty(f) || featuresOn.Contains(f);

    /// <summary>A table read back from <see cref="Snapshot"/> bytes, wired as a parsed one.</summary>
    public static QuestTable FromSnapshot(ReadOnlyMemory<byte> body, Func<string, bool> featureOn, BalanceOverlay balance = null)
    {
        var t = Snapshot.Read<QuestTable>(body);
        t.Wire(featureOn, balance);
        return t;
    }
}
