using System.Runtime.InteropServices;

namespace Ms2.Audio;

/// <summary>
/// A looping event's sound as its stream's data: decoded into a kept buffer with the event's fade-in baked in place
/// (<see cref="EventFadeIn.BakeInPlace"/>: <see cref="EventFadeIn.Bytes"/>'s bytes and loop range, with neither the PCM
/// array nor the faded copy of it). The field's ambient loops are decoded again on every field load, and each was those
/// two arrays of its whole PCM (8 MB each for a long loop) on the large object heap, which the stock GC never compacts
/// (Satori's low latency mode only under the loading screen).
/// <see cref="Release"/> gives the buffer back once the engine has copied the bytes.
/// </summary>
public sealed class EventLoopPcm
{
    /// <summary>The kept buffers: a field's loops are decoded at once, and the longest are over 20 MB (AMB_AbandonedForest_01).</summary>
    static readonly KeptBuffers Buffers = new(3);

    byte[] buffer;
    public int Length, Rate, Channels, LoopBegin, LoopEnd;
    /// <summary>The sound's channels before the fade (<see cref="Player3DOutput.Channels(Pcm16)"/>).</summary>
    public StereoChannels Stereo;

    /// <summary>A long loop's frames, which it plays from as it goes (<see cref="Open"/>) in place of <see cref="Bytes"/>, with
    /// the fade-in's frames: its voice reads the stream above sample for sample (MpegStreamTests). Null when decoded.</summary>
    public MpegStream Stream;
    public int FadeFrames;

    /// <summary>The PCM size over which <see cref="Open"/> streams a loop (12 s of 44.1 kHz stereo).</summary>
    public const int StreamOverBytes = 2 << 20;

    /// <summary>The stream's 16-bit little-endian bytes, with the frame after the loop's end (<see cref="LoopTail"/>); empty
    /// once released.</summary>
    public ReadOnlySpan<byte> Bytes => buffer == null ? default : buffer.AsSpan(0, Length);

    /// <summary>The looping sound of <paramref name="mpeg"/> with a fade-in of <paramref name="fadeInMs"/>: the bytes and
    /// loop range of <see cref="EventFadeIn.Bytes"/> of <see cref="MpegDecoder.Decode(byte[])"/>'s PCM; null without a payload.</summary>
    public static EventLoopPcm Decode(byte[] mpeg, int fadeInMs)
    {
        if (mpeg == null) return null;
        var r = new EventLoopPcm();
        int frames;
        var run = MpegFrameRun.Open(mpeg);
        if (run != null)
        {
            (r.Rate, r.Channels) = (run.Rate, run.Channels);
            r.buffer = Buffers.Rent(checked((run.SampleCount + (EventFadeIn.Frames(fadeInMs, run.Rate) + 1) * run.Channels) * 2));
            try
            {
                run.DecodeInto(r.buffer);
                run.DecodeHead(int.MaxValue);
            }
            catch
            {
                r.Release();
                throw;
            }
            frames = run.Written / run.Channels;
        }
        else
        {
            // not a bank payload's frame run: the stream decoder's PCM, copied in
            var pcm = MpegDecoder.Decode(mpeg);
            (r.Rate, r.Channels) = (pcm.Rate, pcm.Channels);
            frames = pcm.Frames;
            r.buffer = Buffers.Rent(checked((frames + EventFadeIn.Frames(fadeInMs, pcm.Rate) + 1) * pcm.Channels * 2));
            MemoryMarshal.AsBytes(pcm.Samples.AsSpan(0, frames * pcm.Channels)).CopyTo(r.buffer);
        }
        r.Stereo = Player3DOutput.Channels(MemoryMarshal.Cast<byte, short>(r.buffer.AsSpan(0, frames * r.Channels * 2)), r.Channels);
        r.Length = EventFadeIn.BakeInPlace(r.buffer, frames, r.Channels, r.Rate, fadeInMs, true, out r.LoopBegin, out r.LoopEnd);
        return r;
    }

    /// <summary>
    /// A field's ambient loop: one whose PCM is over <see cref="StreamOverBytes"/> as its frames (<see cref="Stream"/>, its loop
    /// range and channels as <see cref="Decode"/> gives them, the channels from one decode pass with nothing kept), a shorter
    /// one (or one that is not a bank payload) decoded (<see cref="Decode"/>). Null without a payload.
    /// </summary>
    public static EventLoopPcm Open(byte[] mpeg, int fadeInMs)
    {
        var run = mpeg == null ? null : MpegFrameRun.Open(mpeg);
        if (run == null || (long)run.SampleCount * 2 <= StreamOverBytes || MpegStream.Open(mpeg) is not { } s) return Decode(mpeg, fadeInMs);
        int n = EventFadeIn.Frames(fadeInMs, s.Rate);
        return new EventLoopPcm { Stream = s, Rate = s.Rate, Channels = s.Channels, FadeFrames = n, LoopBegin = n, LoopEnd = n + s.Frames, Stereo = s.Stereo() };
    }

    /// <summary>Gives the buffer back for the next decode; <see cref="Bytes"/> is empty after. Safe to call again and from
    /// two threads at once: the buffer goes back once.</summary>
    public void Release()
    {
        var b = Interlocked.Exchange(ref buffer, null);
        Length = 0;
        if (b != null) Buffers.Return(b);
    }
}
