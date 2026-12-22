using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

namespace Ms2.Formats.Pixels;

/// <summary>
/// Second pass over a picture made ETC2 from BC1, BC2 or BC3: puts back the colours the fast encoder loses. ETC's usual modes move a
/// block's red, green and blue together, so a red line on black turns grey, and its flat blocks are always at least 2 off (black
/// comes out as 2, 2, 2, which an additive texture shows). A BC colour block is flat or lies on the line between its two end colours, so:
/// a flat block becomes a planar one of that colour, and a block with a visible error becomes a T or H block (two colours and a
/// distance) of the end colours when that is nearer. Both formats keep their colour blocks in the same order and of the same size.
/// </summary>
public static class Etc2Refine
{
    /// <summary>A block's squared error, summed over its 48 values, from which the T and H modes are tried: 4 a value (36 dB).</summary>
    const int Visible = 48 * 16;

    /// <summary>The blocks in one parallel piece: a few milliseconds of the worst kind.</summary>
    const int Piece = 1024;

    static readonly int[] Distances = { 3, 6, 11, 16, 23, 32, 41, 64 };
    static readonly int[] Small = { 2, 5, 9, 13, 18, 24, 33, 47 }, Large = { 8, 17, 29, 42, 60, 80, 106, 183 };

    /// <summary>
    /// Refines the colour blocks of <paramref name="etc"/>, every mip level, against the BC blocks <paramref name="bc"/> they were made from.
    /// <paramref name="blockBytes"/> is 8 (BC1 and ETC2 RGB8) or 16 (BC2, BC3 and ETC2 RGBA8, whose second half is the colour).
    /// </summary>
    public static void Run(byte[] bc, byte[] etc, int blockBytes)
    {
        if (blockBytes is not (8 or 16)) throw new ArgumentOutOfRangeException(nameof(blockBytes));
        if (bc.Length != etc.Length || bc.Length % blockBytes != 0) throw new ArgumentException("the two pictures have other sizes");
        int n = bc.Length / blockBytes, pieces = (n + Piece - 1) / Piece;
        void One(int p)
        {
            Span<int> px = stackalloc int[48];
            for (int i = p * Piece; i < Math.Min(n, (p + 1) * Piece); i++)
            {
                int at = i * blockBytes + blockBytes - 8;
                Block(bc.AsSpan(at, 8), etc.AsSpan(at, 8), blockBytes == 8, px);
            }
        }
        if (pieces == 1) One(0);
        else Parallel.For(0, pieces, One);
    }

    static void Block(ReadOnlySpan<byte> bc, Span<byte> etc, bool bc1, Span<int> px)
    {
        Span<int> pal = stackalloc int[12];
        Palette(bc, bc1, pal);
        uint idx = BinaryPrimitives.ReadUInt32LittleEndian(bc[4..]);
        bool flat = true;
        for (int i = 0; i < 16; i++)
        {
            int k = (int)(idx >> (2 * i) & 3) * 3;
            px[i * 3] = pal[k]; px[i * 3 + 1] = pal[k + 1]; px[i * 3 + 2] = pal[k + 2];
            flat &= px[i * 3] == px[0] && px[i * 3 + 1] == px[1] && px[i * 3 + 2] == px[2];
        }
        if (flat)
        {
            BinaryPrimitives.WriteUInt64BigEndian(etc, Planar(px[0], px[1], px[2]));
            return;
        }
        Span<int> now = stackalloc int[48];
        Decode(etc, now);
        int best = 0;
        for (int i = 0; i < 48; i++) { int d = now[i] - px[i]; best += d * d; }
        if (best <= Visible) return;
        ulong block = 0;
        // the end colours, and each with the third nearest the other: a block that uses three of the four
        TwoColours(px, pal[..3], pal[3..6], ref best, ref block);
        TwoColours(px, pal[3..6], pal[..3], ref best, ref block);
        TwoColours(px, pal[..3], pal[9..12], ref best, ref block);
        TwoColours(px, pal[3..6], pal[6..9], ref best, ref block);
        if (block != 0) BinaryPrimitives.WriteUInt64BigEndian(etc, block);
    }

    /// <summary>The four colours of a BC colour block; BC1's three-colour form has black as the fourth.</summary>
    static void Palette(ReadOnlySpan<byte> b, bool bc1, Span<int> p)
    {
        int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8;
        for (int e = 0; e < 2; e++)
        {
            int c = e == 0 ? c0 : c1, r = c >> 11, g = c >> 5 & 63, l = c & 31;
            p[e * 3] = r << 3 | r >> 2; p[e * 3 + 1] = g << 2 | g >> 4; p[e * 3 + 2] = l << 3 | l >> 2;
        }
        bool four = !bc1 || c0 > c1;
        for (int k = 0; k < 3; k++)
        {
            p[6 + k] = four ? (2 * p[k] + p[3 + k]) / 3 : (p[k] + p[3 + k]) / 2;
            p[9 + k] = four ? (p[k] + 2 * p[3 + k]) / 3 : 0;
        }
    }

