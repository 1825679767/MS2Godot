using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Ms2.Formats.Cache;

/// <summary>
/// The cache files of one client data folder (one Xml.m2d): one file per piece and configuration, named by a hash of its
/// key. A key is the piece, its configuration (language, locale, features) and the build of the code that makes and reads
/// it (the module version ids of its assemblies), so a changed parser or table class reads as a missing file. A missing,
/// stale or damaged file is parsed again; the parse is also the reference the check mode compares the cache with.
/// </summary>
public sealed class CacheStore
{
    public string Dir { get; }

    /// <summary>MS2_UICACHE: "off" parses every piece as without a cache; "check" reads the cache and a parse and
    /// reports their first difference; anything else (the default) reads the cache.</summary>
    public static string Mode => (Environment.GetEnvironmentVariable("MS2_UICACHE") ?? "").Trim().ToLowerInvariant();

    public CacheStore(string dir) => Dir = dir;

    /// <summary>The store of a pack set's data folder (set by the game; null, or a null store, parses every table).</summary>
    public static Func<Pack.PackSet, CacheStore> Of;

    /// <summary>Told each <see cref="Load{T}"/> outcome (the game's perf log).</summary>
    public static Action<Outcome> Logged;

    /// <summary>The SHA-1 (lower-case hex) of a client file (set by the game, which remembers it per file; null keys nothing by file).</summary>
    public static Func<string, string> HashOf;

    /// <summary>
    /// <see cref="Get{T}"/> on the store of <paramref name="packs"/> (<see cref="Of"/>), or <paramref name="parse"/> when it
    /// has none: for the tables read once per pack set inside the libraries.
    /// </summary>
    public static T Load<T>(Pack.PackSet packs, string piece, string config, string build, Func<T> parse, Action<T> wire) where T : class
    {
        var store = Of?.Invoke(packs);
        if (store == null) return parse();
        var t = store.Get(piece, config, build, parse, wire, out var outcome);
        Logged?.Invoke(outcome);
        return t;
    }

    /// <summary>The build part of a key: the module version id of each assembly (deterministic builds: it changes with the code).</summary>
    public static string Build(params Assembly[] code) =>
        string.Join(",", code.Append(typeof(CacheStore).Assembly).Distinct().Select(a => a.ManifestModule.ModuleVersionId.ToString("N")[..12]));

    public static string Key(string piece, string config, string build) => $"{piece}|{build}|{config}";

