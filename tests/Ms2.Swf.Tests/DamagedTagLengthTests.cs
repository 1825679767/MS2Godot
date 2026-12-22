using System.Text;
using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

/// <summary>
/// A damaged movie's tag length: a negative one moves the reader back, so the tag loop read the same tags for ever.
/// Every bad length ends the movie there, with the tags before it kept.
/// </summary>
public class DamagedTagLengthTests
{
    const int ShowFrame = 1, FrameLabel = 43, DefineSprite = 39, Unknown = 200;

    static byte[] Tag(int code, int length, params byte[] body)
    {
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        w.Write((ushort)(code << 6 | 63)); w.Write(length); w.Write(body);
        return o.ToArray();
    }

    static byte[] Label(string name) => Tag(FrameLabel, name.Length + 1, Encoding.ASCII.GetBytes(name + "\0"));

    static byte[] Movie(params byte[][] tags)
    {
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        w.Write("FWS"u8); w.Write((byte)10); w.Write(0);
        w.Write((byte)0);                                  // stage rectangle with 0 bits per side
        w.Write((ushort)(24 << 8)); w.Write((ushort)1);    // frame rate, frame count
        foreach (var t in tags) w.Write(t);
        w.Flush();
        var b = o.ToArray();
        BitConverter.GetBytes(b.Length).CopyTo(b, 4);
        return b;
    }

    /// <summary>Parses on its own thread: a loop that never ends fails the test instead of stopping the run.</summary>
    static SwfMovie Parse(byte[] file)
    {
        SwfMovie m = null; Exception err = null;
        var t = new Thread(() => { try { m = SwfMovie.Parse(file); } catch (Exception e) { err = e; } }) { IsBackground = true };
        t.Start();
        Assert.That(t.Join(TimeSpan.FromSeconds(10)), Is.True, "the parse did not end");
        Assert.That(err, Is.Null);
        return m;
    }

    /// <summary>-6 is the tag's own header (the same tag again), -7 and less an earlier byte, the last ones overflow
    /// the position.</summary>
    [TestCase(-6)]
    [TestCase(-1)]
    [TestCase(-20)]
    [TestCase(int.MinValue)]
    [TestCase(int.MaxValue)]
    [TestCase(1000)]
    public void ABadLengthEndsTheMovieThere(int length)
    {
        var m = Parse(Movie(Label("kept"), Tag(Unknown, length), Label("after"), Tag(0, 0)));
        Assert.Multiple(() =>
        {
            Assert.That(m.Problems, Has.Count.EqualTo(1));
            Assert.That(m.Problems[0], Does.Contain($"tag {Unknown}").And.Contain("overruns"));
            Assert.That(m.Stats[Unknown].Failed, Is.EqualTo(1));
            Assert.That(m.Stats[FrameLabel].Parsed, Is.EqualTo(1), "the tag before the damage is read once");
        });
    }

    /// <summary>The same loop reads a sprite's own tags; the movie's next tag is still read after a damaged sprite.</summary>
    [Test]
    public void ABadLengthInASpriteEndsTheSpriteOnly()
    {
        var inner = Tag(Unknown, -6);
        var sprite = new byte[] { 7, 0, 1, 0 }.Concat(inner).ToArray();
        var m = Parse(Movie(Tag(DefineSprite, sprite.Length, sprite), Label("after"), Tag(0, 0)));
        Assert.Multiple(() =>
        {
            Assert.That(m.Stats[Unknown].Failed, Is.EqualTo(1));
            Assert.That(m.Stats[FrameLabel].Parsed, Is.EqualTo(1));
        });
    }

    /// <summary>Sprites in sprites without an end: refused, as no catch stops a thread that is out of stack.</summary>
    [Test]
    public void SpritesNestedAsDeepAsTheFileAreRefusedNotAStackOverflow()
    {
        // each level is a sprite tag that holds the rest of the file: 6 bytes of header, an id and a frame count
        const int Levels = 200_000, Level = 10;
        var o = new MemoryStream(); var w = new BinaryWriter(o);
        for (int i = 0; i < Levels; i++)
        {
            w.Write((ushort)(DefineSprite << 6 | 63)); w.Write((Levels - i) * Level - 6);
            w.Write((ushort)1); w.Write((ushort)1);
        }
        w.Flush();
        var m = Parse(Movie(Label("kept"), o.ToArray()));
        Assert.That(m.Problems, Has.Some.Contains(nameof(InsufficientExecutionStackException)));
        Assert.That(m.Stats[FrameLabel].Parsed, Is.EqualTo(1));
    }

    [Test]
    public void TheReaderRefusesANegativeAndAnOverflowingLength()
    {
        var r = new SwfReader(new byte[16], 8, 16);
        Assert.Throws<EndOfStreamException>(() => r.Skip(-4));
        Assert.Throws<EndOfStreamException>(() => r.Skip(int.MaxValue));
        Assert.That(r.Position, Is.EqualTo(8));
        r.Skip(8);
        Assert.That(r.AtEnd, Is.True);
    }
}
