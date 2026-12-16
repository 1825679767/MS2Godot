using System.Buffers.Binary;

namespace Ms2.Formats.Pixels;

/// <summary>
/// Pure managed DXT5 (BC3) block compressor and mipmap chain encoder for RGBA8 images.
/// Used by UGC texture upload conversion (CUgcImageConverter::ConvertTexture @0x14186a5b0,
/// src/ms2/client/ms2/ugcmanager_1.cpp:448-479: D3DFMT_DXT5 with full mipmaps) so uploads work
/// identically in exported builds where Godot's editor-only BC/S3TC compressor (CVTT,
/// <c>_image_compress_bc_func</c>) is absent.
/// </summary>
public static class Dxt5Encoder
{
    public const uint Dxt5FourCC = 0x35545844;

    /// <summary>Byte size of one DXT5 mip level (<paramref name="width"/> x <paramref name="height"/>).</summary>
    public static int LevelBytes(int width, int height) =>
        Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * 16;

    /// <summary>Total byte size of <paramref name="levels"/> DXT5 mip levels starting at <paramref name="width"/> x <paramref name="height"/>.</summary>
    public static long ChainBytes(int width, int height, int levels)
    {
        long total = 0;
        int w = width, h = height;
        for (int i = 0; i < levels; i++)
        {
            total += LevelBytes(w, h);
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }
        return total;
    }

    /// <summary>
    /// Encodes an RGBA8 image into DXT5 surface bytes: level 0 only when <paramref name="mipmaps"/> is false,
    /// or the full mip chain down to 1x1 (<see cref="DdsMipChain.FullCount"/> levels, 2x2 alpha-weighted box filter,
    /// matching CUgcImageConverter::CopySurfaces D3DX_FILTER_BOX, ugcmanager_1.cpp:770) when true.
    /// </summary>
    public static byte[] EncodeMipChain(ReadOnlySpan<byte> rgba, int width, int height, bool mipmaps = true)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        long topBytes = (long)width * height * 4;
        if (rgba.Length < topBytes) throw new ArgumentException("RGBA buffer shorter than width * height * 4.", nameof(rgba));

        int levels = mipmaps ? DdsMipChain.FullCount(width, height) : 1;
        var output = new byte[ChainBytes(width, height, levels)];
        int offset = EncodeLevel(rgba, width, height, output);
        if (levels == 1) return output;

        int cw = Math.Max(1, width >> 1), ch = Math.Max(1, height >> 1);
        var bufA = new byte[cw * ch * 4];
        DownsampleBox2x2(rgba, width, height, bufA, cw, ch);
        offset += EncodeLevel(bufA, cw, ch, output.AsSpan(offset));