    static int Clamp(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

    /// <summary>A three-bit difference with its sign.</summary>
    static int Signed3(ulong v) => (int)(v & 7) << 29 >> 29;

    /// <summary>Whether the five-bit colour and its difference, whose lowest bit is <paramref name="low"/>, leave 0..31: what marks T, H and planar.</summary>
    static bool Overflows(ulong d, int low)
    {
        int v = (int)(d >> (low + 3) & 31) + Signed3(d >> low);
        return v is < 0 or > 31;
    }

    /// <summary>The block with its spare bits (three from <paramref name="high"/>, one at <paramref name="low"/> + 2) set so that this colour overflows.</summary>
    static ulong Overflowing(ulong d, int high, int low)
    {
        // with the colour's two free high bits set and a positive difference, or clear and a negative one
        ulong up = (d | 7UL << high) & ~(1UL << (low + 2)), down = d | 1UL << (low + 2);
        return Overflows(up, low) ? up : down;
    }

    /// <summary>A planar block of one colour, at its 6, 7 and 6 bits.</summary>
    static ulong Planar(int red, int green, int blue)
    {
        static ulong Near(int v, int bits)
        {
            int max = (1 << bits) - 1, e = (v * max + 127) / 255, best = e, off = int.MaxValue;
            for (int t = Math.Max(0, e - 1); t <= Math.Min(max, e + 1); t++)
            {
                int o = Math.Abs((t << (8 - bits) | t >> (2 * bits - 8)) - v);
                if (o < off) { off = o; best = t; }
            }
            return (ulong)best;
        }
        ulong r = Near(red, 6), g = Near(green, 7), b = Near(blue, 6);
        ulong d = r << 57 | (g >> 6) << 56 | (g & 63) << 49 | (b >> 5) << 48 | (b >> 3 & 3) << 43 | (b & 7) << 39
                | (r >> 1) << 34 | 1UL << 33 | (r & 1) << 32 | g << 25 | b << 19 | r << 13 | g << 6 | b;
        // red and green must stay in range, blue must not
        if (Overflows(d, 56)) d ^= 1UL << 63;
        if (Overflows(d, 48)) d ^= 1UL << 55;
        return Overflowing(d, 45, 40);
    }

    /// <summary>Tries the T and H blocks of two colours at every distance; the nearest one below <paramref name="best"/> goes to <paramref name="block"/>.</summary>
    static void TwoColours(ReadOnlySpan<int> px, ReadOnlySpan<int> a, ReadOnlySpan<int> b, ref int best, ref ulong block)
    {
        Span<int> qa = stackalloc int[3], qb = stackalloc int[3], p = stackalloc int[12];
        for (int k = 0; k < 3; k++) { qa[k] = (a[k] * 15 + 127) / 255; qb[k] = (b[k] * 15 + 127) / 255; }
        for (int mode = 0; mode < 2; mode++)
            for (int di = 0; di < 8; di++)
            {
                int dist = Distances[di];
                for (int k = 0; k < 3; k++)
                {
                    int x = qa[k] * 17, y = qb[k] * 17;
                    if (mode == 0) { p[k] = x; p[3 + k] = Clamp(y + dist); p[6 + k] = y; p[9 + k] = Clamp(y - dist); }
                    else { p[k] = Clamp(x + dist); p[3 + k] = Clamp(x - dist); p[6 + k] = Clamp(y + dist); p[9 + k] = Clamp(y - dist); }
                }
                int sum = 0;
                uint sel = 0;
                for (int i = 0; i < 16 && sum < best; i++)
                {
                    int r = px[i * 3], g = px[i * 3 + 1], l = px[i * 3 + 2], near = int.MaxValue, at = 0;
                    for (int j = 0; j < 4; j++)
                    {
                        int dr = r - p[j * 3], dg = g - p[j * 3 + 1], db = l - p[j * 3 + 2], e = dr * dr + dg * dg + db * db;
                        if (e < near) { near = e; at = j; }
                    }
                    sum += near;
                    int n = (i & 3) * 4 + (i >> 2);   // ETC counts down the columns
                    sel |= (uint)(at >> 1) << (16 + n) | (uint)(at & 1) << n;
                }
                if (sum >= best) continue;
                ulong made = mode == 0 ? T(qa, qb, di, sel) : H(qa, qb, di, sel);
                if (made == 0) continue;
                best = sum;
                block = made;
            }
    }

    static ulong T(ReadOnlySpan<int> a, ReadOnlySpan<int> b, int di, uint sel)
    {
        ulong d = sel | (ulong)(a[0] >> 2) << 59 | (ulong)(a[0] & 3) << 56 | (ulong)a[1] << 52 | (ulong)a[2] << 48
                | (ulong)b[0] << 44 | (ulong)b[1] << 40 | (ulong)b[2] << 36 | (ulong)(di >> 1) << 34 | 1UL << 33 | (ulong)(di & 1) << 32;
        return Overflowing(d, 61, 56);
    }

    /// <summary>0 when the block cannot be written: the order of the two colours is the distance's lowest bit, and equal colours have one order.</summary>
    static ulong H(ReadOnlySpan<int> a, ReadOnlySpan<int> b, int di, uint sel)
    {
        int ca = a[0] << 8 | a[1] << 4 | a[2], cb = b[0] << 8 | b[1] << 4 | b[2];
        if (ca >= cb != ((di & 1) == 1))
        {
            if (ca == cb) return 0;
            (ca, cb) = (cb, ca);
            sel ^= 0xFFFF0000;
        }
        ulong g = (ulong)(ca >> 4 & 15), l = (ulong)(ca & 15);
        ulong d = sel | (ulong)(ca >> 8) << 59 | (g >> 1) << 56 | (g & 1) << 52 | (l >> 3) << 51 | (l & 7) << 47
                | (ulong)cb << 35 | (ulong)(di >> 2) << 34 | 1UL << 33 | (ulong)(di >> 1 & 1) << 32;
        if (Overflows(d, 56)) d ^= 1UL << 63;
        return Overflowing(d, 53, 48);
    }

    /// <summary>The 16 colours of an ETC2 RGB8 block, row by row.</summary>
    public static void Decode(ReadOnlySpan<byte> block, Span<int> px)
    {
        ulong d = BinaryPrimitives.ReadUInt64BigEndian(block);
        int B(int at, int bits) => (int)(d >> at & ((1UL << bits) - 1));
        Span<int> p = stackalloc int[12];
        bool diff = B(33, 1) == 1;
        if (diff && !Overflows(d, 56) && !Overflows(d, 48) && Overflows(d, 40))
        {
            Span<int> o = stackalloc int[] { B(57, 6), B(56, 1) << 6 | B(49, 6), B(48, 1) << 5 | B(43, 2) << 3 | B(39, 3) };
            Span<int> h = stackalloc int[] { B(34, 5) << 1 | B(32, 1), B(25, 7), B(19, 6) }, v = stackalloc int[] { B(13, 6), B(6, 7), B(0, 6) };
            for (int k = 0; k < 3; k++)
            {
                int bits = k == 1 ? 7 : 6;
                int c = o[k] << (8 - bits) | o[k] >> (2 * bits - 8), x = h[k] << (8 - bits) | h[k] >> (2 * bits - 8), y = v[k] << (8 - bits) | v[k] >> (2 * bits - 8);
                for (int i = 0; i < 16; i++) px[i * 3 + k] = Clamp((i & 3) * (x - c) + (i >> 2) * (y - c) + 4 * c + 2 >> 2);
            }
            return;
        }
        if (diff && (Overflows(d, 56) || Overflows(d, 48)))
        {
            bool t = Overflows(d, 56);
            int a = t ? (B(59, 2) << 2 | B(56, 2)) << 8 | B(48, 8) : B(59, 4) << 8 | (B(56, 3) << 1 | B(52, 1)) << 4 | B(51, 1) << 3 | B(47, 3);
            int b = t ? B(36, 12) : B(35, 12);
            int dist = Distances[t ? B(34, 2) << 1 | B(32, 1) : B(34, 1) << 2 | B(32, 1) << 1 | (a >= b ? 1 : 0)];
            for (int k = 0; k < 3; k++)
            {
                int x = (a >> (8 - 4 * k) & 15) * 17, y = (b >> (8 - 4 * k) & 15) * 17;
                p[k] = t ? x : Clamp(x + dist); p[3 + k] = t ? Clamp(y + dist) : Clamp(x - dist);
                p[6 + k] = t ? y : Clamp(y + dist); p[9 + k] = Clamp(y - dist);
            }
            for (int i = 0; i < 16; i++)
            {
                int n = (i & 3) * 4 + (i >> 2), s = (B(16 + n, 1) << 1 | B(n, 1)) * 3;
                px[i * 3] = p[s]; px[i * 3 + 1] = p[s + 1]; px[i * 3 + 2] = p[s + 2];
            }
            return;
        }
        for (int k = 0; k < 3; k++)
        {
            int low = 56 - 8 * k;
            if (diff)
            {
                int x = B(low + 3, 5), y = x + Signed3(d >> low);
                p[k] = x << 3 | x >> 2; p[3 + k] = y << 3 | y >> 2;
            }
            else { p[k] = B(low + 4, 4) * 17; p[3 + k] = B(low, 4) * 17; }
        }
        bool flip = B(32, 1) == 1;
        for (int i = 0; i < 16; i++)
        {
            int x = i & 3, y = i >> 2, half = (flip ? y : x) >> 1, n = x * 4 + y, table = B(half == 0 ? 37 : 34, 3);
            int m = B(n, 1) == 1 ? Large[table] : Small[table];
            if (B(16 + n, 1) == 1) m = -m;
            for (int k = 0; k < 3; k++) px[i * 3 + k] = Clamp(p[half * 3 + k] + m);
        }
    }
}
