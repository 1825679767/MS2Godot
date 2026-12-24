using System;
using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// The 3D sounds that start again by themselves (<see cref="SoundClip.Repeats"/>: a sparking lamp, a field's sheep, the Rune
/// Blader's lasting field). FMOD's event starts one sound, and another each time its spawn time has passed, drawn anew
/// between the definition's two (fmod_event64 0x180028540), until the event is stopped: so the voice is held like a looping
/// one's, and ends with whoever stops it, with the node it follows, or with the field. A timer brings the next start; nothing
/// is done per frame.
/// </summary>
public partial class FieldAudio
{
    /// <summary>One voice's repeating event, for as long as it holds its ticket.</summary>
    sealed class Repeat
    {
        public string Path;
        public int Ticket;
        public SoundProperties Times;
        /// <summary>The player's own volume and pitch factor, on top of each sound's.</summary>
        public float Volume, Rate;
        /// <summary>When the last sounds end (<see cref="loopClock"/>), as many as may play at once, and the next to replace.</summary>
        public double[] Ends;
        public int Oldest;
        public Action Next;
    }

    readonly Repeat[] repeats3d = new Repeat[EffectVoiceSlots.ClientChannels];

    /// <summary>The voices whose event goes on starting sounds, and the sounds started that way, for the checks.</summary>
    public int Repeating3d
    {
        get
        {
            int n = 0;
            foreach (var r in repeats3d) if (r != null) n++;
            return n;
        }
    }
    public int RepeatsPlayed { get; private set; }

    /// <summary>The event of <paramref name="path"/> goes on in <paramref name="slot"/> after its first sound, which starts
    /// <paramref name="delay"/> seconds from now and lasts <paramref name="length"/> seconds.</summary>
    void BeginRepeats(string path, int slot, int ticket, SoundClip clip, float volume, float rate, double delay, double length)
    {
        // a player holds one stream, so only a definition of a single wave overlaps itself; one of several waves (the longest
        // may reach a little into the next start) waits for its last sound
        int most = clip.Repeats.MaxSpawned > 1 && library.ResolveEventClips(path) is { Length: 1 } ? clip.Repeats.MaxSpawned : 1;
        var r = new Repeat { Path = path, Ticket = ticket, Times = clip.Repeats, Volume = volume, Rate = rate, Ends = new double[most] };
        r.Next = () => NextRepeat(slot, r);
        repeats3d[slot] = r;
        voices3d[slot].MaxPolyphony = most;
        Sounding(r, delay + length);
        After(r, delay + NextTime(r));
    }

    static double NextTime(Repeat r) => r.Times.NextSpawn(Random.Shared) / 1000.0;

    void Sounding(Repeat r, double seconds)
    {
        r.Ends[r.Oldest] = loopClock + seconds;
        r.Oldest = (r.Oldest + 1) % r.Ends.Length;
    }

    // the mixer's time, which the game's time scale does not reach; a timer never fires in the frame that made it
    void After(Repeat r, double seconds) => TreeTimers.After(GetTree(), Math.Max(seconds, 0.001), r.Next, ignoreTimeScale: true);

    /// <summary>The spawn time has passed: the next sound starts, unless as many as the definition allows still play (then as
    /// the oldest of them ends). A silence picked is a turn without a sound.</summary>
    void NextRepeat(int slot, Repeat r)
    {
        // stopped, taken by a newer sound, or gone with the field: the timer ends here
        if (!IsInstanceValid(this) || !IsInsideTree() || repeats3d[slot] != r || ui?.EventLimits.SlotOf(r.Ticket) != slot) return;
        var v = voices3d[slot];
        if (v == null || !IsInstanceValid(v)) return;
        double wait = r.Ends[r.Oldest] - loopClock;
        if (wait > 0) { After(r, wait); return; }
        After(r, NextTime(r));
        if (library?.ResolveEvent(r.Path) is not { } clip || EventSound(clip, keep: true) is not { Wav: { } wav } sound) return;
        float rate = r.Rate * clip.Rate;
        if (v.Stream != wav) v.Stream = wav;
        v.PitchScale = rate;
        SetAttenuation(v, slot, clip, clip.Volume * r.Volume, v.GlobalPosition, sound.Stereo);
        Sounding(r, (clip.Seconds > 0 ? clip.Seconds : wav.GetLength()) / rate);
        RepeatsPlayed++;
        Start3d(v, slot, clip);
    }

    /// <summary>The voice's event is over: its timer, when it fires, finds nothing to start.</summary>
    void EndRepeats(int slot)
    {
        if (repeats3d[slot] == null) return;
        repeats3d[slot] = null;
        if (voices3d[slot] is { } v && IsInstanceValid(v)) v.MaxPolyphony = 1;
    }
}
