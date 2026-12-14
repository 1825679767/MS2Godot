using System;
using Ms2.Formats.Pixels;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The lit texels of a glow texture (<see cref="GlowTexels"/>), read from synthetic DXT1 and DXT5 files.</summary>
public class GlowTexelsTests
{
    // a DDS file of w x h texels with fourCC four and the given top level blocks
    static byte[] Dds(int w, int h, string four, byte[] blocks)
    {
        var d = new byte[128 + blocks.Length];
        d[0] = (byte)'D'; d[1] = (byte)'D'; d[2] = (byte)'S'; d[3] = (byte)' ';
        BitConverter.GetBytes(124).CopyTo(d, 4);
        BitConverter.GetBytes(h).CopyTo(d, 12);
        BitConverter.GetBytes(w).CopyTo(d, 16);
        BitConverter.GetBytes(32).CopyTo(d, 76);
        BitConverter.GetBytes(4).CopyTo(d, 80);   // DDPF_FOURCC
        for (int i = 0; i < 4; i++) d[84 + i] = (byte)four[i];
        blocks.CopyTo(d, 128);
        return d;
    }

    // a DXT colour block: c0 for indices 0, c1 for 1 (c0 > c1: four colours), index i for every texel
    static byte[] ColourBlock(ushort c0, ushort c1, int index)
    {
        var b = new byte[8];
        BitConverter.GetBytes(c0).CopyTo(b, 0);
        BitConverter.GetBytes(c1).CopyTo(b, 2);
        uint idx = 0;
        for (int t = 0; t < 16; t++) idx |= (uint)index << (2 * t);
        BitConverter.GetBytes(idx).CopyTo(b, 4);
        return b;
    }

    const ushort Red = 0xF800, Black = 0x0000, Blue = 0x001F;

    [Test]
    public void Dxt1CountsTheLitBlocksColourAndShare()
    {
        // two blocks: one all red, one all black
        var blocks = new byte[16];
        ColourBlock(Red, Black, 0).CopyTo(blocks, 0);
        ColourBlock(Red, Black, 1).CopyTo(blocks, 8);
        var r = GlowTexels.Of(Dds(8, 4, "DXT1", blocks), alpha: false);
        Assert.That(r, Is.Not.Null);
        Assert.That(r.Value.Share, Is.EqualTo(0.5f));
        Assert.That(r.Value.R, Is.EqualTo(1f));
        Assert.That(r.Value.G + r.Value.B, Is.Zero);
    }

    [Test]
    public void Dxt5AlphaCountsOnlyWhenAsked()
    {
        // one block: blue colour, alpha 0 everywhere (a0 = a1 = 0, all indices 0)
        var block = new byte[16];
        ColourBlock(Blue, Black, 0).CopyTo(block, 8);
        var dds = Dds(4, 4, "DXT5", block);
        Assert.That(GlowTexels.Of(dds, alpha: false).Value.Share, Is.EqualTo(1f), "a glow map: the alpha is not read");
        Assert.That(GlowTexels.Of(dds, alpha: false).Value.B, Is.EqualTo(1f));
        Assert.That(GlowTexels.Of(dds, alpha: true).Value.Share, Is.Zero, "an additive part's texture: a clear texel is not lit");
        block[0] = 255; block[1] = 255;   // alpha 1
        Assert.That(GlowTexels.Of(Dds(4, 4, "DXT5", block), alpha: true).Value.Share, Is.EqualTo(1f));
    }

    [Test]
    public void DarkTexelsAreNotLitAndOtherFilesAreNotRead()
    {
        var r = GlowTexels.Of(Dds(4, 4, "DXT1", ColourBlock(Black, Black, 0)), alpha: false);
        Assert.That(r.Value.Share, Is.Zero);
        Assert.That(GlowTexels.Of(Dds(4, 4, "ATI2", new byte[16]), alpha: false), Is.Null);
        Assert.That(GlowTexels.Of(new byte[200], alpha: false), Is.Null);
        Assert.That(GlowTexels.Of(Dds(64, 64, "DXT1", new byte[8]), alpha: false), Is.Null, "shorter than its blocks");
    }
    [Test]
    public void EmittedIsTheLinearMeanOverEveryTexel()
    {
        // two blocks: one all red, one all black: half the surface gives off red 1
        var blocks = new byte[16];
        ColourBlock(Red, Black, 0).CopyTo(blocks, 0);
        ColourBlock(Red, Black, 1).CopyTo(blocks, 8);
        var e = GlowTexels.Emitted(Dds(8, 4, "DXT1", blocks), alpha: false, strength: 1f);
        Assert.That(e[0], Is.EqualTo(0.5f).Within(1e-6));
        Assert.That(e[1] + e[2], Is.Zero);
        // the strength scales the gamma colour before the sRGB decode: red 0.5 is 0.214 linear, on half the texels
        e = GlowTexels.Emitted(Dds(8, 4, "DXT1", blocks), alpha: false, strength: 0.5f);
        Assert.That(e[0], Is.EqualTo(0.5 * Math.Pow((0.5 + 0.055) / 1.055, 2.4)).Within(1e-5));
        // over white the display clips it: strength 1.2 gives what 1 does
        e = GlowTexels.Emitted(Dds(8, 4, "DXT1", blocks), alpha: false, strength: 1.2f);
        Assert.That(e[0], Is.EqualTo(0.5f).Within(1e-6));
    }

