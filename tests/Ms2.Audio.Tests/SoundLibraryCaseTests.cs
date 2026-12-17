using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>SoundLibrary opens MS2Sound.fev and FSB banks case-insensitively on case-sensitive file systems.</summary>
[DataFixture]
public class SoundLibraryCaseTests
{
    [Test]
    [GameData]
    public void SoundLibraryOpensLowercaseFevAndUppercaseFsbExtensionOnRealData()
    {
        var soundDir = Path.Combine(DataSets.Dir(), "Sound");
        var root = Path.Combine(Path.GetTempPath(), "ms2-audio-ci-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.CreateSymbolicLink(Path.Combine(root, "ms2sound.fev"), Path.Combine(soundDir, "MS2Sound.fev"));
            var sysFsb = Directory.GetFiles(soundDir, "MS2Sound_System*.fsb").First();
            File.CreateSymbolicLink(Path.Combine(root, Path.GetFileNameWithoutExtension(sysFsb).ToLowerInvariant() + ".FSB"), sysFsb);

            var lib = new SoundLibrary(root);
            Assert.That(lib.Fev.Banks.Count, Is.GreaterThan(0), DataSets.Name);
            Assert.That(lib.HasBankForVoice("MS2Sound_System", 0), Is.True, DataSets.Name);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
