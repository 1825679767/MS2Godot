using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>SoundLibrary opens MS2Sound.fev and FSB banks case-insensitively on case-sensitive file systems, without
/// throwing on case-duplicate bank names and with deterministic ordinal selection.</summary>
[DataFixture]
public class SoundLibraryCaseTests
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
    public void ResolveFevAndScanBankFilesHandleCaseDuplicatesDeterministically()
    {
        var root = Path.Combine(Path.GetTempPath(), "ms2-audio-unit-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var lowerFev = Path.Combine(root, "ms2sound.fev");
            var upperFev = Path.Combine(root, "MS2SOUND.FEV");
            File.WriteAllBytes(lowerFev, Array.Empty<byte>());
            if (!OperatingSystem.IsWindows())
            {
                File.WriteAllBytes(upperFev, Array.Empty<byte>());
                // Ordinal comparison places 'M' before 'm', independent of filesystem readdir order.
                Assert.That(SoundLibrary.ResolveFev(root), Is.EqualTo(upperFev));
                var exactFev = Path.Combine(root, "MS2Sound.fev");
                File.WriteAllBytes(exactFev, Array.Empty<byte>());
                Assert.That(SoundLibrary.ResolveFev(root), Is.EqualTo(exactFev));
            }
            else
            {
                Assert.That(SoundLibrary.ResolveFev(root), Is.EqualTo(Path.Combine(root, "MS2Sound.fev")));
            }

            var lowerFsb = Path.Combine(root, "ms2sound_system.fsb");
            var upperFsb = Path.Combine(root, "MS2SOUND_SYSTEM.FSB");
            File.WriteAllBytes(lowerFsb, Array.Empty<byte>());
            if (!OperatingSystem.IsWindows()) File.WriteAllBytes(upperFsb, Array.Empty<byte>());

            var map = SoundLibrary.ScanBankFiles(root);
            Assert.That(map.TryGetValue("MS2Sound_System.fsb", out var picked), Is.True);
            if (!OperatingSystem.IsWindows()) Assert.That(picked, Is.EqualTo(upperFsb));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [GameData]
    public void SoundLibraryOpensLowercaseFevAndUppercaseFsbExtensionOnRealData()
    {
        var soundDir = Path.Combine(DataSets.Dir(), "Sound");
        var root = Path.Combine(Path.GetTempPath(), "ms2-audio-ci-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "ms2sound.fev"), Path.Combine(soundDir, "MS2Sound.fev"));
            var sysFsb = Directory.GetFiles(soundDir, "MS2Sound_System*.fsb").First();
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, Path.GetFileNameWithoutExtension(sysFsb).ToLowerInvariant() + ".FSB"), sysFsb);

            var lib = new SoundLibrary(root);
            Assert.That(lib.Fev.Banks.Count, Is.GreaterThan(0), DataSets.Name);
            Assert.That(lib.HasBankForVoice("MS2Sound_System", 0), Is.True, DataSets.Name);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    [GameData]
    public void SoundLibraryHandlesCaseDuplicateFsbFilesWithoutCrashing()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("case-duplicate filenames require a case-sensitive filesystem");
        var soundDir = Path.Combine(DataSets.Dir(), "Sound");
        var root = Path.Combine(Path.GetTempPath(), "ms2-audio-dup-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, "ms2sound.fev"), Path.Combine(soundDir, "MS2Sound.fev"));
            var sysFsb = Directory.GetFiles(soundDir, "MS2Sound_System*.fsb").First();
            var stem = Path.GetFileNameWithoutExtension(sysFsb);
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, stem.ToLowerInvariant() + ".fsb"), sysFsb);
            CreateSymlinkOrIgnoreOnWindows(Path.Combine(root, stem.ToUpperInvariant() + ".FSB"), sysFsb);

            var lib = new SoundLibrary(root);
            Assert.That(lib.HasBankForVoice("MS2Sound_System", 0), Is.True, DataSets.Name);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
