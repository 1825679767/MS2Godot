using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

namespace Ms2.Formats.Pixels;

/// <summary>
/// Makes a BC1, BC2 or BC3 picture an ETC2 one of the same size, block by block, without the engine (its compressors are in the
/// editor only). A BC colour block has four colours at most, so the fits below work on those and how many pixels have each.
/// A flat block becomes a planar one of that colour (ETC's usual modes are at least 2 off, and an additive texture shows a black of
/// 2, 2, 2); other blocks take the nearest of the usual two-halves modes, a planar block (a slope) and, for a visible error, the
/// T and H modes (two colours and a distance): the usual modes move red, green and blue together, so a red line on black turns grey.
/// </summary>
public static class Etc2FromBc
{
    /// <summary>What the picture's blocks are: BC1 (8 bytes, made ETC2 RGB8), BC2 or BC3 (16 bytes, made ETC2 RGBA8).</summary>
    public enum Source { Bc1, Bc2, Bc3 }

    /// <summary>A block's squared error, summed over its 48 values, from which a planar block is tried: 2 a value (42 dB).</summary>
    const int Seen = 48 * 4;

    /// <summary>The same for the T and H modes: 4 a value (36 dB).</summary>
    const int Visible = 48 * 16;

    /// <summary>The blocks in one parallel piece: a few milliseconds of the worst kind.</summary>
    const int Piece = 1024;

    static readonly int[] Distances = { 3, 6, 11, 16, 23, 32, 41, 64 };
    static readonly int[] Small = { 2, 5, 9, 13, 18, 24, 33, 47 }, Large = { 8, 17, 29, 42, 60, 80, 106, 183 };

    /// <summary>The steps of the alpha block's 16 tables, before its multiplier; each row's fourth is its lowest, its last its highest.</summary>
    static readonly sbyte[] AlphaSteps =
    {
        -3, -6, -9, -15, 2, 5, 8, 14,    -3, -7, -10, -13, 2, 6, 9, 12,   -2, -5, -8, -13, 1, 4, 7, 12,    -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11,    -3, -7, -9, -11, 2, 6, 8, 10,    -4, -7, -8, -11, 3, 6, 7, 10,    -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9,     -2, -5, -8, -10, 1, 4, 7, 9,     -2, -4, -8, -10, 1, 3, 7, 9,     -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9,     -1, -2, -3, -10, 0, 1, 2, 9,     -4, -6, -8, -9, 3, 5, 7, 8,      -3, -5, -7, -9, 2, 4, 6, 8,
    };

    /// <summary>The ETC2 blocks of <paramref name="bc"/>, every mip level: both formats keep their blocks in the same order and of the same size.</summary>
    public static byte[] Convert(byte[] bc, Source from)
    {
        int size = from == Source.Bc1 ? 8 : 16;
        if (bc.Length % size != 0) throw new ArgumentException("not whole blocks", nameof(bc));
        var etc = new byte[bc.Length];
        int n = bc.Length / size, pieces = (n + Piece - 1) / Piece;
        void One(int p)
        {
            for (int i = p * Piece; i < Math.Min(n, (p + 1) * Piece); i++)
            {
                int at = i * size;
                if (size == 16)
                {
                    Alpha(bc.AsSpan(at, 8), etc.AsSpan(at, 8), from == Source.Bc2);
                    at += 8;
                }
                Colour(bc.AsSpan(at, 8), etc.AsSpan(at, 8), from == Source.Bc1);
            }
        }
        if (pieces == 1) One(0);
        else Parallel.For(0, pieces, One);
        return etc;
    }

