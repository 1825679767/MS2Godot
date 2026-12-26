using Ms2.Formats.Options;
using Ms2.Formats.Pack;

namespace Ms2.Ui.Launch;

/// <summary>What a folder of game files is: the key of a text (<see cref="LaunchText"/>) for what is wrong with it, or null and which
/// game its files are of.</summary>
public readonly record struct FolderAnswer(string Problem, ServerKind Kind);

/// <summary>A folder with the client's game files, for the setup screen and for the servers that have their own.</summary>
public static class GameFolder
{
    /// <summary>The key of a text for what is missing, null when the folder looks like a client's Data folder.</summary>
    public static string Problem(string dir)
    {
        if (string.IsNullOrEmpty(dir)) return LaunchText.FilesNone;
        if (!Directory.Exists(dir)) return LaunchText.FilesGone;
        if (PackSet.ResolveFile(dir, "Xml.m2d") == null) return LaunchText.FilesNoXml;
        var model = PackSet.ResolveDirectory(dir, "Resource/Model");
        return model == null || Directory.GetFiles(model, "*.m2d", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).Length == 0
            ? LaunchText.FilesNoModel : null;
    }

    /// <summary>The folder's check, and which game it is of. It reads the disk, which can be slow or gone: for a worker.</summary>
    public static FolderAnswer Read(string dir)
    {
        try
        {
            if (Problem(dir) is { } wrong) return new(wrong, ServerKind.Unknown);
            using var packs = new PackSet(dir);
            // the version reads as Korean when the pack does not open
            if (!packs.List("Xml").Any()) return new(LaunchText.FilesUnread, ServerKind.Unknown);
            return packs.MissingPart() == null ? new(null, KindOf(packs)) : new(LaunchText.FilesPart, ServerKind.Unknown);
        }
        // whatever a damaged pack makes of its reader, the folder is not usable
        catch (Exception) { return new(LaunchText.FilesUnread, ServerKind.Unknown); }
    }

    public static ServerKind KindOf(PackSet packs) => LobbyFeatures.LocaleOf(packs) switch { "KR" => ServerKind.Korean, "NA" => ServerKind.Global, "CN" => ServerKind.Chinese, _ => ServerKind.Unknown };

    /// <summary>Whether game files are of the version a server runs; true while one of the two is not known. The Chinese files are a twin
    /// of the Korean ones and fit the servers of that version.</summary>
    public static bool Fits(ServerKind server, ServerKind files) =>
        server == ServerKind.Unknown || files == ServerKind.Unknown || server == (files == ServerKind.Chinese ? ServerKind.Korean : files);

    /// <summary>The same folder by its path; the disk is not asked.</summary>
    public static bool Same(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b);
        return string.Equals(Plain(a), Plain(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    static string Plain(string dir)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return dir; }
    }

    const int MostLetters = 24;

    /// <summary>The end of the path, short enough for a row: its last two names, the front cut when they are long.</summary>
    public static string End(string dir)
    {
        var names = (dir ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        string end = string.Join('/', names.TakeLast(2));
        if (end.Length > MostLetters)
        {
            int cut = end.Length - (MostLetters - 1);
            if (char.IsLowSurrogate(end[cut])) cut++;       // no half of a letter
            return "\u2026" + end[cut..].TrimStart('/');
        }
        return names.Length > 2 ? "\u2026/" + end : end;
    }
}
