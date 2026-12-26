using Ms2.Formats.Cache;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>What is removed of the copies earlier versions kept (<see cref="OldCopies"/>): theirs, and nothing else.</summary>
public class OldCopiesTests
{
    string dir;
    string Root => Path.Combine(dir, "uigen");
    string Code => Path.Combine(Root, "KEY-1");

    [SetUp] public void Make() => dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ms2-old-" + Guid.NewGuid().ToString("N"))).FullName;
    [TearDown] public void Drop() => Directory.Delete(dir, true);

    string Put(params string[] path)
    {
        var f = Path.Combine([dir, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, "x");
        return f;
    }

    [Test]
    public void OnlyWhatEarlierVersionsWrote()
    {
        string[] old =
        {
            Put("uigen", "data-0123456789abcdef", "inputs.txt"), Put("uigen", "data-0123456789abcdef", "tables", "a.bin"),
            Put("uigen", "xml-stamp.txt"), Put("uigen", "xml-stamp-00ff.txt"), Put("uigen", "KEY-1", "additional-00ff-v3.bin"),
            Put("navmesh", "02000001_tw_tria.v5.00ff.navmesh"), Put("navmesh", "02000001_tw_tria.inputs"), Put("navmesh", "a.v5.0.navmesh.00.tmp"),
        };
        string[] others =
        {
            Put("uigen", "data-mine", "notes.txt"), Put("uigen", "data-0123456789abcdef0", "x"), Put("uigen", "stamps.tsv"), Put("uigen", "KEY-1", "Ms2.UiCode.dll"),
            Put("options.xml"), Put("shots", "data-0123456789abcdef", "a.png"),
        };
        OldCopies.Remove(Root, Code);
        Assert.That(old.Where(File.Exists), Is.Empty);
        Assert.That(others.Where(f => !File.Exists(f)), Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(dir, "navmesh")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(Root, "data-0123456789abcdef")), Is.False);
        Assert.DoesNotThrow(() => OldCopies.Remove(Root, Code));      // nothing left, or a second game at the same time
        Assert.DoesNotThrow(() => OldCopies.Remove(Path.Combine(dir, "none"), Path.Combine(dir, "none", "KEY")));
    }

    [Test]
    public void AFileOfTheUsersKeepsTheFolder()
    {
        var mine = Put("navmesh", "readme.txt");
        var mesh = Put("navmesh", "a.v5.0.navmesh");
        Directory.CreateDirectory(Root);
        OldCopies.Remove(Root, Code);
        Assert.That(File.Exists(mine), Is.True);
        Assert.That(File.Exists(mesh), Is.False);
    }

    /// <summary>A folder put elsewhere with a link: the link goes, the files behind it stay.</summary>
    [Test]
    public void ALinkIsNotFollowed()
    {
        var far = Put("disk", "tables", "a.bin");
        var mesh = Put("disk", "mesh", "a.v5.0.navmesh");
        Directory.CreateDirectory(Root);
        Directory.CreateSymbolicLink(Path.Combine(Root, "data-0123456789abcdef"), Path.Combine(dir, "disk", "tables"));
        Directory.CreateSymbolicLink(Path.Combine(dir, "navmesh"), Path.Combine(dir, "disk", "mesh"));
        OldCopies.Remove(Root, Code);
        Assert.That(File.Exists(far) && File.Exists(mesh), Is.True);
        Assert.That(Directory.Exists(Path.Combine(Root, "data-0123456789abcdef")), Is.False);
    }
}
