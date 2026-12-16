using System.Buffers.Binary;
using Ms2.Formats.Pixels;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Pure managed DXT5 (BC3) encoder (<see cref="Dxt5Encoder"/>) used for UGC texture uploads
/// (CUgcImageConverter::ConvertTexture @0x14186a5b0, ugcmanager_1.cpp:448-479).
/// </summary>
public class Dxt5EncoderTests
{
    [Test]
    public void SolidBlockRoundTripsExact()
    {
        var src = new byte[64];
        for (int k = 0; k < 16; k++)
        {
            src[k * 4] = 255;
            src[k * 4 + 1] = 0;
            src[k * 4 + 2] = 255;
            src[k * 4 + 3] = 180;
        }
        var block = new byte[16];
        Dxt5Encoder.EncodeBlock(src, block);
        var decoded = DdsMipChain.Decode(block, 4, 4, Dxt5Encoder.Dxt5FourCC);
        for (int k = 0; k < 16; k++)
        {
            Assert.That(decoded[k * 4], Is.EqualTo(255));
            Assert.That(decoded[k * 4 + 1], Is.EqualTo(0));
            Assert.That(decoded[k * 4 + 2], Is.EqualTo(255));
            Assert.That(decoded[k * 4 + 3], Is.EqualTo(180));
        }
    }

    [Test]
    public void OpposingCornerColoursRoundTripWithoutBoundingBoxArtifacts()
    {
        // A red/blue edge fails naive AABB endpoints (which emit black and magenta); PCA picks red and blue directly.
        var src = new byte[64];
        for (int k = 0; k < 16; k++)
        {
            bool red = (k & 1) == 0;
            src[k * 4] = red ? (byte)255 : (byte)0;
            src[k * 4 + 1] = 0;
            src[k * 4 + 2] = red ? (byte)0 : (byte)255;
            src[k * 4 + 3] = 255;
        }
        var block = new byte[16];
        Dxt5Encoder.EncodeBlock(src, block);
        var decoded = DdsMipChain.Decode(block, 4, 4, Dxt5Encoder.Dxt5FourCC);
        for (int k = 0; k < 16; k++)
        {
            bool red = (k & 1) == 0;
            Assert.That(decoded[k * 4], Is.EqualTo(red ? 255 : 0), $"texel {k} R");
            Assert.That(decoded[k * 4 + 1], Is.EqualTo(0), $"texel {k} G");
            Assert.That(decoded[k * 4 + 2], Is.EqualTo(red ? 0 : 255), $"texel {k} B");
            Assert.That(decoded[k * 4 + 3], Is.EqualTo(255), $"texel {k} A");
        }
    }

    [Test]
    public void AlphaCutoutWithAntialiasedEdgePreservesZeroAndFullAlpha()
    {
        var src = new byte[64];
        byte[] alphas = { 0, 0, 0, 0, 120, 125, 130, 135, 140, 145, 150, 155, 255, 255, 255, 255 };
        for (int k = 0; k < 16; k++)
        {
            src[k * 4] = 200; src[k * 4 + 1] = 100; src[k * 4 + 2] = 50;
            src[k * 4 + 3] = alphas[k];
        }
        var block = new byte[16];
        Dxt5Encoder.EncodeBlock(src, block);
        var decoded = DdsMipChain.Decode(block, 4, 4, Dxt5Encoder.Dxt5FourCC);
        for (int k = 0; k < 16; k++)
        {
            if (alphas[k] is 0 or 255)
                Assert.That(decoded[k * 4 + 3], Is.EqualTo(alphas[k]), $"texel {k} endpoint alpha");
            else
                Assert.That(Math.Abs(decoded[k * 4 + 3] - alphas[k]), Is.LessThanOrEqualTo(6), $"texel {k} mid alpha");
        }
    }

    [TestCase(256, 256)]
    [TestCase(512, 512)]
    [TestCase(64, 32)]
    [TestCase(300, 200)]
    [TestCase(13, 9)]
    [TestCase(1, 1)]
    public void FullMipChainMatchesHeaderAndDecodesCleanly(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int q = (y * width + x) * 4;
                rgba[q] = (byte)(width > 1 ? x * 255 / (width - 1) : 200);
                rgba[q + 1] = (byte)(height > 1 ? y * 255 / (height - 1) : 120);
                rgba[q + 2] = (byte)((x + y) * 127 / Math.Max(1, width + height - 2));
                rgba[q + 3] = (byte)(128 + (x & 127));
            }