        if (levels == 2) return output;
        var bufB = new byte[Math.Max(1, cw >> 1) * Math.Max(1, ch >> 1) * 4];
        byte[] src = bufA, dst = bufB;
        for (int level = 2; level < levels; level++)
        {
            int nw = Math.Max(1, cw >> 1), nh = Math.Max(1, ch >> 1);
            DownsampleBox2x2(src, cw, ch, dst, nw, nh);
            offset += EncodeLevel(dst, nw, nh, output.AsSpan(offset));
            cw = nw; ch = nh;
            (src, dst) = (dst, src);
        }
        return output;
    }

    /// <summary>Encodes one RGBA8 mip level into DXT5 blocks in <paramref name="dst"/>; returns bytes written.</summary>
    public static int EncodeLevel(ReadOnlySpan<byte> rgba, int width, int height, Span<byte> dst)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        int needed = bw * bh * 16;
        if (dst.Length < needed) throw new ArgumentException("Destination buffer too small for DXT5 level.", nameof(dst));

        Span<byte> block = stackalloc byte[64];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int baseX = bx * 4, baseY = by * 4;
                if (baseX + 4 <= width && baseY + 4 <= height)
                {
                    int rowStride = width * 4;
                    int row0 = baseY * rowStride + baseX * 4;
                    rgba.Slice(row0, 16).CopyTo(block);
                    rgba.Slice(row0 + rowStride, 16).CopyTo(block[16..]);
                    rgba.Slice(row0 + rowStride * 2, 16).CopyTo(block[32..]);
                    rgba.Slice(row0 + rowStride * 3, 16).CopyTo(block[48..]);
                }
                else
                {
                    for (int y = 0; y < 4; y++)
                    {
                        int sy = Math.Min(baseY + y, height - 1);
                        for (int x = 0; x < 4; x++)
                        {
                            int sx = Math.Min(baseX + x, width - 1);
                            rgba.Slice((sy * width + sx) * 4, 4).CopyTo(block[((y * 4 + x) * 4)..]);
                        }
                    }
                }
                EncodeBlock(block, dst.Slice((by * bw + bx) * 16, 16));
            }
        }
        return needed;
    }

    /// <summary>Encodes one 4x4 RGBA8 block (64 bytes) into one 16-byte DXT5 block (8-byte BC4 alpha + 8-byte BC1 4-colour).</summary>
    public static void EncodeBlock(ReadOnlySpan<byte> blockRgba, Span<byte> dst)
    {
        EncodeAlpha(blockRgba, dst[..8]);
        EncodeColour(blockRgba, dst[8..16]);
    }

    /// <summary>
    /// 2x2 alpha-weighted box downsample; when an input dimension is odd and &gt; 1, the final output texel
    /// blends the trailing 3 source columns/rows (polyphase 3-tap box) so the trailing edge is preserved.
    /// Even / power-of-two dimensions use an exact 2x2 box (matching D3DX_FILTER_BOX).
    /// </summary>
    static void DownsampleBox2x2(ReadOnlySpan<byte> src, int w, int h, Span<byte> dst, int nw, int nh)
    {
        bool oddW = w > 1 && (w & 1) != 0;
        bool oddH = h > 1 && (h & 1) != 0;
        for (int y = 0; y < nh; y++)
        {
            int sy0 = y * 2;
            int syCount = h == 1 ? 1 : (oddH && y == nh - 1) ? 3 : 2;
            for (int x = 0; x < nw; x++)
            {
                int sx0 = x * 2;
                int sxCount = w == 1 ? 1 : (oddW && x == nw - 1) ? 3 : 2;
                int r = 0, g = 0, b = 0, a = 0, cr = 0, cg = 0, cb = 0;
                for (int dy = 0; dy < syCount; dy++)
                {
                    int row = (sy0 + dy) * w;
                    for (int dx = 0; dx < sxCount; dx++)
                        Accum(src, (row + sx0 + dx) * 4, ref r, ref g, ref b, ref a, ref cr, ref cg, ref cb);
                }
                int count = sxCount * syCount;
                int at = (y * nw + x) * 4;
                if (a > 0)
                {
                    dst[at] = (byte)((r + a / 2) / a);
                    dst[at + 1] = (byte)((g + a / 2) / a);
                    dst[at + 2] = (byte)((b + a / 2) / a);
                }
                else
                {
                    dst[at] = (byte)((cr + count / 2) / count);
                    dst[at + 1] = (byte)((cg + count / 2) / count);
                    dst[at + 2] = (byte)((cb + count / 2) / count);
                }
                dst[at + 3] = (byte)((a + count / 2) / count);
            }
        }
    }

    static void Accum(ReadOnlySpan<byte> src, int q, ref int r, ref int g, ref int b, ref int a, ref int cr, ref int cg, ref int cb)
    {
        int sr = src[q], sg = src[q + 1], sb = src[q + 2], sa = src[q + 3];
        r += sr * sa; g += sg * sa; b += sb * sa; a += sa;
        cr += sr; cg += sg; cb += sb;
    }

    // ---- DXT5 alpha block (BC4) -------------------------------------------------------------------------------------

    static void EncodeAlpha(ReadOnlySpan<byte> t, Span<byte> b)
    {
        int minA = 255, maxA = 0;
        for (int k = 0; k < 16; k++)
        {
            int a = t[k * 4 + 3];
            if (a < minA) minA = a;
            if (a > maxA) maxA = a;
        }
        if (minA == maxA)
        {
            b[0] = (byte)maxA;
            b[1] = (byte)maxA;
            b[2..8].Clear();
            return;
        }

        // 8-value mode: a0 > a1
        long err8 = EvaluateAlpha(t, maxA, minA, out ulong bits8);
        int bestA0 = maxA, bestA1 = minA;
        ulong bestBits = bits8;

        // 6-value + {0, 255} mode (a0 <= a1) preserves 0/255 alpha edges exactly while dedicating 6 steps to intermediate alphas
        if (minA == 0 || maxA == 255)
        {
            int minMid = 255, maxMid = 0;
            for (int k = 0; k < 16; k++)
            {
                int a = t[k * 4 + 3];
                if (a > 0 && a < 255)
                {
                    if (a < minMid) minMid = a;
                    if (a > maxMid) maxMid = a;
                }
            }
            if (minMid <= maxMid)
            {
                long err6 = EvaluateAlpha(t, minMid, maxMid, out ulong bits6);
                if (err6 < err8)
                {
                    bestA0 = minMid;
                    bestA1 = maxMid;
                    bestBits = bits6;
                }
            }
        }

        b[0] = (byte)bestA0;
        b[1] = (byte)bestA1;
        for (int i = 0; i < 6; i++) b[2 + i] = (byte)(bestBits >> (8 * i));
    }

    static long EvaluateAlpha(ReadOnlySpan<byte> t, int a0, int a1, out ulong bits)
    {
        Span<int> p = stackalloc int[8];
        p[0] = a0; p[1] = a1;
        if (a0 > a1)
        {
            for (int i = 2; i < 8; i++) p[i] = ((8 - i) * a0 + (i - 1) * a1) / 7;
        }
        else
        {
            for (int i = 2; i < 6; i++) p[i] = ((6 - i) * a0 + (i - 1) * a1) / 5;
            p[6] = 0;
            p[7] = 255;
        }

        bits = 0;
        long total = 0;
        for (int k = 0; k < 16; k++)
        {
            int a = t[k * 4 + 3];
            int best = 0, bestD = int.MaxValue;
            for (int i = 0; i < 8; i++)
            {
                int d = p[i] - a;
                int dd = d * d;
                if (dd < bestD) { bestD = dd; best = i; if (dd == 0) break; }
            }
            bits |= (ulong)best << (3 * k);
            total += bestD;
        }
        return total;
    }

    // ---- DXT5 colour block (BC1 4-colour mode) ----------------------------------------------------------------------

    static ushort To565(int r, int g, int b) =>
        (ushort)(((r * 31 + 127) / 255) << 11 | ((g * 63 + 127) / 255) << 5 | ((b * 31 + 127) / 255));

    static void Unpack565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
        r = (r5 << 3) | (r5 >> 2);
        g = (g6 << 2) | (g6 >> 4);
        b = (b5 << 3) | (b5 >> 2);
    }

    static void EncodeColour(ReadOnlySpan<byte> t, Span<byte> b)
    {
        int minR = 255, minG = 255, minB = 255;
        int maxR = 0, maxG = 0, maxB = 0;
        int sumR = 0, sumG = 0, sumB = 0;
        for (int k = 0; k < 16; k++)
        {
            int r = t[k * 4], g = t[k * 4 + 1], bl = t[k * 4 + 2];
            if (r < minR) minR = r; if (r > maxR) maxR = r;
            if (g < minG) minG = g; if (g > maxG) maxG = g;
            if (bl < minB) minB = bl; if (bl > maxB) maxB = bl;
            sumR += r; sumG += g; sumB += bl;
        }
        if (minR == maxR && minG == maxG && minB == maxB)
        {
            ushort c = To565(minR, minG, minB);
            BinaryPrimitives.WriteUInt16LittleEndian(b, c);
            BinaryPrimitives.WriteUInt16LittleEndian(b[2..], c);
            BinaryPrimitives.WriteUInt32LittleEndian(b[4..], 0u);
            return;
        }

        // Principal colour axis via 3x3 covariance + power iteration (handles opposing-corner edges like red/blue cleanly)
        double mr = sumR * (1.0 / 16.0), mg = sumG * (1.0 / 16.0), mb = sumB * (1.0 / 16.0);
        double cxx = 0, cxy = 0, cxz = 0, cyy = 0, cyz = 0, czz = 0;
        for (int k = 0; k < 16; k++)
        {
            double dr = t[k * 4] - mr, dg = t[k * 4 + 1] - mg, db = t[k * 4 + 2] - mb;
            cxx += dr * dr; cxy += dr * dg; cxz += dr * db;
            cyy += dg * dg; cyz += dg * db; czz += db * db;
        }
        // Start power iteration from the largest-variance covariance row: guaranteed non-orthogonal to the dominant eigenvector
        // (unlike (maxR-minR, maxG-minG, maxB-minB), which is orthogonal to anti-correlated axes such as red vs blue).
        double vx, vy, vz;
        if (cxx >= cyy && cxx >= czz) { vx = cxx; vy = cxy; vz = cxz; }
        else if (cyy >= czz) { vx = cxy; vy = cyy; vz = cyz; }
        else { vx = cxz; vy = cyz; vz = czz; }
        double vlen = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        if (vlen >= 1e-9)
        {
            vx /= vlen; vy /= vlen; vz /= vlen;
            for (int iter = 0; iter < 4; iter++)
            {
                double nx = cxx * vx + cxy * vy + cxz * vz;
                double ny = cxy * vx + cyy * vy + cyz * vz;
                double nz = cxz * vx + cyz * vy + czz * vz;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-9) break;
                vx = nx / len; vy = ny / len; vz = nz / len;
            }
        }
        else
        {
            vx = 1; vy = 1; vz = 1;
        }

        double minProj = double.PositiveInfinity, maxProj = double.NegativeInfinity;
        int minK = 0, maxK = 0;
        for (int k = 0; k < 16; k++)
        {
            double proj = (t[k * 4] - mr) * vx + (t[k * 4 + 1] - mg) * vy + (t[k * 4 + 2] - mb) * vz;
            if (proj < minProj) { minProj = proj; minK = k; }
            if (proj > maxProj) { maxProj = proj; maxK = k; }
        }

        ushort bestC0 = To565(t[maxK * 4], t[maxK * 4 + 1], t[maxK * 4 + 2]);
        ushort bestC1 = To565(t[minK * 4], t[minK * 4 + 1], t[minK * 4 + 2]);
        if (bestC0 < bestC1) (bestC0, bestC1) = (bestC1, bestC0);
        long bestErr = EvaluateColour(t, bestC0, bestC1, out uint bestIdx);

        // Least-squares endpoint refinement (2 passes, accepted only when decoded error strictly improves)
        for (int pass = 0; pass < 2 && bestErr > 0; pass++)
        {
            int aa = 0, bb = 0, ab = 0;
            int sr0 = 0, sg0 = 0, sb0 = 0, sr1 = 0, sg1 = 0, sb1 = 0;
            for (int k = 0; k < 16; k++)
            {
                int idx = (int)((bestIdx >> (2 * k)) & 3);
                int w0 = idx == 0 ? 3 : idx == 1 ? 0 : idx == 2 ? 2 : 1;
                int w1 = 3 - w0;
                aa += w0 * w0; bb += w1 * w1; ab += w0 * w1;
                int r = t[k * 4], g = t[k * 4 + 1], bl = t[k * 4 + 2];
                sr0 += w0 * r; sg0 += w0 * g; sb0 += w0 * bl;
                sr1 += w1 * r; sg1 += w1 * g; sb1 += w1 * bl;
            }
            int det = aa * bb - ab * ab;
            if (det == 0) break;
            double inv = 3.0 / det;
            int e0r = Math.Clamp((int)Math.Round((bb * sr0 - ab * sr1) * inv), 0, 255);
            int e0g = Math.Clamp((int)Math.Round((bb * sg0 - ab * sg1) * inv), 0, 255);
            int e0b = Math.Clamp((int)Math.Round((bb * sb0 - ab * sb1) * inv), 0, 255);
            int e1r = Math.Clamp((int)Math.Round((aa * sr1 - ab * sr0) * inv), 0, 255);
            int e1g = Math.Clamp((int)Math.Round((aa * sg1 - ab * sg0) * inv), 0, 255);
            int e1b = Math.Clamp((int)Math.Round((aa * sb1 - ab * sb0) * inv), 0, 255);

            ushort nc0 = To565(e0r, e0g, e0b), nc1 = To565(e1r, e1g, e1b);
            if (nc0 < nc1) (nc0, nc1) = (nc1, nc0);
            if (nc0 == bestC0 && nc1 == bestC1) break;
            long nerr = EvaluateColour(t, nc0, nc1, out uint nidx);
            if (nerr < bestErr) { bestErr = nerr; bestC0 = nc0; bestC1 = nc1; bestIdx = nidx; }
            else break;
        }

        BinaryPrimitives.WriteUInt16LittleEndian(b, bestC0);
        BinaryPrimitives.WriteUInt16LittleEndian(b[2..], bestC1);
        BinaryPrimitives.WriteUInt32LittleEndian(b[4..], bestIdx);
    }

    static long EvaluateColour(ReadOnlySpan<byte> t, ushort c0, ushort c1, out uint idx)
    {
        Span<int> p = stackalloc int[12];
        Unpack565(c0, out p[0], out p[1], out p[2]);
        Unpack565(c1, out p[3], out p[4], out p[5]);
        for (int c = 0; c < 3; c++)
        {
            p[6 + c] = (2 * p[c] + p[3 + c]) / 3;
            p[9 + c] = (p[c] + 2 * p[3 + c]) / 3;
        }

        idx = 0;
        long total = 0;
        for (int k = 0; k < 16; k++)
        {
            int r = t[k * 4], g = t[k * 4 + 1], bl = t[k * 4 + 2];
            int best = 0, bestD = int.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                int dr = p[i * 3] - r, dg = p[i * 3 + 1] - g, db = p[i * 3 + 2] - bl;
                int dd = dr * dr + dg * dg + db * db;
                if (dd < bestD) { bestD = dd; best = i; if (dd == 0) break; }
            }
            idx |= (uint)best << (2 * k);
            total += bestD;
        }
        return total;
    }
}
