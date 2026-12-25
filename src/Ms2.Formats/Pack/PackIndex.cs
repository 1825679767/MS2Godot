using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Maple2.File.IO;
using Maple2.File.IO.Crypto;
using Maple2.File.IO.Crypto.Common;
using Maple2.File.IO.Crypto.Stream;
using Ms2.Formats.Cache;

namespace Ms2.Formats.Pack;

/// <summary>
/// The entry list of one archive (its .m2h index: names and the place, size and coding of each entry). The package's
/// reader decrypts and parses the whole index each time an archive is opened; here the list it gives is kept per install
/// as a cache file of the data folder's store (<see cref="CacheStore.Of"/>), keyed by the SHA-1 of the archive's .m2h
/// (the list is a function of that file alone) and the build of this code and of the package. A missing, stale or damaged
/// file opens the archive with the package's reader as before, and writes the file.
/// </summary>
public static class PackIndex
{
    /// <summary>One entry: its name (with '/' separators) and the header fields the reads use.</summary>
    public sealed class Entry : IPackFileHeader
    {
        public string Name { get; init; }
        /// <summary>The entry's place in the package reader's list (that reader is opened again only for a fallback read).</summary>
        public int Ordinal { get; init; }
        public PackVersion Version { get; init; }
        public Encryption BufferFlag { get; set; }
        public int FileIndex { get; set; }
        public ulong Offset { get; set; }
        public uint EncodedFileSize { get; set; }
        public ulong CompressedFileSize { get; set; }
        public ulong FileSize { get; set; }
        /// <summary>The name of the part file the entry lies in (<see cref="IsSplit"/>), "" for the archive's own file.</summary>
        public string Part { get; internal set; } = "";
        public void Encode(BinaryWriter pWriter) => throw new NotSupportedException("an index entry is read only");

        public override string ToString() =>
            $"{Ordinal} {Name} {Version} {(uint)BufferFlag:x8} {FileIndex} {Offset} {EncodedFileSize} {CompressedFileSize} {FileSize}{(Part == "" ? "" : " " + Part)}";
    }

    /// <summary>The entries the package's reader lists, in its order.</summary>
    public static Entry[] FromReader(M2dReader r) => FromFiles(r.Files, split: false);

    static Entry[] FromFiles(IReadOnlyList<PackFileEntry> files, bool split)
    {
        var list = new Entry[files.Count];
        for (int i = 0; i < list.Length; i++)
        {
            var e = files[i];
            var h = e.FileHeader;
            list[i] = new Entry
            {
                Name = e.Name.Replace('\\', '/'), Ordinal = i, Version = h.Version, BufferFlag = h.BufferFlag, FileIndex = h.FileIndex,
                Offset = h.Offset, EncodedFileSize = h.EncodedFileSize, CompressedFileSize = h.CompressedFileSize, FileSize = h.FileSize,
                Part = split ? e.Hash ?? "" : "",
            };
        }
        return list;
    }

    /// <summary>The package reader's own entry of <paramref name="e"/>.</summary>
    public static PackFileEntry PackageEntry(M2dReader r, Entry e)
    {
        if (e.Ordinal < r.Files.Count && r.Files[e.Ordinal].Name.Replace('\\', '/') == e.Name) return r.Files[e.Ordinal];
        return r.Files.Last(f => f.Name.Replace('\\', '/') == e.Name);
    }

    /// <summary>The package reader's own entry of the one <paramref name="h"/> holds the header of: the entry at its place in
    /// the list when the headers agree, else the last entry with the same place in the archive file and sizes.</summary>
    internal static PackFileEntry PackageEntry(M2dReader r, in Head h)
    {
        var o = h;
        bool Same(PackFileEntry f) => f.FileHeader.Offset == o.Offset && f.FileHeader.EncodedFileSize == o.EncodedFileSize
            && f.FileHeader.CompressedFileSize == o.CompressedFileSize && f.FileHeader.FileSize == o.FileSize;
        if (h.Ordinal < r.Files.Count && Same(r.Files[h.Ordinal])) return r.Files[h.Ordinal];
        return r.Files.Last(Same);
    }

