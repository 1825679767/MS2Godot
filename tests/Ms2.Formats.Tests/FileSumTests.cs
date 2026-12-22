using Ms2.Formats.Cache;
using Ms2Godot;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The sum next to a per-install assembly (<see cref="FileSum"/>) and the precompiled image's use of it.</summary>
public class FileSumTests
{
    string dir;

    [SetUp] public void SetUp() => Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "ms2-sum-" + Guid.NewGuid().ToString("N")));
    [TearDown] public void TearDown() => Directory.Delete(dir, true);

    string[] Files() => Directory.GetFiles(dir).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();

    string Made(string name, byte[] bytes)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path + ".tmp", bytes);
        FileSum.Publish(path + ".tmp", path);
        return path;
    }

    [TestCase(0)]
    [TestCase(10)]
    [TestCase((1 << 20) - 1)]
    [TestCase(1 << 20)]
    [TestCase((2 << 20) + 5)]
    public void APublishedFileIsWholeUntilAByteChanges(int length)
    {
        var bytes = new byte[length];
        new Random(length).NextBytes(bytes);
        var path = Made("a.dll", bytes);
        Assert.That(Files(), Is.EqualTo(new[] { "a.dll", "a.dll.sum" }));
        Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Whole));
        foreach (int at in new[] { 0, length / 2, length - 1 }.Where(i => i >= 0 && i < length).Distinct())
        {
            var bad = (byte[])bytes.Clone();
            bad[at] ^= 1;
            File.WriteAllBytes(path, bad);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(at + 1));
            Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Damaged), $"byte {at}");
        }
        File.WriteAllBytes(path, bytes.Append((byte)0).ToArray());
        Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Damaged), "a byte more");
    }

    [Test]
    public void AMissingFileOrSumIsToldApart()
    {
        var path = Path.Combine(dir, "a.dll");
        Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Missing));
        Made("a.dll", new byte[] { 1, 2, 3 });
        foreach (var text in new[] { "", "\0\0\0\0\0\0\0\0\0\0\0", "3", "3 xyz\n", "-3 00000000\n" })
        {
            File.WriteAllText(path + FileSum.Suffix, text);
            Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Unknown), text);
        }
        FileSum.Drop(path);
        Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Unknown));
        File.Delete(path);
        Assert.That(FileSum.Check(path), Is.EqualTo(FileSum.State.Missing));
    }

    [Test]
    public void AFileThatCouldNotBePutInPlaceLeavesNoSum()
    {
        var path = Path.Combine(dir, "a.dll");
        Directory.CreateDirectory(path);   // stands in for a file another process holds: the rename fails
        File.WriteAllBytes(path + ".tmp", new byte[] { 1 });
        Assert.That(() => FileSum.Publish(path + ".tmp", path), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(Files(), Is.Empty, "no sum, no temporary file");
    }

    /// <summary>An image with a damaged page keeps its headers, so it still names its module: its sum has it compiled again.
    /// The image kept keeps its sum; the sum of an old image goes with it.</summary>
    [Test]
    public void ADamagedImageIsCompiledAgain()
    {
        if (OperatingSystem.IsWindows()) Assert.Pass("the stand-in compiler is a shell script");
        var dll = Path.Combine(dir, "Lib.dll");
        File.Copy(typeof(object).Assembly.Location, dll);   // precompiled, as the shared framework's libraries are
        var compiler = Path.Combine(dir, "crossgen2");
        File.WriteAllText(compiler, "#!/bin/sh\ncp \"$1\" \"$3\"\n");
        var old = PrecompiledImage.NameOf(dll, Guid.NewGuid(), "8.0");
        File.WriteAllBytes(old, new byte[1]);
        File.WriteAllText(old + FileSum.Suffix, "1 00000000\n");
        double? Compile() => PrecompiledImage.Compile(compiler, dll, "8.0", Array.Empty<string>(), TimeSpan.FromSeconds(30),
            w => Assert.Fail(w), f => FileSum.Check(f) == FileSum.State.Whole, FileSum.Publish);
        var image = PrecompiledImage.NameOf(dll, PrecompiledImage.Mvid(dll).Value.id, "8.0");

        Assert.That(Compile(), Is.GreaterThanOrEqualTo(0));
        Assert.That(Files(), Is.EqualTo(new[] { "Lib.dll", Path.GetFileName(image), Path.GetFileName(image) + ".sum", "crossgen2" }));
        Assert.That(Compile(), Is.EqualTo(-1), "a whole image stays");

        using (var fs = new FileStream(image, FileMode.Open, FileAccess.Write)) { fs.Position = fs.Length - 8192; fs.Write(new byte[4096]); }
        Assert.That(PrecompiledImage.ImageOf(dll, "8.0", out _), Is.EqualTo(image), "its headers alone do not tell");
        Assert.That(FileSum.Check(image), Is.EqualTo(FileSum.State.Damaged));
        Assert.That(Compile(), Is.GreaterThanOrEqualTo(0));
        Assert.That(FileSum.Check(image), Is.EqualTo(FileSum.State.Whole));

        FileSum.Drop(image);
        Assert.That(Compile(), Is.GreaterThanOrEqualTo(0), "an image of an earlier version, with no sum");
        Assert.That(PrecompiledImage.ImageOf(dll, "9.0", out var note), Is.Null);
        Assert.That(note, Does.Contain(Path.GetFileName(image)).And.Not.Contain(".sum"));
    }
}
