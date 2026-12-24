using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Which client folders keep their preparation: those the player can still start with, and for a while those that went.</summary>
[TestFixture]
public class FolderUseTests
{
    string file;
    static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    [SetUp] public void SetUp() => file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "folders-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void TearDown() => File.Delete(file);

    [Test]
    public void AWantedFolderStaysAndARemovedOneGoesLater()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a1", "shared" }, Now);
        use.Note("/b/Data/", new[] { "b1", "shared" }, Now);
        var later = Now + FolderUse.Grace + TimeSpan.FromDays(1);
        // no disk is asked: neither folder exists here
        Assert.That(use.Sort(new[] { "/a/Data", "/b/Data", null }, later).Drop, Is.Empty);
        Assert.That(use.Sort(new[] { "/a/Data" }, Now + TimeSpan.FromDays(1)).Drop, Is.Empty, "a server removed today can come back tomorrow");
        var (keep, drop) = use.Sort(new[] { "/a/Data" }, later);
        Assert.That(keep, Is.EquivalentTo(new[] { "a1", "shared" }));
        Assert.That(drop, Is.EquivalentTo(new[] { "b1" }), "what both have stays");
        Assert.That(use.Sort(null, later).Drop, Is.Empty, "a list that cannot be read takes nothing away");
    }

    [Test]
    public void AFolderIsForgottenWithItsPreparation()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a0" }, Now - TimeSpan.FromDays(90));
        use.Note("/a/Data", new[] { "a1" }, Now);
        use.Note("/b/Data", new[] { "b1" }, Now - TimeSpan.FromDays(90));
        var drop = use.Sort(new[] { "/a/Data" }, Now).Drop;
        Assert.That(drop, Is.EquivalentTo(new[] { "b1" }));
        use.Forget(drop);
        Assert.That(File.ReadAllLines(file), Has.Length.EqualTo(1).And.All.Contain("a1"));
        Assert.That(use.Sort(Array.Empty<string>(), Now).Drop, Is.Empty);
    }
}