        int levels = DdsMipChain.FullCount(width, height);
        var surface = Dxt5Encoder.EncodeMipChain(rgba, width, height, mipmaps: true);
        Assert.That(surface.Length, Is.EqualTo(Dxt5Encoder.ChainBytes(width, height, levels)));

        // Verify top-level decode accuracy
        int topBytes = Dxt5Encoder.LevelBytes(width, height);
        var topDecoded = DdsMipChain.Decode(surface.AsSpan(0, topBytes), width, height, Dxt5Encoder.Dxt5FourCC);
        double mse = 0;
        for (int i = 0; i < rgba.Length; i++)
        {
            int d = topDecoded[i] - rgba[i];
            mse += d * d;
        }
        double rmse = Math.Sqrt(mse / rgba.Length);
        // Tiny images (13x9) span ~128 per channel across a single 4x4 2D gradient block, whose theoretical 1D-line lower bound is ~11
        double maxRmse = Math.Min(width, height) >= 32 ? 6.0 : 14.0;
        Assert.That(rmse, Is.LessThan(maxRmse), $"{width}x{height} top mip RMSE");

        // Verify wrapping in a standard DXT5 DDS header passes DdsPixels / DdsMipChain checks
        var dds = WrapDds(width, height, levels, surface);
        Assert.That(DdsPixels.IsBlockCompressed(dds), Is.True);
        Assert.That(DdsPixels.HasUnflaggedLinearSize(dds), Is.False);
        Assert.That(DdsMipChain.IsShort(dds), Is.False, "full mip chain must not be detected as short");
    }

    [TestCase(5, 5, 4, 4, 1, 1)]
    [TestCase(5, 4, 4, 0, 1, 0)]
    [TestCase(4, 5, 0, 4, 0, 1)]
    public void OddDimensionMipDownsamplePreservesTrailingEdge(int w, int h, int hotX, int hotY, int mipX, int mipY)
    {
        var rgba = new byte[w * h * 4];
        for (int i = 3; i < rgba.Length; i += 4) rgba[i] = 255;
        int hot = (hotY * w + hotX) * 4;
        rgba[hot] = rgba[hot + 1] = rgba[hot + 2] = 255;

        var surface = Dxt5Encoder.EncodeMipChain(rgba, w, h, mipmaps: true);
        int mip0Bytes = Dxt5Encoder.LevelBytes(w, h);
        int mw = Math.Max(1, w >> 1), mh = Math.Max(1, h >> 1);
        int mip1Bytes = Dxt5Encoder.LevelBytes(mw, mh);
        var mip1 = DdsMipChain.Decode(surface.AsSpan(mip0Bytes, mip1Bytes), mw, mh, Dxt5Encoder.Dxt5FourCC);
        int at = (mipY * mw + mipX) * 4;
        Assert.That(mip1[at], Is.GreaterThan(15), $"mip1 ({mipX},{mipY}) R must preserve trailing source pixel ({hotX},{hotY})");
        Assert.That(mip1[at + 1], Is.GreaterThan(15), $"mip1 ({mipX},{mipY}) G must preserve trailing source pixel ({hotX},{hotY})");
        Assert.That(mip1[at + 2], Is.GreaterThan(15), $"mip1 ({mipX},{mipY}) B must preserve trailing source pixel ({hotX},{hotY})");
    }

    static byte[] WrapDds(int width, int height, int mipCount, ReadOnlySpan<byte> surface)
    {
        uint linearSize = (uint)Dxt5Encoder.LevelBytes(width, height);
        uint flags = 0x00001007u | 0x00080000u | (mipCount > 1 ? 0x00020000u : 0u);
        uint caps = 0x00001000u | (mipCount > 1 ? 0x00400008u : 0u);
        var buf = new byte[128 + surface.Length];
        buf[0] = (byte)'D'; buf[1] = (byte)'D'; buf[2] = (byte)'S'; buf[3] = (byte)' ';
        var h = buf.AsSpan(4, 124);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..4], 124u);
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..8], flags);
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..12], (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..16], (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..20], linearSize);
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..28], (uint)mipCount);
        BinaryPrimitives.WriteUInt32LittleEndian(h[72..76], 32u);
        BinaryPrimitives.WriteUInt32LittleEndian(h[76..80], 0x4u);
        BinaryPrimitives.WriteUInt32LittleEndian(h[80..84], Dxt5Encoder.Dxt5FourCC);
        BinaryPrimitives.WriteUInt32LittleEndian(h[104..108], caps);
        surface.CopyTo(buf.AsSpan(128));
        return buf;
    }
}
