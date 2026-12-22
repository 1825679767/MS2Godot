using System;
using System.Buffers.Binary;
using Ms2.Formats.Pixels;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The second pass of the BC to ETC2 conversion: flat blocks keep their colour, two-colour blocks keep their hues, and nothing gets worse.</summary>
public class Etc2RefineTests
{
    static ushort C565(int r, int g, int b) => (ushort)(r >> 3 << 11 | g >> 2 << 5 | b >> 3);

    static byte[] Bc1(ushort c0, ushort c1, uint idx)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(b, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), c1);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), idx);
        return b;
    }

    static int[] Source(byte[] bc)
    {
        var rgba = DdsMipChain.Decode(bc, 4, 4, 0x31545844);
        var px = new int[48];
        for (int i = 0; i < 16; i++) for (int k = 0; k < 3; k++) px[i * 3 + k] = rgba[i * 4 + k];
        return px;
    }

    static int Error(byte[] bc, byte[] etc)
    {
        var a = Source(bc);
        Span<int> b = stackalloc int[48];
        Etc2Refine.Decode(etc, b);
        int e = 0;
        for (int i = 0; i < 48; i++) e += (a[i] - b[i]) * (a[i] - b[i]);
        return e;
    }

    /// <summary>What the fast encoder writes for a flat block: the five-bit base and the smallest step.</summary>
    static byte[] FastFlat(int r, int g, int b) => new byte[] { (byte)(r & 0xF8), (byte)(g & 0xF8), (byte)(b & 0xF8), 2, 0, 0, 0, 0 };

    [Test]
    public void AFlatBlockKeepsItsColour()
    {
        // the fast encoder's black is 2, 2, 2
        Span<int> px = stackalloc int[48];
        Etc2Refine.Decode(FastFlat(0, 0, 0), px);
        Assert.That(px[0], Is.EqualTo(2));
        for (int c = 0; c < 65536; c++)
        {
            var bc = Bc1((ushort)c, (ushort)c, 0);
            var etc = FastFlat(0, 0, 0);
            Etc2Refine.Run(bc, etc, 8);
            Etc2Refine.Decode(etc, px);
            var want = Source(bc);
            for (int i = 0; i < 48; i++)
                if (Math.Abs(px[i] - want[i]) > (want[i] is 0 or 255 ? 0 : 2)) Assert.Fail($"colour {c:X4}, value {i}: {px[i]} for {want[i]}");
        }
    }

    [TestCase(255, 0, 0, 0, 0, 0)]
    [TestCase(56, 0, 0, 0, 0, 0)]
    [TestCase(0, 0, 248, 248, 248, 0)]
    [TestCase(248, 128, 0, 0, 128, 248)]
    public void TwoHuesStayTwoHues(int r0, int g0, int b0, int r1, int g1, int b1)
    {
        ushort a = C565(r0, g0, b0), b = C565(r1, g1, b1);
        // left half one colour, right half the other: with both orders of the end colours
        foreach (var bc in new[] { Bc1(Math.Max(a, b), Math.Min(a, b), 0x50505050), Bc1(Math.Min(a, b), Math.Max(a, b), 0x50505050) })
        {
            var etc = FastFlat((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2);
            Etc2Refine.Run(bc, etc, 8);
            Assert.That(Error(bc, etc), Is.LessThan(48 * 40));
        }
    }

    /// <summary>Random blocks over random ETC2 ones: the decoder and the writer agree, so no block is further off than it was.</summary>
    [Test]
    public void NoBlockGetsWorse()
    {
        var rnd = new Random(7);
        const int N = 20000;
        byte[] bc = new byte[N * 8], etc = new byte[N * 8];
        rnd.NextBytes(bc);
        rnd.NextBytes(etc);
        var before = (byte[])etc.Clone();
        Etc2Refine.Run(bc, etc, 8);
        int changed = 0;
        long was = 0, now = 0;
        for (int i = 0; i < N; i++)
        {
            var s = bc.AsSpan(i * 8, 8).ToArray();
            int e0 = Error(s, before.AsSpan(i * 8, 8).ToArray()), e1 = Error(s, etc.AsSpan(i * 8, 8).ToArray());
            if (e1 > e0) Assert.Fail($"block {i}: {e1} after {e0}");
            was += e0;
            now += e1;
            if (e1 < e0) changed++;
        }
        Assert.That(changed, Is.GreaterThan(N * 9 / 10));
        Assert.That(now, Is.LessThan(was / 4));
    }

    /// <summary>The 16-byte formats: the alpha half stays byte for byte, the colour half reads four colours in either order of the ends.</summary>
    [Test]
    public void AlphaHalfStays()
    {
        var bc = new byte[32];
        var etc = new byte[32];
        new Random(3).NextBytes(etc);
        var alpha = etc.AsSpan(16, 8).ToArray();
        Bc1(0, 0xF800, 0xFFFFFFFF).CopyTo(bc, 24);
        Etc2Refine.Run(bc, etc, 16);
        Assert.That(etc.AsSpan(16, 8).ToArray(), Is.EqualTo(alpha));
        Span<int> px = stackalloc int[48];
        Etc2Refine.Decode(etc.AsSpan(24, 8), px);
        Assert.That(px[0], Is.EqualTo(170).Within(2));   // two thirds of the red end: BC2 and BC3 have no three-colour form
    }

    [Test]
    public void OtherSizesAreRefused()
    {
        Assert.Throws<ArgumentException>(() => Etc2Refine.Run(new byte[8], new byte[16], 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => Etc2Refine.Run(new byte[12], new byte[12], 12));
    }
}