    static string Short(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant()[..16];

    public string PathOf(string piece, string key) => Path.Combine(Dir, $"{piece}-{Short(key)}.bin");

    /// <summary>
    /// The folder or a file directly in it was written in the last <paramref name="within"/>: a folder another process may
    /// be building (a cleanup leaves it for a later run).
    /// </summary>
    public static bool RecentlyTouched(string dir, TimeSpan within)
    {
        var since = DateTime.UtcNow - within;
        try
        {
            if (Directory.GetLastWriteTimeUtc(dir) > since) return true;
            foreach (var f in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                if (f.LastWriteTimeUtc > since) return true;
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>The file of the key is there with the key in its header and the length its header states (the header alone
    /// is read: a launch's check; the body's checksum is checked when it is read).</summary>
    public bool Has(string piece, string key) => CacheFile.IsCurrent(PathOf(piece, key), key);

    /// <summary>
    /// Set while the setup step runs (the player's start on the setup screen): <see cref="Current"/> then reads every body
    /// and checks its checksum. Off (a launch), a file is current by its header, so a launch reads no body it does not use;
    /// a damaged body is found when it is read, removed and parsed again.
    /// </summary>
    public static volatile bool CheckBodies;

    /// <summary>The file of the key needs no build: <see cref="IsWhole"/> while <see cref="CheckBodies"/>, else <see cref="Has"/>.</summary>
    public bool Current(string piece, string key) => CheckBodies ? IsWhole(piece, key) : Has(piece, key);

    public byte[] Read(string piece, string key) => CacheFile.Read(PathOf(piece, key), key);

    /// <summary><see cref="Read(string, string)"/> into a reused buffer (<see cref="CacheFile.Read(string, string, ref byte[])"/>):
    /// the body's length, -1 when there is none.</summary>
    public int Read(string piece, string key, ref byte[] buffer) => CacheFile.Read(PathOf(piece, key), key, ref buffer);

    /// <summary>Removes the piece's file of the key (a file whose body can't be read though its checksum held), so the
    /// next build or load makes it again.</summary>
    public void Remove(string piece, string key)
    {
        try { File.Delete(PathOf(piece, key)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The file of the key is there and its body matches its checksum (read whole: the setup step's check).</summary>
    public bool IsWhole(string piece, string key) => CacheFile.IsWhole(PathOf(piece, key), key);

    /// <summary>Writes the piece's file, then removes the piece's files of other builds (and of other configurations when
    /// <paramref name="onlyConfig"/>: a piece whose configuration is the hash of its input has one current file).</summary>
    public void Write(string piece, string key, ReadOnlySpan<byte> body, bool onlyConfig = false)
    {
        var path = PathOf(piece, key);
        CacheFile.Write(path, key, body);
        var build = key.Split('|')[1];
        var files = Listing.Of(Dir).FilesOf(piece);
        path = Path.GetFullPath(path);   // the listing's names are full paths (a store made with a relative folder)
        lock (files)
        {
            if (!files.Contains(path, Listing.PathComparer)) files.Add(path);
            int at = piece.Length + 1 + 16 + 4;
            for (int i = files.Count - 1; i >= 0; i--)
            {
                var f = files[i];
                if (Listing.PathComparer.Equals(f, path)) continue;
                var name = Path.GetFileName(f);
                if (name.EndsWith(".bin", StringComparison.Ordinal))
                {
                    // a name that differs in case where names match without case is another piece's file: it stays
                    if (name.Length != at) continue;
                    var k = CacheFile.KeyOf(f);
                    if (k != null && k.Split('|') is { Length: >= 3 } p && p[0] != piece) continue;
                    if (k == null || k.Split('|') is not { Length: >= 3 } q || q[1] != build || onlyConfig)
                        try { File.Delete(f); files.RemoveAt(i); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    continue;
                }
                // the piece's files of writes that did not finish (a process stopped between the write and the rename); those
                // of a process still running stay
                if (name.Length <= at + CacheFile.TmpMark.Length || !name.StartsWith(piece, StringComparison.Ordinal)
                    || !CacheFile.TmpPid(name.AsSpan(at + CacheFile.TmpMark.Length), out int pid) || !Leftover(f, pid)) continue;
                try { File.Delete(f); files.RemoveAt(i); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>Test hook: listed paths compare with the given comparer (a case-insensitive file system), listings made so far forgotten.</summary>
    internal static void UseListedPathComparer(StringComparer c) => Listing.UseComparer(c);

    /// <summary>The number of listings <see cref="Write"/> made of folder <paramref name="dir"/> (one per process).</summary>
    public static int Listings(string dir) => Listing.Made.TryGetValue(Listing.DirKey(dir), out int n) ? n : 0;

    /// <summary>
    /// The piece files of one folder, by piece, listed once per process at its first <see cref="Write"/>: a folder holds a
    /// file per piece (thousands), so listing it at each write made each write cost the whole folder's listing. A write adds
    /// its own file; a file the sweep removes leaves the list. A file another process writes into the folder later is not
    /// seen by this process's sweeps (the next process's write of the piece removes it).
    /// </summary>
    sealed class Listing
    {
        // a folder is the same folder with or without a trailing separator, and in any case on Windows
        internal static StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        static System.Collections.Concurrent.ConcurrentDictionary<string, Entry> byDir = new(PathComparer);
        internal static System.Collections.Concurrent.ConcurrentDictionary<string, int> Made = new(PathComparer);

        /// <summary>Test hook: the comparer of listed paths (a case-insensitive file system), with no listing made yet.</summary>
        internal static void UseComparer(StringComparer c)
        {
            PathComparer = c;
            byDir = new(c);
            Made = new(c);
        }
        sealed class Entry { public volatile Listing Value; }
        readonly Dictionary<string, List<string>> byPiece = new(StringComparer.OrdinalIgnoreCase);

        internal static string DirKey(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));

        /// <summary>The folder's listing, made once: the first writers of a setup build come from parallel workers at once,
        /// and they wait for the one listing; a listing that failed is not kept (the next write lists again).</summary>
        public static Listing Of(string dir)
        {
            var key = DirKey(dir);
            var e = byDir.GetOrAdd(key, static _ => new Entry());
            if (e.Value is { } ready) return ready;
            lock (e) return e.Value ??= new Listing(key);
        }

        Listing(string dir)
        {
            Made.AddOrUpdate(dir, 1, (_, n) => n + 1);
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                // piece-<16 hex>.bin, or that and a temporary file's tail
                var name = Path.GetFileName(f.AsSpan());
                int bin = name.EndsWith(".bin", StringComparison.Ordinal) ? name.Length - 4 : name.LastIndexOf(".bin" + CacheFile.TmpMark, StringComparison.Ordinal);
                if (bin < 18 || name[bin - 17] != '-') continue;
                FilesOf(name[..(bin - 17)].ToString()).Add(f);
            }
        }

        /// <summary>The piece's list (lock it to use it).</summary>
        public List<string> FilesOf(string piece)
        {
            lock (byPiece)
            {
                if (!byPiece.TryGetValue(piece, out var l)) byPiece[piece] = l = new List<string>();
                return l;
            }
        }
    }

    /// <summary>How old a temporary file is removed at though its process id names a running process (the id may be another
    /// process's by now: no write takes this long).</summary>
    public static readonly TimeSpan TmpMaxAge = TimeSpan.FromDays(1);

    /// <summary>A temporary file of process <paramref name="pid"/> is a write that will not finish: the process is gone, or the
    /// file is older than <see cref="TmpMaxAge"/>.</summary>
    internal static bool Leftover(string f, int pid)
    {
        if (!Running(pid)) return true;
        try { return File.GetLastWriteTimeUtc(f) < DateTime.UtcNow - TmpMaxAge; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool Running(int pid)
    {
        if (pid == Environment.ProcessId) return true;
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (Exception) { return true; }   // access denied and the like: the process is there, its file stays
    }

    /// <summary>
    /// Removes the temporary files of writes that did not finish (a process stopped between the write and the rename: its
    /// files are never read, the name read is the renamed one); the count removed. Files of a process still running stay,
    /// unless older than <see cref="TmpMaxAge"/>.
    /// </summary>
    public int RemoveLeftovers()
    {
        int n = 0;
        if (!Directory.Exists(Dir)) return 0;
        foreach (var f in Directory.GetFiles(Dir, "*.bin.tmp*"))
        {
            var tail = f[(f.LastIndexOf(".tmp", StringComparison.Ordinal) + 4)..];
            if (!CacheFile.TmpPid(tail, out int pid) || !Leftover(f, pid)) continue;
            try { File.Delete(f); n++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return n;
    }

    /// <summary>What a piece's load did, for the perf log.</summary>
    public sealed class Outcome
    {
        public string Piece, Source, Diff;
        public double ReadMs, ParseMs, WriteMs;
        public long Bytes;
        /// <summary>What a piece parsed on first use allocated on its thread, the write of its file included.</summary>
        public long Allocated;
        public override string ToString() =>
            $"{Piece}: {Source}" + (Allocated > 0 ? $" allocated {Allocated / 1048576.0:F1} MB" : "") + (Bytes > 0 ? $" {Bytes / 1048576.0:F1} MB" : "") + (ReadMs > 0 ? $" read {ReadMs:F0} ms" : "")
            + (ParseMs > 0 ? $" parse {ParseMs:F0} ms" : "") + (WriteMs > 0 ? $" write {WriteMs:F0} ms" : "") + (Diff != null ? $" DIFF {Diff}" : "");
    }

    static readonly List<(string Piece, int Thread)> firstUse = new();
    static int firstUseBuilds;

    /// <summary>
    /// How many pieces this process has parsed and written on first use (<see cref="Get{T}(string,string,string,Func{T},Action{T},out Outcome)"/>
    /// without a current file), on any thread. The setup step builds every piece (<see cref="Ensure{T}(string,string,string,Func{T})"/>,
    /// not counted), so after it this stays 0: a window's open that raises it paid for a table the setup left out.
    /// </summary>
    public static int FirstUseBuilds => Volatile.Read(ref firstUseBuilds);

    /// <summary>The names of the <see cref="FirstUseBuilds"/> from the <paramref name="from"/>th on, in the order they were built.</summary>
    public static string[] FirstUsePieces(int from = 0) { lock (firstUse) return firstUse.Skip(from).Select(p => p.Piece).ToArray(); }

    /// <summary>The names of the <see cref="FirstUseBuilds"/> built on the calling thread: asked on the main thread, the tables a frame waited for.</summary>
    public static string[] FirstUsePiecesHere()
    {
        int here = Environment.CurrentManagedThreadId;
        lock (firstUse) return firstUse.Where(p => p.Thread == here).Select(p => p.Piece).ToArray();
    }

    /// <summary>
    /// The piece from its cache file, else from <paramref name="parse"/> (and the file is written for the next session).
    /// <paramref name="wire"/> sets what a snapshot does not hold (the functions over the table's data) on a read table.
    /// </summary>
    public T Get<T>(string piece, string config, string build, Func<T> parse, Action<T> wire, out Outcome outcome) where T : class =>
        Get(piece, config, build, parse, t => Snapshot.Write(t), b => { var t = Snapshot.Read<T>(b); wire(t); return t; },
            (a, b) => Snapshot.Diff(a, b), out outcome);

    /// <summary><see cref="Get{T}(string,string,string,Func{T},Action{T},out Outcome)"/> with the piece's own file format:
    /// <paramref name="write"/> makes the body, <paramref name="read"/> reads it back (throwing InvalidDataException on a
    /// body it can't read), <paramref name="diff"/> gives the first difference of two tables or null.</summary>
    public T Get<T>(string piece, string config, string build, Func<T> parse, Func<T, byte[]> write, Func<byte[], T> read,
        Func<T, T, string> diff, out Outcome outcome, bool onlyConfig = false) where T : class
    {
        outcome = new Outcome { Piece = piece };
        var mode = Mode;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        if (mode == "off") { outcome.Source = "off"; var p = parse(); outcome.ParseMs = sw.Elapsed.TotalMilliseconds; return p; }
        var key = Key(piece, config, build);
        // whatever goes wrong reading the cache (a damaged file, a reader's bug), the piece is parsed: the cache is never
        // why a table fails; the outcome says what went wrong
        T cached = null;
        try
        {
            var body = Read(piece, key);
            if (body != null) { cached = read(body); outcome.Bytes = body.Length; }
        }
        catch (Exception e) { cached = null; outcome.Diff = "unreadable: " + e.GetType().Name + ": " + e.Message; }
        outcome.ReadMs = sw.Elapsed.TotalMilliseconds;
        if (cached != null && mode != "check") { outcome.Source = "cache"; return cached; }
        sw.Restart();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var fresh = parse();
        outcome.ParseMs = sw.Elapsed.TotalMilliseconds;
        if (cached != null)
        {
            outcome.Source = "check";
            outcome.Diff = diff(cached, fresh);
            return cached;
        }
        outcome.Source = "parse";
        sw.Restart();
        try
        {
            var bytes = write(fresh);
            Directory.CreateDirectory(Dir);
            Write(piece, key, bytes, onlyConfig);
            outcome.Bytes = bytes.Length;
        }
        catch (Exception e) { outcome.Diff = "not written: " + e.GetType().Name + ": " + e.Message; }   // the parse is returned all the same
        outcome.WriteMs = sw.Elapsed.TotalMilliseconds;
        outcome.Allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        lock (firstUse) { firstUse.Add((piece, Environment.CurrentManagedThreadId)); Volatile.Write(ref firstUseBuilds, firstUse.Count); }
        return fresh;
    }

    /// <summary>Builds the piece's file when it is not <see cref="Current"/> (at the setup step, whole: a damaged body is built
    /// again there, never at a first open); true when it was built.</summary>
    public bool Ensure<T>(string piece, string config, string build, Func<T> parse) where T : class =>
        Ensure(piece, config, build, parse, t => Snapshot.Write(t));

    /// <summary><see cref="Ensure{T}(string,string,string,Func{T})"/> with the piece's own file format.</summary>
    public bool Ensure<T>(string piece, string config, string build, Func<T> parse, Func<T, byte[]> write, bool onlyConfig = false) where T : class
    {
        var key = Key(piece, config, build);
        if (Current(piece, key)) return false;
        var bytes = write(parse());
        Directory.CreateDirectory(Dir);
        Write(piece, key, bytes, onlyConfig);
        return true;
    }
}
