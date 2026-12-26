using System.Buffers;
using System.Buffers.Text;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Reflection;
using Microsoft.Win32.SafeHandles;
using Maple2.File.IO;
using Maple2.File.IO.Crypto;
using Maple2.File.IO.Crypto.Common;
using Maple2.File.IO.Crypto.Keys;
using Maple2.File.IO.Crypto.Stream;

namespace Ms2.Formats.Pack;

/// <summary>
/// The player's own client data: opens m2d/m2h archives under the client's Data folder on demand and reads
/// entries by archive-relative name (case-insensitive).
/// </summary>
public sealed class PackSet : IDisposable
{
    public string DataDir { get; }
    readonly Dictionary<string, Archive> open = new(StringComparer.OrdinalIgnoreCase);
    readonly object gate = new();
    readonly Dictionary<string, string> translations = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Values built from this pack set's data, keyed by their <see cref="PackCache{T}"/>; they live as long as the pack set.</summary>
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<object, object> Owned = new(ReferenceEqualityComparer.Instance);

    sealed class Archive
    {
        public M2dReader Reader;                          // the package's reader, opened only for a read that falls back to it
        public string Path;
        // An entry's header fields are a value in the name table (no object per entry), and the file-name lookup is a set of
        // the same name strings compared by their file name (no second string per entry): 207k entries in the KMS data.
        public Dictionary<string, PackIndex.Head> ByName;
        public HashSet<string> ByBaseName;                // the entry names, keyed by file name ignoring case (first wins)
        public SafeFileHandle Handle;                     // the archive file, opened on the first read of its own
        // a split archive (PackIndex.IsSplit) has these in place of the reader, the path and the handle
        public string Index;                              // its .m2h
        public string[] Parts;                            // its part files' names; null: the archive is one file
        public SafeFileHandle[] PartHandles;              // each opened on the first read from it
    }

    static PackSet session;
    static readonly object sessionLock = new();

    /// <summary>The pack set of this session: the client opens its archives once and keeps them across map changes, so every field
    /// load of the same Data folder gets the same one. It holds only the archive index, the open readers and pure-data caches.</summary>
    public static PackSet Shared(string dataDir)
    {
        lock (sessionLock)
        {
            if (session == null || !string.Equals(session.DataDir, dataDir, StringComparison.Ordinal)) session = new PackSet(dataDir);
            return session;
        }
    }

