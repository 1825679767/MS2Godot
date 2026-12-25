using System;
using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// A music slot's player, and a UI sound's (<see cref="UiAudio"/>): a segment decoded whole plays as its stream (<see cref="PlayWav"/>), a bank payload from its
/// compressed frames as it plays (<see cref="PlayStream"/>, <see cref="StreamFeed"/>). The calls below cover both:
/// <see cref="Position"/>, <see cref="PlayFrom"/>, <see cref="StopVoice"/>, and <see cref="Ended"/> where a stream played
/// once has been heard to its end (the stream's Finished, or the feed's drain).
/// </summary>
public partial class MusicVoice : AudioStreamPlayer
{
    readonly StreamFeed feed;
    int fade;

    public MusicVoice()
    {
        feed = new StreamFeed(OnStreamDrained);
        Finished += () => { if (!feed.Active) Ended?.Invoke(); };
    }

    /// <summary>The sound played once has been heard to its end (the player has stopped).</summary>
    public event Action Ended;

    /// <summary>Whether the voice plays a bank payload from its frames.</summary>
    public bool Streamed => feed.Active;
    public StreamFeed Feed => feed;

    public void PlayWav(AudioStreamWav wav, double from = 0)
    {
        feed.Stop();
        Stream = wav;
        Play((float)from);
    }

    /// <summary>Plays <paramref name="source"/> from <paramref name="from"/> seconds, over and over when
    /// <paramref name="loops"/>, with a fade-in of <paramref name="fadeFrames"/>.</summary>
    public void PlayStream(MpegStream source, bool loops, double from = 0, int fadeFrames = 0)
    {
        fade = fadeFrames;
        Stream = StreamFeed.Generator(source.Rate);
        feed.Start(() => Play(), GetStreamPlayback, source, fadeFrames, loops, (long)Math.Round(from * source.Rate));
    }

    /// <summary>Plays the voice's sound again from <paramref name="seconds"/> (a seek).</summary>
    public void PlayFrom(double seconds)
    {
        if (feed.Active && feed.Source is { } s) PlayStream(s, feed.Loops, seconds, fade);
        else Play((float)seconds);
    }

    /// <summary>The sound the voice plays: its frames when streamed, else its stream (a streamed voice's stream is the
    /// generator all voices at its rate share).</summary>
    public object Sound => feed.Active ? feed.Source : Stream;

    /// <summary>The length of <see cref="Sound"/> in seconds, 0 without one.</summary>
    public double Length => feed.Source?.Seconds ?? (feed.Active ? 0 : Stream?.GetLength() ?? 0);

    /// <summary>Where the voice is in its sound, in seconds.</summary>
    public double Position => feed.Active ? feed.Position : GetPlaybackPosition();

    public void StopVoice()
    {
        feed.Stop();
        Stop();
    }

    void OnStreamDrained(int generation)
    {
        if (generation != feed.Generation || !feed.Active) return;
        StopVoice();
        Ended?.Invoke();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) feed.Stop();
    }
}
