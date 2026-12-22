namespace Ms2.Audio;

/// <summary>
/// Port extension, the Sound tab's shorter pause between songs (<see cref="MusicController.SkipLongPauses"/>): which segments
/// are nothing but a long pause. Most field cues go from their song into a segment of 32.9 s that holds only noise at about
/// -84 dBFS and from there back to the song. The rule is that sample's own content, silent from end to end and longer than
/// <see cref="MinSeconds"/>, so it holds for either data set and names no cue; the authored bridges of 2.5 and 5.0 s
/// (cues 102 and 113) are shorter and stay.
/// </summary>
public static class MusicLongPause
{
    /// <summary>A silent segment up to this long is the song's own break and is played.</summary>
    public const double MinSeconds = 8.0;

    /// <summary>The highest sample of a silent segment, -60 dBFS: far above the pauses' noise, far below any music.</summary>
    public const float SilentPeak = 0.001f;

    const int StepFrames = 4096;

    /// <summary>
    /// Whether the segment <paramref name="clip"/> is a long pause: its length from the bank's header first, which reads
    /// nothing else, then its samples until the first one that is not silent. It reads and decodes the payload, so it runs on
    /// a pool thread.
    /// </summary>
    public static bool Measure(SoundClip clip)
    {
        if (clip == null || clip.Seconds <= MinSeconds) return false;
        var mpeg = clip.Mp3;
        if (mpeg == null) return false;
        if (MpegStream.Open(mpeg) is not { } stream)
        {
            var pcm = MpegDecoder.Decode(mpeg);
            if (pcm == null || pcm.Seconds <= MinSeconds) return false;
            foreach (short s in pcm.Samples)
                if (Math.Abs((int)s) > SilentPeak * short.MaxValue) return false;
            return true;
        }
        var cursor = new MpegStreamCursor(stream, 0, false);
        var stereo = new float[StepFrames * 2];
        while (!cursor.Ended)
        {
            int n = cursor.Read(stereo, StepFrames);
            if (n <= 0) break;
            for (int i = 0; i < n * 2; i++)
                if (MathF.Abs(stereo[i]) > SilentPeak) return false;
        }
        return stream.Seconds > MinSeconds;
    }
}
