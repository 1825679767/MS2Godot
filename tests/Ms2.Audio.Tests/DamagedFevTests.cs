using System.Text;
using Ms2.Audio;
using NUnit.Framework;

namespace Ms2.Audio.Tests;

/// <summary>
/// A damaged sound project: a negative chunk size, name length or point count moved the reader back, so the parse read the
/// same bytes for ever. Each size is refused before it is used. The project here is a small whole one, damaged one size at a
/// time.
/// </summary>
public class DamagedFevTests
{
    /// <summary>A project file in pieces; every size it writes is remembered by name, for the damage.</summary>
    sealed class Project
    {
        readonly MemoryStream o = new();
        public readonly Dictionary<string, int> At = new();
        public Project I(int v, string name = null)
        {
            if (name != null) At[name] = (int)o.Position;
            o.Write(BitConverter.GetBytes(v));
            return this;
        }
        public Project Raw(string s) { o.Write(Encoding.ASCII.GetBytes(s)); return this; }
        public Project Zero(int n) { o.Write(new byte[n]); return this; }
        /// <summary>A length (with its closing zero) and the text.</summary>
        public Project Text(string s, string name) => I(s.Length + 1, name).Raw(s + "\0");
        public Project Chunk(string tag, Project body)
        {
            Raw(tag); I((int)body.o.Length, tag);
            foreach (var (k, v) in body.At) At[k] = v + (int)o.Position;
            o.Write(body.o.ToArray());
            if ((o.Length & 1) != 0) o.WriteByte(0);
            return this;
        }
        public byte[] Bytes => o.ToArray();
    }

    static readonly string[] Strings = ["group", "event", "(distance)", "def"];

    static Project Whole()
    {
        var strr = new Project().I(Strings.Length, "strings");
        for (int i = 0, at = 0; i < Strings.Length; at += Strings[i++].Length + 1) strr.I(at);
        foreach (var s in Strings) strr.Raw(s + "\0");

        var lgcy = new Project().Zero(8).Text("proj", "project name").I(1, "banks").I(1, "bank languages")
            .Zero(8).Zero(8).I(-1).Text("bank", "bank name");
        // the category tree: a master with one child
        lgcy.Text("master", "category name").Zero(16).I(1, "sub categories").Text("sfx", "sub category name").Zero(16).I(0);
        // one group with one user property of each kind, and one layered 3D event
        lgcy.I(1, "top groups").I(0)
            .I(2, "properties").Text("a", "property name").I(0).I(5).Text("b", "second property name").I(2).Text("text", "property text")
            .I(0, "sub groups").I(1, "events");
        lgcy.I(8).I(1).Zero(0x34 - 8).I(0x10 | 0x04000000).Zero(0xa8 - 0x38);
        lgcy.I(1, "layers").I(0).I(1 << 16).I(1 | 0 << 16);
        return Finish(strr, lgcy);
    }

    static Project Finish(Project strr, Project lgcy)
    {
        // the layer's 10 bytes are u32 flags, u16 parameter, u16 sounds, u16 envelopes: written above as flags, (0, 1), then the
        // envelope count with the first half of the sound; the 58 byte sound ends the odd halves
        lgcy.Zero(56);
        lgcy.I(-1).I(0).I(0).I(0xc).I(0).I(1, "points").I(0).Zero(8);
        lgcy.I(1, "parameters").I(2).I(0).I(0).I(BitConverter.SingleToInt32Bits(100f)).Zero(16);
        lgcy.I(0, "event properties").I(1, "categories").Text("master/sfx", "event category");
        // the sound definitions' one property record, then the definitions: one, silent
        lgcy.I(1).Zero(SoundProperties.Size);
        lgcy.I(1).I(3).I(0).I(1).I(2).I(100);
        // the music: one segment with its sound bank (these sizes count their own 8 byte heads)
        lgcy.I(56).Raw("comp").I(48).Raw("sgms").I(40).Raw("sgmd").I(1).I(1).Raw("smp ").Text("segment", "segment bank name").I(0).I(0);

        var p = new Project().Raw("RIFF").I(0).Raw("FEV ").Raw("FMT ").I(4).I(0).Raw("LIST").I(0).Raw("PROJ");
        p.Chunk("OBCT", new Project().I(1, "objects").I(17).I(1));
        p.Chunk("LANG", new Project().I(1, "languages").Text("Korea", "language name").I(0));
        p.Chunk("EPRP", new Project().I(1, "envelope points").I(0).I(BitConverter.SingleToInt32Bits(0.5f)).I(0));
        p.Chunk("LGCY", lgcy);
        p.Chunk("STRR", strr);
        return p;
    }

