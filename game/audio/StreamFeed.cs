using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// One player's sound read from its compressed frames as it plays (<see cref="MpegStream"/>), in place of a stream of its
/// whole decoded PCM: the player plays an <see cref="AudioStreamGenerator"/> at the sound's rate, and <see cref="StreamFeeder"/>'s
/// thread keeps that playback's buffer filled from a <see cref="MpegStreamCursor"/>. Each sample is the 16-bit value / 32767.0,
/// as the engine reads 16-bit stream data, so the voice hears the samples the decoded stream held, with its loop and fade-in
/// (MpegStreamTests). <see cref="Start"/> fills the start before the mix can read it (under the audio server's lock) and then
/// primes the resampler on it, so a start plays its first sample at once as a stream's does: the generator's own start primes
/// the resampler before its playback is active, which reads nothing and would put 128 frames of silence (2.9 ms at 44.1 kHz)
/// before the sound, and a mix rate other than the sound's would then resample it on another phase than the stream's. The
/// position is the start's plus the frames the mix has taken.
/// A sound played once that has been heard to its end runs the owner's drain call on the main thread, where a stream's
/// player would have finished; until its owner stops it the buffer gets silence.
/// </summary>
public sealed class StreamFeed
{
    /// <summary>The buffer the mix reads from, in seconds of sound: a feeder held up (a collection, a busy machine) has this
    /// long before the voice runs dry. The feeder tops it up every <see cref="StreamFeeder.PeriodMs"/>.</summary>
    public const float BufferSeconds = 0.5f;
    /// <summary>The frames decoded and pushed at a time.</summary>
    const int Chunk = 1024;
    /// <summary>The frames filled at the start, before the feeder's first pass.</summary>
    const int Prefill = 4 * Chunk;

    static readonly Dictionary<int, AudioStreamGenerator> generators = new();

    readonly object gate = new();
    readonly Action<int> drained;
    MpegStreamCursor cursor;
    AudioStreamGeneratorPlayback playback;
    /// <summary>Counts the starts and stops: a decode made for an older start is dropped.</summary>
    int generation;
    int capacity;
    long startFrame, pushed, realPushed;
    bool ended, drainPosted;
    // the feeder's own (one feeder thread): the chunk it decodes into, outside the lock
    readonly Vector2[] chunk = new Vector2[Chunk];
    // the main thread's own: a start's prefill, decoded into it and copied by the push (one array for every start)
    static readonly Vector2[] first = new Vector2[Prefill];

    /// <param name="drained">Run on the main thread when a sound played once has been heard to its end, with the
    /// <see cref="Generation"/> of that start (a start or stop since makes it stale).</param>
    public StreamFeed(Action<int> drained) => this.drained = drained;

    /// <summary>The sound playing (null when stopped).</summary>
    public MpegStream Source { get; private set; }
    public bool Active => playback != null;
    public bool Loops { get; private set; }
    /// <summary>Counts the starts and stops (main thread).</summary>
    public int Generation => generation;

    /// <summary>The stream a player plays for a sound at <paramref name="rate"/>: one generator per rate, shared (each play
    /// makes its own playback and buffer).</summary>
    public static AudioStreamGenerator Generator(int rate)
    {
        if (!generators.TryGetValue(rate, out var g) || !GodotObject.IsInstanceValid(g))
            generators[rate] = g = new AudioStreamGenerator { MixRateMode = AudioStreamGenerator.AudioStreamGeneratorMixRate.Custom, MixRate = rate, BufferLength = BufferSeconds };
        return g;
    }

