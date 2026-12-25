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
    public void AFreshInstallHasNoFolder() => Assert.That(OldNpcBakes.Remove(Path.Combine(root, "none")), Is.Zero);
}
