using System.Text.RegularExpressions;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The tooltip tables' and item models' cache files when they can not be used as they are: cut, damaged or of another string
/// language. A read then gives what the XML holds and writes the file again, and the setup step does the same without a read.
/// </summary>
[NonParallelizable]   // sets process-wide hooks the product reads
[DataFixture]
public class TooltipCacheRecoveryTests
{
    static readonly string[] Pieces = { "setitems", "mergeoptions", "itemextraction", "enchanttransform", "beautycoupons", "housing", "gachaboxes" };

    static bool IsNew(string file) =>
        Regex.Match(Path.GetFileName(file), @"^(.+)-[^-]+\.bin$") is { Success: true } m
        && (Pieces.Contains(m.Groups[1].Value) || m.Groups[1].Value.StartsWith("itemmodel-", StringComparison.Ordinal));

    static bool Build(PackSet packs, string language, CacheStore store) =>
        GameTables.BuildCache(packs, language, store) | ItemModelTable.BuildCache(packs, store);

    static int[] Models(PackSet packs) => packs.List("Xml").Any(n => n == "itemmodel/113.xml")
        ? Regex.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "itemmodel/113.xml")), "<ItemModel[^>]* id=\"(\\d+)\"")
            .Select(m => int.Parse(m.Groups[1].Value)).ToArray()
        : Array.Empty<int>();

    static void SameRows(PackSet packs, string language)
    {
        var plain = new PackSet(DataSets.Dir());   // no store: parses
        var (a, b) = (new GameTables(plain, language), new GameTables(packs, language));
        Assert.That(Snapshot.Diff(a.SetItems, b.SetItems), Is.Null);
        Assert.That(Snapshot.Diff(a.MergeOptions, b.MergeOptions), Is.Null);
        Assert.That(Snapshot.Diff(a.Extraction, b.Extraction), Is.Null);
        Assert.That(Snapshot.Diff(a.EnchantTransform, b.EnchantTransform), Is.Null);
        Assert.That(Snapshot.Diff(a.BeautyCoupons, b.BeautyCoupons), Is.Null);
        Assert.That(b.GachaBoxes.ShopIds(), Is.EqualTo(a.GachaBoxes.ShopIds()));
        foreach (int id in a.Items.Ids().Take(3000)) Assert.That(b.Housing.PriceOf((uint)id), Is.EqualTo(a.Housing.PriceOf((uint)id)));
        var (m, n) = (new ItemModelTable(plain), new ItemModelTable(packs));
        foreach (int id in Models(plain)) Assert.That(Snapshot.Diff(m.Get(id), n.Get(id)), Is.Null, $"model {id}");
    }

    static void WithStore(Action<PackSet, CacheStore, string> body)
    {
        var packs = new PackSet(DataSets.Dir());
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "tooltip-recovery-" + Guid.NewGuid().ToString("N"));
        var store = new CacheStore(dir);
        var (of, bodies) = (CacheStore.Of, CacheStore.CheckBodies);
        try
        {
            CacheStore.Of = p => p == packs ? store : null;
            Assert.That(Build(packs, "en", store), Is.True);
            body(packs, store, dir);
        }
        finally
        {
            (CacheStore.Of, CacheStore.CheckBodies) = (of, bodies);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    static void Spoil(string file, string how)
    {
        var b = File.ReadAllBytes(file);
        if (how == "empty") b = Array.Empty<byte>();
        else if (how == "cut") b = b[..(b.Length / 2)];
        else b[^(b.Length / 4 + 1)] ^= 0x40;   // one bit of the body
        File.WriteAllBytes(file, b);
    }

    [Test]
    [GameData]
    public void ASpoiledFileIsParsedAgainAndRewritten([Values("empty", "cut", "bit")] string how) => WithStore((packs, store, dir) =>
    {
        var files = Directory.GetFiles(dir).Where(IsNew).ToDictionary(f => f, File.ReadAllBytes);
        Assert.That(files.Keys.Count(f => !Path.GetFileName(f).StartsWith("itemmodel-", StringComparison.Ordinal)), Is.EqualTo(Pieces.Length));

        // the read of a session
        foreach (var f in files.Keys) Spoil(f, how);
        SameRows(packs, "en");
        foreach (var (f, whole) in files)
            if (!Path.GetFileName(f).StartsWith("itemmodel-", StringComparison.Ordinal))
                Assert.That(File.ReadAllBytes(f), Is.EqualTo(whole), $"{Path.GetFileName(f)} after a read");

        // the setup step, which looks at the bodies
        foreach (var f in files.Keys) Spoil(f, how);
        CacheStore.CheckBodies = true;
        Assert.That(Build(packs, "en", store), Is.True);
        foreach (var (f, whole) in files) Assert.That(File.ReadAllBytes(f), Is.EqualTo(whole), $"{Path.GetFileName(f)} after the setup");
        Assert.That(Build(packs, "en", store), Is.False);
    });

    [Test]
    [GameData]
    public void AnotherLanguageGetsItsOwnRows() => WithStore((packs, store, dir) =>
    {
        SameRows(packs, "kr");
        SameRows(packs, "en");
    });

    [Test]
    [GameData]
    public void AnInstallWithoutTheNewFilesGetsThemAtTheNextSetup() => WithStore((packs, store, dir) =>
    {
        var files = Directory.GetFiles(dir).Where(IsNew).ToDictionary(f => f, File.ReadAllBytes);
        foreach (var f in files.Keys) File.Delete(f);
        Assert.That(Build(packs, "en", store), Is.True);
        foreach (var (f, whole) in files) Assert.That(File.ReadAllBytes(f), Is.EqualTo(whole), Path.GetFileName(f));
    });
}
