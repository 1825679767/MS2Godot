namespace Ms2.Audio;

/// <summary>
/// The frame after a loop's end, for Godot's WAV mixer. AudioStreamPlaybackWAV::_mix_internal (audio_stream_wav.cpp) plays a
/// forward loop up to and including frame loop_end and goes on at loop_begin + 1: the frame at loop_end stands for the
/// loop's first one. A loop over the whole sound has nothing there, so each pass played whatever 2 or 4 bytes follow the
/// data in memory, and ended the app where the data ends at the end of its memory block. With a copy of the loop's first
/// frame at its end, what is heard is the loop [begin, end) itself, and no read leaves the data. An event's loop is made with
/// that frame (<see cref="EventFadeIn"/>); PCM that comes without it is copied with it (<see cref="Write"/>).
/// </summary>
public static class LoopTail
{
    /// <summary>The bytes <see cref="Write"/> needs for <paramref name="length"/> bytes of PCM looping up to frame <paramref name="end"/>.</summary>
    public static int Size(int length, int frameBytes, int end) => Math.Max(length, checked((end + 1) * frameBytes));

    /// <summary>Whether <paramref name="pcm"/> has the frame already: its frame <paramref name="end"/> is there and is frame
    /// <paramref name="begin"/>.</summary>
    public static bool Has(ReadOnlySpan<byte> pcm, int frameBytes, int begin, int end) =>
        begin >= 0 && begin < end && (end + 1L) * frameBytes <= pcm.Length
        && pcm.Slice(end * frameBytes, frameBytes).SequenceEqual(pcm.Slice(begin * frameBytes, frameBytes));

    /// <summary>Copies <paramref name="pcm"/> (frames of <paramref name="frameBytes"/> bytes) into <paramref name="into"/> with
    /// frame <paramref name="begin"/> at frame <paramref name="end"/>, and gives the length written (<see cref="Size"/>).
    /// The loop range must lie in the PCM: 0 &lt;= begin &lt; end &lt;= its frames.</summary>
    public static int Write(ReadOnlySpan<byte> pcm, Span<byte> into, int frameBytes, int begin, int end)
    {
        if (begin < 0 || begin >= end || (long)end * frameBytes > pcm.Length)
            throw new ArgumentOutOfRangeException(nameof(end), $"loop [{begin}, {end}) in {pcm.Length} bytes of {frameBytes}-byte frames");
        pcm.CopyTo(into);
        pcm.Slice(begin * frameBytes, frameBytes).CopyTo(into[(end * frameBytes)..]);
        return Size(pcm.Length, frameBytes, end);
    }
}
