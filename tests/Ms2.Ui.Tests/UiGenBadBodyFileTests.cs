using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A body file of the UI code that does not compile is left out and its bodies run in the interpreter
/// (<see cref="UiGenerator.Compile"/>): the rest is still built, with Init made again without the file. Until this test the
/// second Init read the body texts after they were dropped, so one bad file failed the whole build.
/// </summary>
[DataFixture]
[NonParallelizable]   // the body-file hook is static
public class UiGenBadBodyFileTests
{
    [Test]
    [GameData]
    public void ABodyFileThatDoesNotCompileIsLeftToTheInterpreter()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var byKey = packs.List("Resource/Gfx").Where(e => e.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => Path.GetFileNameWithoutExtension(e).ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        byte[] Read(string k) => byKey.TryGetValue(k.ToLowerInvariant(), out var e) ? packs.Read("Resource/Gfx", e) : null;
        var blocks = new Dictionary<string, Ms2.Swf.Abc.AbcFile>();
        foreach (var k in byKey.Keys.OrderBy(k => k, StringComparer.Ordinal).Take(160))   // enough code for two body files on both data sets
            foreach (var (_, abc) in new Ms2.Avm2.Flash.MovieSource(Read).Abc(k)) blocks.TryAdd(abc.Hash, abc);
        Assert.That(blocks, Is.Not.Empty);

        UiGenerator.BodyFileEdit = (f, text) => f == 0 ? text + "\nclass Broken { int X => missing; }\n" : text;
        try
        {
            var res = new UiGenerator.Result();
            using var ms = new MemoryStream();
            var lost = UiGenerator.Compile(blocks, ms, res);
            TestContext.Progress.WriteLine($"{blocks.Count} blocks: body files {res.BodyFiles}, bad {res.BadBodyFiles}, {lost?.Count} blocks with interpreted bodies");
            Assert.That(lost, Is.Not.Null, "the build goes on without the file: " + string.Join("; ", res.Errors));
            Assert.That(res.BadBodyFiles, Is.EqualTo(1));
            Assert.That(res.Errors, Has.Some.Contains("missing"));
            Assert.That(lost, Is.Not.Empty, "the blocks with bodies in that file");
            Assert.That(ms.Length, Is.GreaterThan(0));
            Assert.That(res.BodyFiles, Is.GreaterThan(1), "the other body files are still compiled");
        }
        finally { UiGenerator.BodyFileEdit = null; }
    }

    /// <summary>A build stopped by an exception (a full disk, no memory) leaves nothing in the player's folder.</summary>
    [Test]
    [GameData]
    public void ABuildThatThrowsLeavesNoFile()
    {
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"uigen-{Guid.NewGuid():N}");
        try
        {
            bool open = false;
            Assert.Throws<IOException>(() => UiGenerator.Build(DataSets.Dir(), Path.Combine(dir, UiGenerator.DllName), progress: (phase, _) =>
            {
                if (!phase.StartsWith("Translating", StringComparison.Ordinal)) return;
                open = Directory.GetFiles(dir).Length == 1;
                throw new IOException("the disk is full");
            }));
            Assert.That(open, Is.True, "the build was writing its file");
            Assert.That(Directory.GetFileSystemEntries(dir), Is.Empty);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
