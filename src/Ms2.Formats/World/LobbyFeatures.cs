using System.Xml.Linq;
using Ms2.Formats.Pack;

namespace Ms2.Ui;

/// <summary>
/// CFeatureManager::IsFeatureEnabled as the KR client runs it: a feature is on when its level in table/feature.xml (the
/// KR attribute, 0 meaning off) is at most the level in table/feature_setting.xml of the START server type. The two server
/// types are kept apart as the client keeps them:
/// <list type="bullet">
/// <item>The start type (<see cref="StartServerType"/>, set once by <see cref="SetStartServerType"/> from the -env argument or
/// the env setting, "Live" otherwise) fixes every feature level for the session: the client's CFeatureManager constructor
/// copies s_strServerType into m_strLocale at startup (featuremanager.cpp:720-725, created after the launch arguments are
/// parsed, ms2.cpp:1756-1757), LoadFeatureSetting takes that row's level into m_nLevel (:756-784) and nothing else writes it.
/// IsFeatureEnabled, IsFeatureEnabledByName and GetLevel (:839, :854, :912) compare against it.</item>
/// <item>The live type name (<see cref="ServerType"/>, <see cref="ServerTypeId"/>, <see cref="IsTestServerType"/>) is what
/// CFeatureManager::SetServerTypeName writes into s_strServerType / s_nServerType (:1116-1122); the server list sets it at login
/// (uiserverlistdialog.cpp:314). It is read live by GetServerTypeName, GetServerType and IsTestServerType and never changes a level.</item>
/// </list>
/// </summary>
public static class LobbyFeatures
{
    static volatile string levelType = "Live";
    static volatile string serverType = "Live";

    /// <summary>The start server type whose feature_setting.xml row gives the levels for the whole session (the client's m_strLocale copy of s_strServerType); "Live" by default.</summary>
    public static string StartServerType => levelType;

    /// <summary>The live server type name (CFeatureManager::GetServerTypeName, s_strServerType): the start type until the server list sets another. Not a level source.</summary>
    public static string ServerType => serverType;

    /// <summary>
    /// The launch-time type: what the client's -env argument (FUN_1414b1f10, unit_1414b1230.cpp:318-319) writes before the feature
    /// manager is created, so it picks the levels (see the class summary) and is also the live name until the server list sets
    /// one. An empty value is ignored. Call it before any level is read.
    /// </summary>
    public static void SetStartServerType(string type)
    {
        if (string.IsNullOrEmpty(type)) return;
        levelType = type;
        SetServerTypeName(type);
    }

    /// <summary>
    /// CFeatureManager::SetServerTypeName (featuremanager.cpp:1116-1122): an empty value is ignored, any other becomes the live
    /// type name and its id (Parse_140219a50 commonenum.cpp:613). It does not refresh the feature manager: the levels stay the
    /// start type's (<see cref="SetStartServerType"/>).
    /// </summary>
    public static void SetServerTypeName(string type)
    {
        if (string.IsNullOrEmpty(type)) return;
        serverType = type;
        serverTypeId = ParseServerType(type);
    }

    static volatile int serverTypeId;

    /// <summary>Parse_140219a50 (commonenum.cpp:613-621): the server type name, case aside, as an id: dev 1, devstage 2, qa 3, stage 4, live 5, anything else (or empty) 0.</summary>
    public static int ParseServerType(string name)
    {
        if (string.IsNullOrEmpty(name)) return 0;
        return name.ToLowerInvariant() switch { "dev" => 1, "devstage" => 2, "qa" => 3, "stage" => 4, "live" => 5, _ => 0 };
    }

    /// <summary>
    /// CFeatureManager::GetServerType (featuremanager.cpp:1125): the live type name's id (s_nServerType, 0 until a name is set).
    /// Read by the KR platform's vfunc_1 (== 4, clientplatformnexonkorea.cpp:383);
    /// STILL-OPEN: not wired (see CharacterListController.ServerListEnabled).
    /// </summary>
    public static int ServerTypeId => serverTypeId;

    /// <summary>CFeatureManager::IsTestServerType (featuremanager.cpp:1131-1133): the live type name's id is 1, 2 or 3 (dev, devstage, qa). Its reader is the character list's server button (uicharacterlistdialog.cpp:723).</summary>
    public static bool IsTestServerType => ServerTypeId is 1 or 2 or 3;

