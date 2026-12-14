using Ms2.Swf;
using NUnit.Framework;

namespace Ms2.Swf.Tests;

/// <summary>
/// DefineMorphShape read on hand-built tags (GitHub issue #138): how the start and the end shape's records pair
/// (ShapeMeshProvider createMorphData @0x142630260, render/sfr_render_03d.cpp:286-430) and a malformed end shape offset
/// (MorphCharacterDef::Read @0x14265f0b0, sfr_gfx_08s3.cpp:229-255).
/// </summary>
public class MorphShapeReadTests
{
    /// <summary>SWF bit writer: unsigned and signed bit fields, most significant bit first.</summary>
    sealed class Bits
    {
        readonly List<bool> bits = new();
        public void U(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((v >> i & 1) != 0); }
        public void S(int v, int n) => U(v & ((1 << n) - 1), n);
        public byte[] Bytes()
        {
            var r = new byte[(bits.Count + 7) / 8];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) r[i / 8] |= (byte)(0x80 >> i % 8);
            return r;
        }
    }

    const int N = 16;   // bits per coordinate, enough for every value below

    static byte[] Rect(int x0, int x1, int y0, int y1)
    {
        var b = new Bits();
        b.U(N, 5); b.S(x0, N); b.S(x1, N); b.S(y0, N); b.S(y1, N);
        return b.Bytes();
    }

    /// <summary>One shape's records: "M x y" moves the pen (with fill 1 on the right on the start side), "L x y" is a
    /// straight edge to (x, y).</summary>
    static byte[] Shape(bool start, params (char Op, int X, int Y)[] recs)
    {
        var b = new Bits();
        b.U(1, 4); b.U(0, 4);                            // one fill style bit, no line styles
        int px = 0, py = 0;
        foreach (var (op, x, y) in recs)
        {
            if (op == 'M')
            {
                b.U(0, 1); b.U(start ? 1 | 4 : 1, 5);        // style change: move to (+ fill 1 on the right)
                b.U(N, 5); b.S(x, N); b.S(y, N);
                if (start) b.U(1, 1);
            }
            else
            {
                b.U(1, 1); b.U(1, 1); b.U(N - 2, 4);         // straight edge, general line
                b.U(1, 1); b.S(x - px, N); b.S(y - py, N);
            }
            px = x; py = y;
        }
        b.U(0, 1); b.U(0, 5);                            // end of shape
        return b.Bytes();
    }

    static byte[] Tag(int code, byte[] body)
    {
        var l = new List<byte>(BitConverter.GetBytes((ushort)(code << 6 | 63)));
        l.AddRange(BitConverter.GetBytes(body.Length));
        l.AddRange(body);
        return l.ToArray();
    }

    /// <summary>A movie with one DefineMorphShape (id 1): one solid fill, the two shapes; <paramref name="offset"/> null
    /// gives the true end shape offset.</summary>
    static SwfMovie Movie(byte[] from, byte[] to, int? offset = null)
    {
        var styles = new List<byte> { 1, 0x00, 255, 0, 0, 255, 0, 0, 255, 255, 0 };   // red -> blue, no line styles
        var t = new List<byte>(BitConverter.GetBytes((ushort)1));
        t.AddRange(Rect(-200, 200, -200, 200));
        t.AddRange(Rect(0, 2200, 0, 2200));
        t.AddRange(BitConverter.GetBytes((uint)(offset ?? styles.Count + from.Length)));
        t.AddRange(styles); t.AddRange(from); t.AddRange(to);
        var body = new List<byte>(Rect(0, 2000, 0, 1000));
        body.AddRange(new byte[] { 0, 10, 1, 0 });
        body.AddRange(Tag(46, t.ToArray()));
        body.AddRange(Tag(1, Array.Empty<byte>()));
        body.AddRange(Tag(0, Array.Empty<byte>()));
        var file = new List<byte> { (byte)'F', (byte)'W', (byte)'S', 9 };
        file.AddRange(BitConverter.GetBytes(8 + body.Count));
        file.AddRange(body);
        return SwfMovie.Parse(file.ToArray());
    }

    // two 10-unit squares joined at the origin, drawn as one path on the start side
    static readonly (char, int, int)[] TwoSquares =
    {
        ('M', 0, 0), ('L', 200, 0), ('L', 200, 200), ('L', 0, 200), ('L', 0, 0),
        ('L', -200, 0), ('L', -200, -200), ('L', 0, -200), ('L', 0, 0),
    };

    [Test]
    public void AnEndSideMoveToMidPathStartsANewOutline()
    {
        // the end side moves the second square to (100, 100) with a move-to between them: the client ends the path on both
        // sides there (createMorphData, edge2 == Edge_EndPath, sfr_render_03d.cpp:364-382), so no end outline has an edge
        // from the first square to the second
        var m = Movie(Shape(true, TwoSquares), Shape(false,
            ('M', 0, 0), ('L', 200, 0), ('L', 200, 200), ('L', 0, 200), ('L', 0, 0),
            ('M', 2000, 2000), ('L', 2200, 2000), ('L', 2200, 2200), ('L', 2000, 2200), ('L', 2000, 2000)));
        Assert.That(m.Problems, Is.Empty);
        var paths = m.Characters[1].Paths;
        Assert.That(paths, Is.Not.Null.And.Count.EqualTo(2), "one outline per square");
        foreach (var p in paths)
        {
            Assert.That(p.To, Has.Length.EqualTo(p.Points.Length));
            bool first = p.To.All(v => v >= 0 && v <= 10), second = p.To.All(v => v >= 100 && v <= 110);
            Assert.That(first || second, $"end outline {string.Join(",", p.To)} lies inside one square");
        }
        Assert.That(paths.Select(p => p.To.Min()).Order(), Is.EqualTo(new[] { 0f, 100f }));
        Assert.That(paths.Select(p => p.Points.Min()).Order(), Is.EqualTo(new[] { -10f, 0f }));
    }

    [Test]
    public void AnEndShapeOffsetIntoTheStylesGivesNoOutline()
    {
        // offset 0 points the end shape back at the fill styles: MorphCharacterDef::Read (sfr_gfx_08s3.cpp:229-255) makes
        // both shapes empty, so the morph draws nothing and the tag is not a parse problem
        var m = Movie(Shape(true, TwoSquares), Shape(false, TwoSquares), offset: 0);
        Assert.That(m.Problems, Is.Empty);
        var c = m.Characters[1];
        Assert.That(c.Kind, Is.EqualTo(CharKind.MorphShape));
        Assert.That(c.Paths, Is.Null);
        Assert.That(c.Bounds, Is.Not.Null);
    }

    [Test]
    public void AnEndShapeOffsetPastTheTagGivesNoOutline()
    {
        var m = Movie(Shape(true, TwoSquares), Shape(false, TwoSquares), offset: 4000);
        Assert.That(m.Problems, Is.Empty);
        Assert.That(m.Characters[1].Paths, Is.Null);
    }
}