    /// <summary>
    /// An entry's header fields as an open archive keeps them: a value in its name table, so no object per entry (the KMS
    /// data has 207k entries, the GMS2 data 272k). The name is the table's key; <see cref="Ordinal"/> is the entry's place in the
    /// package reader's list (the fallback read finds the package's own entry by it). FileIndex is not kept: no read uses it.
    /// </summary>
    internal readonly record struct Head
    {
        // two of the version's four bytes say all of it (the four magics differ in the last letter): with the part's number they
        // take the place the version had alone, so the table is no larger for the archives of one file
        readonly ushort version;
        const uint MagicEnd = MagicV1 & 0xffff0000;
        public PackVersion Version { get => (PackVersion)(MagicEnd | version); init => version = (ushort)(uint)value; }
        /// <summary>The place of the entry's part file in the open archive's list of them (0 where the archive is one file).</summary>
        public ushort Part { get; init; }
        public Encryption BufferFlag { get; init; }
        public uint EncodedFileSize { get; init; }
        public int Ordinal { get; init; }
        public ulong Offset { get; init; }
        public ulong CompressedFileSize { get; init; }
        public ulong FileSize { get; init; }

        public Head(Entry e, int part = 0)
        {
            Part = checked((ushort)part);
            Version = e.Version; BufferFlag = e.BufferFlag; EncodedFileSize = e.EncodedFileSize; Ordinal = e.Ordinal;
            Offset = e.Offset; CompressedFileSize = e.CompressedFileSize; FileSize = e.FileSize;
        }

        /// <summary>An index entry of these fields named <paramref name="name"/> (FileIndex 0: not kept).</summary>
        public Entry ToEntry(string name) => new()
        {
            Name = name, Ordinal = Ordinal, Version = Version, BufferFlag = BufferFlag, Offset = Offset,
            EncodedFileSize = EncodedFileSize, CompressedFileSize = CompressedFileSize, FileSize = FileSize,
        };
    }

    // The header sizes after the magic (CPackStreamVer1Data 0x3c, Ver2Data 0x34, Ver3Data 0x38; ms2filestring.h:60-93)
    // and the place of m_listSize in each (Ver1 and Ver2 after a 4-byte field and two 8-byte sizes, Ver3 after two 4-byte fields).
    const uint MagicV1 = 0x4632534d, MagicV2 = 0x4632534e, MagicV3 = 0x4632534f, MagicV4 = 0x46325350;

    /// <summary>
    /// The archive's index opens as the client opens it (CPackFile::Open @0x1406af680, ms2filestring.cpp:187): an index
    /// that is missing, shorter than its magic, of another magic, shorter than its version's header, or whose file list is
    /// empty opens no archive (the client returns 0 and the archive lists nothing). A client install can hold such a pair
    /// of empty files (XmlDebug.m2h/.m2d), which the package's reader cannot open: it maps the .m2d, and an empty file
    /// cannot be mapped.
    /// </summary>
    public static bool Opens(string m2h)
    {
        Span<byte> head = stackalloc byte[4 + 0x3c];
        int n;
        try
        {
            using var fs = new FileStream(m2h, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            n = fs.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if (n < 4) return false;
        int size, list;
        switch (BinaryPrimitives.ReadUInt32LittleEndian(head))
        {
            case MagicV1: size = 0x3c; list = 4 + 8 + 8; break;
            case MagicV2: size = 0x34; list = 4 + 8 + 8; break;
            case MagicV3: case MagicV4: size = 0x38; list = 4 + 4 + 8 + 8; break;
            default: return false;
        }
        if (n < 4 + size) return false;
        return BinaryPrimitives.ReadUInt64LittleEndian(head[(4 + list)..]) != 0;
    }

    /// <summary>The sibling file sharing <paramref name="path"/>'s base name with <paramref name="extension"/>, matched
    /// case-insensitively on case-sensitive file systems; null when absent.</summary>
    internal static string CompanionPath(string path, string extension)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var direct = Path.ChangeExtension(path, extension);
        if (File.Exists(direct)) return direct;
        if (OperatingSystem.IsWindows()) return null;
        var dir = Path.GetDirectoryName(direct);
        var name = Path.GetFileName(direct);
        return string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) ? null : PackSet.ResolveFile(dir, name);
    }

