using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>A start removes the npc animation bakes earlier versions saved, once, and nothing beside them.</summary>
public class OldNpcBakesTests
{
    string root = "";

    [SetUp] public void Make() => root = Directory.CreateTempSubdirectory("old-npc-bakes-").FullName;
    [TearDown] public void Clear() => Directory.Delete(root, true);

    string Put(string dir, string name)
    {
        Directory.CreateDirectory(Path.Combine(root, dir));
        var f = Path.Combine(root, dir, name);
        File.WriteAllText(f, "x");
        return f;
    }

    [Test]
    public void EveryClientFoldersNpcBakesGo()
    {
        var gone = new[]
        {
            Put("a-v7", "animbake-02_01_02010001_02010001_stan.kfm-706e48951a185347.bin"),
            Put("a-v7", "animbake-pet_61000001_pcat.kfm-0123456789abcdef.bin"),
            Put("b-v7", "animbake-02_01_02010002_02010002_rina.kfm-c7a3c7a4cf3e2245.bin"),
            Put("b-v7", "npcbakes.stamp"),
        };
        var kept = new[]
        {
            Put("a-v7", "animbake-pc-male-base-706e48951a185347.bin"),
            Put("a-v7", "animbake-pc-female-706e48951a185347.bin"),
            Put("b-v7", "atlas-awaken_i3.dds-259075cb14a1f93f.bin"),
            Put("b-v7", "lampheads-259075cb14a1f93f.bin"),
        };
        Assert.That(OldNpcBakes.Remove(root), Is.EqualTo(3), "the bakes (the stamp is not one)");
        Assert.That(gone.Where(File.Exists), Is.Empty);
        Assert.That(kept.Where(f => !File.Exists(f)), Is.Empty);
        Assert.That(OldNpcBakes.Remove(root), Is.Zero, "a second start finds none");
    }

    [Test]
    public void AFileThatCannotGoKeepsNoOther()
    {
        // a folder of the file's name: the delete is refused on every system, as that of a file another client has open is on Windows
        Directory.CreateDirectory(Path.Combine(root, "a-v7", "npcbakes.stamp"));
        var unsure = Put("a-v7", "animbake-02_01_02010001_02010001_stan.kfm-706e48951a185347.bin");
        var gone = Put("b-v7", "animbake-02_01_02010002_02010002_rina.kfm-c7a3c7a4cf3e2245.bin");
        Assert.That(OldNpcBakes.Remove(root), Is.EqualTo(1));
        Assert.That(File.Exists(gone), Is.False);
        Assert.That(File.Exists(unsure), Is.True, "with its stamp there the folder still counts as whole for an earlier version");
    }

    [Test]
    public void ALinkedFolderIsNotOurs()
    {
        var other = Directory.CreateTempSubdirectory("old-npc-bakes-other-").FullName;
        try
        {
            var file = Path.Combine(other, "animbake-02_01_02010001_02010001_stan.kfm-706e48951a185347.bin");
            File.WriteAllText(file, "x");
            try { Directory.CreateSymbolicLink(Path.Combine(root, "a-v7"), other); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Assert.Ignore("no right to make a link here"); }
            Assert.That(OldNpcBakes.Remove(root), Is.Zero);
            Assert.That(File.Exists(file), Is.True);
        }
        finally { Directory.Delete(other, true); }
    }

    [Test]
    public void AFreshInstallHasNoFolder() => Assert.That(OldNpcBakes.Remove(Path.Combine(root, "none")), Is.Zero);
}
