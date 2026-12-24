namespace Ms2.Video;

/// <summary>The picture buffers of the movies that are read as they play, handed on from a film that ended to the next: a mouse
/// going over a bag of them starts and ends one after the other, all of one size. It holds what one film has in use.</summary>
internal static class FramePool
{
    const int Held = 10;                    // the decoder's three, a playback's queue of four, its shown one and the one being filled
    const int MaxLuma = 1 << 20;            // a bigger picture's are not worth holding
    static readonly List<YuvFrame> frames = new(Held);

    /// <summary>How many frames of this size it holds; for tests.</summary>
    internal static int Count(int width, int height)
    {
        int n = 0;
        lock (frames) foreach (var f in frames) if (f.Width == width && f.Height == height) n++;
        return n;
    }

    /// <summary>A zeroed frame of this size, one of the pool's or a new one.</summary>
    public static YuvFrame Take(int width, int height, int lumaStride, int lumaHeight, int chromaStride, int chromaHeight)
    {
        YuvFrame got = null;
        lock (frames)
            for (int i = frames.Count - 1; i >= 0 && got == null; i--)
            {
                var f = frames[i];
                if (f.Width != width || f.Height != height || f.LumaStride != lumaStride || f.LumaHeight != lumaHeight
                    || f.ChromaStride != chromaStride || f.ChromaHeight != chromaHeight) continue;
                got = f;
                frames.RemoveAt(i);
            }
        if (got == null) return new YuvFrame(width, height, lumaStride, lumaHeight, chromaStride, chromaHeight);
        Array.Clear(got.Y);                 // as a new one: a stream may begin on a picture that builds on none
        Array.Clear(got.Cb);
        Array.Clear(got.Cr);
        got.Time = 0;
        return got;
    }

    /// <summary>A frame nobody reads or writes any more; with the pool full the one held longest goes.</summary>
    public static void Return(YuvFrame frame)
    {
        if (frame == null || frame.Y.Length > MaxLuma) return;
        lock (frames)
        {
            if (frames.Count == Held) frames.RemoveAt(0);
            frames.Add(frame);
        }
    }
}