    [Test]
    public void EmittedTakesTheMaskAndTheAlpha()
    {
        // a mid grey block (16 of 31, 32 of 63): under the bright form's mask (0.5 to 0.8) it is barely lit
        const ushort Grey = (16 << 11) | (32 << 5) | 16;
        var grey = Dds(4, 4, "DXT1", ColourBlock(Grey, Black, 0));
        float all = GlowTexels.Emitted(grey, alpha: false, strength: 1f)[0];
        float masked = GlowTexels.Emitted(grey, alpha: false, strength: 1f, low: 0.5f, high: 0.8f)[0];
        Assert.That(masked, Is.LessThan(all * 0.05f).And.GreaterThan(0f));
        Assert.That(GlowTexels.Emitted(grey, alpha: false, strength: 1f, low: 0.6f, high: 0.8f)[0], Is.Zero);
        // a clear texel of a blended part gives off nothing; an opaque one all of it
        var block = new byte[16];
        ColourBlock(Blue, Black, 0).CopyTo(block, 8);
        Assert.That(GlowTexels.Emitted(Dds(4, 4, "DXT5", block), alpha: true, strength: 1f)[2], Is.Zero);
        Assert.That(GlowTexels.Emitted(Dds(4, 4, "DXT5", block), alpha: false, strength: 1f)[2], Is.EqualTo(1f).Within(1e-6));
        block[0] = 255; block[1] = 255;
        Assert.That(GlowTexels.Emitted(Dds(4, 4, "DXT5", block), alpha: true, strength: 1f)[2], Is.EqualTo(1f).Within(1e-6));
        Assert.That(GlowTexels.Emitted(new byte[200], alpha: false, strength: 1f), Is.Null);
    }

    /// <summary>The emission map holds what each texel emits, linear (the lamp's head weighs a texel by it, World.LampHead):
    /// a grey texel under no mask its decoded grey, a white one 1, a black one and one the mask leaves out nothing.</summary>
    [Test]
    public void MapIsEachTexelsLinearEmission()
    {
        const ushort Grey = (16 << 11) | (32 << 5) | 16, White = 0xFFFF;
        var blocks = new byte[16];
        ColourBlock(Grey, Black, 0).CopyTo(blocks, 0);
        ColourBlock(White, Black, 0).CopyTo(blocks, 8);
        var m = GlowTexels.Map(Dds(8, 4, "DXT1", blocks), false, 1f, -1f, 0f, out int w, out int h);
        Assert.That((w, h), Is.EqualTo((8, 4)));
        Assert.That(m[0], Is.EqualTo(Math.Pow((16 / 31.0 + 0.055) / 1.055, 2.4)).Within(1e-5));
        Assert.That(m[7], Is.EqualTo(1f).Within(1e-6));
        // under the bright mask (0.5 to 0.8) the grey (0.52) is barely lit, the white fully
        m = GlowTexels.Map(Dds(8, 4, "DXT1", blocks), false, 1f, 0.5f, 0.8f, out _, out _);
        Assert.That(m[0], Is.LessThan(0.01f).And.GreaterThan(0f));
        Assert.That(m[7], Is.EqualTo(1f).Within(1e-6));
        Assert.That(GlowTexels.Map(Dds(4, 4, "DXT1", ColourBlock(Black, Black, 0)), false, 1f, -1f, 0f, out _, out _), Has.All.Zero);
    }

    [Test]
    public void BrightnessIsEachTexelsBrightestChannel()
    {
        // a grey block (red 16 of 31 the brightest) beside a white one
        const ushort Grey = (16 << 11) | (32 << 5) | 16, White = 0xFFFF;
        var blocks = new byte[16];
        ColourBlock(Grey, Black, 0).CopyTo(blocks, 0);
        ColourBlock(White, Black, 0).CopyTo(blocks, 8);
        var b = GlowTexels.Brightness(Dds(8, 4, "DXT1", blocks), out int w, out int h);
        Assert.That((w, h), Is.EqualTo((8, 4)));
        Assert.That(b[0], Is.EqualTo(16 / 31f).Within(1e-6));
        Assert.That(b[7], Is.EqualTo(1f));
        Assert.That(GlowTexels.Brightness(new byte[200], out _, out _), Is.Null);
    }
}