    /// <summary>An alpha block: a base, a multiplier and one of 16 step tables. A block of one value, or of 0 and 255, is exact.</summary>
    static void Alpha(ReadOnlySpan<byte> bc, Span<byte> etc, bool explicitAlpha)
    {
        Span<int> value = stackalloc int[16], count = stackalloc int[16], step = stackalloc int[8], pick = stackalloc int[16], bestPick = stackalloc int[16];
        value.Clear();
        count.Clear();
        bestPick.Clear();
        ulong idx = BinaryPrimitives.ReadUInt64LittleEndian(bc);
        int bits = explicitAlpha ? 4 : 3, kinds = 1 << bits;
        if (explicitAlpha) for (int k = 0; k < 16; k++) value[k] = k * 17;
        else
        {
            int a0 = bc[0], a1 = bc[1];
            idx >>= 16;
            value[0] = a0;
            value[1] = a1;
            if (a0 > a1) for (int k = 1; k < 7; k++) value[k + 1] = ((7 - k) * a0 + k * a1) / 7;
            else
            {
                for (int k = 1; k < 5; k++) value[k + 1] = ((5 - k) * a0 + k * a1) / 5;
                value[7] = 255;
            }
        }
        int low = 255, high = 0;
        for (int i = 0; i < 16; i++)
        {
            int k = (int)(idx >> (bits * i)) & (kinds - 1);
            count[k]++;
            low = Math.Min(low, value[k]);
            high = Math.Max(high, value[k]);
        }
        if (low == high)
        {
            // table 13's fifth step is 0
            BinaryPrimitives.WriteUInt64BigEndian(etc, (ulong)low << 56 | 1UL << 52 | 13UL << 48 | 0x924924924924UL);
            return;
        }
        int best = int.MaxValue, bestBase = 0, bestMul = 1, bestTable = 0;
        for (int t = 0; t < 16 && best > 0; t++)
        {
            int down = AlphaSteps[t * 8 + 3], up = AlphaSteps[t * 8 + 7], first = Math.Clamp((high - low) / (up - down), 1, 15);
            for (int mul = first; mul <= Math.Min(15, first + 1) && best > 0; mul++)
            {
                int b = Clamp(low + high - mul * (up + down) + 1 >> 1);
                for (int j = 0; j < 8; j++) step[j] = Clamp(b + mul * AlphaSteps[t * 8 + j]);
                int sum = 0;
                for (int k = 0; k < kinds && sum < best; k++)
                {
                    if (count[k] == 0) continue;
                    int near = int.MaxValue;
                    for (int j = 0; j < 8; j++)
                    {
                        int d = step[j] - value[k];
                        if (d * d < near) { near = d * d; pick[k] = j; }
                    }
                    sum += near * count[k];
                }
                if (sum >= best) continue;
                best = sum;
                (bestBase, bestMul, bestTable) = (b, mul, t);
                pick.CopyTo(bestPick);
            }
        }
        ulong o = (ulong)bestBase << 56 | (ulong)bestMul << 52 | (ulong)bestTable << 48;
        for (int i = 0; i < 16; i++)
            o |= (ulong)bestPick[(int)(idx >> (bits * i)) & (kinds - 1)] << (45 - 3 * ((i & 3) * 4 + (i >> 2)));   // down the columns
        BinaryPrimitives.WriteUInt64BigEndian(etc, o);
    }

    static void Colour(ReadOnlySpan<byte> bc, Span<byte> etc, bool bc1)
    {
        Span<int> pal = stackalloc int[12], count = stackalloc int[4];
        Palette(bc, bc1, pal);
        uint idx = BinaryPrimitives.ReadUInt32LittleEndian(bc[4..]);
        count.Clear();
        for (int i = 0; i < 16; i++) count[(int)(idx >> (2 * i) & 3)]++;
        int one = (int)(idx & 3) * 3;
        bool flat = true;
        for (int k = 0; k < 4; k++)
            flat &= count[k] == 0 || pal[k * 3] == pal[one] && pal[k * 3 + 1] == pal[one + 1] && pal[k * 3 + 2] == pal[one + 2];
        if (flat)
        {
            var c = pal.Slice(one, 3);
            BinaryPrimitives.WriteUInt64BigEndian(etc, Planar(c, c, c));
            return;
        }
        int best = int.MaxValue;
        ulong block = 0;
        TwoHalves(pal, idx, ref best, ref block);
        if (best > Seen) Slope(pal, idx, ref best, ref block);
        if (best > Visible)
        {
            // the end colours, and each with the third nearest the other: a block that uses three of the four
            TwoColours(pal, count, idx, pal[..3], pal[3..6], ref best, ref block);
            TwoColours(pal, count, idx, pal[3..6], pal[..3], ref best, ref block);
            TwoColours(pal, count, idx, pal[..3], pal[9..12], ref best, ref block);
            TwoColours(pal, count, idx, pal[3..6], pal[6..9], ref best, ref block);
            // and the means of the two colours at each end
            Span<int> mid = stackalloc int[6];
            for (int c = 0; c < 3; c++)
            {
                mid[c] = Mean(count[0], pal[c], count[2], pal[6 + c]);
                mid[3 + c] = Mean(count[1], pal[3 + c], count[3], pal[9 + c]);
            }
            TwoColours(pal, count, idx, mid[..3], mid[3..6], ref best, ref block);
        }
        BinaryPrimitives.WriteUInt64BigEndian(etc, block);
    }

