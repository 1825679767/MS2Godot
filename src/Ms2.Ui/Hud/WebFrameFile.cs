using System.IO.MemoryMappedFiles;

namespace Ms2.Ui.Hud;

/// <summary>
/// The shared frame file one page of the page renderer (engine/webhost) draws into: a 64-byte header (magic 'MS2W', the
/// published and consumed frame counters, the frame's width and height), then the pixels, RGBA, rows packed at the frame
/// width. The renderer writes a frame only when the last one was taken (consumed == published), then publishes it; this side
/// copies it out and marks it consumed. The file is made here, at its largest size, before the renderer opens it.
/// </summary>
public sealed class WebFrameFile : IDisposable
{
    public const uint Magic = 0x5732534d;
    public const int HeaderBytes = 64;
    const int PublishedAt = 4, ConsumedAt = 8, WidthAt = 12, HeightAt = 16;

    public string Path { get; }
    public int MaxWidth { get; }
    public int MaxHeight { get; }

    readonly MemoryMappedFile map;
    readonly MemoryMappedViewAccessor view;

    WebFrameFile(string path, int maxWidth, int maxHeight, MemoryMappedFile map, MemoryMappedViewAccessor view)
    {
        Path = path;
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;
        this.map = map;
        this.view = view;
    }

    /// <summary>A new frame file at <paramref name="path"/> (replaced if one is there) for pages up to the given size.</summary>
    public static WebFrameFile Create(string path, int maxWidth, int maxHeight)
    {
        long bytes = HeaderBytes + (long)maxWidth * maxHeight * 4;
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite))
            fs.SetLength(bytes);
        var map = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, bytes, MemoryMappedFileAccess.ReadWrite);
        var view = map.CreateViewAccessor(0, bytes, MemoryMappedFileAccess.ReadWrite);
        view.Write(0, Magic);
        return new WebFrameFile(path, maxWidth, maxHeight, map, view);
    }

    /// <summary>
    /// The newest frame, when one was published since the last call: its rows are copied to the top left of
    /// <paramref name="dst"/>, an RGBA image <paramref name="dstWidth"/> x <paramref name="dstHeight"/> (what does not fit is
    /// left out), and the frame is marked taken so the renderer can write the next one. False when nothing new came.
    /// </summary>
    public bool TryTake(byte[] dst, int dstWidth, int dstHeight, out int width, out int height)
    {
        width = height = 0;
        uint published = view.ReadUInt32(PublishedAt);
        Interlocked.MemoryBarrier();
        if (published == view.ReadUInt32(ConsumedAt)) return false;
        width = Math.Clamp(view.ReadInt32(WidthAt), 0, MaxWidth);
        height = Math.Clamp(view.ReadInt32(HeightAt), 0, MaxHeight);
        int rowBytes = Math.Min(width, dstWidth) * 4;
        int rows = Math.Min(height, dstHeight);
        for (int y = 0; y < rows && rowBytes > 0; y++)
            view.ReadArray(HeaderBytes + (long)y * width * 4, dst, y * dstWidth * 4, rowBytes);
        Interlocked.MemoryBarrier();
        view.Write(ConsumedAt, published);
        return true;
    }

    /// <summary>Whether a frame was published since the last one taken, and its size.</summary>
    public bool Peek(out int width, out int height)
    {
        width = height = 0;
        uint published = view.ReadUInt32(PublishedAt);
        Interlocked.MemoryBarrier();
        if (published == view.ReadUInt32(ConsumedAt)) return false;
        width = Math.Clamp(view.ReadInt32(WidthAt), 0, MaxWidth);
        height = Math.Clamp(view.ReadInt32(HeightAt), 0, MaxHeight);
        return true;
    }

    /// <summary>The frame <see cref="Peek"/> saw, copied packed (width * height * 4 bytes) into <paramref name="dst"/>, and
    /// marked taken; false when nothing new came or <paramref name="dst"/> is not that size.</summary>
    public bool Take(byte[] dst)
    {
        if (!Peek(out int width, out int height) || dst.Length != width * height * 4) return false;
        uint published = view.ReadUInt32(PublishedAt);
        view.ReadArray(HeaderBytes, dst, 0, dst.Length);
        Interlocked.MemoryBarrier();
        view.Write(ConsumedAt, published);
        return true;
    }

    /// <summary>The mapping closed and the file deleted.</summary>
    public void Dispose()
    {
        view.Dispose();
        map.Dispose();
        try { File.Delete(Path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
