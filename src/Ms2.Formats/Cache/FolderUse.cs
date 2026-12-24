using System.Globalization;

namespace Ms2.Formats.Cache;

/// <summary>
/// Which client folders the game was started with, when last, and the hashes of the files their preparation is made of: one text file,
/// a line for each folder. A folder that is still wanted keeps its preparation while its disk is away; one that is no longer wanted
/// (its server was removed) loses it once it was not used for a while, although its files are still there.
/// </summary>
public sealed class FolderUse
{
    /// <summary>How long after its last use the preparation of a folder nobody wants stays.</summary>
    public static TimeSpan Grace = TimeSpan.FromDays(14);

    sealed record Line(string Folder, DateTime Used, string[] Hashes);

    readonly string file;
    public FolderUse(string file) => this.file = file;

    static string Plain(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));

    List<Line> Load()
    {
        var lines = new List<Line>();
        if (!File.Exists(file)) return lines;
        foreach (string raw in File.ReadAllLines(file))
        {
            var f = raw.Split('\t');
            if (f.Length == 3 && DateTime.TryParse(f[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var used))
                lines.Add(new Line(f[0], used, f[2].Split(',', StringSplitOptions.RemoveEmptyEntries)));
        }
        return lines;
    }

    void Save(List<Line> lines) => Options.AtomicFile.Write(file, string.Concat(lines.Select(l =>
        $"{l.Folder}\t{l.Used.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}\t{string.Join(",", l.Hashes)}\n")));

    /// <summary>The game runs with this folder now, whose files have these hashes.</summary>
    public void Note(string folder, IEnumerable<string> hashes, DateTime utc)
    {
        folder = Plain(folder);
        var lines = Load();
        lines.RemoveAll(l => l.Folder == folder);
        lines.Add(new Line(folder, utc, hashes.ToArray()));
        Save(lines);
    }

    /// <summary>
    /// The hashes whose preparation stays whatever is on the disk, and those whose preparation goes. <paramref name="wanted"/> are the
    /// folders of the saved servers and the common one; null = they are not known, and nothing goes.
    /// </summary>
    public (HashSet<string> Keep, HashSet<string> Drop) Sort(IEnumerable<string> wanted, DateTime utc)
    {
        var want = wanted?.Where(w => !string.IsNullOrEmpty(w)).Select(Plain).ToHashSet();
        var (keep, drop) = (new HashSet<string>(), new HashSet<string>());
        foreach (var l in Load()) (want == null || want.Contains(l.Folder) || utc - l.Used < Grace ? keep : drop).UnionWith(l.Hashes);
        drop.ExceptWith(keep);
        return (keep, drop);
    }

    /// <summary>Forgets the folders all of whose hashes are gone.</summary>
    public void Forget(IReadOnlySet<string> dropped)
    {
        var lines = Load();
        if (lines.RemoveAll(l => l.Hashes.All(dropped.Contains)) > 0) Save(lines);
    }
}
