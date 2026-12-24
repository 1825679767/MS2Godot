namespace Ms2.Video;

/// <summary>
/// Plays a <see cref="UsmVideo"/> against a clock: a worker thread decodes a few frames ahead into its own buffers and
/// <see cref="Update"/> hands out the frame due at the given time. Large movies (1080p) decode in about a frame's time,
/// so the work stays off the caller's thread.
/// </summary>
public sealed class VideoPlayback : IDisposable
{
    readonly UsmVideo video;
    readonly Queue<YuvFrame> ready = new(), free = new();
    readonly object gate = new();
    readonly Thread worker;
    readonly int depth;
    readonly bool owns;
    volatile bool stop;
    bool decoderDone, closed;
    YuvFrame shown;

    /// <summary>Restart at the end instead of stopping (the client's VideoPlayer.setLoop(true)).</summary>
    public bool Loop { get; }
    /// <summary>The last frame was shown and no more will come (never true while looping).</summary>
    public bool Finished { get; private set; }
    /// <summary>Times the movie started over.</summary>
    public int Loops { get; private set; }
    public UsmVideo Video => video;

    /// <param name="owns">nobody else reads the movie: it is closed when the decoding ends, on the worker</param>
    public VideoPlayback(UsmVideo video, bool loop, int depth = 4, bool owns = false)
    {
        this.owns = owns;
        this.video = video ?? throw new ArgumentNullException(nameof(video));
        Loop = loop;
        this.depth = Math.Max(2, depth);
        worker = new Thread(Run) { IsBackground = true, Name = "usm decode" };
        worker.Start();
    }

    void Run()
    {
        double offset = 0, step = video.FrameRate > 0 ? 1 / video.FrameRate : 1 / 30.0;
        YuvFrame slot = null;                   // the frame being filled: neither in the queue nor free
        try
        {
            while (!stop)
            {
                lock (gate)
                {
                    while (!stop && ready.Count >= depth) Monitor.Wait(gate);
                    if (stop) return;
                    slot = free.Count > 0 ? free.Dequeue() : null;
                }
                var f = video.Next();
                if (f == null)
                {
                    if (!Loop || video.Decoder.FramesDecoded == 0) break;
                    offset += video.Decoder.FramesDecoded * step;
                    video.Rewind();
                    lock (gate) { if (slot != null) free.Enqueue(slot); slot = null; Loops++; }
                    continue;
                }
                if (slot == null || slot.Y.Length != f.Y.Length || slot.Cb.Length != f.Cb.Length)
                    slot = owns ? FramePool.Take(f.Width, f.Height, f.LumaStride, f.LumaHeight, f.ChromaStride, f.ChromaHeight)
                        : new YuvFrame(f.Width, f.Height, f.LumaStride, f.LumaHeight, f.ChromaStride, f.ChromaHeight);
                Buffer.BlockCopy(f.Y, 0, slot.Y, 0, f.Y.Length);
                Buffer.BlockCopy(f.Cb, 0, slot.Cb, 0, f.Cb.Length);
                Buffer.BlockCopy(f.Cr, 0, slot.Cr, 0, f.Cr.Length);
                slot.Time = offset + (video.Decoder.FramesDecoded - 1) * step;
                lock (gate) { ready.Enqueue(slot); slot = null; Monitor.PulseAll(gate); }
            }
        }
        catch (Exception)
        {
            // a corrupt stream ends the movie, whatever the decode throws on it: on this thread it would end the program
        }
        finally
        {
            if (owns)
            {
                video.Dispose();
                lock (gate)
                {
                    if (slot != null) free.Enqueue(slot);       // the film ended, or broke, with this one still to fill
                    closed = true;
                    if (stop) GiveBack();
                }
            }
        }
        lock (gate) { decoderDone = true; Monitor.PulseAll(gate); }
    }

    /// <summary>The frames go back to the pool, once nobody shows them and the worker is out of its loop.</summary>
    void GiveBack()
    {
        while (ready.Count > 0) FramePool.Return(ready.Dequeue());
        while (free.Count > 0) FramePool.Return(free.Dequeue());
        FramePool.Return(shown);
        shown = null;
    }

    /// <summary>
    /// The frame to show at <paramref name="seconds"/> since the start, or null if the shown one is still current.
    /// A returned frame stays valid until the next call.
    /// </summary>
    public YuvFrame Update(double seconds)
    {
        lock (gate)
        {
            YuvFrame next = null;
            while (ready.Count > 0 && (ready.Peek().Time <= seconds || shown == null && next == null))
            {
                if (next != null) free.Enqueue(next);
                next = ready.Dequeue();
            }
            if (next != null)
            {
                if (shown != null) free.Enqueue(shown);
                shown = next;
                drained = ready.Count == 0;
                Monitor.PulseAll(gate);
            }
            else if (decoderDone && ready.Count == 0) Finished = true;
            return next;
        }
    }

    bool drained;       // the last new frame was the last one decoded by then

    /// <summary>How far a loop's picture may fall behind its clock, in seconds.</summary>
    public const double MaxLag = 0.5;

    /// <summary>
    /// The time a loop's clock goes on from: <paramref name="seconds"/>, or the shown frame's own time when the decoder has fallen
    /// more than <see cref="MaxLag"/> behind. The queue holds a few frames only, so at a low frame rate (the window in the
    /// background) a loop loses ground with every call, and would then run through all it missed at the decoder's speed.
    /// </summary>
    public double Settle(double seconds)
    {
        lock (gate) return Loop && shown != null && drained && seconds - shown.Time > MaxLag ? shown.Time : seconds;
    }

    /// <summary>Waits (up to <paramref name="timeoutMs"/>) until the first frame is decoded; for tools and tests.</summary>
    public bool WaitFirstFrame(int timeoutMs)
    {
        lock (gate)
        {
            var end = Environment.TickCount64 + timeoutMs;
            while (ready.Count == 0 && shown == null && !decoderDone)
            {
                long left = end - Environment.TickCount64;
                if (left <= 0 || !Monitor.Wait(gate, (int)left)) break;
            }
            return ready.Count > 0 || shown != null;
        }
    }

    /// <summary>Ends the decoding without waiting for it: the worker leaves after the frame it is on. For a movie nobody else reads.
    /// The frame <see cref="Update"/> gave last is not the caller's any more.</summary>
    public void End()
    {
        lock (gate)
        {
            stop = true;
            if (closed) GiveBack();
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Ends the decoding and waits for the worker, so the movie can be read by another.</summary>
    public void Dispose()
    {
        End();
        worker.Join(2000);
    }
}
