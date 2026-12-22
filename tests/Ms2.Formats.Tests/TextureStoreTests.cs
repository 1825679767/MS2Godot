using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The store of textures converted for a device without block-compressed (BC) textures.</summary>
public class TextureStoreTests
{
    string dir;

    [SetUp]
    public void SetUp() => dir = Directory.CreateTempSubdirectory("texstore").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(dir, true);

    static TextureStore.Texture Make(int w, int h, bool mips, TextureStore.Layout layout, int seed)
    {
        var b = new byte[TextureStore.LengthOf(w, h, mips, layout)];
        new Random(seed).NextBytes(b);
        return new(w, h, mips, layout, b);
    }

    [TestCase(256, 128, true, TextureStore.Layout.Etc2Rgb8)]
    [TestCase(128, 128, false, TextureStore.Layout.Etc2Rgba8)]
    [TestCase(4, 512, true, TextureStore.Layout.Etc2Rgba8)]
    public void AWrittenTextureReadsBack(int w, int h, bool mips, TextureStore.Layout layout)
    {
        var store = new TextureStore(dir, long.MaxValue);
        var key = TextureStore.KeyOf(new byte[] { 1, 2, 3 });
        Assert.That(store.Read(key), Is.Null);
        var t = Make(w, h, mips, layout, 1);
        store.Write(key, t);
        var r = store.Read(key);
        Assert.That(r, Is.Not.Null);
        Assert.That((r.Value.Width, r.Value.Height, r.Value.Mipmaps, r.Value.Layout), Is.EqualTo((w, h, mips, layout)));
        Assert.That(r.Value.Bytes, Is.EqualTo(t.Bytes));
        Assert.That(store.Read(TextureStore.KeyOf(new byte[] { 1, 2, 4 })), Is.Null, "another file's key");
    }

    // 256x128 with its chain: 256x128 .. 1x1, 8 bytes a block; the levels below 4 pixels still take a block
    [Test]
    public void TheLengthCountsEveryLevel()
    {
        Assert.That(TextureStore.LengthOf(8, 8, true, TextureStore.Layout.Etc2Rgb8), Is.EqualTo(8 * (4 + 1 + 1 + 1)));
        Assert.That(TextureStore.LengthOf(8, 2, true, TextureStore.Layout.Etc2Rgba8), Is.EqualTo(16 * (2 + 1 + 1 + 1)));
        Assert.That(TextureStore.LengthOf(8, 8, false, TextureStore.Layout.Etc2Rgba8), Is.EqualTo(16 * 4));
    }

    [Test]
    public void ATextureOfTheWrongLengthIsNotWritten()
    {
        var store = new TextureStore(dir, long.MaxValue);
        Assert.Throws<ArgumentException>(() => store.Write(TextureStore.KeyOf(default), new(8, 8, true, TextureStore.Layout.Etc2Rgb8, new byte[32])));
    }

    [Test]
    public void ADamagedFileReadsAsNone()
    {
        var store = new TextureStore(dir, long.MaxValue);
        var key = TextureStore.KeyOf(new byte[] { 9 });
        store.Write(key, Make(64, 64, true, TextureStore.Layout.Etc2Rgb8, 2));
        var path = store.PathOf(key);
        var b = File.ReadAllBytes(path);
        b[^5] ^= 0x40;
        File.WriteAllBytes(path, b);
        Assert.That(store.Read(key), Is.Null);
        File.WriteAllBytes(path, b.AsSpan(0, b.Length / 2).ToArray());
        Assert.That(store.Read(key), Is.Null);
    }

    [Test]
    public void PastTheLimitTheLeastRecentlyUsedGoFirst()
    {
        var keys = Enumerable.Range(0, 10).Select(i => TextureStore.KeyOf(new[] { (byte)i })).ToArray();
        var all = new TextureStore(dir, long.MaxValue);
        for (int i = 0; i < keys.Length; i++)
        {
            all.Write(keys[i], Make(64, 64, false, TextureStore.Layout.Etc2Rgba8, i));
            File.SetLastWriteTimeUtc(all.PathOf(keys[i]), DateTime.UtcNow.AddDays(-20 + i));
        }
        long one = new FileInfo(all.PathOf(keys[0])).Length;
        Assert.That(all.Trim(), Is.Zero, "under the limit nothing goes");
        Assert.That(all.Read(keys[0]), Is.Not.Null);   // used again: the newest now
        var store = new TextureStore(dir, one * 6);
        Assert.That(store.Trim(), Is.EqualTo(one * 5));
        Assert.That(keys.Select(k => File.Exists(store.PathOf(k))), Is.EqualTo(new[] { true, false, false, false, false, false, true, true, true, true }));
    }

    [Test]
    public void AStoppedProcessesUnfinishedFileGoes()
    {
        var store = new TextureStore(dir, long.MaxValue);
        var key = TextureStore.KeyOf(new byte[] { 5 });
        store.Write(key, Make(4, 4, false, TextureStore.Layout.Etc2Rgb8, 1));
        string gone = store.PathOf(key) + CacheFile.TmpMark + int.MaxValue + "-1", mine = store.PathOf(key) + CacheFile.TmpMark + Environment.ProcessId + "-1";
        File.WriteAllBytes(gone, new byte[7]);
        File.WriteAllBytes(mine, new byte[7]);
        Assert.That(store.Trim(), Is.EqualTo(7));
        Assert.That((File.Exists(gone), File.Exists(mine), store.Read(key) != null), Is.EqualTo((false, true, true)));

        // a process id is used again: after a day the unfinished file is nobody's, whoever has the id now
        File.SetLastWriteTimeUtc(mine, DateTime.UtcNow.AddDays(-2));
        Assert.That(store.Trim(), Is.EqualTo(7));
        Assert.That((File.Exists(mine), store.Read(key) != null), Is.EqualTo((false, true)));
    }

    /// <summary>One long session stays under the limit too, not only the next start; several threads write at once.</summary>
    [Test]
    public void WritesKeepTheFolderUnderItsLimit()
    {
        long one = TextureStore.LengthOf(64, 64, false, TextureStore.Layout.Etc2Rgba8), limit = one * 20;
        var store = new TextureStore(dir, limit);
        store.Trim();
        Parallel.For(0, 100, new ParallelOptions { MaxDegreeOfParallelism = 4 },
            i => store.Write(TextureStore.KeyOf(new[] { (byte)i }), Make(64, 64, false, TextureStore.Layout.Etc2Rgba8, i)));
        long held = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        // a write that ends while another thread trims is counted for the next one
        Assert.That(held, Is.InRange(limit / 2, limit + 4 * (one + 200)));
        store.Write(TextureStore.KeyOf(new byte[] { 200, 1 }), Make(64, 64, false, TextureStore.Layout.Etc2Rgba8, 7));
        Assert.That(store.Read(TextureStore.KeyOf(new byte[] { 200, 1 })), Is.Not.Null, "the newest stays");
    }
}