    static int Mean(int n, int a, int m, int b) => n + m == 0 ? a : (n * a + m * b + (n + m >> 1)) / (n + m);

    /// <summary>
    /// The usual modes: the block's left and right or upper and lower half, each one colour and a table of four steps that move its three
    /// values together. The two colours have 5 bits a value when they are near each other, else 4.
    /// </summary>
    static void TwoHalves(ReadOnlySpan<int> pal, uint idx, ref int best, ref ulong block)
    {
        Span<int> count = stackalloc int[16], q = stackalloc int[12], table = stackalloc int[4];
        count.Clear();
        for (int i = 0; i < 16; i++)
        {
            int k = (int)(idx >> (2 * i) & 3);
            count[(i >> 1 & 1) * 4 + k]++;
            count[8 + (i >> 3) * 4 + k]++;
        }
        for (int flip = 0; flip < 2; flip++)
        {
            var c0 = count.Slice(flip * 8, 4);
            var c1 = count.Slice(flip * 8 + 4, 4);
            int e = Fit(pal, c0, 5, q[..3], out table[0]) + Fit(pal, c1, 5, q[3..6], out table[1]);
            bool near = true;
            for (int k = 0; k < 3; k++) near &= q[3 + k] - q[k] is >= -4 and <= 3;
            if (near && e < best)
            {
                ulong d = 1UL << 33;
                for (int k = 0; k < 3; k++) d |= (ulong)q[k] << (59 - 8 * k) | (ulong)(q[3 + k] - q[k] & 7) << (56 - 8 * k);
                best = e;
                block = Steps(pal, idx, d, flip, 5, q[..6], table[..2]);
            }
            if (near && e <= Seen) continue;
            e = Fit(pal, c0, 4, q[6..9], out table[2]) + Fit(pal, c1, 4, q[9..12], out table[3]);
            if (e < best)
            {
                ulong d = 0;
                for (int k = 0; k < 3; k++) d |= (ulong)q[6 + k] << (60 - 8 * k) | (ulong)q[9 + k] << (56 - 8 * k);
                best = e;
                block = Steps(pal, idx, d, flip, 4, q[6..12], table[2..4]);
            }
        }
    }

    static int Wide(int v, int bits) => bits == 5 ? v << 3 | v >> 2 : v * 17;

    /// <summary>
    /// The colour and the table for one half's pixels, and their squared error. Steps move the three values together, so without the
    /// clamp a colour's error is that of its mean difference plus a part no step changes: the table is chosen by the first alone.
    /// </summary>
    static int Fit(ReadOnlySpan<int> pal, ReadOnlySpan<int> count, int bits, Span<int> q, out int table)
    {
        Span<int> want = stackalloc int[3], step = stackalloc int[4], now = stackalloc int[3];
        int max = (1 << bits) - 1, best = int.MaxValue;
        table = 0;
        step.Clear();
        for (int turn = 0; turn < 3; turn++)
        {
            // the mean of what the colour must be under the steps of the last turn
            want.Clear();
            for (int k = 0; k < 4; k++)
                for (int c = 0; c < 3; c++) want[c] += count[k] * (pal[k * 3 + c] - step[k]);
            bool same = turn > 0;
            for (int c = 0; c < 3; c++)
            {
                int v = Math.Clamp((want[c] * max + 4 * 255) / (8 * 255), 0, max);
                same &= v == q[c];
                now[c] = v;
            }
            if (same) break;
            int least = int.MaxValue, t = 0;
            Span<int> mean = stackalloc int[4];
            for (int k = 0; k < 4; k++)
            {
                mean[k] = 0;
                for (int c = 0; c < 3; c++) mean[k] += pal[k * 3 + c] - Wide(now[c], bits);
            }
            for (int i = 0; i < 8; i++)
            {
                int sum = 0;
                for (int k = 0; k < 4; k++)
                {
                    if (count[k] == 0) continue;
                    int m = Math.Abs(mean[k]), a = m - 3 * Small[i], b = m - 3 * Large[i];
                    sum += count[k] * Math.Min(a * a, b * b);
                }
                if (sum < least) { least = sum; t = i; }
            }
            int e = 0;
            for (int k = 0; k < 4; k++)
            {
                if (count[k] == 0) continue;
                e += count[k] * Nearest(pal.Slice(k * 3, 3), now, bits, t, out int s);
                step[k] = StepOf(t, s);
            }
            if (e >= best) break;
            best = e;
            table = t;
            now.CopyTo(q);
            if (e == 0) break;
        }
        return best;
    }

