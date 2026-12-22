using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The UI atlas cache (game/scripts/AtlasCache.cs) is keyed by the Gfx archive's and index's hashes and ImageCache.Version, not
/// by the build of Ms2.Formats: a game update that touches that library does not decode the 863 atlases again at every
/// player's setup (9.8 s on the restore data, 15.2 s on GMS2). So the Version is what says "what the files hold changed", and
/// these tests keep that honest: the code the files' bytes come from is hashed here, and an edit to it fails until the Version
/// is bumped (the bytes changed) or the new hash is recorded (they did not), either way on purpose.
/// What is not hashed, and why: the archive read (PackSet: decrypt, inflate) is the data decode, which its own tests hold to
/// the package reader's bytes; the LZ4 package decodes any valid block whatever level wrote it; ImageCache's read, compare and
/// build-scheduling code decides when a file is read or made, not what it holds.
/// </summary>
public class AtlasFormTests
{
    /// <summary>The ImageCache.Version the recorded hash was taken at, and the hash of the atlas code.</summary>
    const int RecordedVersion = 1;
    const string RecordedHash = "0749d929a5c476fa";

    const string Tag = "atlas-form";
    const string ImageCacheFile = "src/Ms2.Formats/Cache/ImageCache.cs";
    const string AtlasCacheFile = "game/scripts/AtlasCache.cs";

    /// <summary>The files whose whole text shapes the bytes: the body layout and its compression, the DDS pixel conversion, and
    /// the cache file's header and checksum layout.</summary>
    static readonly string[] Whole =
    {
        "src/Ms2.Formats/Cache/ImageBlob.cs",
        "src/Ms2.Formats/Pixels/DdsPixels.cs",
        "src/Ms2.Formats/Cache/CacheFile.cs",
    };

    [Test]
    public void AtlasCodeIsHashedAtItsVersion()
    {
        var (hash, version) = Current();
        Assert.That(version, Is.GreaterThanOrEqualTo(RecordedVersion), "ImageCache.Version went down");
        Assert.That(hash == RecordedHash && version == RecordedVersion, Is.True,
            $"The atlas code changed: hash {hash} at ImageCache.Version {version}, recorded hash {RecordedHash} at Version {RecordedVersion} " +
            $"(hashed: the '{Tag}' region of {ImageCacheFile} and all of {string.Join(", ", Whole)}). The per-install atlas cache is keyed by " +
            "ImageCache.Version, not by the game build, so pick one:\n" +
            $"(a) the edit changes what some atlas file holds (a pixel, the body layout, the compression, the file header): bump ImageCache.Version " +
            $"to {version + (version == RecordedVersion ? 1 : 0)}, then set RecordedVersion = {version + (version == RecordedVersion ? 1 : 0)} and " +
            $"RecordedHash = \"{hash}\" in tests/Ms2.Formats.Tests/AtlasFormTests.cs (every install decodes its atlases again once at setup, 10 to 15 s);\n" +
            $"(b) the files stay byte for byte the same (a rename, a comment, a speed-up with the same values): set RecordedHash = \"{hash}\" and " +
            "leave the version.\n" +
            "Not sure: open the game's UI with MS2_UICACHE=check on an atlas cache built before the edit; an 'atlas cache: ... DIFF' line means (a).");
    }

    [Test]
    public void AtlasRegionIsMarkedInPairs()
    {
        var text = FormGuard.Read(ImageCacheFile);
        Assert.That(FormGuard.Begins(text, Tag), Is.GreaterThanOrEqualTo(1));
        var regions = FormGuard.Regions(text, Tag);
        Assert.That(regions.Count, Is.EqualTo(FormGuard.Begins(text, Tag)), "every 'atlas-form: begin' needs its 'atlas-form: end'");
        var all = string.Concat(regions);
        Assert.That(all, Does.Contain("public static byte[] Encode(").And.Contain("public const int Version ="),
            "the marked region holds the version and the encoder of a file's body");
    }

    /// <summary>The key has no assembly ids in it (the shape that decoded every atlas again on every game update): the build
    /// part is a constant, the config holds the format version, and CacheStore.Build (module version ids) is not called.</summary>
    [Test]
    public void AtlasKeyHasNoAssemblyIds()
    {
        var code = Regex.Replace(Regex.Replace(FormGuard.Read(AtlasCacheFile), @"///.*", ""), @"//.*", "");
        Assert.That(code, Does.Not.Contain("CacheStore.Build("), "AtlasCache keys on module version ids again");
        Assert.That(code, Does.Not.Contain("ModuleVersionId").And.Not.Contain("GetName().Version").And.Not.Contain("GetLastWriteTime(typeof"));
        Assert.That(code, Does.Contain("const string BuildPart ="), "the atlases' build part is one constant");
        Assert.That(Regex.Matches(code, @"CacheStore\.Key\(").Count, Is.EqualTo(1), "one key site (KeyOf: the read's and the build's go through it)");
        Assert.That(Regex.Matches(code, @"CacheStore\.Key\([^;]*\bBuildPart\b").Count, Is.EqualTo(1), "the build part of the key comes from BuildPart");
        Assert.That(code, Does.Contain("ImageCache.Version"), "the format version is part of the key's config");
    }

    static (string Hash, int Version) Current()
    {
        var sb = new StringBuilder();
        sb.Append("imagecache\n");
        foreach (var r in FormGuard.Regions(FormGuard.Read(ImageCacheFile), Tag)) sb.Append(r).Append("\n--\n");
        foreach (var f in Whole) sb.Append(f).Append('\n').Append(FormGuard.Read(f)).Append("\n--\n");
        var m = Regex.Match(FormGuard.Read(ImageCacheFile), @"public const int Version = (\d+);");
        Assert.That(m.Success, "ImageCache.Version not found");
        return (FormGuard.Hash(sb.ToString()), int.Parse(m.Groups[1].Value));
    }
}
