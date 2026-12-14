using System.Buffers.Binary;

namespace Ms2.Formats.Pixels;

/// <summary>
/// A block-compressed DDS file whose header holds more than one mip level but fewer than the full chain (a 512x512 DXT1
/// file of 3 levels, 512 to 128). The client takes it as it is: NiDDSReader reads the header's level count
/// (NiDDSReader.cpp:323-333), NiDevImageConverter makes mips only for a file of one level (NiDevImageConverter.cpp:592-600),
/// and NiDX9SourceTextureData creates the texture with the file's level count and uploads those levels
/// (NiDX9SourceTextureData.cpp:443, :467-469, :495-515), so
/// D3D9 samples those levels and clamps at the last one. Godot's DDS reader takes the header's count too, but an Image holds
/// one level or the full chain: such a file loads as an empty image (Image::set_data's size check fails, the load still
/// returns OK) and an empty image fails ImageTexture.CreateFromImage.
/// <see cref="Complete"/> keeps the file's levels and makes the missing tail from its last level (a 2x2 box filter, alpha
/// weighted, each level encoded again in the file's format). The tail is drawn only where the client would sample its last
/// level magnified less than 1:2^k; the client draws that last level there. DXT1, DXT3 and DXT5; another format is not
/// completed (the DDS census lists the files of each kind).
/// </summary>
public static class DdsMipChain
{
    const uint MipCountFlag = 0x20000, DepthFlag = 0x800000, CubeMapCaps = 0x200;
    const uint Dxt1 = 0x31545844, Dxt3 = 0x33545844, Dxt5 = 0x35545844;

    static uint U32(ReadOnlySpan<byte> d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d[at..]);

    static int BlockBytes(uint fourCC) => fourCC == Dxt1 ? 8 : fourCC is Dxt3 or Dxt5 ? 16 : 0;

    /// <summary>The levels of a full chain from <paramref name="w"/> x <paramref name="h"/> down to 1x1.</summary>
    public static int FullCount(int w, int h)
    {
        int n = 1;
        while (w > 1 || h > 1) { w = Math.Max(1, w >> 1); h = Math.Max(1, h >> 1); n++; }
        return n;
    }

    static int LevelBytes(int w, int h, int bb) => Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * bb;

    /// <summary>The bytes of the first <paramref name="levels"/> levels.</summary>
    static long ChainBytes(int w, int h, int levels, int bb)
    {
        long s = 0;
        for (int i = 0; i < levels; i++) { s += LevelBytes(w, h, bb); w = Math.Max(1, w >> 1); h = Math.Max(1, h >> 1); }
        return s;
    }

    /// <summary>A 2D DXT1/3/5 file whose header says 1 &lt; levels &lt; the full chain and whose data holds those levels.</summary>
    public static bool IsShort(ReadOnlySpan<byte> d)
    {
        if (!DdsPixels.IsBlockCompressed(d)) return false;
        int bb = BlockBytes(U32(d, 84));
        uint flags = U32(d, 8);
        if (bb == 0 || (flags & MipCountFlag) == 0 || (U32(d, 112) & CubeMapCaps) != 0 || (flags & DepthFlag) != 0 && U32(d, 24) > 1) return false;
        int h = (int)U32(d, 12), w = (int)U32(d, 16), n = (int)U32(d, 28);
        if (w <= 0 || h <= 0 || w > 16384 || h > 16384) return false;
        return n > 1 && n < FullCount(w, h) && 128 + ChainBytes(w, h, n, bb) <= d.Length;
    }

    /// <summary><paramref name="d"/> with its full chain (<see cref="IsShort"/>): the header, the file's levels as they are,
    /// then the missing levels made from the last one; the header's level count set to the full chain. A file that is not
    /// short comes back as a copy.</summary>
    public static byte[] Complete(ReadOnlySpan<byte> d)
    {
        if (!IsShort(d)) return d.ToArray();
        uint fourCC = U32(d, 84);
        int bb = BlockBytes(fourCC);
        int h = (int)U32(d, 12), w = (int)U32(d, 16), n = (int)U32(d, 28), full = FullCount(w, h);
        long kept = ChainBytes(w, h, n, bb);
        var o = new byte[128 + ChainBytes(w, h, full, bb)];
        d[..(int)(128 + kept)].CopyTo(o);
        BinaryPrimitives.WriteUInt32LittleEndian(o.AsSpan(28), (uint)full);
        // the last level the file holds, decoded
        int lw = w, lh = h;
        for (int i = 1; i < n; i++) { lw = Math.Max(1, lw >> 1); lh = Math.Max(1, lh >> 1); }
        int last = (int)(128 + kept - LevelBytes(lw, lh, bb));
        var rgba = Decode(d[last..(int)(128 + kept)], lw, lh, fourCC);
        int at = (int)(128 + kept);
        for (int i = n; i < full; i++)
        {
            rgba = Half(rgba, lw, lh, out lw, out lh);
            at += Encode(rgba, lw, lh, fourCC, o.AsSpan(at));
        }
        return o;
    }

