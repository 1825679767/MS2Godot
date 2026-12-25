namespace Ms2.Formats.Pack;

/// <summary>
/// GetXmlPath("Table", file) as the client opens it: the file system's read-only open tries the locale folder in front of
/// the file name first (CFileSystem::GetLocalePath, filesystem.cpp:928: dirname + g_strLocaleDir + filename), then the
/// plain path (ms2memfile.cpp:392). g_strLocaleDir is a build constant: "kr/" in the KMS exe
/// (meratmarketbasketinfo.cpp:211); the GMS2 data keeps its tables in table/na/. The exe of the GMS2 build is packed, so
/// the region folder is taken from the data: the first folder of <see cref="RegionFolders"/> that holds the file.
/// </summary>
public static class TablePath
{
    /// <summary>The region folders the data uses, in the order they are tried.</summary>
    public static readonly string[] RegionFolders = { "kr", "na", "cn" };

    /// <summary>The region folder the data is the client's own: the first of <see cref="RegionFolders"/> whose table/&lt;r&gt;/multicontrol.xml the pack holds, "kr" when none (plain tables only). Only multicontrol.xml decides: a pack without it is read as KR.</summary>
    public static string Region(Func<string, bool> exists)
    {
        foreach (var r in RegionFolders) if (exists("table/" + r + "/multicontrol.xml")) return r;
        return RegionFolders[0];
    }

    /// <summary>Entry names to try for a table file, locale folder first, the plain path last (lower case, as the packs hold them).</summary>
    public static IEnumerable<string> Candidates(string file)
    {
        file = file.Replace('\\', '/').ToLowerInvariant();
        foreach (var r in RegionFolders) yield return "table/" + r + "/" + file;
        yield return "table/" + file;
    }

    /// <summary>The first existing entry of <see cref="Candidates"/>, null when none exists.</summary>
    public static string Resolve(Func<string, bool> exists, string file)
    {
        foreach (var c in Candidates(file)) if (exists(c)) return c;
        return null;
    }

    /// <summary>The table's entry in the Xml archive, null when the data has none.</summary>
    public static string Resolve(PackSet packs, string file) => Resolve(e => packs.Exists("Xml", e), file);

    /// <summary>CPackFile::GetLocalePath (@0x1406b2660, ms2filestring.cpp:605) for a file that is not a string file: the
    /// locale folder put in front of the file name ("storybook/39000001/01.png" -> "storybook/39000001/na/01.png").</summary>
    public static string LocaleEntry(string entry, string region)
    {
        entry = entry.Replace('\\', '/');
        int slash = entry.LastIndexOf('/');
        return entry[..(slash + 1)] + region + "/" + entry[(slash + 1)..];
    }

    /// <summary>CPackFile::Read (@0x1406b0e20, ms2filestring.cpp:350) of a file that is not a string file: in the NA locale
    /// mode (g_nLocaleMode 2, which FUN_1406509e0 localepath.cpp:601 sets with the "na/" folder) first the mode entry, the
    /// locale folder and the string folder <paramref name="language"/> in front of the file name
    /// ("etc/statpoint.png" -> "etc/na/en/statpoint.png"); then the locale entry (<see cref="LocaleEntry"/>), then the entry
    /// as given; null when the archive holds none of them.</summary>
    public static string ResolveEntry(Func<string, bool> exists, string entry, string region, string language = null)
    {
        if (string.IsNullOrEmpty(entry)) return null;
        if (region == "na" && !string.IsNullOrEmpty(language))
        {
            string mode = LocaleEntry(entry, region + "/" + language.ToLowerInvariant());
            if (exists(mode)) return mode;
        }
        string local = LocaleEntry(entry, region);
        if (exists(local)) return local;
        return exists(entry) ? entry : null;
    }

    /// <summary>
    /// A Resource/Image read of the port (UiAssets.ImageFileUncached): <see cref="ResolveEntry"/>, else the first entry of the
    /// archive with the same file name (<paramref name="byFileName"/> of the entry, the port's rescue for a path the data
    /// keeps in another folder). Story book pages get no rescue: CPackFile::Read finds nothing for a page the data lacks and
    /// the viewer shows no image, while their numbered names ("01.png") are in many folders, so a match by name would be
    /// another picture.
    /// </summary>
    public static string ImageEntry(Func<string, bool> exists, Func<string, string> byFileName, string entry, string region, string language)
    {
        if (string.IsNullOrEmpty(entry)) return null;
        var name = ResolveEntry(exists, entry, region, language);
        if (name != null || entry.Replace('\\', '/').StartsWith("storybook/", StringComparison.OrdinalIgnoreCase)) return name;
        return byFileName(entry);
    }
}
