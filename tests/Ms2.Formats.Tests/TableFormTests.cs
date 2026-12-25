using System.Text.RegularExpressions;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Two per-install table caches are keyed by their data and a form version, not by the build of Ms2.Formats (every game update
/// touches that library, and each such update built these again at every player's setup): the movies' layouts
/// (game/scripts/LayoutCache.cs; 27 to 47 s at setup, Debug build) and the archives' file lists (PackIndex; 2 to 4 s). The
/// version is what says "what the files hold changed", and these tests keep that honest: the code the files' bytes come from is
/// hashed here (for the layouts, Ms2.Swf but the files no layout byte comes from: see LayoutSkipped), and an edit to it fails
/// until the version is bumped (the bytes changed) or the new hash is recorded (they did not), either way on purpose.
/// The other table caches (quests, game tables, guide, per-file rows, asset catalog) stay on the module version ids: their
/// bytes come from parsers spread over Ms2.Formats, Ms2.Quest and Ms2.Ui (PackXml, FeatureElements, GameStrings, ...), so
/// a guard over them is either the whole assemblies (it would fire on every edit, no saving) or marked regions that a missed
/// edit leaves stale in a player's folder.
/// </summary>
public class TableFormTests
{
    // ---- layouts: Ms2.Swf but the AS3 translator, decompiler, font writer and font table (it names no other library of ours), keyed by
    // Ms2.Swf.LayoutCodec.Version ----
    const int LayoutRecordedVersion = 4;
    const string LayoutRecordedHash = "3bc79290d0d2fae2";
    const string LayoutCacheFile = "game/scripts/LayoutCache.cs";
    const string SwfFolder = "src/Ms2.Swf";

    /// <summary>The files of Ms2.Swf no layout byte comes from: the AS3 to C# translator, the decompiler, the font writer and the
    /// client's font table (the UI generator's and the font import's code). <see cref="LayoutSkipsOnlyCodeTheLayoutsDoNotReach"/> holds that the
    /// hashed files never name their types; every other file of the library, a new one included, is hashed.</summary>
    static readonly string[] LayoutSkipped =
    {
        "src/Ms2.Swf/Abc/Decompiler.cs",
        "src/Ms2.Swf/Abc/Translator.cs",
        "src/Ms2.Swf/FontConfig.cs",
        "src/Ms2.Swf/TtfWriter.cs",
    };

    [Test]
    public void LayoutCodeIsHashedAtItsVersion()
    {
        var hash = FormGuard.Hash(FormGuard.ReadFolder(SwfFolder, LayoutSkipped));
        var m = Regex.Match(FormGuard.Read("src/Ms2.Swf/LayoutCodec.cs"), @"public const int Version = (\d+);");
        Assert.That(m.Success, "LayoutCodec.Version not found");
        var version = int.Parse(m.Groups[1].Value);
        Assert.That(version, Is.GreaterThanOrEqualTo(LayoutRecordedVersion), "LayoutCodec.Version went down");
        Assert.That(hash == LayoutRecordedHash && version == LayoutRecordedVersion, Is.True,
            $"The layout code changed: hash {hash} at LayoutCodec.Version {version}, recorded hash {LayoutRecordedHash} at Version {LayoutRecordedVersion} " +
            $"(hashed: every .cs of {SwfFolder} but {string.Join(", ", LayoutSkipped.Select(Path.GetFileName))}). The per-install layout cache " +
            "is keyed by LayoutCodec.Version, not by the game build, so pick one:\n" +
            $"(a) the edit changes what some layout holds (a value, a field, an order LayoutJson.Build or LayoutCodec.Write gives): bump " +
            $"LayoutCodec.Version in src/Ms2.Swf/LayoutCodec.cs to {version + (version == LayoutRecordedVersion ? 1 : 0)}, then set " +
            $"LayoutRecordedVersion = {version + (version == LayoutRecordedVersion ? 1 : 0)} and LayoutRecordedHash = \"{hash}\" in " +
            "tests/Ms2.Formats.Tests/TableFormTests.cs (every install builds its layouts again once at setup, 30 to 50 s);\n" +
            $"(b) the layouts stay byte for byte the same (a rename, a comment, a speed-up with the same values): set LayoutRecordedHash = \"{hash}\" " +
            "and leave the version.\n" +
            "Not sure: open the game's UI with MS2_UICACHE=check on a layout cache built before the edit; a 'layout cache: ...' line with a " +
            "difference means (a).");
    }

    /// <summary>The skipped files hold no layout code: no hashed file names a type they declare, they extend no hashed type
    /// (no partial types, no extension methods), and the hashed files keep no shared static state they could set.</summary>
    [Test]
    public void LayoutSkipsOnlyCodeTheLayoutsDoNotReach()
    {
        var files = FormGuard.Files(SwfFolder);
        foreach (var f in LayoutSkipped) Assert.That(files, Does.Contain(f), $"{f} is in LayoutSkipped but not in {SwfFolder}");
        var hashed = files.Where(f => !LayoutSkipped.Contains(f)).ToList();
        string Code(string f) => Regex.Replace(Regex.Replace(FormGuard.Read(f), @"///.*", ""), @"//.*", "");
        var hashedCode = string.Concat(hashed.Select(Code));
        foreach (var f in LayoutSkipped)
        {
            var code = Code(f);
            Assert.That(Regex.IsMatch(code, @"\bpartial\b"), Is.False, $"{f} declares a partial type: the layout guard must hash it");
            Assert.That(Regex.IsMatch(code, @"\(\s*this\s"), Is.False, $"{f} declares an extension method: the layout guard must hash it");
            // the top-level types (a nested one is named through its outer type); the namespace is file-scoped, so they start the line
            Assert.That(Regex.IsMatch(code, @"^namespace [\w.]+;", RegexOptions.Multiline), $"{f}: no file-scoped namespace");
            var types = Regex.Matches(code, @"^(?:(?:public|internal|private|protected|static|sealed|abstract|readonly|ref|file)\s+)*(?:class|struct|record|enum|interface)\s+(\w+)",
                RegexOptions.Multiline).Select(x => x.Groups[1].Value).Distinct().ToList();
            Assert.That(types, Is.Not.Empty, $"{f}: no type found");
            foreach (var t in types)
                Assert.That(Regex.IsMatch(hashedCode, @"\b" + t + @"\b"), Is.False,
                    $"the layout code names {t} of {f}: drop that file from LayoutSkipped (the layout guard must hash it) and record the new hash");
        }
        foreach (var f in hashed)
            Assert.That(Regex.IsMatch(Code(f), @"^\s*(public|internal)\s+static\s+(?!readonly\b|class\b|extern\b)[\w<>\[\],. ?]+\s+\w+\s*(=|;|\{\s*get\s*;\s*set\b)", RegexOptions.Multiline),
                Is.False, $"{f} has a settable shared static field: code outside the layout guard could change what a layout holds");
    }

    [Test]
    public void LayoutSwfNamesNoOtherLibraryOfOurs()
    {
        // the guard above hashes Ms2.Swf alone: a reference to another of our libraries would put code outside it into the files
        var csproj = FormGuard.Read("src/Ms2.Swf/Ms2.Swf.csproj");
        Assert.That(csproj, Does.Not.Contain("ProjectReference"), "Ms2.Swf references a library: the layout guard must hash it too");
        Assert.That(Regex.IsMatch(FormGuard.ReadFolder(SwfFolder), @"^\s*(global )?using Ms2\.(?!Swf)", RegexOptions.Multiline), Is.False, "Ms2.Swf uses another Ms2 namespace");
    }

    [Test]
    public void LayoutKeyHasNoAssemblyIds()
    {
        var code = Regex.Replace(Regex.Replace(FormGuard.Read(LayoutCacheFile), @"///.*", ""), @"//.*", "");
        Assert.That(code, Does.Not.Contain("CacheStore.Build("), "LayoutCache keys on module version ids again");
        Assert.That(code, Does.Not.Contain("ModuleVersionId"));
        Assert.That(code, Does.Contain("\"form\" + LayoutCodec.Version"), "the layouts' build part is the format version");
    }

    [Test]
    public void AnUnreadableLayoutRemovesTheFileItRead()
    {
        // CacheStore.Remove takes the whole key (piece|build|config) as Get wrote it; the config part alone names
        // another file, so the unreadable one stayed and every load rebuilt the layout from the movie
        var code = Regex.Replace(Regex.Replace(FormGuard.Read(LayoutCacheFile), @"///.*", ""), @"//.*", "");
        Assert.That(code, Does.Contain("Remove(Piece(key), CacheStore.Key(Piece(key), s.Config + \",\" + key, Build))"));
        Assert.That(code, Does.Not.Contain("Remove(Piece(key), s.Config"));
    }

    // ---- pack indexes: PackIndex.cs and the archive reader package (its build id is in the key), keyed by PackIndex.FormVersion ----
    const int IndexRecordedVersion = 1;
    const string IndexRecordedHash = "38920bca15b4a0ae";
    const string PackIndexFile = "src/Ms2.Formats/Pack/PackIndex.cs";

    [Test]
    public void PackIndexCodeIsHashedAtItsVersion()
    {
        var hash = FormGuard.Hash(FormGuard.Read(PackIndexFile));
        var version = PackIndex.FormVersion;
        Assert.That(version, Is.GreaterThanOrEqualTo(IndexRecordedVersion), "PackIndex.FormVersion went down");
        Assert.That(hash == IndexRecordedHash && version == IndexRecordedVersion, Is.True,
            $"The archive index code changed: hash {hash} of {PackIndexFile} at PackIndex.FormVersion {version}, recorded hash {IndexRecordedHash} at " +
            $"FormVersion {IndexRecordedVersion}. The per-install index cache is keyed by FormVersion (and the archive reader package's build), not by " +
            "the game build, so pick one:\n" +
            $"(a) the edit changes what an index file holds (Write, Read or FromReader give other bytes or entries): bump PackIndex.FormVersion " +
            $"to {version + (version == IndexRecordedVersion ? 1 : 0)}, then set IndexRecordedVersion = {version + (version == IndexRecordedVersion ? 1 : 0)} " +
            $"and IndexRecordedHash = \"{hash}\" in tests/Ms2.Formats.Tests/TableFormTests.cs (every install builds its indexes again once, 2 to 4 s);\n" +
            $"(b) the index files stay byte for byte the same (Opens, Archives, Load, a comment, a rename): set IndexRecordedHash = \"{hash}\" and " +
            "leave the version.");
    }

    /// <summary>The key's build part holds the form version and the reader package's build id, and not Ms2.Formats' own.</summary>
    [Test]
    public void PackIndexKeyHasNoFormatsBuildId()
    {
        var formats = typeof(PackIndex).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];
        Assert.That(PackIndex.Build, Does.StartWith("form" + PackIndex.FormVersion + ","));
        Assert.That(PackIndex.Build, Does.Not.Contain(formats), "the index key names the Ms2.Formats build again");
        Assert.That(PackIndex.Build.Split(',').Length, Is.EqualTo(2), "form version + the reader package's build id");
    }
}