    public PackSet(string dataDir)
    {
        if (ResolveDirectory(dataDir, "Resource") == null)
            throw new DirectoryNotFoundException($"not a client Data folder (no Resource/ in it): {dataDir}");
        DataDir = dataDir;
        // Only a matching install can opt into the local text pack. Never redirect
        // item, map, protocol or sound archives when switching data folders.
        string root = Path.Combine(Path.GetDirectoryName(typeof(PackSet).Assembly.Location) ?? "", "Localization", "KR");
        string manifest = Path.Combine(root, "Xml.m2h.sha256");
        if (!File.Exists(manifest) || ResolveFile(dataDir, "Xml.m2h") is not { } header) return;
        using var stream = File.OpenRead(header);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(File.ReadAllText(manifest).Trim(), StringComparison.OrdinalIgnoreCase)) return;
        string locale = Path.Combine(root, "gameoptionlocale.xml");
        if (!File.Exists(locale) || !File.Exists(Path.Combine(root, "cn", "korflash.xml"))) return;
        translations.Add("table/gameoptionlocale.xml", locale);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "cn"), "*.xml"))
            translations.Add("string/cn/" + Path.GetFileName(file), file);
    }

    string Translation(string archive, string entry) =>
        translations.Count > 0 && archive.Equals("Xml", StringComparison.OrdinalIgnoreCase)
            ? translations.GetValueOrDefault(entry.Replace('\\', '/')) : null;

    /// <summary>
    /// Resolves a relative file path under <paramref name="root"/>, trying the exact path first and falling back to a
    /// cached, deterministic (ordinal-minimum) case-insensitive segment walk on case-sensitive file systems (the Windows
    /// client's CFileSystem / CPackFile::Open @0x1406af680 opens archives and folders case-insensitively). Returns the
    /// resolved path, or null when absent.
    /// </summary>
    public static string ResolveFile(string root, string relativePath) => ResolvePath(root, relativePath, directory: false, out _);

    /// <summary>Same as <see cref="ResolveFile"/> for a directory.</summary>
    public static string ResolveDirectory(string root, string relativePath) => ResolvePath(root, relativePath, directory: true, out _);

    internal static string ResolveFile(string root, string relativePath, out bool scanned) =>
        ResolvePath(root, relativePath, directory: false, out scanned);

    internal static string ResolveDirectory(string root, string relativePath, out bool scanned) =>
        ResolvePath(root, relativePath, directory: true, out scanned);

    readonly record struct ResolvedEntry(string Path, string StampDir, long StampTicks);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Root, string Rel, bool Dir), ResolvedEntry> resolveCache = new();
    const int MaxResolveCache = 4096;
    const long MissFreshWindowTicks = TimeSpan.TicksPerMillisecond * 50;

    static void CacheResolved((string Root, string Rel, bool Dir) key, ResolvedEntry entry)
    {
        if (resolveCache.Count >= MaxResolveCache) resolveCache.Clear();
        resolveCache[key] = entry;
    }

    static string ResolvePath(string root, string relativePath, bool directory, out bool scanned)
    {
        scanned = false;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(relativePath)) return null;
        var normalized = relativePath.Replace('\\', '/');
        var direct = Path.Combine(root, normalized);
        if (directory ? Directory.Exists(direct) : File.Exists(direct)) return direct;
        if (OperatingSystem.IsWindows()) return null;

        var key = (root, normalized, directory);
        if (resolveCache.TryGetValue(key, out var cached))
        {
            if (cached.Path != null)
            {
                if (directory ? Directory.Exists(cached.Path) : File.Exists(cached.Path)) return cached.Path;
            }
            else if (cached.StampDir == null)
            {
                if (!Directory.Exists(root)) return null;
            }
            else if (Directory.Exists(cached.StampDir))
            {
                try
                {
                    long nowTicks = Directory.GetLastWriteTimeUtc(cached.StampDir).Ticks;
                    if (nowTicks == cached.StampTicks && (DateTime.UtcNow.Ticks - nowTicks) >= MissFreshWindowTicks)
                        return null;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        if (!Directory.Exists(root))
        {
            CacheResolved(key, new ResolvedEntry(null, null, 0));
            return null;
        }
        var cur = root;
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return directory ? root : null;
        for (int i = 0; i < parts.Length; i++)
        {
            bool last = i == parts.Length - 1;
            var seg = parts[i];
            var exact = Path.Combine(cur, seg);
            if ((last && !directory) ? File.Exists(exact) : Directory.Exists(exact))
            {
                cur = exact;
                continue;
            }
            scanned = true;
            string best = null, bestName = null;
            try
            {
                var entries = (last && !directory) ? Directory.EnumerateFiles(cur) : Directory.EnumerateDirectories(cur);
                foreach (var e in entries)
                {
                    var name = Path.GetFileName(e);
                    if (!string.Equals(name, seg, StringComparison.OrdinalIgnoreCase)) continue;
                    if (bestName == null || StringComparer.Ordinal.Compare(name, bestName) < 0) { best = e; bestName = name; }
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (best == null)
            {
                long stamp = 0;
                try { stamp = Directory.GetLastWriteTimeUtc(cur).Ticks; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                CacheResolved(key, new ResolvedEntry(null, cur, stamp));
                return null;
            }
            cur = best;
        }
        CacheResolved(key, new ResolvedEntry(cur, null, 0));
        return cur;
    }

    /// <param name="archive">archive path relative to the Data folder without extension, e.g. "Resource/Model/Character"</param>
    Archive Get(string archive)
    {
        // The index of one archive takes tens of milliseconds to open. It is built under a lock of its own, so other
        // archives open (and open ones are read) meanwhile; the pack set's lock is held only for the table lookups.
        object mine;
        lock (gate)
        {
            if (open.TryGetValue(archive, out var done)) return done;
            if (!opening.TryGetValue(archive, out mine)) opening[archive] = mine = new object();
        }
        lock (mine)
        {
            lock (gate) if (open.TryGetValue(archive, out var done)) return done;
            var rel = archive.Replace('\\', '/') + ".m2d";
            var path = ResolveFile(DataDir, rel);
            var index = path != null ? PackIndex.CompanionPath(path, ".m2h") : SplitIndex(archive);
            if (path == null && index == null) throw new FileNotFoundException("archive not found", Path.Combine(DataDir, rel));
            var entries = PackIndex.Load(path ?? Path.ChangeExtension(index, ".m2d"));
            var a = new Archive
            {
                Path = path,
                ByName = new Dictionary<string, PackIndex.Head>(entries.Length, StringComparer.OrdinalIgnoreCase),
                ByBaseName = new HashSet<string>(entries.Length, FileNameComparer.Instance),
            };
            int[] at = null;
            if (index != null && PackIndex.IsSplit(index))
            {
                a.Index = index;
                a.Parts = PackIndex.PartNames(entries, out at);
                a.PartHandles = new SafeFileHandle[a.Parts.Length];
            }
            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                a.ByName[e.Name] = new PackIndex.Head(e, at == null ? 0 : at[i]);
                a.ByBaseName.Add(e.Name);
            }
            lock (gate) open[archive] = a;
            return a;
        }
    }

    /// <summary>The archive's index file when the archive is split over part files, else null.</summary>
    string SplitIndex(string archive) =>
        ResolveFile(DataDir, archive.Replace('\\', '/') + ".m2h") is { } index && PackIndex.IsSplit(index) ? index : null;

    /// <summary>
    /// The files the archive's bytes lie in, its index last: what a cache built from the archive is keyed by. The one .m2d and its
    /// .m2h, named and not opened, or a split archive's parts (<see cref="PackIndex.IsSplit"/>) in the order its index first names them.
    /// A file that is not there is named all the same, for the caller's read to report.
    /// </summary>
    public string[] FilesOf(string archive)
    {
        var own = Path.Combine(DataDir, archive.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
        if (SplitIndex(archive) == null) return new[] { own + ".m2d", own + ".m2h" };
        var a = Get(archive);
        return a.Parts.Select(p => PackIndex.PartPath(a.Index, p) ?? MissingPath(a, p)).Append(a.Index).ToArray();
    }

    /// <summary>The first part file that a split archive's index names and the folder lacks or has only the beginning of (a copy or a
    /// download that stopped), relative to the folder; null when all are there. The client opens no archive that lacks one (CMS2FileString::Open @0x1406bd250 says so in a message box). Here the archive
    /// opens and the reads of the missing part's entries fail; the check of a picked folder asks this first.</summary>
    public string MissingPart()
    {
        foreach (var archive in PackIndex.Archives(DataDir))
        {
            if (SplitIndex(archive) == null) continue;
            var a = Get(archive);
            var ends = new ulong[a.Parts.Length];
            foreach (var h in a.ByName.Values) ends[h.Part] = Math.Max(ends[h.Part], h.Offset > long.MaxValue ? ulong.MaxValue : h.Offset + h.EncodedFileSize);
            for (int i = 0; i < ends.Length; i++)
                if (PackIndex.PartPath(a.Index, a.Parts[i]) is not { } file || SizeOf(file) is not { } size || (ulong)size < ends[i])
                    return Path.GetRelativePath(DataDir, MissingPath(a, a.Parts[i])).Replace('\\', '/');
        }
        return null;
    }

    /// <summary>The bytes a read of the file finds: of the file a link leads to, not of the link itself; null when it leads nowhere.</summary>
    static long? SizeOf(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget != null) file = file.ResolveLinkTarget(true) as FileInfo;
        return file is { Exists: true } ? file.Length : null;
    }

    static string MissingPath(Archive a, string part) => Path.Combine(Path.GetDirectoryName(a.Index)!, PackIndex.PartName(a.Index, part));

    readonly Dictionary<string, object> opening = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Opens the named archives on background threads, side by side, so later reads find them open. A name that
    /// is missing or fails to open is left for the read that needs it to report.</summary>
    public void Prefetch(params string[] archives)
    {
        foreach (var name in archives)
            System.Threading.Tasks.Task.Run(() => { try { Get(name); } catch (Exception) { } });
    }

    public IEnumerable<string> List(string archive) =>
        translations.Count > 0 && archive.Equals("Xml", StringComparison.OrdinalIgnoreCase)
            ? Get(archive).ByName.Keys.Union(translations.Keys, StringComparer.OrdinalIgnoreCase) : Get(archive).ByName.Keys;

    /// <summary>The index entry of <paramref name="entry"/>, null when the archive has none.</summary>
    internal PackIndex.Entry EntryOf(string archive, string entry)
    {
        var name = entry.Replace('\\', '/');
        var a = Get(archive);
        if (!a.ByName.TryGetValue(name, out var h)) return null;
        var e = h.ToEntry(name);
        if (a.Parts != null) e.Part = a.Parts[h.Part];
        return e;
    }

    /// <summary>Sets the stored encryption flag of <paramref name="entry"/> (a test's way to send a read down another route).</summary>
    internal void SetBufferFlag(string archive, string entry, Encryption flag)
    {
        var a = Get(archive);
        var name = entry.Replace('\\', '/');
        lock (gate) a.ByName[name] = a.ByName[name] with { BufferFlag = flag };
    }

    public bool Exists(string archive, string entry) => Translation(archive, entry) != null || Get(archive).ByName.ContainsKey(entry.Replace('\\', '/'));

    /// <summary>The entry, its sizes checked against the archive file. They come from the archive's header file, and in a
    /// damaged or cut-off install can say anything up to 4 GB: no buffer is sized by them before this.</summary>
    PackIndex.Head Find(string archive, string entry, out Archive a)
    {
        a = Get(archive);
        if (!a.ByName.TryGetValue(entry.Replace('\\', '/'), out var e))
            throw new FileNotFoundException($"{entry} not in {archive}");
        ulong length = (ulong)RandomAccess.GetLength(HandleOf(a, e));
        if (e.Offset > length || e.EncodedFileSize > length - e.Offset || e.FileSize > (ulong)e.EncodedFileSize * MaxInflate)
            throw new InvalidDataException($"{entry}: its header does not fit {archive} (a damaged or incomplete game data file)");
        return e;
    }

    /// <summary>More than a deflated byte can inflate to (a match of 258 bytes takes two bits or more: under 1032).</summary>
    internal const ulong MaxInflate = 1032;

    public byte[] Read(string archive, string entry)
    {
        if (Translation(archive, entry) is { } file) return File.ReadAllBytes(file);
        var e = Find(archive, entry, out var a);
        if (((uint)e.BufferFlag & XorFlag) == XorFlag) return ReadXor(a, e);
        return ReadPlain(a, e);
    }

    /// <summary>The entry's bytes as <see cref="Read"/> gives them, for a reader done with them before it lets go: the first
    /// <paramref name="length"/> bytes of the array. With <paramref name="rented"/> the array is one of <see cref="Buffers"/>
    /// (an entry up to 4 MB, read the platform-AES way), handed back through <see cref="Return"/> and not used after; the
    /// caller may change the bytes. Without it the array is the caller's, as from <see cref="Read"/>.</summary>
    public byte[] ReadRented(string archive, string entry, out int length, out bool rented)
    {
        if (Translation(archive, entry) is { } file)
        {
            var bytes = File.ReadAllBytes(file);
            length = bytes.Length;
            rented = false;
            return bytes;
        }
        var e = Find(archive, entry, out var a);
        rented = false;
        if (((uint)e.BufferFlag & XorFlag) != XorFlag && e.FileSize > 0 && e.FileSize <= MaxRented && RentPlain(a, e) is { } got)
        {
            length = (int)e.FileSize;
            rented = true;
            return got;
        }
        var b = Read(archive, entry);
        length = b.Length;
        return b;
    }

    /// <summary>Hands back an array <see cref="ReadRented"/> gave with its rented flag set.</summary>
    public static void Return(byte[] rented) => Buffers.Return(rented);

    const ulong MaxRented = 4 << 20;

    /// <summary><see cref="ReadPlain"/> into an array of <see cref="Buffers"/> (exactly the entry's size at its start), or null
    /// where the platform-AES route did not read it (the caller reads it the usual way then).</summary>
    byte[] RentPlain(Archive a, PackIndex.Head e)
    {
        int size = (int)e.FileSize;
        byte[] plain = null, output = null;
        bool pooled = false;
        try
        {
            plain = Decrypted(a, e, out int length, out pooled);
            if (plain == null || !pooled) return null;
            if (((uint)e.BufferFlag & ZlibFlag) != ZlibFlag)
            {
                if (length != size) return null;
                var r = plain; plain = null;
                return r;
            }
            output = Buffers.Rent(size);
            using (var z = new ZLibStream(new MemoryStream(plain, 0, length, false), CompressionMode.Decompress))
            {
                z.ReadExactly(output.AsSpan(0, size));
                Span<byte> more = stackalloc byte[1];
                if (z.Read(more) != 0) return null;
            }
            var o = output; output = null;
            return o;
        }
        catch (Exception) { return null; }
        finally
        {
            if (pooled && plain != null) Buffers.Return(plain);
            if (output != null) Buffers.Return(output);
        }
    }

    /// <summary>The entry's bytes as <see cref="Read"/> gives them, as a stream that inflates them as it is read (no array of
    /// the whole entry). A stream whose inflated length is not the entry's size throws <see cref="InvalidDataException"/>
    /// at its end, where <see cref="Read"/> would fall back to the package's reader. An entry that is only XORed (every movie)
    /// is read from its archive as the stream is read, and the stream can seek; it ends with the set.</summary>
    public Stream OpenRead(string archive, string entry)
    {
        if (Translation(archive, entry) is { } file) return File.OpenRead(file);
        var e = Find(archive, entry, out var a);
        if (((uint)e.BufferFlag & XorFlag) == XorFlag && ((uint)e.BufferFlag & ZlibFlag) != ZlibFlag)
            return new XorStream(HandleOf(a, e), e.Version, (long)e.Offset, (long)e.EncodedFileSize);
        if (((uint)e.BufferFlag & XorFlag) != XorFlag && ((uint)e.BufferFlag & ZlibFlag) == ZlibFlag && Decrypted(a, e, out int length, out bool pooled) is { } plain)
            return new InflateStream(plain, length, (long)e.FileSize, pooled);
        return new MemoryStream(Read(archive, entry), false);
    }

    /// <summary>A XORed entry read in place: positioned reads of the archive file into the caller's span, unXORed there.</summary>
    sealed class XorStream : Stream
    {
        readonly SafeFileHandle handle;
        readonly byte[] key;
        readonly long offset, size;
        long at;
        public XorStream(SafeFileHandle handle, PackVersion version, long offset, long size)
        {
            (this.handle, this.offset, this.size) = (handle, offset, size);
            CipherKeys.GetXorKey(version, out key);
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            long left = size - at;
            if (left <= 0 || buffer.Length == 0) return 0;
            if (buffer.Length > left) buffer = buffer[..(int)left];
            int n = RandomAccess.Read(handle, buffer, offset + at);
            if (n == 0) throw new EndOfStreamException("the archive ends inside the entry");
            XorAt(key, buffer[..n], at, size);
            at += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => size;
        public override long Position { get => at; set => at = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
        public override long Seek(long to, SeekOrigin origin) =>
            Position = to + origin switch { SeekOrigin.Current => at, SeekOrigin.End => size, _ => 0 };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>An entry's inflate, checked against its size: more bytes, or fewer at the end, throw.</summary>
    internal sealed class InflateStream : Stream
    {
        readonly ZLibStream z;
        readonly long size;
        long read;
        byte[] rented;
        public InflateStream(byte[] deflated, long size) : this(deflated, deflated.Length, size, false) { }
        /// <summary>The inflate of the first <paramref name="length"/> bytes of <paramref name="deflated"/>; a
        /// <paramref name="pooled"/> array goes back to the shared pool when the stream is disposed.</summary>
        public InflateStream(byte[] deflated, int length, long size, bool pooled)
        {
            z = new ZLibStream(new MemoryStream(deflated, 0, length, false), CompressionMode.Decompress);
            this.size = size;
            if (pooled) rented = deflated;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = z.Read(buffer);
            read += n;
            if (read > size || (n == 0 && buffer.Length > 0 && read != size)) throw new InvalidDataException($"inflated {read} bytes of an entry of {size}");
            return n;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                z.Dispose();
                if (rented != null) { Buffers.Return(rented); rented = null; }
            }
            base.Dispose(disposing);
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => size;
        public override long Position { get => read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // M2dReader.GetBytes allocates about six times the entry's size on the way (copies of the encrypted block, the
    // decrypted block, a growing inflate buffer). The same bytes come from the package's own decrypt (which is kept: the
    // cipher is not reimplemented here) over exactly the entry's encoded bytes, then an inflate into a buffer of the
    // exact size. Anything unexpected falls back to GetBytes, which is the baseline.
    static MethodInfo decrypt;
    static bool noDecrypt;

    // The package's AES entries are base64 text of a CTR-style stream: keystream block i is AES-ECB(key) of the 128-bit
    // big-endian counter iv + i (CipherKeys.GetKeyAndIV gives key and iv), xored over the decoded bytes. The package makes one
    // transform call and one 16-byte array per block and runs over the base64 length (a third more blocks than bytes). Here
    // the same standard AES (System.Security.Cryptography.Aes, AES-NI) makes exactly the needed blocks, a chunk at a time into
    // one stack buffer, and the xor is vectorized. The base64 is decoded in place, so the entry's encoded bytes are the only
    // array. Returns the decrypted length at the start of src, or -1 for anything else (not an AES entry, any exception);
    // decoded says whether the in-place decode ran, after which src may be overwritten and the package's decrypt runs on a
    // fresh read (a miss before it leaves src as read).
    // FastAesMisses counts every entry the platform-AES route did not decrypt (a -1 return for any reason); Fallbacks every
    // read that ended in the package's GetBytes. Zero of both over a test run means every entry took the fast path.
    // EncodedReads counts the reads of an entry's encoded bytes from its archive file.
    internal static long FastAesHits, FastAesMisses, Fallbacks, EncodedReads;

    static int Miss() { Interlocked.Increment(ref FastAesMisses); return -1; }

    const int KeystreamChunk = 4096;

    /// <summary>The pool of the encoded bytes a read decrypts in. Not ArrayPool.Shared: that one keeps an array per thread
    /// and per core for each size, freed only by gen2 collections a minute after its last use, so a burst of reads on all
    /// cores (a field load) left ~95 MB of buffers held on a 32-core box. This one keeps at most 4 arrays of each size up
    /// to 4 MB (under 32 MB in all); an entry encoded larger gets a new array. Its arrays of 128 KB and more are kept weakly
    /// (<see cref="Cache.SparePool{T}"/>): a full collection after the load frees them, where the plain pool held them all.</summary>
    internal static readonly ArrayPool<byte> Buffers = new Cache.SparePool<byte>(4 << 20, 4);

    /// <summary>A coded block decoded in place (base64 over AES), without its inflate: the bytes it gives, or -1.</summary>
    internal static int Decode(PackVersion version, ulong packed, Encryption flag, Span<byte> block) => FastAes(version, packed, flag, block, out _);

    static int FastAes(PackVersion version, ulong packed, Encryption flag, Span<byte> src, out bool decoded)
    {
        decoded = false;
        try
        {
            if (((uint)flag & 0xee000000) != 0xee000000) return Miss();
            CipherKeys.GetKeyAndIV(version, (uint)packed, out var key, out var iv);
            if (key == null || iv == null || iv.Length != 16 || (key.Length != 16 && key.Length != 24 && key.Length != 32)) return Miss();
            decoded = true;
            if (Base64.DecodeFromUtf8InPlace(src, out int written) != System.Buffers.OperationStatus.Done) return Miss();
            using var aes = Aes.Create();
            aes.Key = key;
            Span<byte> chunk = stackalloc byte[KeystreamChunk];
            int vs = Vector<byte>.Count;
            for (int at = 0; at < written; at += KeystreamChunk)
            {
                int n = Math.Min(KeystreamChunk, written - at);
                var ks = chunk[..((n + 15) / 16 * 16)];
                for (int b = 0; b < ks.Length; b += 16)
                {
                    iv.CopyTo(ks.Slice(b, 16));
                    for (int k = 15; k >= 0 && ++iv[k] == 0; k--) { }
                }
                aes.EncryptEcb(ks, ks, PaddingMode.None);
                var d = src.Slice(at, n);
                int i = 0;
                for (; i + vs <= n; i += vs)
                    (new Vector<byte>(d[i..]) ^ new Vector<byte>(ks[i..])).CopyTo(d[i..]);
                for (; i < n; i++) d[i] ^= ks[i];
            }
            Interlocked.Increment(ref FastAesHits);
            return written;
        }
        catch (Exception) { return Miss(); }
    }

    byte[] ReadPlain(Archive a, PackIndex.Head e)
    {
        var h = e;
        try
        {
            var plain = Decrypted(a, e, out int length, out bool pooled);
            if (plain != null)
            {
                try
                {
                    if (((uint)h.BufferFlag & ZlibFlag) != ZlibFlag)
                        return length != (int)h.FileSize ? Fallback(a, e) : !pooled && length == plain.Length ? plain : plain.AsSpan(0, length).ToArray();
                    var output = new byte[(int)h.FileSize];
                    using var z = new ZLibStream(new MemoryStream(plain, 0, length, false), CompressionMode.Decompress);
                    z.ReadExactly(output);
                    Span<byte> more = stackalloc byte[1];
                    if (z.Read(more) != 0) return Fallback(a, e);
                    return output;
                }
                finally { if (pooled) Buffers.Return(plain); }
            }
        }
        catch (Exception) { }
        return Fallback(a, e);
    }

    /// <summary>The entry's decrypted bytes (deflated when its flag has the zlib bit), the first <paramref name="length"/> of the
    /// array, or null where only the package's reader can read it. A <paramref name="pooled"/> array is rented from the shared
    /// pool (the platform-AES route reads and decrypts in it): the caller returns it once done with the bytes and keeps no
    /// reference to it after.</summary>
    byte[] Decrypted(Archive a, PackIndex.Head e, out int length, out bool pooled)
    {
        var h = e;
        length = 0;
        pooled = false;
        try
        {
            if (!noDecrypt)
            {
                decrypt ??= typeof(M2dReader).Assembly.GetType("Maple2.File.IO.Crypto.CryptoManager")
                    ?.GetMethod("Decrypt", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
                var ps = decrypt?.GetParameters();
                if (ps == null || ps.Length != 5 || ps[0].ParameterType != typeof(PackVersion) || ps[1].ParameterType != typeof(uint)
                    || ps[2].ParameterType != typeof(uint) || ps[3].ParameterType != typeof(Encryption) || ps[4].ParameterType != typeof(byte[]))
                    noDecrypt = true;
            }
            // an empty entry goes to the package reader, whatever it does with it (none in the KMS2 archives: 0 of 210645)
            if (!noDecrypt && h.EncodedFileSize > 0 && h.FileSize > 0 && h.FileSize <= int.MaxValue)
            {
                int size = checked((int)h.EncodedFileSize);
                var buf = Buffers.Rent(size);
                bool give = false;
                try
                {
                    var span = buf.AsSpan(0, size);
                    if (!ReadEncoded(a, in h, span)) return null;
                    var flag = (Encryption)((uint)h.BufferFlag & ~ZlibFlag);   // the package's decrypt, without its inflate
                    length = FastAes(h.Version, h.CompressedFileSize, flag, span, out bool decoded);
                    if (length >= 0) { give = pooled = true; return buf; }
                    // the package's decrypt takes an array of exactly the encoded bytes
                    byte[] exact;
                    if (!decoded) exact = span.ToArray();
                    else if (!ReadEncoded(a, in h, exact = new byte[size])) return null;   // the in-place decode overwrote them
                    byte[] plain;
                    lock (gate) plain = (byte[])decrypt.Invoke(null, new object[] { h.Version, (uint)h.EncodedFileSize, (uint)h.CompressedFileSize, flag, exact });
                    length = plain?.Length ?? 0;
                    return plain;
                }
                finally { if (!give) Buffers.Return(buf); }
            }
        }
        catch (Exception) { }
        return null;
    }

    bool ReadEncoded(Archive a, in PackIndex.Head h, Span<byte> buf)
    {
        Interlocked.Increment(ref EncodedReads);
        return RandomAccess.Read(HandleOf(a, h), buf, (long)h.Offset) == buf.Length;
    }

    // only the handle's first open takes the set's lock: a positioned read needs none, and a worker's read of a big
    // entry (tens of milliseconds on a busy disk) would otherwise hold up every lookup and read the main thread makes
    SafeFileHandle HandleOf(Archive a, in PackIndex.Head h)
    {
        if (a.Parts == null)
            lock (gate) return a.Handle ??= OpenData(a.Path);
        lock (gate) return a.PartHandles[h.Part] ??= OpenData(PathOf(a, h));
    }

    static SafeFileHandle OpenData(string path) => File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    /// <summary>The file the entry lies in.</summary>
    static string PathOf(Archive a, in PackIndex.Head h)
    {
        if (a.Parts == null) return a.Path;
        var part = a.Parts[h.Part];
        return PackIndex.PartPath(a.Index, part) ?? throw new FileNotFoundException("a part of the game data is missing", MissingPath(a, part));
    }

    byte[] Fallback(Archive a, PackIndex.Head e)
    {
        Interlocked.Increment(ref Fallbacks);
        if (a.Parts != null) return PartFallback(a, e);
        lock (gate)
        {
            a.Reader ??= PackIndex.OpenReader(a.Path);
            return a.Reader.GetBytes(PackIndex.PackageEntry(a.Reader, e));
        }
    }

    /// <summary>The package's read of an entry of a split archive: its reader opens no part file, so it is handed the entry's encoded
    /// bytes alone, as a map that starts with them.</summary>
    byte[] PartFallback(Archive a, PackIndex.Head e)
    {
        var encoded = new byte[e.EncodedFileSize];
        if (!ReadEncoded(a, e, encoded)) throw new EndOfStreamException("the archive ends inside the entry");
        using var map = System.IO.MemoryMappedFiles.MemoryMappedFile.CreateNew(null, Math.Max(1, encoded.Length));
        using (var view = map.CreateViewStream()) view.Write(encoded);
        try { return CryptoManager.DecryptData((e with { Offset = 0 }).ToEntry(""), map); }
        // the part does not belong to this index (another version's, or two swapped) or is damaged: whatever the package makes of its bytes
        catch (Exception why) when (why is not OutOfMemoryException)
        {
            throw new InvalidDataException($"{PackIndex.PartName(a.Index, a.Parts[e.Part])}: an entry does not read (a damaged file, or one of another version)", why);
        }
    }

    // Encryption.Xor (0xff000000) contains the Aes bits (0xee000000), so the reader's decrypt takes such entries for
    // AES and returns garbage (the movie archive, Resource/Movie, stores its .usm files this way). They are read here
    // with the package's XOR (CryptoManager.EncryptXor, which it does not expose), done in place by Xor below.
    const uint XorFlag = 0xff000000, ZlibFlag = 9;

    static byte[] ReadXor(Archive a, PackIndex.Head e)
    {
        var h = e;
        var buf = new byte[h.EncodedFileSize];
        using (var fs = new FileStream(PathOf(a, h), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            fs.Position = (long)h.Offset;
            fs.ReadExactly(buf);
        }
        Xor(h.Version, buf);
        if (((uint)h.BufferFlag & ZlibFlag) == ZlibFlag)
        {
            using var z = new ZLibStream(new MemoryStream(buf), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            z.CopyTo(ms);
            buf = ms.ToArray();
        }
        return buf;
    }

    /// <summary>CryptoManager.EncryptXor (Maple2.File.IO) in place: the whole 4-byte words XORed with the version's 2048-byte key
    /// over and over (a little-endian word XOR is the bytes' XOR), then the last 0-3 bytes with the key's first bytes. The package
    /// makes a 4-byte array per word (BitConverter.GetBytes): about 8 times a movie's size in garbage, 190 MB for a 24 MB guide video.</summary>
    internal static void Xor(PackVersion version, Span<byte> data)
    {
        CipherKeys.GetXorKey(version, out byte[] key);
        XorAt(key, data, 0, data.Length);
    }

    /// <summary><see cref="Xor"/> of a part: <paramref name="data"/> is what stands at <paramref name="from"/> of an entry of
    /// <paramref name="size"/> bytes.</summary>
    internal static void XorAt(byte[] key, Span<byte> data, long from, long size)
    {
        int words = (int)Math.Clamp((size & ~3L) - from, 0, data.Length);     // the part of it in whole words
        for (int at = 0; at < words;)
        {
            int inKey = (int)((from + at) % key.Length);
            var d = data[at..Math.Min(words, at + key.Length - inKey)];
            ReadOnlySpan<byte> k = key.AsSpan(inKey, d.Length);
            at += d.Length;
            int i = 0;
            if (Vector.IsHardwareAccelerated)
                for (; i <= d.Length - Vector<byte>.Count; i += Vector<byte>.Count)
                    (new Vector<byte>(d[i..]) ^ new Vector<byte>(k[i..])).CopyTo(d[i..]);
            for (; i < d.Length; i++) d[i] ^= k[i];
        }
        for (int i = words; i < data.Length; i++) data[i] ^= key[(int)(from + i - (size & ~3L))];
    }

    /// <summary>Finds an entry by file name alone (texture references carry no folder). Returns null if absent.</summary>
    public string FindByFileName(string archive, string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return Get(archive).ByBaseName.TryGetValue(fileName, out var n) ? n : null;
    }

    /// <summary>Compares paths by their file name (the part after the last '/' or '\\'), ignoring case: the file-name set
    /// keeps the entry names themselves and takes a path or a bare file name as the key.</summary>
    sealed class FileNameComparer : IEqualityComparer<string>
    {
        public static readonly FileNameComparer Instance = new();
        static ReadOnlySpan<char> FileName(string s) => s.AsSpan(s.AsSpan().LastIndexOfAny('/', '\\') + 1);
        public bool Equals(string x, string y) =>
            ReferenceEquals(x, y) || x != null && y != null && FileName(x).Equals(FileName(y), StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(string s) => string.GetHashCode(FileName(s), StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        lock (gate)
        {
            foreach (var a in open.Values)
            {
                a.Reader?.Dispose();
                a.Handle?.Dispose();
                foreach (var h in a.PartHandles ?? Array.Empty<SafeFileHandle>()) h?.Dispose();
            }
            open.Clear();
        }
    }
}
