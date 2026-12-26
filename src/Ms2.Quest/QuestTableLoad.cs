using Ms2.Formats.Pack;

namespace Ms2.Quest;

public sealed partial class QuestTable
{
    /// <summary>A name for an enabled-feature load: the string languages in order, the locale and a hash of the features turned on.</summary>
    public static string LoadKey(string[] languages, string locale, IEnumerable<string> featuresOn)
    {
        var joined = string.Join(",", featuresOn.OrderBy(f => f, StringComparer.Ordinal));
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(joined))).ToLowerInvariant();
        return $"{string.Join(",", languages)}|{locale}|on:{hash}";
    }

    /// <summary>
    /// <see cref="Load(PackSet, string[], string, Func{string, bool})"/> with only the features named in
    /// <paramref name="featuresOn"/> on (CFeatureManager::IsFeatureEnabledByName, featuremanager.cpp:832: any name absent
    /// from table/feature.xml is off).
    /// </summary>
    public static QuestTable LoadEnabled(PackSet packs, string[] languages, string locale, IReadOnlyCollection<string> featuresOn) =>
        Load(packs, languages, locale, FeatureIn(featuresOn));

    // its own method, so the closure holds the enabled feature set only (IsFeatureEnabledByName: empty is on, unknown is off)
    internal static Func<string, bool> FeatureIn(IReadOnlyCollection<string> featuresOn) => f => string.IsNullOrEmpty(f) || featuresOn.Contains(f);
}