    /// <summary>
    /// Plays <paramref name="source"/> from <paramref name="from"/> (the cursor's frames: for a
    /// loop with a fade-in, its baked stream's). <paramref name="play"/> starts the player (its Play); the start's frames are
    /// in the new playback's buffer before the mix runs again. Main thread: the cursor and the prefill's decode (a few MPEG
    /// frames, about 0.5 ms) run here so the start is heard at once.
    /// </summary>
    public void Start(Action play, Func<AudioStreamPlayback> getPlayback, MpegStream source, int fadeFrames, bool loops, long from)
    {
        var c = new MpegStreamCursor(source, fadeFrames, loops);
        c.Seek(from);
        long begin = c.Position;
        int n = c.Read(MemoryMarshal.Cast<Vector2, float>(first.AsSpan()), Prefill);
        lock (gate)
        {
            generation++;
            AudioServer.Lock();
            try
            {
                play();
                playback = getPlayback() as AudioStreamGeneratorPlayback;
                if (playback == null) { cursor = null; Source = null; return; }
                capacity = playback.GetFramesAvailable();
                int take = Math.Min(n, capacity);
                if (take > 0) playback.PushBuffer(first.AsSpan(0, take));
                // the resampler's history and first block from the frames just pushed, as AudioStreamPlaybackWAV::start
                // fills it (active first, then begin_resample); the generator's start ran it on an inactive playback
                playback.BeginResample();
                // a prefill longer than the buffer (a buffer under Prefill frames): the cursor goes back to the frames not pushed
                if (take < n) c.Seek(begin + take);
                cursor = c;
                Source = source;
                Loops = loops;
                startFrame = begin;
                pushed = realPushed = take;
                ended = c.Ended && take == n;
                drainPosted = false;
            }
            finally { AudioServer.Unlock(); }
        }
        StreamFeeder.Add(this);
    }

    /// <summary>Stops feeding (the owner stops the player). Main thread.</summary>
    public void Stop()
    {
        lock (gate)
        {
            generation++;
            if (playback != null) StreamFeeder.StoppedSkips += playback.GetSkips();
            playback = null;
            cursor = null;
            Source = null;
        }
        StreamFeeder.Remove(this);
    }

    /// <summary>The frame the voice is at, in the cursor's frames (a loop's inside its range); the start's frame when
    /// stopped. Main thread.</summary>
    public long PositionFrames
    {
        get
        {
            lock (gate)
            {
                if (playback == null || cursor == null) return startFrame;
                long consumed = Math.Clamp(pushed - (capacity - playback.GetFramesAvailable()), 0, realPushed);
                long t = startFrame + consumed;
                if (cursor.Loops && t >= cursor.LoopEnd) t = cursor.LoopBegin + (t - cursor.LoopBegin) % cursor.Source.Frames;
                return t;
            }
        }
    }

    public double Position => Source is { } s ? (double)PositionFrames / s.Rate : 0;

    /// <summary>The mix's skips on this voice's playback (frames it found no data for): 0 unless the feeder fell behind.</summary>
    public long Skips
    {
        get { lock (gate) return playback?.GetSkips() ?? 0; }
    }

    /// <summary>The feeder's pass: tops the buffer up. The decode runs outside the lock, the pushes under it, and a push for
    /// a start the main thread has since replaced or stopped is dropped. Feeder thread, under EngineCalls.Gate.</summary>
    internal void Pump()
    {
        for (int step = 0; step < 16; step++)
        {
            int gen, free;
            MpegStreamCursor c;
            bool done;
            lock (gate)
            {
                if (playback == null) return;
                gen = generation;
                c = cursor;
                done = ended;
                free = playback.GetFramesAvailable();
                if (done && !drainPosted && pushed - (capacity - free) >= realPushed)
                {
                    drainPosted = true;
                    var g = gen;
                    Callable.From(() => drained(g)).CallDeferred();
                }
            }
            if (free < Chunk) return;
            int n = 0;
            var floats = MemoryMarshal.Cast<Vector2, float>(chunk.AsSpan());
            if (!done)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try { n = c.Read(floats, Chunk); }
                catch (Exception e)
                {
                    // a sound that does not decode ends there, as one played to its end
                    GD.PushWarning($"streamed sound ended early: {e.Message}");
                }
                StreamFeeder.DecodeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                StreamFeeder.DecodedSeconds += (double)n / c.Source.Rate;
            }
            if (n < Chunk) floats[(n * 2)..].Clear();
            lock (gate)
            {
                if (generation != gen || playback == null) return;
                playback.PushBuffer(chunk);
                pushed += Chunk;
                realPushed += n;
                if (n < Chunk) ended = true;
            }
        }
    }
}