    /// <summary>A table's step by its two bits: the high one is the sign, the low one the larger.</summary>
    static int StepOf(int table, int s) => (s & 1) == 1 ? (s & 2) != 0 ? -Large[table] : Large[table] : (s & 2) != 0 ? -Small[table] : Small[table];

    /// <summary>The step of a table that brings the colour <paramref name="q"/> nearest to <paramref name="c"/>, and the squared error left.</summary>
    static int Nearest(ReadOnlySpan<int> c, ReadOnlySpan<int> q, int bits, int table, out int at)
    {
        int r = Wide(q[0], bits), g = Wide(q[1], bits), b = Wide(q[2], bits), near = int.MaxValue;
        at = 0;
        for (int s = 0; s < 4; s++)
        {
            int m = StepOf(table, s), dr = Clamp(r + m) - c[0], dg = Clamp(g + m) - c[1], db = Clamp(b + m) - c[2], e = dr * dr + dg * dg + db * db;
            if (e < near) { near = e; at = s; }
        }
        return near;
    }

    /// <summary>The block <paramref name="d"/> with its tables, its halves' direction and every pixel's step.</summary>
    static ulong Steps(ReadOnlySpan<int> pal, uint idx, ulong d, int flip, int bits, ReadOnlySpan<int> q, ReadOnlySpan<int> table)
    {
        Span<int> s = stackalloc int[8];
        for (int k = 0; k < 8; k++) Nearest(pal.Slice((k & 3) * 3, 3), q.Slice((k >> 2) * 3, 3), bits, table[k >> 2], out s[k]);
        d |= (ulong)table[0] << 37 | (ulong)table[1] << 34 | (ulong)flip << 32;
        for (int i = 0; i < 16; i++)
        {
            int half = flip == 1 ? i >> 3 : i >> 1 & 1;
            d |= Select(i, s[half * 4 + (int)(idx >> (2 * i) & 3)]);
        }
        return d;
    }

    /// <summary>A pixel's two bits; ETC counts down the columns.</summary>
    static uint Select(int i, int s)
    {
        int n = (i & 3) * 4 + (i >> 2);
        return (uint)(s >> 1) << (16 + n) | (uint)(s & 1) << n;
    }

