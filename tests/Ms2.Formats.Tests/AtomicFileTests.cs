using System.Text;
using System.Xml.Linq;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The one writer of the player's own files (<see cref="AtomicFile"/>) and the reading of a damaged settings file
/// (<see cref="ConfigSalvage"/>).</summary>
public class AtomicFileTests
{
    string dir;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "ms2-atomic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(dir, recursive: true);

    string At(string name) => Path.Combine(dir, name);

    [Test]
    public void AFileIsWrittenAndReplacedAndNothingElseIsLeft()
    {
        var path = Path.Combine(dir, "new", "folder", "a.txt");
        AtomicFile.Write(path, "one");
        AtomicFile.Write(path, "two é", flush: false);
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(Encoding.UTF8.GetBytes("two é")), "UTF-8 without a byte order mark");
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)), Is.EqualTo(new[] { path }));
    }

    [Test]
    public void AWriteThatFailsPartWayKeepsTheOldFileWhole()
    {
        var path = At("a.txt");
        File.WriteAllText(path, "old");
        Assert.Throws<IOException>(() => AtomicFile.Write(path, s =>
        {
            s.Write(new byte[100000]);
            throw new IOException("disk full");
        }));
        Assert.That(File.ReadAllText(path), Is.EqualTo("old"));
        Assert.That(Directory.GetFiles(dir), Has.Length.EqualTo(1), "no temporary file is left");
    }

    [Test]
    public void ALinkIsWrittenThrough()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("links need a privilege on Windows");
        var real = At("real.xml");
        var link = At("GameOption.xml");
        File.WriteAllText(real, "<ms2/>");
        File.CreateSymbolicLink(link, real);
        GameOption.WriteFile(link, new XDocument(new XElement("ms2", new XElement("option"))));
        Assert.That(new FileInfo(link).LinkTarget, Is.EqualTo(real), "the link stays");
        Assert.That(XDocument.Load(real).Root.Element("option"), Is.Not.Null, "its target has the new text");

        var gone = At("not-yet.xml");
        var ahead = At("ahead.xml");
        File.CreateSymbolicLink(ahead, gone);
        AtomicFile.Write(ahead, "x");
        Assert.That(File.ReadAllText(gone), Is.EqualTo("x"), "a link to a file that is not there yet makes it");
    }

    [Test]
    public void AReadOnlyFileIsRefusedAndStays()
    {
        var path = At("GameOption.xml");
        File.WriteAllText(path, "<ms2/>");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => GameOption.WriteFile(path, new XDocument(new XElement("other"))));
            Assert.That(File.ReadAllText(path), Is.EqualTo("<ms2/>"));
            Assert.That(Directory.GetFiles(dir), Has.Length.EqualTo(1));
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    [Test]
    public void TheNewFileKeepsTheOldOnesMode()
    {
        if (OperatingSystem.IsWindows()) Assert.Ignore("Unix file modes");
        var path = At("a.txt");
        File.WriteAllText(path, "old");
        const UnixFileMode own = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(path, own);
        AtomicFile.Write(path, "new");
        Assert.That(File.GetUnixFileMode(path), Is.EqualTo(own));
    }

    [Test]
    public void EveryDamagedFileIsKeptOnce()
    {
        var path = At("settings.cfg");
        File.WriteAllText(path, "first");
        var a = AtomicFile.KeepDamaged(path);
        Assert.That(AtomicFile.KeepDamaged(path), Is.EqualTo(a), "the same bytes are not copied again");
        File.WriteAllText(path, "second");
        var b = AtomicFile.KeepDamaged(path);
        Assert.That((File.ReadAllText(a), File.ReadAllText(b)), Is.EqualTo(("first", "second")));
        Assert.That(Directory.GetFiles(dir), Has.Length.EqualTo(3));
    }

    static List<string> Entries(string text, Func<string, bool> accept)
    {
        var got = new List<string>();
        ConfigSalvage.Read(text, (section, entry) =>
        {
            if (!accept(entry)) return false;
            got.Add(section + "/" + entry.Replace("\n", "\\n"));
            return true;
        });
        return got;
    }

    [Test]
    public void EntriesAfterTheDamageAreFound()
    {
        const string text = "; comment\n[paths]\n\ndata=\"/games/a=b;[c]\"\n\n[render]\n\nfsr=\u0001\u0002\nui_scale=150\r\nnotes=\"cut of\n[ui]\nkey=true\n";
        Assert.That(Entries(text, ConfigSalvage.IsWholeLine), Is.EqualTo(new[]
        {
            "paths/data=\"/games/a=b;[c]\"", "render/fsr=\u0001\u0002", "render/ui_scale=150", "ui/key=true",
        }));
    }

    [Test]
    public void AValueOverSeveralLinesIsOneEntry()
    {
        const string text = "[a]\nlist=[1,\n2, \"]\\\"\",\n3]\nafter=1\n";
        Assert.That(Entries(text, _ => true), Is.EqualTo(new[] { "a/list=[1,\\n2, \"]\\\"\",\\n3]", "a/after=1" }));
    }

    [Test]
    public void ANulEndsAnEntryAndABadByteDoesNotStopTheRead()
    {
        var bytes = Encoding.Latin1.GetBytes("\u00EF\u00BB\u00BF[a]\nx=1\nname=\"\u00FF\"\ncut=\"ab\0\0\0\ny=2\0\0");
        Assert.That(ConfigSalvage.HasNul(bytes), Is.True);
        Assert.That(Entries(ConfigSalvage.Text(bytes), ConfigSalvage.IsWholeLine), Is.EqualTo(new[] { "a/x=1", "a/name=\"\uFFFD\"", "a/y=2" }));
    }

    [TestCase("a=1", true)]
    [TestCase("a=\"x\"", true)]
    [TestCase("a=", false)]
    [TestCase("a=\"x", false)]
    [TestCase("a=[1", false)]
    [TestCase("=1", false)]
    [TestCase("a=1\nb=2", false)]
    public void AWholeLineHasAValueThatCloses(string entry, bool whole) => Assert.That(ConfigSalvage.IsWholeLine(entry), Is.EqualTo(whole));
}