    /// <summary>
    /// The value of the client's <c>-env:&lt;type&gt;</c> argument, or null. FUN_1414b13f0 (unit_1414b1230.cpp:153-166) splits an
    /// argument that starts with '-' at ':' (FUN_14028c3e0 commonutil.cpp:352, CString::Tokenize: empty parts skipped) and keeps
    /// the first two parts as name and value when both are there; a later one of the same name replaces it (g_args.SetAt). The
    /// name "-env" is matched as written. FUN_1414b1f10 (unit_1414b1230.cpp:318-319) hands the value to SetServerTypeName.
    /// </summary>
    public static string EnvArg(IEnumerable<string> args)
    {
        string value = null;
        foreach (var a in args ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrEmpty(a) || a[0] != '-') continue;
            var parts = a.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0] == "-env") value = parts[1];
        }
        return value;
    }

    /// <summary>The levels a pack set's client reads (each client folder its own: a loose feature.xml in one is not the other's).</summary>
    sealed class Levels
    {
        /// <summary>The start type these levels were read for.</summary>
        public string Type;
        public int Server;
        /// <summary>The locale this data is the client's: "KR" or "NA" (see <see cref="LocaleOf"/>).</summary>
        public string Locale = "KR";
        public readonly Dictionary<string, int> Names = new();
        /// <summary>Every feature name in table/feature.xml, including the ones its level leaves off (LoadFeature skips those).</summary>
        public readonly HashSet<string> All = new(StringComparer.Ordinal);
        /// <summary>The hash of <see cref="LobbyFeatures.Stamp"/>, made at its first use: the levels do not change once read, and
        /// every cached table asks for it.</summary>
        public string Stamp;
    }

    static readonly PackCache<Levels> sets = new();

    /// <summary>
    /// The locale the client runs as (CFeatureManager::GetLocaleName, read by IsElementAvailable commonutil.cpp:1047,
    /// SelectFeatureElement FUN_14036dfa0, LoadFeature featuremanager.cpp:804-806, the locale folder of GetLocalePath
    /// filesystem.cpp:928 and CreateClientPlatform ms2clientplatform.cpp:29). The KMS exe's is "KR". The data tells which
    /// client it belongs to: the region folder <see cref="TablePath"/> finds in the pack (table/kr/ is KR, table/na/ is NA), so
    /// one value serves the feature levels, the element locales and the table folders alike.
    /// STILL-OPEN: the GMS2 build's own GetLocaleName constant (its exe is packed); "NA" is what its data (feature_setting.xml,
    /// feature.xml, item environments, table/na/) is written for.
    /// </summary>
    public static string LocaleOf(PackSet packs) => packs == null ? "KR" : Load(packs).Locale;

    /// <summary>The service region of the data (the client's DAT_143ab0248, set by its "-locale" argument (read at unit_1414b1230.cpp:320-321, FUN_1414b1f10) through
    /// SetRegionByCode localepath.cpp:293-301; GetRegionCode: 0 KR, 2 NA): the data's locale, so the KMS2 data is 0 and the
    /// GMS2 data 2.</summary>
    public static int RegionOf(PackSet packs) => Ms2.Formats.Options.GameOptionLocale.RegionId(LocaleOf(packs));

    /// <summary>The one line to log at login when the data and the server are not the same client's (GMS2 data is locale NA, KMS data KR), else null (null too when the data is unknown: <paramref name="dataLocale"/> null or empty). A warning only: the login goes on.</summary>
    public static string MismatchWarning(bool serverIsGms2, string dataLocale)
    {
        if (string.IsNullOrEmpty(dataLocale)) return null;
        bool dataIsGms2 = string.Equals(dataLocale, "NA", StringComparison.OrdinalIgnoreCase);
        if (serverIsGms2 == dataIsGms2) return null;
        return serverIsGms2 ? "data and server do not match: use GMS2 data for a GMS2 server (this data is " + dataLocale + ")"
            : "data and server do not match: use KMS data for a KMS server (this data is " + dataLocale + ")";
    }

    /// <summary>CFeatureManager::IsLocaleInList: empty, or a comma list holding the client's locale.</summary>
    public static bool IsLocaleInList(PackSet packs, string list) => string.IsNullOrEmpty(list)
        || list.Split(',').Any(l => string.Equals(l.Trim(), LocaleOf(packs), StringComparison.OrdinalIgnoreCase));

    /// <summary>The level of a feature name (m_nameLevels); 0 for an unknown name, as the client's failed Lookup leaves it.</summary>
    public static int LevelOf(PackSet packs, string feature)
    {
        return feature != null && Load(packs).Names.TryGetValue(feature, out int level) ? level : 0;
    }

    /// <summary>IsFeatureEnabledByName: an empty name is on, an unknown name is off.</summary>
    public static bool IsEnabledByName(PackSet packs, string feature) => string.IsNullOrEmpty(feature) || IsEnabled(packs, feature);

    public static bool IsEnabled(PackSet packs, string feature)
    {
        var l = Load(packs);
        return l.Names.TryGetValue(feature, out int level) && level <= l.Server;
    }

    /// <summary>
    /// The names of table/feature.xml that are on in this client (CFeatureManager::IsFeatureEnabledByName,
    /// featuremanager.cpp:832: a non-zero level at most the start type's). Any name absent from this set is off.
    /// </summary>
    public static HashSet<string> Enabled(PackSet packs)
    {
        var l = Load(packs);
        var on = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, level) in l.Names)
            if (level <= l.Server) on.Add(name);
        return on;
    }

    /// <summary>
    /// The names of table/feature.xml that are off in this client (a level above the start type's, or none at all): the set the
    /// client's IsFeatureEnabledByName answers no for. A name absent from the table is off to the client too but cannot be
    /// listed here (it is not in the data); callers with a name of their own pass it to <see cref="IsEnabled"/> or
    /// <see cref="Enabled"/>.
    /// </summary>
    public static HashSet<string> Disabled(PackSet packs)
    {
        var l = Load(packs);
        var off = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in l.All)
            if (!l.Names.TryGetValue(name, out int level) || level > l.Server) off.Add(name);
        return off;
    }

    /// <summary>The levels as read (the start type's, then each feature's), hashed: part of a cache key of the tables whose
    /// rows are picked by feature (a loose feature.xml changes it).</summary>
    public static string Stamp(PackSet packs)
    {
        var l = Load(packs);
        return l.Stamp ??= StampOf(l);
    }

    static string StampOf(Levels l)
    {
        var text = l.Server + ";" + string.Join(";", l.Names.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value));
        return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
    }

    static Levels Load(PackSet packs)
    {
        var l = sets.GetValue(packs, Read);
        if (ReferenceEquals(l.Type, levelType)) return l;
        l = Read(packs);
        sets.AddOrUpdate(packs, l);
        return l;
    }

    static Levels Read(PackSet packs)
    {
        var levels = new Levels { Type = levelType, Locale = TablePath.Region(e => Loose(packs.DataDir, "Xml/" + e) != null || HasPacked(packs, e)).ToUpperInvariant() };
        string Locale = levels.Locale;
        // the first row whose type is the start type's, case aside (CFeatureManager::LoadFeatureSetting, featuremanager.cpp:777-781);
        // no such row leaves the level 0
        foreach (var s in Xml(packs, "table/feature_setting.xml", Locale)?.Root.Elements("setting") ?? Enumerable.Empty<XElement>())
            if (string.Equals((string)s.Attribute("type"), levels.Type, StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse((string)s.Attribute(Locale), out int l)) levels.Server = l;
                break;
            }
        foreach (var f in Xml(packs, "table/feature.xml", Locale)?.Root.Elements("feature") ?? Enumerable.Empty<XElement>())
            // a level of 0 (or no KR attribute) is skipped, so the feature stays off (CFeatureManager::LoadFeature, featuremanager.cpp:804-806)
            if ((string)f.Attribute("name") is { } name)
            {
                levels.All.Add(name);
                if (int.TryParse((string)f.Attribute(Locale), out int l) && l != 0) levels.Names[name] = l;
            }
        return levels;
    }

    /// <summary>
    /// CFileSystem::LoadXmlFile (filesystem.cpp:393) and CPackFile::Read (ms2filestring.cpp:350-361): a loose file under the
    /// data folder is read first (the client always reads loose files, FUN_14039bf70 returns true), then its loose locale copy
    /// (GetLocalePath: "kr/" before the file name, filesystem.cpp:928), then the packed locale copy, and finally the packed
    /// entry. A client folder with Data/Xml/Table/feature.xml next to Xml.m2d runs with that file's levels.
    /// STILL-OPEN: the other tables (assets.Table, GameTables) read the pack alone.
    /// </summary>
    static XDocument Xml(PackSet packs, string entry, string locale)
    {
        var text = ResolveXml(entry, locale, p => Loose(packs.DataDir, "Xml/" + p),
                              p => HasPacked(packs, p) ? Ms2.Formats.Text.PackXml.Text(packs.Read("Xml", p)) : null);
        return text == null ? null : XDocument.Parse(text.TrimStart('\ufeff'));
    }

    internal static string ResolveXml(string entry, string locale, Func<string, string> loose, Func<string, string> packed)
    {
        var localeEntry = LocalePath(entry, locale);
        return loose(entry) ?? loose(localeEntry) ?? packed(localeEntry) ?? packed(entry);
    }

    static bool HasPacked(PackSet packs, string entry)
    {
        try { return packs.Exists("Xml", entry); }
        catch (FileNotFoundException) { return false; }
    }

    static string LocalePath(string entry, string locale)
    {
        int slash = entry.LastIndexOf('/');
        return entry[..(slash + 1)] + locale.ToLowerInvariant() + "/" + entry[(slash + 1)..];
    }

    /// <summary>A loose file's text by a path under <paramref name="dir"/>, its segments matched without case (Windows paths); null when absent.</summary>
    static string Loose(string dir, string path)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
        var cur = dir;
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            bool last = i == parts.Length - 1;
            var hit = (last ? Directory.EnumerateFiles(cur) : Directory.EnumerateDirectories(cur))
                .FirstOrDefault(e => string.Equals(Path.GetFileName(e), parts[i], StringComparison.OrdinalIgnoreCase));
            if (hit == null) return null;
            cur = hit;
        }
        return File.ReadAllText(cur);
    }
}
