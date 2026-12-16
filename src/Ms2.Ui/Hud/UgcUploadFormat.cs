using System.Buffers.Binary;
using System.IO.Compression;

namespace Ms2.Ui.Hud;

/// <summary>
/// Pure format helpers for UGC uploads (CUgcImageConverter &amp; CUgcCompress, src/ms2/client/ms2/ugcmanager_1.cpp):
/// <list type="bullet">
/// <item>Banner/blueprint fit size (ConvertBanner @0x14186ac50, ugcmanager_1.cpp:575-605): fits inside 384x240 preserving aspect ratio.</item>
/// <item>Mip level count (GetMipLevels @0x14186b760, ugcmanager_1.cpp:740-758).</item>
/// <item>Standard 128-byte DDS header for DXT5/DXT1 texture uploads (ConvertTexture @0x14186a5b0, ugcmanager_1.cpp:447).</item>
/// <item>RFC 1950 zlib stream compression for .m2u packages (CUgcCompress::DoCompress @0x141869e90, ugcmanager_1.cpp:284).</item>
/// </list>
/// </summary>
public static class UgcUploadFormat
{
    public const int ItemTextureSize = 512;
    public const int IconSize = 48;
    public const int BannerMaxWidth = 384;
    public const int BannerMaxHeight = 240;
    public const int MaxUploadBytes = 0x100000;
    /// <summary>Maximum source image file length accepted for upload conversion (128 MiB: covers a 4096x4096 RGBA8 DDS with mipmaps).</summary>
    public const long MaxSourceImageBytes = 128L << 20;

