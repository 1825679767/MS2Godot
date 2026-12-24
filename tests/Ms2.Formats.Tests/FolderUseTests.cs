using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Which client folders keep their preparation: those the player can still start with, and for a while those that went.</summary>
[TestFixture]
public class FolderUseTests
{
    string file;
    static readonly DateTime Now = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
    static readonly DateTime Later = Now + FolderUse.Grace + TimeSpan.FromDays(1);
    [SetUp] public void SetUp() => file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "folders-" + Guid.NewGuid().ToString("N"));
    [TearDown] public void TearDown() { File.Delete(file); File.Delete(file + ".lock"); }

    static readonly string[] None = Array.Empty<string>();

    [Test]
    public void AWantedFolderStaysAndARemovedOneGoesLater()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a1", "shared" }, Now);
        use.Note("/b/Data/", new[] { "b1", "shared" }, Now);
        // no disk is asked: neither folder exists here, and no stamp names the files of the second
        FolderUse.Kept Kept(string[] wanted, DateTime utc) => use.Keep(new[] { "a1", "shared" }, "/a/Data", new[] { "a1", "shared" }, wanted, utc);
        Assert.That(Kept(new[] { "/a/Data", "/b/Data", null }, Later).Has("b1"), Is.True);
        Assert.That(Kept(new[] { "/a/Data" }, Now + TimeSpan.FromDays(1)).Has("b1"), Is.True, "a server removed today can come back tomorrow");
        var kept = Kept(new[] { "/a/Data" }, Later);
        Assert.That((kept.Has("a1"), kept.Has("shared"), kept.Has("b1")), Is.EqualTo((true, true, false)), "what both have stays");
        Assert.That(use.Keep(new[] { "a1", "b1", "shared" }, "/a/Data", None, new[] { "/a/Data" }, Later).Has("b1"), Is.False, "its files are still there");
        Assert.That(Kept(null, Later).Has("b1"), Is.True, "a list that cannot be read takes nothing away");
    }

    /// <summary>The setup removes old files before it notes the folder again: the line has the hashes of before the patch then.</summary>
    [Test]
    public void WhatWasPreparedBeforeAPatchGoes()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a1", "index1" }, Now);
        use.Note("/b/Data", new[] { "b1", "index9" }, Now);
        var kept = use.Keep(new[] { "a2", "index2", "map2" }, "/a/Data/", new[] { "a2", "index2" }, new[] { "/a/Data", "/b/Data" }, Now);
        Assert.That((kept.Has("a1"), kept.Has("a2"), kept.Has("b1")), Is.EqualTo((false, true, true)));
        Assert.That(kept.HasAll("Xml=index1,Map=map2,nif=n"), Is.False);
        Assert.That(kept.HasAll("Xml=index2,Map=map1,nif=n"), Is.False);
        Assert.That(kept.HasAll("Xml=index2,Map=map2,nif=n"), Is.True);
        Assert.That(kept.HasAll("Xml=index9,Map=map9,nif=n"), Is.True, "the other folder's, whose disk is away");
        // patched to the version an unwanted folder has: its files are in use now
        use.Note("/old/Data", new[] { "a2", "index2" }, Now - TimeSpan.FromDays(90));
        Assert.That(use.Keep(new[] { "a2", "index2" }, "/a/Data", new[] { "a2", "index2" }, new[] { "/a/Data" }, Now).Has("a2"), Is.True);
    }

    [Test]
    public void AFolderIsForgottenWithItsPreparation()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a0" }, Now - TimeSpan.FromDays(90));
        use.Note("/a/Data", new[] { "a1", "shared" }, Now);
        use.Note("/b/Data", new[] { "b1", "shared" }, Now - TimeSpan.FromDays(90));
        var wanted = new[] { "/a/Data" };
        Assert.That(use.AnyToGo(wanted, Now), Is.True);
        use.Forget(wanted, Now);
        Assert.That(File.ReadAllLines(file), Has.Length.EqualTo(1).And.All.Contain("a1"));
        Assert.That(use.AnyToGo(wanted, Now), Is.False, "also one that shared a file with a folder that stays");
    }

    [Test]
    public void AFolderAClientRunsWithStays()
    {
        var use = new FolderUse(file);
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var start = self.StartTime.ToUniversalTime();
        use.Note("/a/Data", new[] { "a1" }, start, Environment.ProcessId);
        Assert.That(use.AnyToGo(None, start + TimeSpan.FromDays(40)), Is.False);
        use.Note("/a/Data", new[] { "a1" }, start + TimeSpan.FromDays(1), int.MaxValue);
        Assert.That(use.AnyToGo(None, start + TimeSpan.FromDays(40)), Is.False, "another one that came and went does not end that");
        use.Note("/b/Data", new[] { "b1" }, start - TimeSpan.FromDays(1), Environment.ProcessId);
        Assert.That(use.AnyToGo(new[] { "/a/Data" }, start + TimeSpan.FromDays(40)), Is.True, "a process that got the number later is none");
    }

    [Test]
    public void AFolderThatBreaksALineOrIsNoneStopsNothing()
    {
        var use = new FolderUse(file);
        use.Note("/a/Data", new[] { "a1" }, Now);
        use.Note("/tab\there\n/Data", new[] { "t1" }, Now);
        Assert.That(File.ReadAllLines(file), Has.Length.EqualTo(1));
        Assert.That(use.AnyToGo(new[] { "/a\0b", "/a/Data" }, Later), Is.False, "a folder no disk can have, from a list edited by hand");
        Assert.That(use.Others("/b/Data"), Is.EqualTo(new[] { "a1" }));
    }

    [Test]
    public void ClientsThatStartTogetherAreBothNoted()
    {
        Parallel.For(0, 16, i => new FolderUse(file).Note($"/f{i}/Data", new[] { "h" + i }, Now));
        Assert.That(File.ReadAllLines(file), Has.Length.EqualTo(16));
    }
}