    /// <summary>Opens <see cref="M2dReader"/> for <paramref name="m2d"/>, bridging differing .m2d/.m2h casing (and
    /// non-lowercase .m2d extensions, which M2dReader treats as .m2h) on case-sensitive file systems via a short-lived
    /// symlink pair.</summary>
    internal static M2dReader OpenReader(string m2d, string m2h = null)
    {
        if (OperatingSystem.IsWindows())
            return new M2dReader(m2d.EndsWith(".m2d", StringComparison.Ordinal) ? m2d : Path.ChangeExtension(m2d, ".m2d"));
        m2h ??= CompanionPath(m2d, ".m2h");
        if (m2h == null || (m2d.EndsWith(".m2d", StringComparison.Ordinal)
            && string.Equals(m2h, Path.ChangeExtension(m2d, ".m2h"), StringComparison.Ordinal)))
            return new M2dReader(m2d);
        var tmp = Path.Combine(Path.GetTempPath(), "ms2-m2d-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var linkM2d = Path.Combine(tmp, "archive.m2d");
            var linkM2h = Path.Combine(tmp, "archive.m2h");
            File.CreateSymbolicLink(linkM2d, Path.GetFullPath(m2d));
            File.CreateSymbolicLink(linkM2h, Path.GetFullPath(m2h));
            return new M2dReader(linkM2d);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The archive's entries lie in part files, "&lt;archive&gt;_&lt;name&gt;.m2d" for the name each entry carries in the index
    /// (CMS2FileString::Open @0x1406bd250: versions 3 and 4; 1 and 2 are the one "&lt;archive&gt;.m2d", OpenSingle @0x1406bd810).
    /// </summary>
    internal static bool IsSplit(string m2h)
    {
        Span<byte> head = stackalloc byte[4];
        try
        {
            using var fs = new FileStream(m2h, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            return fs.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4 && BinaryPrimitives.ReadUInt32LittleEndian(head) is MagicV3 or MagicV4;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    /// <summary>The path of the part <paramref name="name"/> of the split archive with the index <paramref name="m2h"/> (an entry without
    /// a part name lies in the archive's own .m2d, as in the client), null when the file is not there.</summary>
    internal static string PartPath(string m2h, string name) =>
        PackSet.ResolveFile(Path.GetDirectoryName(m2h), PartName(m2h, name));

    internal static string PartName(string m2h, string name) =>
        Path.GetFileNameWithoutExtension(m2h) + (name == "" ? "" : "_" + name) + ".m2d";

    /// <summary>The entries of a split archive, from its index file alone. The package's reader has the versions' keys, but opens one
    /// data file and takes the header's list sizes for the table's: the six sizes stand in CPackStreamVer3Data's order
    /// (ms2filestring.h) as table compressed, table encoded, list size, list compressed, list encoded, table size.</summary>
    static Entry[] FromSplitIndex(string m2h)
    {
        using var br = new BinaryReader(new FileStream(m2h, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var s = IPackStream.CreateStream(br);
        (s.CompressedHeaderSize, s.EncodedHeaderSize, s.DataSize, s.HeaderSize) = (s.EncodedHeaderSize, s.DataSize, s.HeaderSize, s.CompressedHeaderSize);
        s.FileList.AddRange(PackFileEntry.CreateFileList(Encoding.UTF8.GetString(CryptoManager.DecryptFileString(s, br.BaseStream))));
        s.FileList.Sort();
        using var table = new BinaryReader(new MemoryStream(CryptoManager.DecryptFileTable(s, br.BaseStream)));
        s.InitFileList(table);
        return FromFiles(s.FileList, split: true);
    }

    static Entry[] Parse(string m2d)
    {
        var m2h = CompanionPath(m2d, ".m2h");
        if (m2h == null || !Opens(m2h)) return Array.Empty<Entry>();
        if (IsSplit(m2h)) return FromSplitIndex(m2h);
        using var r = OpenReader(m2d, m2h);
        return FromReader(r);
    }

    /// <summary>The entries of the archive at <paramref name="m2d"/> (archive-relative name <paramref name="archive"/>). A split archive
    /// has no such file: its index is the .m2h beside that name.</summary>
    public static Entry[] Load(PackSet packs, string archive, string m2d)
    {
        // The package's reader sets the opening thread's culture to en-US; the cached open does the same, so the threads
        // that open archives format and parse numbers as they do with the reader.
        CultureInfo.CurrentCulture = new CultureInfo("en-US");
        var store = CacheStore.Of?.Invoke(packs);
        string m2hHash = null, m2h = null;
        if (store != null && CacheStore.HashOf != null && (m2h = CompanionPath(m2d, ".m2h")) != null)
            try { m2hHash = CacheStore.HashOf(m2h); }
            catch (IOException) { }
        if (m2hHash == null) return Parse(m2d);
        bool split = IsSplit(m2h);
        var t = store.Get(Piece(archive), m2hHash, split ? SplitBuild : Build, () => Parse(m2d), split ? WriteSplit : Write, split ? ReadSplit : Read, Diff,
            out var outcome, onlyConfig: true);
        CacheStore.Logged?.Invoke(outcome);
        return t;
    }

    /// <summary>Writes the index file of the archive when it is not there (the setup step); true when it was built.</summary>
    public static bool BuildCache(string archive, string m2d, CacheStore store)
    {
        var m2h = CompanionPath(m2d, ".m2h");
        var m2hHash = m2h == null ? null : CacheStore.HashOf?.Invoke(m2h);
        if (m2hHash == null) return false;
        bool split = IsSplit(m2h);
        return store.Ensure(Piece(archive), m2hHash, split ? SplitBuild : Build, () => Parse(m2d), split ? WriteSplit : Write, onlyConfig: true);
    }

    /// <summary>The archives of a data folder: each .m2h with its .m2d or of a split archive, as the folder-relative name without extension. A folder
    /// whose name starts with "!" (the GMS2 data's "!backup" holds an older Xml.m2d) is skipped by our pack naming (PackSet names
    /// its archives by their own path, "Xml", "Resource/Exported"; no KMS data has a "!" folder); it is not a rule of the client.</summary>
    public static IEnumerable<string> Archives(string dataDir)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive };
        var m2ds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in Directory.EnumerateFiles(dataDir, "*.m2d", opts))
            m2ds.Add(Path.GetRelativePath(dataDir, Path.ChangeExtension(d, null)).Replace('\\', '/'));
        var m2hs = Directory.EnumerateFiles(dataDir, "*.m2h", opts)
            .Select(h => (Name: Path.GetRelativePath(dataDir, Path.ChangeExtension(h, null)).Replace('\\', '/'), File: h))
            .Where(n => !n.Name.Split('/').Any(part => part.StartsWith('!')) && (m2ds.Contains(n.Name) || IsSplit(n.File)))
            .Select(n => n.Name)
            .OrderBy(n => n, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var rel in m2hs)
            if (seen.Add(rel)) list.Add(rel);
        return list;
    }

    static string Piece(string archive) => "index-" + archive.Replace('\\', '/').Replace('/', '_').ToLowerInvariant();

    /// <summary>What the index files hold: bump when an edit to this file changes an index's bytes (TableFormTests hashes the
    /// file and fails until it is bumped or the new hash recorded). The build part of the key is this and the archive reader
    /// package's build, not Ms2.Formats' own: a game update that leaves this file as it was reads every index as before.</summary>
    internal const int FormVersion = 1;

    internal static string Build => "form" + FormVersion + "," + PackageBuild;

    /// <summary>The same for a split archive's index: the entries' part files, then the body of the other archives.</summary>
    internal const int SplitFormVersion = 1;

    internal static string SplitBuild => "split" + SplitFormVersion + "form" + FormVersion + "," + PackageBuild;

    static string PackageBuild => typeof(M2dReader).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];

    // The parts' names (count, then each as BinaryWriter writes a string), then two bytes per entry, the place of its part
    // among them, then the entries as Write puts them.
    static byte[] WriteSplit(Entry[] list)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        var parts = PartNames(list, out var at);
        w.Write((ushort)parts.Length);
        foreach (var p in parts) w.Write(p);
        w.Write(list.Length);
        foreach (var i in at) w.Write((ushort)i);
        w.Write(Write(list));
        w.Flush();
        return ms.ToArray();
    }

    static Entry[] ReadSplit(byte[] body)
    {
        using var r = new BinaryReader(new MemoryStream(body, false), Encoding.UTF8);
        try
        {
            var parts = new string[r.ReadUInt16()];
            for (int i = 0; i < parts.Length; i++) parts[i] = r.ReadString();
            int count = r.ReadInt32();
            if (count < 0 || count > body.Length / 48) throw new InvalidDataException("index: bad entry count");
            int at = (int)r.BaseStream.Position;
            var list = Read(body[(at + count * 2)..]);
            if (list.Length != count) throw new InvalidDataException("index: two entry counts");
            for (int i = 0; i < count; i++) list[i].Part = parts[BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(at + i * 2))];
            return list;
        }
        catch (Exception e) when (e is EndOfStreamException or IndexOutOfRangeException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("index: bad part list", e);
        }
    }

    /// <summary>The part files the entries name, each once in the entries' order, and each entry's place among them.</summary>
    internal static string[] PartNames(Entry[] list, out int[] at)
    {
        var names = new List<string>();
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        at = new int[list.Length];
        for (int i = 0; i < list.Length; i++)
        {
            if (!known.TryGetValue(list[i].Part, out int n))
            {
                known[list[i].Part] = n = names.Count;
                names.Add(list[i].Part);
            }
            at[i] = n;
        }
        if (names.Count > ushort.MaxValue) throw new InvalidDataException("index: more part files than an archive has");
        return names.ToArray();
    }

    // The body: the entry count, then per entry the header fields and the name, stored as the length of the prefix it
    // shares with the previous name plus the rest (UTF-8): names are listed folder by folder, so most of each is shared.
    static byte[] Write(Entry[] list)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.UTF8);
        w.Write(list.Length);
        byte[] prev = Array.Empty<byte>();
        foreach (var e in list)
        {
            w.Write((uint)e.Version);
            w.Write((uint)e.BufferFlag);
            w.Write(e.FileIndex);
            w.Write(e.Offset);
            w.Write(e.EncodedFileSize);
            w.Write(e.CompressedFileSize);
            w.Write(e.FileSize);
            var name = Encoding.UTF8.GetBytes(e.Name);
            int shared = 0, max = Math.Min(Math.Min(prev.Length, name.Length), ushort.MaxValue);
            while (shared < max && prev[shared] == name[shared]) shared++;
            // a cut inside a multi-byte character would still decode right (the bytes are joined before decoding)
            w.Write((ushort)shared);
            w.Write(name.Length - shared);
            w.Write(name, shared, name.Length - shared);
            prev = name;
        }
        w.Flush();
        return ms.ToArray();
    }

    static Entry[] Read(byte[] body)
    {
        var s = body.AsSpan();
        int o = 0;
        int count = BinaryPrimitives.ReadInt32LittleEndian(s);
        o += 4;
        if (count < 0 || count > body.Length / 46) throw new InvalidDataException("index: bad entry count");
        var list = new Entry[count];
        var name = new byte[256];
        int len = 0;
        for (int i = 0; i < count; i++)
        {
            if (o + 46 > body.Length) throw new InvalidDataException("index: short body");
            var version = (PackVersion)BinaryPrimitives.ReadUInt32LittleEndian(s[o..]);
            var flag = (Encryption)BinaryPrimitives.ReadUInt32LittleEndian(s[(o + 4)..]);
            int fileIndex = BinaryPrimitives.ReadInt32LittleEndian(s[(o + 8)..]);
            ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(s[(o + 12)..]);
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(s[(o + 20)..]);
            ulong compressed = BinaryPrimitives.ReadUInt64LittleEndian(s[(o + 24)..]);
            ulong size = BinaryPrimitives.ReadUInt64LittleEndian(s[(o + 32)..]);
            int shared = BinaryPrimitives.ReadUInt16LittleEndian(s[(o + 40)..]);
            int rest = BinaryPrimitives.ReadInt32LittleEndian(s[(o + 42)..]);
            o += 46;
            if (shared > len || rest < 0 || o + rest > body.Length) throw new InvalidDataException("index: bad name");
            if (shared + rest > name.Length) Array.Resize(ref name, Math.Max(name.Length * 2, shared + rest));
            s.Slice(o, rest).CopyTo(name.AsSpan(shared));
            o += rest;
            len = shared + rest;
            list[i] = new Entry
            {
                Name = Encoding.UTF8.GetString(name, 0, len), Ordinal = i, Version = version, BufferFlag = flag, FileIndex = fileIndex,
                Offset = offset, EncodedFileSize = encoded, CompressedFileSize = compressed, FileSize = size,
            };
        }
        if (o != body.Length) throw new InvalidDataException("index: trailing bytes");
        return list;
    }

    static string Diff(Entry[] a, Entry[] b)
    {
        if (a.Length != b.Length) return $"{a.Length} entries vs {b.Length}";
        for (int i = 0; i < a.Length; i++)
            if (a[i].ToString() != b[i].ToString()) return $"entry {i}: {a[i]} vs {b[i]}";
        return null;
    }
}
