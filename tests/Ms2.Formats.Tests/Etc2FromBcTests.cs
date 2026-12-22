using System;
using System.Buffers.Binary;
using Ms2.Formats.Pixels;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The BC to ETC2 conversion: flat blocks keep their colour, two-colour blocks their hues, slopes their steps, and alpha its ends.</summary>
public class Etc2FromBcTests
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

    static int Error(byte[] bc, ReadOnlySpan<byte> etc)
    {
        var a = Source(bc);
        Span<int> b = stackalloc int[48];
        Etc2FromBc.Decode(etc, b);
        int e = 0;
        for (int i = 0; i < 48; i++) e += (a[i] - b[i]) * (a[i] - b[i]);
        return e;
    }

    /// <summary>An ETC2 alpha block's values, by the format's own rule: base + multiplier * step, the pixels down the columns.</summary>
    static int[] AlphaOf(ReadOnlySpan<byte> etc, int[] steps)
    {
        ulong d = BinaryPrimitives.ReadUInt64BigEndian(etc);
        var a = new int[16];
        for (int i = 0; i < 16; i++)
        {
            int n = (i & 3) * 4 + (i >> 2), s = (int)(d >> (45 - 3 * n) & 7);
            a[i] = Math.Clamp((int)(d >> 56) + (int)(d >> 52 & 15) * steps[(int)(d >> 48 & 15) * 8 + s], 0, 255);
        }
        return a;
    }

    /// <summary>The format's table of alpha steps, in its own order (Khronos data format specification, ETC2 RGBA8).</summary>
    static readonly int[] Steps =
    {
        -3, -6, -9, -15, 2, 5, 8, 14, -3, -7, -10, -13, 2, 6, 9, 12, -2, -5, -8, -13, 1, 4, 7, 12, -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11, -3, -7, -9, -11, 2, 6, 8, 10, -4, -7, -8, -11, 3, 6, 7, 10, -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9, -2, -5, -8, -10, 1, 4, 7, 9, -2, -4, -8, -10, 1, 3, 7, 9, -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9, -1, -2, -3, -10, 0, 1, 2, 9, -4, -6, -8, -9, 3, 5, 7, 8, -3, -5, -7, -9, 2, 4, 6, 8,
    };

    [Test]
    public void AFlatBlockKeepsItsColour()
    {
        Span<int> px = stackalloc int[48];
        for (int c = 0; c < 65536; c++)
        {
            var bc = Bc1((ushort)c, (ushort)c, 0);
            Etc2FromBc.Decode(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc1), px);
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
        // two colours in a pattern no half of the block is free of, with both orders of the end colours
        foreach (var bc in new[] { Bc1(Math.Max(a, b), Math.Min(a, b), 0x11441144), Bc1(Math.Min(a, b), Math.Max(a, b), 0x11441144) })
            Assert.That(Error(bc, Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc1)), Is.LessThan(48 * 40));
    }

    /// <summary>A slope from left to right in four steps, in colours the three values of which do not move together.</summary>
    [Test]
    public void ASlopeStaysASlope()
    {
        var bc = Bc1(C565(200, 100, 40), C565(120, 60, 80), 0x78787878);   // indices 0, 2, 3, 1 across
        Assert.That(Error(bc, Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc1)), Is.LessThan(48 * 6));
    }

    /// <summary>
    /// Random blocks, two unrelated colours and their mixes in every pattern, the worst there are for ETC2 (a game's textures are near 6):
    /// the bounds are the measured errors and a tenth, so a block written in a mode's wrong layout, off by thousands, or a lost mode fails.
    /// </summary>
    [Test]
    public void RandomBlocksStayNear()
    {
        const int N = 20000;
        var bc = new byte[N * 8];
        new Random(7).NextBytes(bc);
        var etc = Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc1);
        long sum = 0;
        int worst = 0;
        for (int i = 0; i < N; i++)
        {
            int e = Error(bc.AsSpan(i * 8, 8).ToArray(), etc.AsSpan(i * 8, 8));
            sum += e;
            worst = Math.Max(worst, e);
        }
        TestContext.Out.WriteLine($"mean squared error {sum / (48.0 * N):F1}, worst block {worst / 48.0:F1}");
        Assert.That(sum / (48.0 * N), Is.LessThan(490));
        Assert.That(worst / 48.0, Is.LessThan(3400));
    }

    /// <summary>The 16-byte formats read four colours in either order of the ends.</summary>
    [Test]
    public void TheColourHalfHasFourColours([Values(Etc2FromBc.Source.Bc2, Etc2FromBc.Source.Bc3)] Etc2FromBc.Source from)
    {
        var bc = new byte[16];
        Bc1(0, 0xF800, 0xFFFFFFFF).CopyTo(bc, 8);
        Span<int> px = stackalloc int[48];
        Etc2FromBc.Decode(Etc2FromBc.Convert(bc, from).AsSpan(8), px);
        Assert.That(px[0], Is.EqualTo(170).Within(2));   // two thirds of the red end
    }

    /// <summary>Every pair of BC3 end values, with each of the eight indices in use: within 28 (26 measured, at eight even values over the whole range: ETC2's steps are uneven), and one value, or the two ends, exact.</summary>
    [Test]
    public void AlphaStaysNear()
    {
        var bc = new byte[16];
        ulong idx = 0;
        for (int i = 0; i < 16; i++) idx |= (ulong)(i & 7) << (3 * i);
        int worst = 0;
        for (int a0 = 0; a0 < 256; a0++)
            for (int a1 = 0; a1 < 256; a1 += a1 == 250 ? 5 : 10)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(bc, idx << 16 | (ulong)a1 << 8 | (ulong)a0);
                var got = AlphaOf(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc3), Steps);
                var want = DdsMipChain.Decode(bc, 4, 4, 0x35545844);
                for (int i = 0; i < 16; i++) worst = Math.Max(worst, Math.Abs(got[i] - want[i * 4 + 3]));
            }
        TestContext.Out.WriteLine($"worst alpha error {worst}");
        Assert.That(worst, Is.LessThanOrEqualTo(28));
        for (int v = 0; v < 256; v++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bc, (ulong)v << 8 | (ulong)v);
            Assert.That(AlphaOf(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc3), Steps), Is.All.EqualTo(v));
        }
        BinaryPrimitives.WriteUInt64LittleEndian(bc, 0x111111111111UL << 16 & 0x2492_4924_9249_0000UL | 0x00FFUL);
        var ends = DdsMipChain.Decode(bc, 4, 4, 0x35545844);
        var made = AlphaOf(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc3), Steps);
        for (int i = 0; i < 16; i++) Assert.That(made[i], Is.EqualTo(ends[i * 4 + 3]));
    }

    [Test]
    public void ExplicitAlphaStaysNear()
    {
        var bc = new byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(bc, 0xFFFF0000FF00F0F0);
        var got = AlphaOf(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc2), Steps);
        for (int i = 0; i < 16; i++) Assert.That(got[i], Is.EqualTo((int)(0xFFFF0000FF00F0F0 >> (4 * i) & 15) * 17), $"pixel {i}");
        BinaryPrimitives.WriteUInt64LittleEndian(bc, 0xFEDCBA9876543210);
        got = AlphaOf(Etc2FromBc.Convert(bc, Etc2FromBc.Source.Bc2), Steps);
        for (int i = 0; i < 16; i++) Assert.That(got[i], Is.EqualTo(i * 17).Within(20), $"pixel {i}");
    }

    [Test]
    public void PartBlocksAreRefused() => Assert.Throws<ArgumentException>(() => Etc2FromBc.Convert(new byte[12], Etc2FromBc.Source.Bc1));
}
