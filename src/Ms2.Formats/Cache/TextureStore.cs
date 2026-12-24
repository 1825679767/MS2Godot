using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using K4os.Compression.LZ4;

namespace Ms2.Formats.Cache;

/// <summary>
/// Textures converted for a device that cannot show the client's block-compressed ones, one file each, made once per
/// install. A file is named by the hash of the texture file's own bytes, so it can never be another version's and equal
/// files in several archives share one. The folder stays under a size limit, checked at the start and as files are
/// written: past it the files least recently used go first (a file used again gets a new time once a day). A file that is missing or damaged reads as null and is converted again.
/// </summary>
public sealed class TextureStore
{
    /// <summary>What a converted texture's bytes are.</summary>
    public enum Layout : byte
    {
        /// <summary>ETC2, 8 bytes per 4x4 block, no alpha.</summary>
        Etc2Rgb8 = 1,
        /// <summary>ETC2 with EAC alpha, 16 bytes per 4x4 block.</summary>
        Etc2Rgba8 = 2,
    }

    /// <summary>A converted texture: every mip level's blocks, largest first, down to 1x1 when <paramref name="Mipmaps"/>.</summary>
    public readonly record struct Texture(int Width, int Height, bool Mipmaps, Layout Layout, byte[] Bytes);

    /// <summary>Part of every key: a change of the encoder or of the file's layout makes every file another one.</summary>
    const string Version = "etc2-2";

    const string Extension = ".tex";
    const int Head = 1 + 1 + 4 + 4 + 4;

    readonly string dir;
    readonly long limit;
    readonly object trimming = new();
    /// <summary>The bytes the folder holds, as far as is known: what the last <see cref="Trim"/> left and what was written since.</summary>
    long held;

    public TextureStore(string dir, long limit)
    {
        this.dir = dir;
        this.limit = limit;
    }

    /// <summary>The key of a texture file's bytes.</summary>
    public static string KeyOf(ReadOnlySpan<byte> file)
    {
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(file, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>The file of a key: 256 folders, so none holds many thousands of files.</summary>
    public string PathOf(string key) => Path.Combine(dir, key[..2], key + Extension);

    /// <summary>The bytes a texture of this size has.</summary>
    public static long LengthOf(int width, int height, bool mipmaps, Layout layout)
    {
        int block = layout == Layout.Etc2Rgb8 ? 8 : 16;
        long n = 0;
        while (true)
        {
            n += (long)((width + 3) / 4) * ((height + 3) / 4) * block;
            if (!mipmaps || width <= 1 && height <= 1) return n;
            width = Math.Max(1, width >> 1);
            height = Math.Max(1, height >> 1);
        }
    }

    /// <summary>The converted texture of <paramref name="key"/>, or null when there is no whole one.</summary>
    public Texture? Read(string key)
    {
        var path = PathOf(key);
        if (!File.Exists(path)) return null;
        if (CacheFile.Read(path, Version + key) is not { } body || Unpack(body) is not { } t) return null;
        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // the time only orders Trim
        return t;
    }

    /// <summary>Writes the converted texture of <paramref name="key"/> (any thread) and trims the folder when that takes it past
    /// its limit; throws as a file write does.</summary>
    public void Write(string key, in Texture t)
    {
        if (t.Bytes.Length != LengthOf(t.Width, t.Height, t.Mipmaps, t.Layout))
            throw new ArgumentException($"{t.Width}x{t.Height} {t.Layout} of {t.Bytes.Length} bytes");
        var buf = ArrayPool<byte>.Shared.Rent(Head + LZ4Codec.MaximumOutputSize(t.Bytes.Length));
        try
        {
            buf[0] = (byte)t.Layout;
            buf[1] = t.Mipmaps ? (byte)1 : (byte)0;
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(2), t.Width);
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(6), t.Height);
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(10), t.Bytes.Length);
            // the fast level: the write runs beside a map's load
            int n = LZ4Codec.Encode(t.Bytes, buf.AsSpan(Head), LZ4Level.L00_FAST);
            if (n < 0) throw new InvalidOperationException("LZ4 encode failed");
            CacheFile.Write(PathOf(key), Version + key, buf.AsSpan(0, Head + n));
            Interlocked.Add(ref held, Head + n);
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
        // looked at again after each trim: other threads wrote meanwhile and left it to this one
        while (Interlocked.Read(ref held) > limit && Monitor.TryEnter(trimming))
        {
            try { Trim(); }
            finally { Monitor.Exit(trimming); }
        }
    }

    static Texture? Unpack(ReadOnlySpan<byte> body)
    {
        if (body.Length < Head || (Layout)body[0] is not (Layout.Etc2Rgb8 or Layout.Etc2Rgba8) || body[1] > 1) return null;
        int w = BinaryPrimitives.ReadInt32LittleEndian(body[2..]), h = BinaryPrimitives.ReadInt32LittleEndian(body[6..]);
        int len = BinaryPrimitives.ReadInt32LittleEndian(body[10..]);
        if (w < 1 || h < 1 || w > ImageBlob.MaxSide || h > ImageBlob.MaxSide || len != LengthOf(w, h, body[1] == 1, (Layout)body[0])) return null;
        var bytes = new byte[len];
        return LZ4Codec.Decode(body[Head..], bytes) == len ? new Texture(w, h, body[1] == 1, (Layout)body[0], bytes) : null;
    }

    /// <summary>
    /// Removes the unfinished files of processes that are gone (or older than <see cref="CacheStore.TmpMaxAge"/>) and, when the folder is over its limit, the files least
    /// recently used until it is at nine tenths of it; the bytes removed.
    /// </summary>
    public long Trim()
    {
        lock (trimming)
        {
            Interlocked.Exchange(ref held, 0);
            long removed = Trim(out long left);
            // files that cannot be removed do not make every later write look through the folder again
            Interlocked.Add(ref held, left <= limit ? left : limit / 10 * 9);
            return removed;
        }
    }

    static readonly EnumerationOptions all = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };

    long Trim(out long total)
    {
        total = 0;
        if (!Directory.Exists(dir)) return 0;
        var files = new List<FileInfo>();
        long removed = 0;
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", all))
        {
            int tmp = f.Name.IndexOf(CacheFile.TmpMark, StringComparison.Ordinal);
            if (tmp >= 0)
            {
                if (CacheFile.TmpPid(f.Name.AsSpan(tmp + CacheFile.TmpMark.Length), out int pid) && CacheStore.Leftover(f.FullName, pid)) removed += Delete(f);
            }
            else if (f.Extension == Extension && SizeOf(f) is var n and > 0) { files.Add(f); total += n; }
        }
        if (total <= limit) return removed;
        files.Sort((a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
        foreach (var f in files)
        {
            if (total <= limit / 10 * 9) break;
            long gone = Delete(f);
            total -= gone;
            removed += gone;
        }
        return removed;
    }

    /// <summary>The file's length, 0 when it is gone by now (another copy of the game trims the same folder).</summary>
    static long SizeOf(FileInfo f)
    {
        try { return f.Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    static long Delete(FileInfo f)
    {
        try { long n = f.Length; f.Delete(); return n; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }
}
