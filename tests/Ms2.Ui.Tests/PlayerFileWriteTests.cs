using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Ms2.Ui.Hud;
using Ms2.Ui.Launch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The files the UI code keeps for the player: a save replaces the file whole (a reader that has the old one open still reads
/// all of it, and no temporary file is left), a file that did not read whole is copied before it is replaced, and one that
/// cannot be read now is not written over.
/// </summary>
public class PlayerFileWriteTests
{
    string dir;

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "player-files-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
    }

    [TearDown]
    public void TearDown()
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { }
    }

    /// <summary>Runs <paramref name="save"/> over an existing file of <paramref name="old"/> with a reader on it.</summary>
    static void ExpectReplacedWhole(string path, string old, Action save, string what)
    {
        File.WriteAllText(path, old);
        using (var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            save();
            using var text = new StreamReader(reader, new UTF8Encoding(false));
            Assert.That(text.ReadToEnd(), Is.EqualTo(old), what + ": the old file is changed in place, so a cut-off save damages it");
        }
        Assert.That(File.ReadAllText(path), Is.Not.EqualTo(old), what + ": saved");
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(path)!), Is.EqualTo(new[] { path }), what + ": nothing else is left");
    }

    static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    // ---- the server list ---------------------------------------------------------------------------------------------
    string Servers => Path.Combine(dir, ServerList.DefaultFileName);

    static ServerList With(ServerList list, string name)
    {
        Assert.That(list.Add(name, "192.0.2.1:6553", out string problem), Is.True, problem);
        return list;
    }

    [Test]
    public void TheServerListIsReplacedWhole()
    {
        var list = With(new ServerList(), "A");
        // a list that reads: one that does not is kept beside the new one (below)
        ExpectReplacedWhole(Servers, "{\"servers\":[],\"later\":\"" + new string('x', 5000) + "\"}", () => Assert.That(list.Save(Servers, out _), Is.True), "server list");
    }

    [TestCase("{\"servers\":[{\"name\":\"Mine\",\"addr", TestName = "ADamagedServerListIsKeptBesideTheNewOne(cut off)")]
    [TestCase("{\"servers\":null}", TestName = "ADamagedServerListIsKeptBesideTheNewOne(no list)")]
    public void ADamagedServerListIsKeptBesideTheNewOne(string damaged)
    {
        File.WriteAllText(Servers, damaged);
        var list = With(ServerList.Load(Servers), "B");
        Assert.That(list.Save(Servers, out string problem), Is.True, problem);
        Assert.That(File.Exists(Servers + ".damaged") ? File.ReadAllText(Servers + ".damaged") : null, Is.EqualTo(damaged));
        Assert.That(ServerList.Load(Servers).Entries.Select(e => e.Name), Is.EqualTo(new[] { "B" }));
        Assert.That(With(list, "C").Save(Servers, out _), Is.True);
        Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(2), "one copy, not one a save");
    }

    /// <summary>A row this version cannot use is no damage: it stays in the file, behind the rows it shows.</summary>
    [Test]
    public void ARowThatDoesNotReadStaysInTheServerList()
    {
        File.WriteAllText(Servers, "{\"servers\":[{\"name\":\"Mine\",\"address\":\"no port at:all\"}]}");
        var list = With(ServerList.Load(Servers), "B");
        Assert.That(list.Save(Servers, out string problem), Is.True, problem);
        Assert.That(With(list, "C").Save(Servers, out _), Is.True);
        Assert.That(File.ReadAllText(Servers), Does.Contain("no port at:all"));
        Assert.That(Directory.GetFiles(dir), Is.EqualTo(new[] { Servers }), "no copy");
        Assert.That(ServerList.Load(Servers).Entries.Select(e => e.Name), Is.EqualTo(new[] { "B", "C" }));
    }

    [Test]
    public void AWholeServerListLeavesNoCopy()
    {
        Assert.That(With(new ServerList(), "A").Save(Servers, out _), Is.True);
        Assert.That(With(ServerList.Load(Servers), "B").Save(Servers, out _), Is.True);
        Assert.That(Directory.GetFiles(dir), Is.EqualTo(new[] { Servers }));
        Assert.That(ServerList.Load(Servers).Count, Is.EqualTo(2));
    }

    [Test]
    public void AServerListThatCouldNotBeReadIsNotWrittenOver()
    {
        Assert.That(With(new ServerList(), "A").Save(Servers, out _), Is.True);
        string before = File.ReadAllText(Servers);
        ServerList list;
        using (Hold(Servers)) list = ServerList.Load(Servers);
        Assert.That(list.Count, Is.Zero);
        Assert.That(With(list, "B").Save(Servers, out string problem), Is.False);
        Assert.That(problem, Is.Not.Empty);
        Assert.That(File.ReadAllText(Servers), Is.EqualTo(before));
    }

    // ---- the block list ----------------------------------------------------------------------------------------------
    string Blinds => Path.Combine(dir, BlindList.FileName);

    static BlindList NewBlindList() => new() { LocalNow = () => 100, ServerNow = () => 100 };

    [Test]
    public void TheBlockListIsReplacedWhole()
    {
        var l = NewBlindList();
        string old = "<ms2><!--" + new string('x', 5000) + "--></ms2>";
        File.WriteAllText(Blinds, old);
        l.Load(Blinds);
        ExpectReplacedWhole(Blinds, old, () => l.Block(0, "Ann"), "block list");
    }

    [TestCase("<ms2><blind type=\"0\" target=\"Bob\" time=\"9", TestName = "ADamagedBlockListIsKeptBesideTheNewOne(cut off)")]
    [TestCase("<other/>", TestName = "ADamagedBlockListIsKeptBesideTheNewOne(another root)")]
    public void ADamagedBlockListIsKeptBesideTheNewOne(string damaged)
    {
        File.WriteAllText(Blinds, damaged);
        var l = NewBlindList();
        l.Load(Blinds);
        l.Block(0, "Ann");
        l.Block(0, "Cid");
        Assert.That(File.Exists(Blinds + ".damaged") ? File.ReadAllText(Blinds + ".damaged") : null, Is.EqualTo(damaged));
        Assert.That(Directory.GetFiles(dir).Length, Is.EqualTo(2), "one copy, not one a save");
        Assert.That(XDocument.Load(Blinds).Root!.Elements("blind").Count(), Is.EqualTo(2));
    }

    [Test]
    public void ABlockListThatCouldNotBeReadIsNotWrittenOver()
    {
        const string Before = "<ms2><blind type=\"0\" target=\"Bob\" time=\"9000\"/></ms2>";
        File.WriteAllText(Blinds, Before);
        var l = NewBlindList();
        using (Hold(Blinds)) l.Load(Blinds);
        l.Block(0, "Ann");
        Assert.That(File.ReadAllText(Blinds), Is.EqualTo(Before));
        l.Load(Blinds);
        l.Block(0, "Ann");
        Assert.That(XDocument.Load(Blinds).Root!.Elements("blind").Count(), Is.EqualTo(2), "read again, it saves again");
    }

    // ---- the guide quest files, staged uploads, downloaded pictures ----------------------------------------------------
    [Test]
    public void TheGuideQuestFilesAreReplacedWhole()
    {
        var write = typeof(LearningQuestController).GetMethod("WriteFile", BindingFlags.NonPublic | BindingFlags.Static)!;
        string path = Path.Combine(dir, "guide.xml");
        var doc = new XDocument(new XElement("ms2", new XElement("quest", new XAttribute("id", 1))));
        ExpectReplacedWhole(path, new string('x', 5000), () => write.Invoke(null, new object[] { path, doc }), "guide quests");
        Assert.That(File.ReadAllText(path), Is.EqualTo("<ms2>\n    <quest id=\"1\" />\n</ms2>".ReplaceLineEndings()), "the same text as before");
    }

    /// <summary>The staged file goes first (as the client's), so the new one must appear under its name only when it is whole.</summary>
    [Test]
    public void AStagedUploadAppearsWhole()
    {
        string path = Path.Combine(dir, "staged.m2u");
        var data = new byte[70_000];
        new Random(3).NextBytes(data);
        using var arrived = new ManualResetEventSlim();
        string how = null;
        using var watch = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName };
        void Note(string name, string kind)
        {
            if (name != "staged.m2u") return;
            Interlocked.CompareExchange(ref how, kind, null);
            arrived.Set();
        }
        watch.Created += (_, e) => Note(e.Name, "created");
        watch.Renamed += (_, e) => Note(e.Name, "renamed");
        watch.EnableRaisingEvents = true;
        Assert.That(UgcUploadFormat.WriteStagedBytes(new object(), () => false, data, path, 0x55), Is.Zero);
        Assert.That(arrived.Wait(5000), Is.True, "the watcher saw the file");
        Assert.That(how, Is.EqualTo("renamed"));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(data));
    }

    [Test]
    public void OnlyAPictureThatWasLookedAtIsRefused()
    {
        string path = Path.Combine(dir, "picture.png");
        Assert.That((ProfileImages.ReadPicture(path, out bool refused), refused), Is.EqualTo(((byte[])null, false)), "missing");
        File.WriteAllBytes(path, new byte[11]);
        using (Hold(path))
            Assert.That((ProfileImages.ReadPicture(path, out refused), refused), Is.EqualTo(((byte[])null, false)), "held by another program");
        Assert.That(ProfileImages.ReadPicture(path, out refused, 11), Has.Length.EqualTo(11));
        Assert.That(refused, Is.False);
        Assert.That((ProfileImages.ReadPicture(path, out refused, 10), refused), Is.EqualTo(((byte[])null, true)), "over the cap");
        File.WriteAllBytes(path, Array.Empty<byte>());
        Assert.That((ProfileImages.ReadPicture(path, out refused), refused), Is.EqualTo(((byte[])null, true)), "empty");
    }
}