/// <summary>
/// The thread that keeps the streamed voices' buffers filled (<see cref="StreamFeed"/>): every <see cref="PeriodMs"/>, or at
/// once after a start, each voice playing gets its buffer topped up. Its engine calls (the playbacks' frame counts and
/// pushes, the deferred drain call) run under <see cref="EngineCalls.Gate"/> while the quit has not closed it, and a voice is
/// taken off before its player leaves the tree, so none reaches the engine's teardown.
/// </summary>
public static class StreamFeeder
{
    public const int PeriodMs = 20;

    static readonly List<StreamFeed> feeds = new();
    static readonly AutoResetEvent wake = new(false);
    static StreamFeed[] pass = new StreamFeed[8];
    static Thread thread;

    internal static void Add(StreamFeed f)
    {
        lock (feeds)
        {
            if (!feeds.Contains(f)) feeds.Add(f);
            if (thread == null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "stream feeder" };
                thread.Start();
            }
        }
        wake.Set();
    }

    internal static void Remove(StreamFeed f)
    {
        lock (feeds) feeds.Remove(f);
    }

    /// <summary>The feeder's decode time and the sound it decoded (feeder thread), and the skips of the voices stopped
    /// (main thread): the census's audio line.</summary>
    internal static long DecodeTicks;
    internal static double DecodedSeconds;
    internal static long StoppedSkips;
    /// <summary>The feeder's longest wait for <see cref="EngineCalls.Gate"/> with voices to fill (feeder thread).</summary>
    internal static long GateWaitMaxTicks;

    /// <summary>The streamed voices' cost over <paramref name="wallSeconds"/>: voices playing, the feeder's decode ms per
    /// second of sound and per second of wall time, and the frames the mix found no data for (0 unless it fell behind).
    /// Main thread.</summary>
    public static string Line(double wallSeconds)
    {
        StreamFeed[] now;
        lock (feeds) now = feeds.ToArray();
        long skips = StoppedSkips;
        foreach (var f in now) skips += f.Skips;
        double ms = DecodeTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency, sec = DecodedSeconds;
        return $"streamed voices {now.Length} decoded_s {sec:F1} decode_ms {ms:F1} ms_per_sound_s {(sec > 0 ? ms / sec : 0):F2} ms_per_wall_s {(wallSeconds > 0 ? ms / wallSeconds : 0):F2} skips {skips} gate_wait_max_ms {GateWaitMaxTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1}";
    }

    /// <summary>The voices playing (the probe's count).</summary>
    public static int Count
    {
        get { lock (feeds) return feeds.Count; }
    }

    static void Run()
    {
        while (true)
        {
            wake.WaitOne(PeriodMs);
            int n;
            lock (feeds)
            {
                n = feeds.Count;
                if (pass.Length < n) pass = new StreamFeed[n * 2];
                feeds.CopyTo(pass);
            }
            // the gate is also held by workers that build engine objects (an off-thread image decode, a bake's arrays):
            // the longest wait with voices to fill is measured against the voices' buffer (BufferSeconds)
            long asked = System.Diagnostics.Stopwatch.GetTimestamp();
            lock (EngineCalls.Gate)
            {
                long waited = System.Diagnostics.Stopwatch.GetTimestamp() - asked;
                if (n > 0 && waited > GateWaitMaxTicks) GateWaitMaxTicks = waited;
                if (EngineCalls.Closed) return;
                for (int i = 0; i < n; i++)
                {
                    // one voice's failure takes that voice off: thrown out of this thread it would end the program
                    try { pass[i].Pump(); }
                    catch (Exception e)
                    {
                        Remove(pass[i]);
                        GD.PushWarning($"streamed voice stopped: {e.Message}");
                    }
                }
            }
            Array.Clear(pass, 0, n);
        }
    }
}
