using Maple2.File.IO.Crypto.Common;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Case-insensitive resolution of client Data folder directories and archive files on case-sensitive file systems
/// (Windows CFileSystem / CPackFile::Open @0x1406af680 opens Resource/, Xml.m2d/.m2h and sub-archives without case).
/// </summary>
[DataFixture]
public class PackCaseInsensitiveTests
{
    static void CreateSymlinkOrIgnoreOnWindows(string link, string target)
    {
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception e) when (OperatingSystem.IsWindows() && e is UnauthorizedAccessException or IOException)
        {
            Assert.Ignore("no symbolic links here: " + e.Message);
        }
    }

    [Test]
    public void ResolveFileDirectoryAndCompanionMatchCaseInsensitively()
    {
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "resource", "model"));
            var xmlM2d = Path.Combine(root, "xml.m2d");
            var xmlM2h = Path.Combine(root, "xml.M2H");
            var gfxM2d = Path.Combine(root, "resource", "gfx.M2D");
            File.WriteAllBytes(xmlM2d, Array.Empty<byte>());
            File.WriteAllBytes(xmlM2h, Array.Empty<byte>());
            File.WriteAllBytes(gfxM2d, Array.Empty<byte>());

            Assert.That(PackSet.ResolveDirectory(root, "Resource"), Is.EqualTo(Path.Combine(root, "resource")));
            Assert.That(PackSet.ResolveDirectory(root, "Resource/Model"), Is.EqualTo(Path.Combine(root, "resource", "model")));
            Assert.That(PackSet.ResolveFile(root, "Xml.m2d"), Is.EqualTo(xmlM2d));
            Assert.That(PackSet.ResolveFile(root, "Resource/Gfx.m2d"), Is.EqualTo(gfxM2d));
            Assert.That(PackSet.ResolveFile(root, "Missing.m2d"), Is.Null);
            Assert.That(PackIndex.CompanionPath(xmlM2d, ".m2h"), Is.EqualTo(xmlM2h));
            Assert.That(PackIndex.CompanionPath(xmlM2h, ".m2d"), Is.EqualTo(xmlM2d));
            Assert.That(PackIndex.Archives(root).ToList(), Does.Contain("xml"));

            var stampFile = Path.Combine(root, "stamps.txt");
            var stamps = new Stamps(stampFile);
            var hExact = stamps.Hash(gfxM2d);
            var hMixed = stamps.Hash(Path.Combine(root, "Resource", "Gfx.m2d"));
            Assert.That(hMixed, Is.EqualTo(hExact), "Stamps.Hash resolves Resource/Gfx.m2d case-insensitively");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void ResolvePathAndCompanionBreakCaseAmbiguitiesDeterministicallyAndPreferExactSegments()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("case-duplicate filenames require a case-sensitive filesystem");
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-ambig-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Resource"));
            Directory.CreateDirectory(Path.Combine(root, "resource"));
            var lowerXml = Path.Combine(root, "xml.m2d");
            var upperXml = Path.Combine(root, "XML.m2d");
            File.WriteAllBytes(lowerXml, Array.Empty<byte>());
            File.WriteAllBytes(upperXml, Array.Empty<byte>());
            // Ordinal order places 'X' before 'x', independent of readdir order.
            Assert.That(PackSet.ResolveFile(root, "Xml.m2d"), Is.EqualTo(upperXml));

            // Multi-segment exact-segment preference: Resource/ exists alongside resource/, while the leaf is lowercase.
            var exactDirGfx = Path.Combine(root, "Resource", "gfx.m2d");
            var lowerDirGfx = Path.Combine(root, "resource", "gfx.m2d");
            File.WriteAllBytes(exactDirGfx, Array.Empty<byte>());
            File.WriteAllBytes(lowerDirGfx, Array.Empty<byte>());
            Assert.That(PackSet.ResolveFile(root, "Resource/Gfx.m2d"), Is.EqualTo(exactDirGfx));

            // CompanionPath picks ordinal-minimum when multiple case-variant companions exist.
            var lowerComp = Path.Combine(root, "xml.M2h");
            var upperComp = Path.Combine(root, "xml.M2H");
            File.WriteAllBytes(lowerComp, Array.Empty<byte>());
            File.WriteAllBytes(upperComp, Array.Empty<byte>());
            Assert.That(PackIndex.CompanionPath(lowerXml, ".m2h"), Is.EqualTo(upperComp));

            // Archives deduplicates case-variant .m2h pairs deterministically.
            var archives = PackIndex.Archives(root).ToList();
            Assert.That(archives, Is.EqualTo(new[] { "xml" }));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void ResolvePathCachesHitsAndMissesAndInvalidatesOnChange()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("case-insensitive fallback cache only runs on case-sensitive filesystems");
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var lowerXml = Path.Combine(root, "xml.m2d");
            File.WriteAllBytes(lowerXml, Array.Empty<byte>());

            Assert.That(PackSet.ResolveFile(root, "Xml.m2d", out bool scanned1), Is.EqualTo(lowerXml));
            Assert.That(scanned1, Is.True, "first case-mismatched lookup scans the directory");
            Assert.That(PackSet.ResolveFile(root, "Xml.m2d", out bool scanned2), Is.EqualTo(lowerXml));
            Assert.That(scanned2, Is.False, "repeat case-mismatched lookup hits the cache without scanning");

            File.Delete(lowerXml);
            // Backdate directory mtime past the freshness window so the subsequent miss is cacheable.
            Directory.SetLastWriteTimeUtc(root, DateTime.UtcNow - TimeSpan.FromSeconds(10));
            Assert.That(PackSet.ResolveFile(root, "Xml.m2d", out bool scannedAfterDelete), Is.Null);
            Assert.That(scannedAfterDelete, Is.True, "deleted file invalidates cached hit");

            Assert.That(PackSet.ResolveFile(root, "Xml.m2d", out bool scannedMissRepeat), Is.Null);
            Assert.That(scannedMissRepeat, Is.False, "unchanged directory serves miss from cache without rescanning");

            File.WriteAllBytes(lowerXml, Array.Empty<byte>());
            Assert.That(PackSet.ResolveFile(root, "Xml.m2d", out bool scannedAfterCreate), Is.EqualTo(lowerXml));
            Assert.That(scannedAfterCreate, Is.True, "new file updates directory mtime and invalidates cached miss");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [GameData]
    public void PackSetOpensLowercaseArchivesOnRealData()
    {
        var data = DataSets.Dir();
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-real-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "resource"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "xml.m2d"), Path.Combine(data, "Xml.m2d"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "xml.m2h"), Path.Combine(data, "Xml.m2h"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "resource", "gfx.m2d"), Path.Combine(data, "Resource", "Gfx.m2d"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "resource", "gfx.m2h"), Path.Combine(data, "Resource", "Gfx.m2h"));

            using var packs = new PackSet(root);
            Assert.That(packs.Exists("Resource/Gfx", "uigameoptiondialog.gfx"), Is.True, DataSets.Name);
            string lang = Ms2.Ui.LobbyFeatures.RegionOf(packs) == 0 ? "kr" : "en";
            var flash = GameStrings.FlashTable(packs, lang, Ms2.Ui.LobbyFeatures.LocaleOf(packs));
            Assert.That(flash.Count, Is.GreaterThan(3000), DataSets.Name);
            Assert.That(flash.ContainsKey("$s_gameoption_multisampling_0x"), Is.True, DataSets.Name);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [GameData]
    public void PackSetOpensMixedCaseM2dAndM2hColdAndOnFallback()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("differing .m2d/.m2h casing requires a case-sensitive filesystem");
        var data = DataSets.Dir();
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-mixed-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "resource"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "xml.m2d"), Path.Combine(data, "Xml.m2d"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "xml.M2H"), Path.Combine(data, "Xml.m2h"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "resource", "gfx.M2D"), Path.Combine(data, "Resource", "Gfx.m2d"));
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "resource", "gfx.m2h"), Path.Combine(data, "Resource", "Gfx.m2h"));

            using var packs = new PackSet(root);
            Assert.That(packs.Exists("Resource/Gfx", "uigameoptiondialog.gfx"), Is.True, DataSets.Name);
            var entry = "table/gameoptionlocale.xml";
            Assert.That(packs.Exists("Xml", entry), Is.True, DataSets.Name);
            var fastBytes = packs.Read("Xml", entry);
            Assert.That(fastBytes.Length, Is.GreaterThan(0), DataSets.Name);

            // Force PackSet.Fallback (M2dReader.GetBytes) on the mixed-case xml.m2d + xml.M2H pair.
            var info = packs.EntryOf("Xml", entry);
            Assert.That(info, Is.Not.Null);
            packs.SetBufferFlag("Xml", entry, (Encryption)((uint)info.BufferFlag & ~0xee000000u));
            var fallbackBytes = packs.Read("Xml", entry);
            Assert.That(fallbackBytes, Is.EqualTo(fastBytes), $"{DataSets.Name}: Fallback read on mixed-case .m2d/.M2H matches");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
