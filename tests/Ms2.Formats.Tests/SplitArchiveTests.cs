using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Maple2.File.IO.Crypto.Common;
using Maple2.File.IO.Crypto.Keys;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Archives whose entries lie in several part files beside one index (versions 3 and 4, the Chinese client's big archives;
/// CMS2FileString::Open @0x1406bd250). The archives here are made by the test, so it runs without any game data.
/// </summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public class SplitArchiveTests
{
    const uint Plain = 0, Zlib = 9, Aes = 0xee000000, AesZlib = Aes | Zlib, Xor = 0xff000000, XorZlib = Xor | Zlib;

    sealed record File_(string Name, string Part, uint Flag, byte[] Bytes, int Wrong = 0);

    string root;

    [SetUp]
    public void NewDataDir()
    {
        root = Path.Combine(Path.GetTempPath(), "ms2-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Resource", "Model"));
    }

    [TearDown]
    public void DeleteDataDir()
    {
        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        Directory.Delete(root, true);
    }

    static byte[] Bytes(int seed, int n)
    {
        var b = new byte[n];
        new Random(seed).NextBytes(b.AsSpan(0, n / 2));   // half noise, half zeros: deflates, and to a length of its own
        return b;
    }

    static readonly File_[] Files =
    {
        new("map/a.nif", "0b9", AesZlib, Bytes(1, 5000)),
        new("map/b.nif", "0b9", Aes, Bytes(2, 333)),
        new("map/c.nif", "f21", Zlib, Bytes(3, 9000)),
        new("map/d.nif", "f21", Plain, Bytes(4, 70)),
        new("movie/e.usm", "f21", Xor, Bytes(5, 6001)),
        new("movie/f.usm", "77a", XorZlib, Bytes(6, 4099)),
        new("own.txt", "", AesZlib, Encoding.UTF8.GetBytes("in the archive's own file")),
    };

    static byte[] Deflate(byte[] b)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(b);
        return ms.ToArray();
    }

    // AES-CTR (the counter is the iv, big-endian) as base64 text, keyed by the size before the coding: the reader's way backwards
    static byte[] Encrypt(PackVersion v, byte[] b)
    {
        CipherKeys.GetKeyAndIV(v, (uint)b.Length, out var key, out var iv);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key;
        var o = (byte[])b.Clone();
        for (int at = 0; at < o.Length; at += 16)
        {
            var ks = aes.EncryptEcb(iv, PaddingMode.None);
            for (int i = at; i < Math.Min(o.Length, at + 16); i++) o[i] ^= ks[i - at];
            for (int k = 15; k >= 0 && ++iv[k] == 0; k--) { }
        }
        return Encoding.ASCII.GetBytes(Convert.ToBase64String(o));
    }

    static (byte[] Encoded, int Packed) Encode(PackVersion v, uint flag, byte[] b)
    {
        var packed = (flag & Zlib) == Zlib ? Deflate(b) : b;
        if ((flag & Xor) == Xor)
        {
            var x = (byte[])packed.Clone();
            PackSet.Xor(v, x);
            return (x, packed.Length);
        }
        return ((flag & Aes) == Aes ? Encrypt(v, packed) : packed, packed.Length);
    }

    /// <summary>Writes the archive: CPackStreamVer3Data (ms2filestring.h), the file list, the table; each part with its entries in order.</summary>
    void WriteArchive(string archive, PackVersion v, IReadOnlyList<File_> files, Func<string, string> relist = null, Action<byte[]> retable = null, Action<byte[]> rehead = null)
    {
        var path = Path.Combine(root, archive);
        var parts = new Dictionary<string, MemoryStream>();
        var table = new MemoryStream();
        var tw = new BinaryWriter(table);
        var list = new StringBuilder();
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            if (!parts.TryGetValue(f.Part, out var part)) parts[f.Part] = part = new MemoryStream();
            var (enc, packed) = Encode(v, f.Flag, f.Bytes);
            tw.Write(f.Flag); tw.Write(i + 1); tw.Write((uint)enc.Length); tw.Write(0);
            tw.Write((ulong)packed); tw.Write((ulong)(f.Bytes.Length + f.Wrong)); tw.Write((ulong)part.Position);
            part.Write(enc);
            list.Append(f.Part == "" ? $"{i + 1},{f.Name}\r\n" : $"{i + 1},{f.Part},{f.Name}\r\n");
        }
        var l = Encoding.UTF8.GetBytes(relist == null ? list.ToString() : relist(list.ToString()));
        var rows = table.ToArray();
        retable?.Invoke(rows);
        var (le, lp) = Encode(v, AesZlib, l);
        var (te, tp) = Encode(v, AesZlib, rows);
        using (var w = new BinaryWriter(File.Create(path + ".m2h")))
        {
            w.Write((uint)v); w.Write(files.Count); w.Write(0);
            w.Write((ulong)tp); w.Write((ulong)te.Length);
            w.Write((ulong)l.Length); w.Write((ulong)lp); w.Write((ulong)le.Length);
            w.Write((ulong)table.Length);
            w.Write(le); w.Write(te);
        }
        if (rehead != null)
        {
            var all = File.ReadAllBytes(path + ".m2h");
            rehead(all);
            File.WriteAllBytes(path + ".m2h", all);
        }
        foreach (var (name, ms) in parts) File.WriteAllBytes(path + (name == "" ? "" : "_" + name) + ".m2d", ms.ToArray());
    }

    const string Map = "Resource/Model/Map";

    static void ReadsAll(PackSet packs, string archive = Map, Func<File_, bool> only = null)
    {
        foreach (var f in Files.Where(only ?? (_ => true)))
        {
            Assert.That(packs.Read(archive, f.Name.ToUpperInvariant()), Is.EqualTo(f.Bytes), f.Name);
            using var s = packs.OpenRead(archive, f.Name);
            var ms = new MemoryStream();
            s.CopyTo(ms);
            Assert.That(ms.ToArray(), Is.EqualTo(f.Bytes), f.Name + " (stream)");
            var r = packs.ReadRented(archive, f.Name, out int n, out bool rented);
            Assert.That(r.AsSpan(0, n).ToArray(), Is.EqualTo(f.Bytes), f.Name + " (rented)");
            if (rented) PackSet.Return(r);
        }
    }

    [TestCase(PackVersion.OS2F)]
    [TestCase(PackVersion.PS2F)]
    public void EveryEntryReadsFromItsPart(PackVersion v)
    {
        WriteArchive(Map, v, Files);
        using var packs = new PackSet(root);
        Assert.That(packs.List(Map), Is.EqualTo(Files.Select(f => f.Name)));
        Assert.That(packs.FindByFileName(Map, "E.USM"), Is.EqualTo("movie/e.usm"));
        ReadsAll(packs);
        Assert.That(packs.MissingPart(), Is.Null);
        Assert.That(PackIndex.Archives(root), Is.EqualTo(new[] { Map }));
        Assert.That(packs.FilesOf(Map).Select(Path.GetFileName), Is.EqualTo(new[] { "Map_0b9.m2d", "Map_f21.m2d", "Map_77a.m2d", "Map.m2d", "Map.m2h" }));
    }

    [Test]
    public void AnArchiveOfOneFileNamesItsTwoFilesUnopened()
    {
        using var packs = new PackSet(root);
        Assert.That(packs.FilesOf("Resource/Exported"), Is.EqualTo(new[] { ".m2d", ".m2h" }.Select(e => Path.Combine(root, "Resource", "Exported" + e))));
        Assert.That(packs.MissingPart(), Is.Null);
    }

    /// <summary>An entry whose stored size is not the inflated one goes to the package's own reader, which is handed the entry alone.</summary>
    [Test]
    public void ThePackagesReadTakesAnEntryOfAPart()
    {
        WriteArchive(Map, PackVersion.PS2F, new[] { Files[0], Files[1] with { Name = "x" }, Files[0] with { Name = "y", Bytes = Files[2].Bytes, Wrong = 1 } });
        File.SetAttributes(Path.Combine(root, Map + "_0b9.m2d"), FileAttributes.ReadOnly);
        using var packs = new PackSet(root);
        long before = PackSet.Fallbacks;
        Assert.That(packs.Read(Map, "y"), Is.EqualTo(Files[2].Bytes));
        Assert.That(PackSet.Fallbacks, Is.EqualTo(before + 1));
    }

    [Test]
    public void ReadOnlyPartsAndOtherLetterCasesRead()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        var dir = Path.Combine(root, "Resource", "Model");
        File.Move(Path.Combine(dir, "Map_f21.m2d"), Path.Combine(dir, "map_F21.M2D"));
        File.Move(Path.Combine(dir, "Map.m2h"), Path.Combine(dir, "MAP.m2h"));
        foreach (var f in Directory.GetFiles(dir)) File.SetAttributes(f, FileAttributes.ReadOnly);
        using var packs = new PackSet(root);
        ReadsAll(packs);
        Assert.That(packs.MissingPart(), Is.Null);
    }

    /// <summary>A folder whose files are links to files kept elsewhere holds all its parts; a link that leads nowhere is a missing one.</summary>
    [Test]
    [Platform(Exclude = "Win", Reason = "making a link needs rights there")]
    public void PartsThatAreLinksRead()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        var kept = Directory.CreateDirectory(Path.Combine(root, "kept")).FullName;
        foreach (var f in Directory.GetFiles(Path.Combine(root, "Resource", "Model"), "Map*"))
        {
            var target = Path.Combine(kept, Path.GetFileName(f) + ".bin");
            File.Move(f, target);
            File.CreateSymbolicLink(f, target);
        }
        using (var packs = new PackSet(root))
        {
            ReadsAll(packs);
            Assert.That(packs.MissingPart(), Is.Null);
        }
        File.Delete(Path.Combine(kept, "Map_f21.m2d.bin"));
        using (var packs = new PackSet(root)) Assert.That(packs.MissingPart(), Is.EqualTo("Resource/Model/Map_f21.m2d"));
    }

    [Test]
    public void AMissingPartIsNamedAndTheOthersRead()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        File.Delete(Path.Combine(root, Map + "_f21.m2d"));
        using var packs = new PackSet(root);
        Assert.That(packs.MissingPart(), Is.EqualTo("Resource/Model/Map_f21.m2d"));
        foreach (var f in Files.Where(f => f.Part == "f21"))
        {
            Assert.That(packs.Exists(Map, f.Name), Is.True);
            Assert.That(() => packs.Read(Map, f.Name), Throws.InstanceOf<FileNotFoundException>().With.Property("FileName").EndsWith("Map_f21.m2d"), f.Name);
        }
        ReadsAll(packs, only: f => f.Part != "f21");
        Assert.That(packs.FilesOf(Map).Count(File.Exists), Is.EqualTo(4));
    }

    [Test]
    public void ACutPartFailsItsOwnEntriesOnly()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        using (var fs = File.OpenWrite(Path.Combine(root, Map + "_0b9.m2d"))) fs.SetLength(fs.Length - 1);
        using var packs = new PackSet(root);
        Assert.That(() => packs.Read(Map, "map/b.nif"), Throws.InstanceOf<InvalidDataException>());
        ReadsAll(packs, only: f => f.Name != "map/b.nif");
    }

    /// <summary>A part a copy or a download left short is named as one that is missing is: the check of a picked folder asks this.</summary>
    [Test]
    public void ACutPartIsNamed()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        using (var fs = File.OpenWrite(Path.Combine(root, Map + "_f21.m2d"))) fs.SetLength(fs.Length - 1);
        using var packs = new PackSet(root);
        Assert.That(packs.MissingPart(), Is.EqualTo("Resource/Model/Map_f21.m2d"));
    }

    /// <summary>Two parts in each other's place, as two versions' files mixed in one folder are: the reads say which file, in one
    /// kind of exception, and give no wrong bytes.</summary>
    [Test]
    public void SwappedPartsAreSaidToBeWrong()
    {
        var files = new[] { Files[0], Files[0] with { Name = "map/z.nif", Part = "f21", Bytes = Bytes(9, 5400) }, Files[1] with { Name = "map/y.nif", Part = "0b9", Bytes = Bytes(8, 900) } };
        WriteArchive(Map, PackVersion.OS2F, files);
        string a = Path.Combine(root, Map + "_0b9.m2d"), b = Path.Combine(root, Map + "_f21.m2d");
        File.Move(a, a + "x"); File.Move(b, a); File.Move(a + "x", b);
        using var packs = new PackSet(root);
        foreach (var f in files)
            Assert.That(() => packs.Read(Map, f.Name), Throws.InstanceOf<InvalidDataException>().With.Message.Contains("Map"), f.Name);
    }

    static readonly TestCaseData[] BadLists =
    {
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "1,0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(two entries of one number)" },
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "0,0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(number 0)" },
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "2000000000,0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(number out of range)" },
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "-2,0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(number below 0)" },
        new TestCaseData((Func<string, string>)(l => l[..l.IndexOf("3,")]), null, null) { TestName = "ADamagedIndexSaysSo(names missing)" },
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "2,/../../0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(part outside the folder)" },
        new TestCaseData((Func<string, string>)(l => l.Replace("2,0b9,", "2,..\\0b9,")), null, null) { TestName = "ADamagedIndexSaysSo(part outside the folder, other slash)" },
        new TestCaseData(null, (Action<byte[]>)(t => BinaryPrimitives.WriteInt32LittleEndian(t.AsSpan(4), 7000)), null) { TestName = "ADamagedIndexSaysSo(header number out of range)" },
        new TestCaseData(null, null, (Action<byte[]>)(h => BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(4 + 0x18), 1UL << 40))) { TestName = "ADamagedIndexSaysSo(list of a terabyte)" },
        new TestCaseData(null, null, (Action<byte[]>)(h => BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(4 + 0x18), int.MaxValue))) { TestName = "ADamagedIndexSaysSo(list of two gigabytes)" },
        new TestCaseData(null, null, (Action<byte[]>)(h => BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(4 + 0x30), 0x28UL << 30))) { TestName = "ADamagedIndexSaysSo(table of forty gigabytes)" },
        new TestCaseData(null, null, (Action<byte[]>)(h => BinaryPrimitives.WriteUInt64LittleEndian(h.AsSpan(4 + 0x10), ulong.MaxValue))) { TestName = "ADamagedIndexSaysSo(coded table past the file)" },
    };

    /// <summary>An index that does not hold together opens nothing: one exception that names the file, and no memory by a size it states.</summary>
    [TestCaseSource(nameof(BadLists))]
    public void ADamagedIndexSaysSo(Func<string, string> relist, Action<byte[]> retable, Action<byte[]> rehead)
    {
        WriteArchive(Map, PackVersion.OS2F, Files, relist, retable, rehead);
        long bytes = Alloc.Least(() =>
        {
            using var packs = new PackSet(root);
            Assert.That(() => packs.List(Map), Throws.InstanceOf<InvalidDataException>().With.Message.Contains("Map.m2h"));
        });
        Assert.That(bytes, Is.LessThan(8 << 20));
    }

    /// <summary>The index cut at every length and with every byte changed once: it lists nothing, reads as it was, or says it is damaged.</summary>
    [Test]
    public void AnyDamageToTheIndexIsAnswered()
    {
        WriteArchive(Map, PackVersion.PS2F, Files);
        var path = Path.Combine(root, Map + ".m2h");
        var good = File.ReadAllBytes(path);
        var other = new List<string>();
        void Try(byte[] bytes, string what)
        {
            File.WriteAllBytes(path, bytes);
            using var packs = new PackSet(root);
            try
            {
                foreach (var name in packs.List(Map).ToList())
                    try { packs.Read(Map, name); }
                    catch (Exception e) when (e is IOException or InvalidDataException) { }
            }
            catch (InvalidDataException) { }
            catch (FileNotFoundException) { }                  // the magic of an archive of one file, which is not there
            catch (Exception e) { other.Add($"{what}: {e.GetType().Name} {e.Message}"); }
        }
        for (int n = 0; n < good.Length; n++) Try(good[..n], "cut at " + n);
        for (int i = 0; i < good.Length; i++) { var b = (byte[])good.Clone(); b[i] ^= (byte)(1 + i * 37 % 255); Try(b, "byte " + i); }
        Assert.That(other, Is.Empty);
    }

    /// <summary>An entry past the first four gigabytes of its part (the file has a hole there, no such space is taken).</summary>
    [Test]
    public void AnEntryPastFourGigabytesReads()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("makes a file with a hole");
        const long far = 5L << 30;
        WriteArchive(Map, PackVersion.OS2F, Files, retable: t => BinaryPrimitives.WriteInt64LittleEndian(t.AsSpan(0x28 + 0x20), far));
        var path = Path.Combine(root, Map + "_0b9.m2d");
        var all = File.ReadAllBytes(path);
        int at = Encode(PackVersion.OS2F, AesZlib, Files[0].Bytes).Encoded.Length;
        using (var fs = File.OpenWrite(path)) { fs.Position = far; fs.Write(all.AsSpan(at)); }
        using var packs = new PackSet(root);
        ReadsAll(packs);
        Assert.That(packs.MissingPart(), Is.Null);
    }

    [Test]
    public void ManyThreadsReadOneSet()
    {
        WriteArchive(Map, PackVersion.OS2F, Files);
        using var packs = new PackSet(root);
        Parallel.For(0, 2000, i =>
        {
            var f = Files[i % Files.Length];
            if (!packs.Read(Map, f.Name).AsSpan().SequenceEqual(f.Bytes)) throw new Exception(f.Name);
        });
    }

    [Test]
    public void DisposeClosesTheParts()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("counts /proc/self/fd");
        WriteArchive(Map, PackVersion.OS2F, Files);
        int Open() => Directory.GetFiles("/proc/self/fd").Count(f => { try { return new FileInfo(f).LinkTarget?.StartsWith(root) == true; } catch (IOException) { return false; } });
        var packs = new PackSet(root);
        packs.List(Map);
        Assert.That(Open(), Is.Zero, "no part is opened before a read from it");
        ReadsAll(packs);
        Assert.That(Open(), Is.EqualTo(4));
        packs.Dispose();
        Assert.That(Open(), Is.Zero);
    }

    /// <summary>The data set's own split archives (the Chinese files have eight; the Korean and global ones none): every part is there and
    /// a sample of each part's entries reads to its stored size without the package's reader.</summary>
    [Test]
    [GameData]
    public void EveryPartOfTheDataReads()
    {
        var data = DataSets.Dir();
        var archives = PackIndex.Archives(data).Where(a => PackIndex.IsSplit(Path.Combine(data, a + ".m2h"))).ToList();
        if (archives.Count == 0) Assert.Ignore("no archive of several files in this data");
        using var packs = new PackSet(data);
        Assert.That(packs.MissingPart(), Is.Null);
        long before = PackSet.Fallbacks;
        var bad = new List<string>();
        foreach (var a in archives)
            foreach (var part in packs.List(a).Select(n => (Name: n, Entry: packs.EntryOf(a, n))).GroupBy(e => e.Entry.Part))
                foreach (var (name, e) in part.OrderBy(e => e.Entry.FileSize).Where((_, i) => i % Math.Max(1, part.Count() / 5) == 0))
                    if (e.FileSize < 32 << 20 && packs.Read(a, name).Length != (int)e.FileSize) bad.Add($"{a}_{part.Key}: {name}");
        Assert.That(bad, Is.Empty);
        Assert.That(PackSet.Fallbacks, Is.EqualTo(before));
    }

    [Test]
    public void AnEntrysHeaderTakesFortyBytes() =>
        Assert.That(System.Runtime.CompilerServices.Unsafe.SizeOf<PackIndex.Head>(), Is.EqualTo(40), "the part's place takes no room of its own");
}
