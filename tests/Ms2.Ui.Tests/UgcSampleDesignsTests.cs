using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sample designs in the design folders (<see cref="UgcSampleDesigns"/>; ugcmanager_4.cpp @0x14188cab0,
/// @0x14188cb10, @0x14188bb20).</summary>
[DataFixture]
public class UgcSampleDesignsTests
{
    sealed class Disk : IUgcFiles
    {
        public readonly Dictionary<string, (byte[] Data, long At)> Files = new(StringComparer.OrdinalIgnoreCase);
        public int Writes;
        long clock = 100;
        public void Put(string path, byte[] data) => Files[path] = (data, ++clock);
        public bool Write(string path, byte[] data)
        {
            if (Files.ContainsKey(path)) return false;
            Writes++;
            Put(path, data);
            return true;
        }
        public IEnumerable<UgcFileEntry> List(string folder) => Files.Where(f => f.Key.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
            .Select(f => new UgcFileEntry(f.Key[(folder.Length + 1)..], f.Value.At, f.Value.At, false)).ToList();
        public bool Exists(string path) => Files.ContainsKey(path);
        public long? WriteTime(string path) => Files.TryGetValue(path, out var f) ? f.At : null;
        public (int Width, int Height)? ImageSize(string path) => Files.ContainsKey(path) ? (256, 256) : null;
        public int MakeThumbnail(string src, string dst, int size) => 0;
        public void DeleteFiles(string folder) { }
        public bool Copy(string src, string dst) => false;
        public byte[] Read(string path) => Files.TryGetValue(path, out var f) ? f.Data : null;
        public void Delete(string path) => Files.Remove(path);
        public void OpenFolder(string folder) { }
        public void OpenInEditor(string path) { }
        public void PickImage(string dir, string filter, Action<string> picked) => picked("");
        public int ConvertTexture(string src, string dst, int size, bool png) => 0;
        public int CompressM2u(string src, string dst) => 0;
    }

    [Test]
    public void OnlyTheOutfitAndCubeKindsHaveSamples()
    {
        Assert.That(UgcSampleDesigns.SourceOf(1, "KR"), Is.EqualTo("custom/equip/kr/"));
        Assert.That(UgcSampleDesigns.SourceOf(2, "NA"), Is.EqualTo("custom/cube/na/"));
        Assert.That(UgcSampleDesigns.SourceOf(6, "KR"), Is.Null);
        var disk = new Disk();
        int asked = 0;
        var samples = new UgcSampleDesigns(disk, () => { asked++; return null; });
        samples.Extract(6);
        Assert.That(asked, Is.Zero);
        samples.Extract(1);                 // no data set: nothing, and no error
        samples.Delete();
        Assert.That(disk.Files, Is.Empty);
    }

    /// <summary>The design window's first scan of the outfit folder lists the eight samples of the data set's locale; a file of the
    /// player's stays as it is, and at the end only the untouched samples go.</summary>
    [Test, GameData]
    public void TheDesignWindowListsTheSampleOutfits()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var disk = new Disk();
        string folder = UgcManager.FolderOf(1);
        byte[] own = { 1, 2, 3 };
        disk.Put(folder + @"\snowman_mask_f.png", own);
        disk.Put(folder + @"\mine.png", own);
        var mgr = new UgcManager(disk, GameTables.Shared(packs, "en"));
        mgr.RefreshLocalFiles(1);
        var names = Enumerable.Range(0, mgr.FileCount).Select(i => mgr.GetFile(i).Name.ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.That(names, Is.EqualTo(new[]
        {
            "maplepattern_coat_f.png", "maplepattern_coat_m.png", "maplepattern_shoes_f.png", "maplepattern_shoes_m.png", "mine.png",
            "snowman_jersey_f.png", "snowman_jersey_m.png", "snowman_mask_f.png", "snowman_mask_m.png",
        }));
        Assert.That(disk.Writes, Is.EqualTo(7));
        Assert.That(disk.Read(folder + @"\snowman_mask_f.png"), Is.SameAs(own), "a file that is there is not replaced");
        Assert.That(disk.Read(folder + @"\snowman_mask_m.png").AsSpan(0, 4).SequenceEqual(new byte[] { 0x89, 0x50, 0x4e, 0x47 }), Is.True, "a png");

        disk.Delete(folder + @"\snowman_jersey_m.png");
        mgr.RefreshLocalFiles(1);
        Assert.That(disk.Writes, Is.EqualTo(7), "written once: a sample the player deleted does not come back in this run");
        mgr.RefreshLocalFiles(2);
        Assert.That(disk.Writes, Is.EqualTo(7), "no data set has cube samples");

        disk.Put(folder + @"\maplepattern_coat_f.png", own);       // the player drew on it
        mgr.Samples.Delete();
        Assert.That(disk.Files.Keys.Select(k => k[(folder.Length + 1)..].ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal),
            Is.EqualTo(new[] { "maplepattern_coat_f.png", "mine.png", "snowman_mask_f.png" }));
    }
}