    /// <summary>Tries a planar block: the plane nearest to the pixels, by least squares.</summary>
    static void Slope(ReadOnlySpan<int> pal, uint idx, ref int best, ref ulong block)
    {
        Span<int> o = stackalloc int[3], h = stackalloc int[3], v = stackalloc int[3], px = stackalloc int[48];
        for (int c = 0; c < 3; c++)
        {
            int sum = 0, across = 0, down = 0;
            for (int i = 0; i < 16; i++)
            {
                int p = pal[(int)(idx >> (2 * i) & 3) * 3 + c];
                sum += p;
                across += p * (2 * (i & 3) - 3);
                down += p * (2 * (i >> 2) - 3);
            }
            // the slopes are across / 40 and down / 40 a pixel; the first pixel is one and a half of each before the mean
            o[c] = Clamp((int)MathF.Round(sum / 16f - (across + down) * 1.5f / 40f));
            h[c] = Clamp((int)MathF.Round(sum / 16f + (across * 2.5f - down * 1.5f) / 40f));
            v[c] = Clamp((int)MathF.Round(sum / 16f + (down * 2.5f - across * 1.5f) / 40f));
        }
        ulong made = Planar(o, h, v);
        Span<byte> b = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(b, made);
        Decode(b, px);
        int e = 0;
        for (int i = 0; i < 16 && e < best; i++)
        {
            int k = (int)(idx >> (2 * i) & 3) * 3;
            for (int c = 0; c < 3; c++) { int d = px[i * 3 + c] - pal[k + c]; e += d * d; }
        }
        if (e >= best) return;
        best = e;
        block = made;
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

    /// <summary>A planar block, at 6, 7 and 6 bits: its first pixel's colour, and those four pixels right of it and below it.</summary>
    static ulong Planar(ReadOnlySpan<int> o, ReadOnlySpan<int> h, ReadOnlySpan<int> v)
    {
        static ulong Near(int v, int bits)
        {
            int max = (1 << bits) - 1, e = (v * max + 127) / 255, best = e, off = int.MaxValue;
            for (int t = Math.Max(0, e - 1); t <= Math.Min(max, e + 1); t++)
            {
                int d = Math.Abs((t << (8 - bits) | t >> (2 * bits - 8)) - v);
                if (d < off) { off = d; best = t; }
            }
            return (ulong)best;
        }
        ulong r = Near(o[0], 6), g = Near(o[1], 7), b = Near(o[2], 6), hr = Near(h[0], 6);
        ulong d = r << 57 | (g >> 6) << 56 | (g & 63) << 49 | (b >> 5) << 48 | (b >> 3 & 3) << 43 | (b & 7) << 39
                | (hr >> 1) << 34 | 1UL << 33 | (hr & 1) << 32 | Near(h[1], 7) << 25 | Near(h[2], 6) << 19
                | Near(v[0], 6) << 13 | Near(v[1], 7) << 6 | Near(v[2], 6);
        // red and green must stay in range, blue must not
        if (Overflows(d, 56)) d ^= 1UL << 63;
        if (Overflows(d, 48)) d ^= 1UL << 55;
        return Overflowing(d, 45, 40);
    }

    /// <summary>Tries the T and H blocks of two colours at every distance; the nearest one below <paramref name="best"/> goes to <paramref name="block"/>.</summary>
    static void TwoColours(ReadOnlySpan<int> pal, ReadOnlySpan<int> count, uint idx, ReadOnlySpan<int> a, ReadOnlySpan<int> b, ref int best, ref ulong block)
    {
        Span<int> qa = stackalloc int[3], qb = stackalloc int[3], p = stackalloc int[12], at = stackalloc int[4];
        for (int k = 0; k < 3; k++) { qa[k] = (a[k] * 15 + 127) / 255; qb[k] = (b[k] * 15 + 127) / 255; }
        for (int mode = 0; mode < 2; mode++)
            for (int di = 0; di < 8; di++)
            {
                int dist = Distances[di], e = 0;
                for (int k = 0; k < 3; k++)
                {
                    int x = qa[k] * 17, y = qb[k] * 17;
                    if (mode == 0) { p[k] = x; p[3 + k] = Clamp(y + dist); p[6 + k] = y; p[9 + k] = Clamp(y - dist); }
                    else { p[k] = Clamp(x + dist); p[3 + k] = Clamp(x - dist); p[6 + k] = Clamp(y + dist); p[9 + k] = Clamp(y - dist); }
                }
                for (int k = 0; k < 4 && e < best; k++)
                {
                    if (count[k] == 0) continue;
                    int near = int.MaxValue;
                    for (int j = 0; j < 4; j++)
                    {
                        int dr = pal[k * 3] - p[j * 3], dg = pal[k * 3 + 1] - p[j * 3 + 1], db = pal[k * 3 + 2] - p[j * 3 + 2], d = dr * dr + dg * dg + db * db;
                        if (d < near) { near = d; at[k] = j; }
                    }
                    e += count[k] * near;
                }
                if (e >= best) continue;
                uint sel = 0;
                for (int i = 0; i < 16; i++) sel |= Select(i, at[(int)(idx >> (2 * i) & 3)]);
                ulong made = mode == 0 ? T(qa, qb, di, sel) : H(qa, qb, di, sel);
                if (made == 0) continue;
                best = e;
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