    /// <summary>One level's blocks as R, G, B, A bytes, <paramref name="w"/> x <paramref name="h"/>.</summary>
    public static byte[] Decode(ReadOnlySpan<byte> blocks, int w, int h, uint fourCC)
    {
        int bb = BlockBytes(fourCC), bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        var px = new byte[w * h * 4];
        Span<byte> t = stackalloc byte[64];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var b = blocks.Slice((by * bw + bx) * bb, bb);
                if (fourCC == Dxt1) DecodeColour(b, t, true);
                else
                {
                    DecodeColour(b[8..], t, false);
                    if (fourCC == Dxt3) for (int k = 0; k < 16; k++) t[k * 4 + 3] = (byte)(((b[k >> 1] >> (4 * (k & 1))) & 15) * 17);
                    else DecodeAlpha(b, t);
                }
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int X = bx * 4 + x, Y = by * 4 + y;
                        if (X < w && Y < h) t.Slice((y * 4 + x) * 4, 4).CopyTo(px.AsSpan((Y * w + X) * 4));
                    }
            }
        return px;
    }

    static void Rgb565(ushort c, Span<int> o)
    {
        int r = c >> 11 & 31, g = c >> 5 & 63, b = c & 31;
        o[0] = r << 3 | r >> 2; o[1] = g << 2 | g >> 4; o[2] = b << 3 | b >> 2;
    }

    /// <summary>A colour block's palette, R, G, B, A for each of the four indices: four colours, or with
    /// <paramref name="dxt1"/> and c0 &lt;= c1 three and a transparent black.</summary>
    static void Palette(ushort c0, ushort c1, bool dxt1, Span<int> p)
    {
        Rgb565(c0, p[0..3]); Rgb565(c1, p[4..7]);
        bool four = !dxt1 || c0 > c1;
        for (int k = 0; k < 3; k++)
        {
            p[8 + k] = four ? (2 * p[k] + p[4 + k]) / 3 : (p[k] + p[4 + k]) / 2;
            p[12 + k] = four ? (p[k] + 2 * p[4 + k]) / 3 : 0;
        }
        p[3] = p[7] = p[11] = 255;
        p[15] = four ? 255 : 0;
    }

    static void DecodeColour(ReadOnlySpan<byte> b, Span<byte> t, bool dxt1)
    {
        Span<int> p = stackalloc int[16];
        Palette(BinaryPrimitives.ReadUInt16LittleEndian(b), BinaryPrimitives.ReadUInt16LittleEndian(b[2..]), dxt1, p);
        uint idx = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
        for (int k = 0; k < 16; k++)
        {
            int i = (int)(idx >> (2 * k) & 3);
            for (int c = 0; c < 4; c++) t[k * 4 + c] = (byte)p[i * 4 + c];
        }
    }

    static void AlphaPalette(int a0, int a1, Span<int> p)
    {
        p[0] = a0; p[1] = a1;
        if (a0 > a1) for (int i = 2; i < 8; i++) p[i] = ((8 - i) * a0 + (i - 1) * a1) / 7;
        else { for (int i = 2; i < 6; i++) p[i] = ((6 - i) * a0 + (i - 1) * a1) / 5; p[6] = 0; p[7] = 255; }
    }

    static void DecodeAlpha(ReadOnlySpan<byte> b, Span<byte> t)
    {
        Span<int> p = stackalloc int[8];
        AlphaPalette(b[0], b[1], p);
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)b[2 + i] << (8 * i);
        for (int k = 0; k < 16; k++) t[k * 4 + 3] = (byte)p[(int)(bits >> (3 * k) & 7)];
    }

    /// <summary>The next level: each texel the mean of its 2x2 (an edge of 1 keeps its one row or column), the colour weighted
    /// by alpha so a transparent texel's black does not darken its neighbours.</summary>
    static byte[] Half(byte[] s, int w, int h, out int nw, out int nh)
    {
        nw = Math.Max(1, w >> 1); nh = Math.Max(1, h >> 1);
        var o = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
            {
                int r = 0, g = 0, b = 0, a = 0, cr = 0, cg = 0, cb = 0, k = 0;
                for (int dy = 0; dy < 2; dy++)
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int sx = Math.Min(2 * x + dx, w - 1), sy = Math.Min(2 * y + dy, h - 1), q = (sy * w + sx) * 4;
                        int al = s[q + 3];
                        r += s[q] * al; g += s[q + 1] * al; b += s[q + 2] * al; a += al;
                        cr += s[q]; cg += s[q + 1]; cb += s[q + 2]; k++;
                    }
                int at = (y * nw + x) * 4;
                if (a > 0) { o[at] = (byte)((r + a / 2) / a); o[at + 1] = (byte)((g + a / 2) / a); o[at + 2] = (byte)((b + a / 2) / a); }
                else { o[at] = (byte)((cr + k / 2) / k); o[at + 1] = (byte)((cg + k / 2) / k); o[at + 2] = (byte)((cb + k / 2) / k); }
                o[at + 3] = (byte)((a + k / 2) / k);
            }
        return o;
    }

    /// <summary>One level encoded in <paramref name="fourCC"/>'s blocks into <paramref name="o"/>; the bytes written.</summary>
    static int Encode(byte[] px, int w, int h, uint fourCC, Span<byte> o)
    {
        int bb = BlockBytes(fourCC), bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        Span<byte> t = stackalloc byte[64];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                // a block past the level's edge repeats its last row and column
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int X = Math.Min(bx * 4 + x, w - 1), Y = Math.Min(by * 4 + y, h - 1);
                        px.AsSpan((Y * w + X) * 4, 4).CopyTo(t[((y * 4 + x) * 4)..]);
                    }
                var b = o.Slice((by * bw + bx) * bb, bb);
                if (fourCC == Dxt1) EncodeColour(t, b, true);
                else
                {
                    EncodeColour(t, b[8..], false);
                    if (fourCC == Dxt3)
                    {
                        b[..8].Clear();
                        for (int k = 0; k < 16; k++) b[k >> 1] |= (byte)((t[k * 4 + 3] * 15 + 127) / 255 << (4 * (k & 1)));
                    }
                    else EncodeAlpha(t, b);
                }
            }
        return bw * bh * bb;
    }

    static ushort To565(int r, int g, int b) => (ushort)((r * 31 + 127) / 255 << 11 | (g * 63 + 127) / 255 << 5 | (b * 31 + 127) / 255);

    /// <summary>A colour block of 16 texels: the endpoints the corners of the texels' colour box; with <paramref name="dxt1"/>
    /// and a texel of alpha under 128, three colours and the transparent index (c0 &lt;= c1), else four (c0 &gt; c1).</summary>
    static void EncodeColour(ReadOnlySpan<byte> t, Span<byte> b, bool dxt1)
    {
        int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0;
        bool clear = false, any = false;
        for (int k = 0; k < 16; k++)
        {
            if (dxt1 && t[k * 4 + 3] < 128) { clear = true; continue; }
            any = true;
            r0 = Math.Min(r0, t[k * 4]); g0 = Math.Min(g0, t[k * 4 + 1]); b0 = Math.Min(b0, t[k * 4 + 2]);
            r1 = Math.Max(r1, t[k * 4]); g1 = Math.Max(g1, t[k * 4 + 1]); b1 = Math.Max(b1, t[k * 4 + 2]);
        }
        ushort hi = any ? To565(r1, g1, b1) : (ushort)0, lo = any ? To565(r0, g0, b0) : (ushort)0;
        ushort c0, c1;
        if (clear) (c0, c1) = (lo, hi);                         // c0 <= c1: three colours and transparent
        else if (hi == lo) (c0, c1) = (hi, lo);                 // one colour: index 0 everywhere
        else (c0, c1) = (hi, lo);                               // c0 > c1: four colours
        Span<int> p = stackalloc int[16];
        Palette(c0, c1, dxt1, p);
        bool four = !dxt1 || c0 > c1;
        uint idx = 0;
        for (int k = 0; k < 16; k++)
        {
            int best = 0;
            if (dxt1 && t[k * 4 + 3] < 128) best = 3;
            else
            {
                int bestD = int.MaxValue;
                for (int i = 0; i < (four ? 4 : 3); i++)
                {
                    int dr = p[i * 4] - t[k * 4], dg = p[i * 4 + 1] - t[k * 4 + 1], db = p[i * 4 + 2] - t[k * 4 + 2];
                    int dd = dr * dr + dg * dg + db * db;
                    if (dd < bestD) { bestD = dd; best = i; }
                }
            }
            idx |= (uint)best << (2 * k);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(b, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(b[2..], c1);
        BinaryPrimitives.WriteUInt32LittleEndian(b[4..], idx);
    }

    /// <summary>A DXT5 alpha block of 16 texels: a0 the highest, a1 the lowest, eight steps between.</summary>
    static void EncodeAlpha(ReadOnlySpan<byte> t, Span<byte> b)
    {
        int lo = 255, hi = 0;
        for (int k = 0; k < 16; k++) { lo = Math.Min(lo, t[k * 4 + 3]); hi = Math.Max(hi, t[k * 4 + 3]); }
        Span<int> p = stackalloc int[8];
        AlphaPalette(hi, lo, p);
        ulong bits = 0;
        for (int k = 0; k < 16; k++)
        {
            int best = 0, bestD = int.MaxValue;
            for (int i = 0; i < 8; i++) { int dd = Math.Abs(p[i] - t[k * 4 + 3]); if (dd < bestD) { bestD = dd; best = i; } }
            bits |= (ulong)best << (3 * k);
        }
        b[0] = (byte)hi; b[1] = (byte)lo;
        for (int i = 0; i < 6; i++) b[2 + i] = (byte)(bits >> (8 * i));
    }
}
