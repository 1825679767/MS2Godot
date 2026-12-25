using Maple2.File.IO;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>An archive's list read from its own index file lists and reads what the package reader's open does.</summary>
[DataFixture]
public class PackIndexTests
{
    [Test]
    public void ABackupFolderIsNotAnArchive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ms2-arch-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var f in new[] { "Xml", "Resource/Exported", "!backup/Xml" })
                foreach (var ext in new[] { ".m2d", ".m2h" })
                {
                    var p = Path.Combine(dir, f + ext);
                    Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                    File.WriteAllBytes(p, new byte[1]);
                }
            Assert.That(PackIndex.Archives(dir), Is.EqualTo(new[] { "Resource/Exported", "Xml" }));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Every archive of the client: the list read from the .m2h itself holds the entries the package's reader lists, in its order.</summary>
    [Test]
    [GameData]
    public void EveryListIsThePackageReaders()
    {
        var data = DataSets.Dir();
        // an install can hold an index the client does not open (KMS2_DEV: empty XmlDebug): it lists nothing and has no map to read (EmptyArchiveTests)
        var archives = PackIndex.Archives(data).Where(a => PackIndex.Opens(Path.Combine(data, a + ".m2h"))).ToList();
        archives.RemoveAll(a => PackIndex.IsSplit(Path.Combine(data, a + ".m2h")));   // the package opens no archive of several files (SplitArchiveTests)
        Assert.That(archives, Does.Contain("Xml").And.Contain("Resource/Gfx"));
        using var packs = new PackSet(data);
        var rnd = new Random(5);
        int entries = 0;
        foreach (var a in archives)
        {
            using var reader = new M2dReader(Path.Combine(data, a + ".m2d"));
            var want = PackIndex.FromReader(reader);
            var got = ArchiveList.Read(Path.Combine(data, a + ".m2h"));
            Assert.That(got, Is.Not.Null, $"{a}: not laid out as the client's");
            Assert.That(got.Length, Is.EqualTo(want.Length), a);
            for (int i = 0; i < want.Length; i++)
                if (got[i].ToString() != want[i].ToString()) Assert.Fail($"{a} entry {i}: {got[i]} vs {want[i]}");
            entries += want.Length;

            // the name table as the reader's open built it (the first spelling of a name keeps its place)
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < want.Length; i++) byName[want[i].Name] = i;
            Assert.That(packs.List(a), Is.EqualTo(byName.Keys), a);
            foreach (var f in reader.Files.OrderBy(_ => rnd.Next()).Take(25))
            {
                var n = f.Name.Replace('\\', '/');
                Assert.That(packs.Exists(a, n), Is.True, $"{a}: {n}");
                Assert.That(packs.FindByFileName(a, Path.GetFileName(n)),
                    Is.EqualTo(want.First(m => string.Equals(Path.GetFileName(m.Name), Path.GetFileName(n), StringComparison.OrdinalIgnoreCase)).Name), $"{a}: {n}");
                if (f.FileHeader.FileSize > 0 && f.FileHeader.FileSize < 4 << 20 && ((uint)f.FileHeader.BufferFlag & 0xff000000) != 0xff000000)
                    Assert.That(packs.Read(a, n), Is.EqualTo(reader.GetBytes(f)), $"{a}: {n}");
            }
        }
        TestContext.Progress.WriteLine($"{data}: {archives.Count} archives, {entries} entries");
    }

    /// <summary>An index cut short, or with a changed byte in it, gives no list or one that fails to read: never other entries.</summary>
    [Test]
    [GameData]
    public void ADamagedListIsNotRead()
    {
        var data = DataSets.Dir();
        // the smallest index of the client
        var m2h = PackIndex.Archives(data).Select(a => Path.Combine(data, a + ".m2h")).Where(PackIndex.Opens).OrderBy(f => new FileInfo(f).Length).First();
        var whole = File.ReadAllBytes(m2h);
        var want = ArchiveList.Read(m2h).Select(e => e.ToString()).ToList();
        var copy = Path.Combine(Path.GetTempPath(), "ms2-list-" + Guid.NewGuid().ToString("N") + ".m2h");
        try
        {
            foreach (int length in new[] { 4, 30, 70, whole.Length / 2, whole.Length - 1 })
            {
                File.WriteAllBytes(copy, whole[..length]);
                Assert.That(Listed(copy), Is.Null, $"{length} of {whole.Length} bytes");
            }
            for (int at = 70; at < whole.Length; at += Math.Max(1, whole.Length / 40))
            {
                var bytes = (byte[])whole.Clone();
                bytes[at] = bytes[at] == (byte)'A' ? (byte)'B' : (byte)'A';
                File.WriteAllBytes(copy, bytes);
                var got = Listed(copy);
                Assert.That(got == null || got.SequenceEqual(want), Is.True, $"byte {at} changed");
            }
        }
        finally { File.Delete(copy); }
    }

    static List<string> Listed(string m2h)
    {
        try { return ArchiveList.Read(m2h)?.Select(e => e.ToString()).ToList(); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException) { return null; }
    }
}
