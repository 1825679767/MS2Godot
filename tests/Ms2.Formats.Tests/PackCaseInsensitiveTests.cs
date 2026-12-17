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
    [GameData]
    public void PackSetOpensLowercaseArchivesOnRealData()
    {
        var data = DataSets.Dir();
        var root = Path.Combine(Path.GetTempPath(), "ms2-ci-real-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "resource"));
            File.CreateSymbolicLink(Path.Combine(root, "xml.m2d"), Path.Combine(data, "Xml.m2d"));
            File.CreateSymbolicLink(Path.Combine(root, "xml.m2h"), Path.Combine(data, "Xml.m2h"));
            File.CreateSymbolicLink(Path.Combine(root, "resource", "gfx.m2d"), Path.Combine(data, "Resource", "Gfx.m2d"));
            File.CreateSymbolicLink(Path.Combine(root, "resource", "gfx.m2h"), Path.Combine(data, "Resource", "Gfx.m2h"));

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
}