    /// <summary>CUgcImageConverter::ConvertBanner (@0x14186ac50, ugcmanager_1.cpp:588-600): scales proportionally to fit inside
    /// <paramref name="maxW"/> x <paramref name="maxH"/> when either side exceeds the limit, clamping to the max.</summary>
    public static (int Width, int Height) FitBanner(int width, int height, int maxW = BannerMaxWidth, int maxH = BannerMaxHeight)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        int w = width, h = height;
        if (w > maxW || h > maxH)
        {
            double scale = Math.Min((double)maxW / w, (double)maxH / h);
            w = Math.Max(1, (int)(w * scale));
            h = Math.Max(1, (int)(h * scale));
        }
        if (w > maxW) w = maxW;
        if (h > maxH) h = maxH;
        return (w, h);
    }

    /// <summary>CUgcImageConverter::GetMipLevels (@0x14186b760, ugcmanager_1.cpp:740-758): max(floor(log2(w))+1, floor(log2(h))+1).</summary>
    public static int GetMipLevels(int width, int height)
    {
        int x = width, y = height, lx = 0, ly = 0;
        while (x > 0) { lx++; x /= 2; }
        while (y > 0) { ly++; y /= 2; }
        return Math.Max(lx, ly);
    }

    /// <summary>Builds a standard DDS file (4-byte magic + 124-byte DDS_HEADER + compressed mip surface bytes) for DXT5 or DXT1
    /// (ConvertTexture @0x14186a5b0, ugcmanager_1.cpp:447-478).</summary>
    public static byte[] BuildDds(int width, int height, int mipCount, bool dxt5, ReadOnlySpan<byte> surfaceData)
    {
        int blockSize = dxt5 ? 16 : 8;
        int blocksW = Math.Max(1, (width + 3) / 4);
        int blocksH = Math.Max(1, (height + 3) / 4);
        uint linearSize = (uint)(blocksW * blocksH * blockSize);
        uint flags = 0x00001007u | 0x00080000u;   // CAPS | HEIGHT | WIDTH | PIXELFORMAT | LINEARSIZE
        if (mipCount > 1) flags |= 0x00020000u;   // MIPMAPCOUNT
        uint caps = 0x00001000u;                  // TEXTURE
        if (mipCount > 1) caps |= 0x00400008u;    // COMPLEX | MIPMAP

        var buf = new byte[128 + surfaceData.Length];
        buf[0] = (byte)'D'; buf[1] = (byte)'D'; buf[2] = (byte)'S'; buf[3] = (byte)' ';
        var h = buf.AsSpan(4, 124);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0..4], 124u);           // dwSize
        BinaryPrimitives.WriteUInt32LittleEndian(h[4..8], flags);          // dwFlags
        BinaryPrimitives.WriteUInt32LittleEndian(h[8..12], (uint)height);  // dwHeight
        BinaryPrimitives.WriteUInt32LittleEndian(h[12..16], (uint)width);  // dwWidth
        BinaryPrimitives.WriteUInt32LittleEndian(h[16..20], linearSize);   // dwPitchOrLinearSize
        BinaryPrimitives.WriteUInt32LittleEndian(h[24..28], (uint)Math.Max(1, mipCount));   // dwMipMapCount
        // DDS_PIXELFORMAT at offset 72 inside DDS_HEADER (file offset 76)
        BinaryPrimitives.WriteUInt32LittleEndian(h[72..76], 32u);          // ddspf.dwSize
        BinaryPrimitives.WriteUInt32LittleEndian(h[76..80], 0x4u);         // DDPF_FOURCC
        h[80] = (byte)'D'; h[81] = (byte)'X'; h[82] = (byte)'T'; h[83] = dxt5 ? (byte)'5' : (byte)'1';
        BinaryPrimitives.WriteUInt32LittleEndian(h[104..108], caps);       // dwCaps
        surfaceData.CopyTo(buf.AsSpan(128));
        return buf;
    }

    /// <summary>
    /// Encodes RGBA8 top-level pixels into a full-mipmap DXT5 DDS file
    /// (CUgcImageConverter::ConvertTexture @0x14186a5b0, ugcmanager_1.cpp:448-479;
    /// CUgcImageConverter::Convert @0x14186b430, :716-718). Returns 0 on success, 0x40 when width or height is
    /// not a multiple of 4 (matching D3D9 CreateTexture failure), or 0x49 on invalid/short input.
    /// </summary>
    public static int EncodeDxt5Dds(ReadOnlySpan<byte> rgba, int width, int height, out byte[] dds)
    {
        dds = null;
        if (width <= 0 || height <= 0 || rgba.Length < (long)width * height * 4) return 0x49;
        if ((width & 3) != 0 || (height & 3) != 0) return 0x40;
        int mipCount = GetMipLevels(width, height);
        var surface = Ms2.Formats.Pixels.Dxt5Encoder.EncodeMipChain(rgba[..(width * height * 4)], width, height, mipmaps: mipCount > 1);
        dds = BuildDds(width, height, mipCount, dxt5: true, surface);
        return 0;
    }

    /// <summary>
    /// Writes staged upload bytes to <paramref name="dstPath"/> under <paramref name="writeGate"/> only if
    /// <paramref name="cancelled"/> is false, preventing a cancelled background worker from overwriting or racing
    /// with a newer upload's shared staging file (e.g. upload.m2u / upload_i.png). Returns 0 on write, 0xd when
    /// cancelled, or <paramref name="failCode"/> on I/O error.
    /// </summary>
    public static int WriteStagedBytes(object writeGate, Func<bool> cancelled, ReadOnlySpan<byte> data, string dstPath, int failCode)
    {
        lock (writeGate)
        {
            if (cancelled()) return 0xd;
            try
            {
                if (File.Exists(dstPath)) File.Delete(dstPath);
                Directory.CreateDirectory(Path.GetDirectoryName(dstPath)!);
                using var fs = File.Create(dstPath);
                fs.Write(data);
                return 0;
            }
            catch (Exception) { return failCode; }
        }
    }

    /// <summary>
    /// Validates a source image's header via a stream (<see cref="UgcImageInfo.Decodable(Stream, int)"/>) before
    /// reading the full file bytes, so non-image or oversized-dimension files are rejected without allocating the
    /// entire file in memory.
    /// </summary>
    public static bool ReadValidatedImage(string path, int maxSide, out byte[] bytes, out UgcImageInfo.Kind kind)
    {
        bytes = null; kind = UgcImageInfo.Kind.None;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            using var s = File.OpenRead(path);
            kind = UgcImageInfo.Decodable(s, maxSide);
            if (kind == UgcImageInfo.Kind.None) return false;
            if (s.Length <= 0 || s.Length > MaxSourceImageBytes) return false;
            s.Position = 0;
            bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            if (kind == UgcImageInfo.Kind.Dds) bytes = Ms2.Formats.Pixels.DdsPixels.ForGodotReader(bytes);
            return true;
        }
        catch (Exception) { bytes = null; kind = UgcImageInfo.Kind.None; return false; }
    }

    /// <summary>CUgcCompress::DoCompress (@0x141869e90, ugcmanager_1.cpp:284-330): standard RFC 1950 zlib deflate stream.</summary>
    public static byte[] CompressZlib(ReadOnlySpan<byte> raw)
    {
        using var ms = new MemoryStream();
        using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            zs.Write(raw);
        return ms.ToArray();
    }

    /// <summary>RFC 1950 zlib header check (matches server WebController.IsZlib).</summary>
    public static bool IsZlib(ReadOnlySpan<byte> file) =>
        file.Length >= 2 && (file[0] & 0x0F) == 8 && (file[0] >> 4) <= 7 && (file[1] & 0x20) == 0 && ((file[0] << 8) | file[1]) % 31 == 0;
}