    static string[] Sizes => Whole().At.Keys.ToArray();

    /// <summary>Loads on its own thread: a loop that never ends fails the test instead of stopping the run.</summary>
    static (FevProject Fev, Exception Error) Load(byte[] bytes)
    {
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"damaged-{Guid.NewGuid():N}.fev");
        File.WriteAllBytes(path, bytes);
        try
        {
            FevProject fev = null; Exception err = null;
            var t = new Thread(() => { try { fev = FevProject.Load(path); } catch (Exception e) { err = e; } }) { IsBackground = true };
            t.Start();
            Assert.That(t.Join(TimeSpan.FromSeconds(10)), Is.True, "the parse did not end");
            return (fev, err);
        }
        finally { File.Delete(path); }
    }

    [Test]
    public void TheWholeProjectIsRead()
    {
        var (fev, err) = Load(Whole().Bytes);
        Assert.That(err, Is.Null);
        var ev = fev.AllEvents.Single();
        Assert.Multiple(() =>
        {
            Assert.That(ev.Name, Is.EqualTo("event"));
            Assert.That(ev.Group, Is.EqualTo("proj/group"));
            Assert.That(ev.Category, Is.EqualTo("master/sfx"));
            Assert.That(ev.Rolloff, Is.Not.Null);
        });
    }

    /// <summary>Every size of the project, damaged: negative ones (among them those that step back exactly onto the same
    /// chunk or record) and one too large for the file.</summary>
    [Test]
    public void ABadSizeIsRefused([ValueSource(nameof(Sizes))] string size,
        [Values(-1, -4, -8, -9, -24, int.MinValue, int.MaxValue, 0x00ffffff)] int value)
    {
        var p = Whole();
        var b = p.Bytes;
        BitConverter.GetBytes(value).CopyTo(b, p.At[size]);
        var (fev, err) = Load(b);
        Assert.That(fev, Is.Null, "a damaged project is not used");
        Assert.That(err, Is.InstanceOf<InvalidDataException>());
        Assert.That(err.Message, Does.StartWith("FEV: bad size"));
    }

    /// <summary>The length of these texts counts their closing zero, so there is none of 0.</summary>
    [TestCase("project name")]
    [TestCase("bank name")]
    [TestCase("segment bank name")]
    public void ANameWithNoLengthIsRefused(string size)
    {
        var p = Whole();
        var b = p.Bytes;
        BitConverter.GetBytes(0).CopyTo(b, p.At[size]);
        var (fev, err) = Load(b);
        Assert.That(fev, Is.Null, "a damaged project is not used");
        Assert.That(err, Is.InstanceOf<InvalidDataException>());
        Assert.That(err.Message, Is.EqualTo($"FEV: bad size 0 at {p.At[size]}"));
    }

    /// <summary>Groups nested without an end: refused, as no catch stops a thread that is out of stack.</summary>
    [Test]
    public void EndlessNestingIsRefused()
    {
        var p = Whole();
        var b = p.Bytes;
        int at = p.At["top groups"] + 4;
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        for (int i = 0; i < 200_000; i++) { w.Write(0); w.Write(0); w.Write(1); w.Write(0); }
        var deep = b[..at].Concat(o.ToArray()).Concat(b[at..]).ToArray();
        BitConverter.GetBytes(BitConverter.ToInt32(b, p.At["LGCY"]) + (int)o.Length).CopyTo(deep, p.At["LGCY"]);
        var (_, err) = Load(deep);
        Assert.That(err, Is.InstanceOf<InvalidDataException>());
        Assert.That(err.Message, Does.Contain("nested"));
    }
}
