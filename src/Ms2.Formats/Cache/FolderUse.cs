using System.Globalization;

namespace Ms2.Formats.Cache;

/// <summary>
/// Which client folders the game was started with, when last, and the hashes of the files their preparation is made of: one text file,
/// a line for each folder. A folder that is still wanted keeps its preparation while its disk is away; one that is no longer wanted
/// (its server was removed) loses it once it was not used for a while, although its files are still there. The folder in use is judged
/// by its files alone (<see cref="Stamps"/>): what was prepared before a patch of them goes at once.
/// </summary>
public sealed class FolderUse
{
    /// <summary>How long after its last use the preparation of a folder nobody wants stays.</summary>
    public static TimeSpan Grace = TimeSpan.FromDays(14);

    sealed record Line(string Folder, DateTime Used, string[] Hashes, int[] Clients);

    readonly string file;
    public FolderUse(string file) => this.file = file;

    static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    static string Plain(string dir)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return dir; }      // a list edited by hand: no folder has this name
    }

    List<Line> Load()
    {
        var lines = new List<Line>();
        if (!File.Exists(file)) return lines;
        foreach (string raw in File.ReadAllLines(file))
        {
            var f = raw.Split('\t');
            if (f.Length < 3 || !DateTime.TryParse(f[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var used)) continue;
            var clients = f.Length > 3 ? f[3].Split(',').Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) ? pid : 0).Where(p => p > 0).ToArray() : Array.Empty<int>();
            lines.Add(new Line(f[0], used, f[2].Split(',', StringSplitOptions.RemoveEmptyEntries), clients));
        }
        return lines;
    }

    void Save(List<Line> lines) => Options.AtomicFile.Write(file, string.Concat(lines.Select(l =>
        $"{l.Folder}\t{l.Used.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}\t{string.Join(",", l.Hashes)}\t{string.Join(",", l.Clients)}\n")));

    /// <summary>The client with this process id runs with this folder now, whose files have these hashes.</summary>
    public void Note(string folder, IEnumerable<string> hashes, DateTime utc, int client = 0)
    {
        folder = Plain(folder);
        if (folder.Any(char.IsControl)) return;     // it would break its line; the folder is judged by its files then
        using var held = Stamps.TryLock(file);
        var lines = Load();
        var clients = lines.Where(l => Paths.Equals(l.Folder, folder)).SelectMany(l => l.Clients.Where(c => Runs(c, l.Used))).Append(client).Where(c => c > 0).Distinct().ToArray();
        lines.RemoveAll(l => Paths.Equals(l.Folder, folder));
        lines.Add(new Line(folder, utc, hashes.ToArray(), clients));
        Save(lines);
    }

    /// <summary>Whether the client that noted a folder at that time still runs. Another process can have its number since.</summary>
    static bool Runs(int client, DateTime noted)
    {
        if (!CacheStore.Running(client)) return false;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(client);
            return p.StartTime.ToUniversalTime() <= noted + TimeSpan.FromMinutes(1);
        }
        catch (ArgumentException) { return false; }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception) { return true; }      // not told: it may be one
    }

    static Func<Line, bool> Stays(IEnumerable<string> wanted, DateTime utc)
    {
        var want = wanted?.Where(w => !string.IsNullOrEmpty(w)).Select(Plain).ToHashSet(Paths);
        return l => want == null || want.Contains(l.Folder) || utc - l.Used < Grace || l.Clients.Any(c => Runs(c, l.Used));
    }

    /// <summary>What stays of the prepared files: that of the files on the disk, and of the other folders.</summary>
    /// <param name="Others">The hashes of the folders not in use that stay, whether or not their disk is there.</param>
    /// <param name="Drop">The hashes whose preparation goes although the files are there.</param>
    public sealed record Kept(IReadOnlySet<string> Files, IReadOnlySet<string> Others, IReadOnlySet<string> Drop)
    {
        /// <summary>Whether what was prepared from the file whose hash begins like this stays.</summary>
        public bool Has(string prefix) => Files.Any(h => h.StartsWith(prefix, StringComparison.Ordinal)) || Others.Any(h => h.StartsWith(prefix, StringComparison.Ordinal));

        /// <summary>Whether a record of these inputs stays ("name=hash" with commas between, the archives' index files). nif.xml is no
        /// client file: a new version of the game brings it to another place, where it was not read yet.</summary>
        public bool HasAll(string inputs)
        {
            var hashes = inputs.Split(',').Where(i => !i.StartsWith("nif=", StringComparison.Ordinal)).Select(i => i[(i.LastIndexOf('=') + 1)..]).ToList();
            return hashes.Any(Others.Contains) || hashes.All(Files.Contains);
        }
    }

    /// <summary>
    /// What stays now. <paramref name="files"/> are the hashes of the files on the disk, <paramref name="loaded"/> those of the folder in
    /// use (<paramref name="folder"/>), which never go. <paramref name="wanted"/> are the folders of the saved servers and the common one; null = they are not known,
    /// and nothing goes.
    /// </summary>
    public Kept Keep(IEnumerable<string> files, string folder, IEnumerable<string> loaded, IEnumerable<string> wanted, DateTime utc)
    {
        var stays = Stays(wanted, utc);
        folder = Plain(folder);
        var (used, others, drop) = (new HashSet<string>(loaded), new HashSet<string>(), new HashSet<string>());
        foreach (var l in Load())
        {
            if (!stays(l)) { drop.UnionWith(l.Hashes); continue; }
            used.UnionWith(l.Hashes);
            if (!Paths.Equals(l.Folder, folder)) others.UnionWith(l.Hashes);
        }
        drop.ExceptWith(used);
        return new(files.Where(h => !drop.Contains(h)).ToHashSet(), others, drop);
    }

    /// <summary>The hashes of the folders on file but this one.</summary>
    public IEnumerable<string> Others(string folder)
    {
        folder = Plain(folder);
        return Load().Where(l => !Paths.Equals(l.Folder, folder)).SelectMany(l => l.Hashes).ToList();
    }

    /// <summary>Whether a folder is on file whose preparation is to go.</summary>
    public bool AnyToGo(IEnumerable<string> wanted, DateTime utc) { var stays = Stays(wanted, utc); return Load().Any(l => !stays(l)); }

    /// <summary>Forgets the folders whose preparation is gone.</summary>
    public void Forget(IEnumerable<string> wanted, DateTime utc)
    {
        var stays = Stays(wanted, utc);
        using var held = Stamps.TryLock(file);
        var lines = Load();
        if (lines.RemoveAll(l => !stays(l)) > 0) Save(lines);
    }
}
