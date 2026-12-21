using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Ms2.Audio;
using Ms2.Ui.Hud;

namespace Ms2Godot;

/// <summary>
/// Godot host for CInstrumentManager's General MIDI output (CMidiOutput, client/ms2/midimessage.cpp:215-371):
/// wraps <see cref="MidiOutput"/> and <see cref="MidiSynth"/> in a single <see cref="AudioStreamPlayer"/> with an
/// <see cref="AudioStreamGenerator"/> (<see cref="BufferSeconds"/> = 0.5 s). A dedicated background feeder thread
/// drives <see cref="MidiOutput.OnTimer"/> and <see cref="MidiOutput.Mix"/> every <see cref="PeriodMs"/> (20 ms,
/// matching timeSetEvent(0x14) at midimessage.cpp:273) under <see cref="EngineCalls.Gate"/> while
/// <see cref="EngineCalls.Closed"/> is unset, matching <see cref="StreamFeeder"/>. Main-thread cost is zero while
/// idle and zero per frame while playing (no <c>_Process</c> work). <see cref="AudioStreamGeneratorPlayback"/>
/// wrappers are explicitly disposed on stop and idle teardown.
/// </summary>
public partial class InstrumentAudio : Node, IInstrumentSound
{
    public const float BufferSeconds = 0.5f;
    public const int PeriodMs = 20;
    const int ChunkFrames = 512;
    const int PrefillFrames = 2 * ChunkFrames;
    const int TargetLeadFrames = 4 * ChunkFrames;
    static readonly StringName MasterBus = "Master";

    readonly MidiSynth synth = new();
    readonly MidiOutput output;
    readonly object playbackGate = new();
    readonly AutoResetEvent wake = new(false);
    // Feeder-thread-only PCM buffer; main-thread-only prefill buffer (never shared concurrently).
    readonly Vector2[] chunk = new Vector2[ChunkFrames];
    readonly Vector2[] prefill = new Vector2[PrefillFrames];
    MidiEvent[] convertBuf = Array.Empty<MidiEvent>();

    AudioStreamPlayer player;
    AudioStreamGenerator generator;
    AudioStreamGeneratorPlayback playback;
    Thread feederThread;
    int generation;
    int capacity;
    bool active;
    bool idleStopPosted;
    bool stopping;
    float peakHeld;
    static readonly Func<int> DefaultClock = static () => unchecked((int)System.Environment.TickCount64);
    Func<int> clockMs = DefaultClock;

    /// <summary>Most recent peak amplitude produced by the synth (0..1).</summary>
    public float LastPeak => synth.LastPeak;

    /// <summary>Maximum peak amplitude observed since creation or <see cref="ResetPeak"/> (0..1).</summary>
    public float PeakHeld => Volatile.Read(ref peakHeld);

    /// <summary>Godot Master bus left/right peak meter in dB (live audio proof).</summary>
    public float BusPeakLeftDb => AudioServer.GetBusPeakVolumeLeftDb(0, 0);
    public float BusPeakRightDb => AudioServer.GetBusPeakVolumeRightDb(0, 0);

    /// <summary>Total NoteOn events started by the synth.</summary>
    public long NotesStarted => synth.NotesStarted;

    /// <summary>Currently active voices (0..<see cref="MidiSynth.MaxVoices"/>).</summary>
    public int ActiveVoices => synth.ActiveVoiceCount;

    /// <summary>Underlying synthesizer (for diagnostics and tests).</summary>
    public MidiSynth Synth => synth;

    /// <summary>Underlying MIDI output scheduler.</summary>
    public MidiOutput Output => output;

    public InstrumentAudio()
    {
        output = new MidiOutput(synth);
    }

    /// <summary>Binds the clock read by <see cref="MidiOutput.OnTimer"/> (CInstrumentManager's ClientTick, ms).
    /// Must be thread-safe and free of Godot engine calls (read on the feeder thread).</summary>
    public void BindClock(Func<int> tickMs) =>
        Volatile.Write(ref clockMs, tickMs ?? DefaultClock);

    public void ResetPeak() => Volatile.Write(ref peakHeld, 0f);

    public override void _Ready()
    {
        SetProcess(false);
        SetPhysicsProcess(false);
        generator = new AudioStreamGenerator
        {
            MixRateMode = AudioStreamGenerator.AudioStreamGeneratorMixRate.Custom,
            MixRate = MidiSynth.SampleRate,
            BufferLength = BufferSeconds,
        };
        player = new AudioStreamPlayer
        {
            Name = "InstrumentMidiPlayer",
            Bus = MasterBus,
            Stream = generator,
        };
        AddChild(player);
    }

    public override void _ExitTree()
    {
        StopPlayback();
        Thread t;
        lock (playbackGate)
        {
            stopping = true;
            t = feederThread;
            feederThread = null;
        }
        if (t != null)
        {
            wake.Set();
            t.Join(1000);
        }
        if (t == null || !t.IsAlive) wake.Dispose();
    }

    bool IsBusy() => output.TimerRunning || output.HasPendingEvents || synth.ActiveVoiceCount > 0;

    void EnsurePlaying()
    {
        if (player == null || !IsInstanceValid(player) || !player.IsInsideTree()) return;
        lock (playbackGate)
        {
            if (stopping) return;
            if (playback != null && player.Playing)
            {
                active = true;
                idleStopPosted = false;
                wake.Set();
                return;
            }
        }

        // Pre-mix initial frames outside both playbackGate and AudioServer.Lock (matching StreamFeed.Start).
        var prefillFloats = MemoryMarshal.Cast<Vector2, float>(prefill.AsSpan());   // perf-ok: MemoryMarshal.Cast is a zero-alloc Span reinterpret, not LINQ
        output.Mix(prefillFloats, PrefillFrames);
        RecordPeak(synth.LastPeak);

        AudioStreamGeneratorPlayback oldPlayback = null;
        lock (playbackGate)
        {
            if (stopping) return;
            if (playback != null && player.Playing)
            {
                active = true;
                idleStopPosted = false;
                wake.Set();
                return;
            }
            generation++;
            oldPlayback = playback;
            playback = null;
            AudioServer.Lock();
            try
            {
                player.Play();
                playback = player.GetStreamPlayback() as AudioStreamGeneratorPlayback;
                if (playback != null)
                {
                    capacity = playback.GetFramesAvailable();
                    int take = Math.Min(PrefillFrames, capacity);
                    if (take > 0) playback.PushBuffer(prefill.AsSpan(0, take));
                    playback.BeginResample();
                }
            }
            finally { AudioServer.Unlock(); }

            active = playback != null;
            idleStopPosted = false;
            if (active && feederThread == null)
            {
                feederThread = new Thread(FeederLoop) { IsBackground = true, Name = "instrument feeder" };
                feederThread.Start();
            }
        }
        oldPlayback?.Dispose();
        wake.Set();
    }

    /// <summary>Stops the player, clears every scheduled track, disposes the playback wrapper, and silences all voices.</summary>
    public void StopPlayback()
    {
        output.ClearAll();
        AudioStreamGeneratorPlayback oldPlayback;
        lock (playbackGate)
        {
            generation++;
            active = false;
            idleStopPosted = false;
            oldPlayback = playback;
            playback = null;
        }
        if (player != null && IsInstanceValid(player) && player.Playing) player.Stop();
        oldPlayback?.Dispose();
    }

    void StopIfIdle(int gen)
    {
        AudioStreamGeneratorPlayback oldPlayback = null;
        bool stopPlayer = false;
        lock (playbackGate)
        {
            if (generation != gen || stopping) return;
            if (IsBusy())
            {
                idleStopPosted = false;
                return;
            }
            generation++;
            active = false;
            idleStopPosted = false;
            oldPlayback = playback;
            playback = null;
            stopPlayer = true;
        }
        if (stopPlayer && player != null && IsInstanceValid(player) && player.Playing) player.Stop();
        oldPlayback?.Dispose();
    }

    void FeederLoop()
    {
        while (true)
        {
            bool waitTimed;
            lock (playbackGate)
            {
                if (stopping) return;
                waitTimed = active;
            }
            if (waitTimed) wake.WaitOne(PeriodMs);
            else wake.WaitOne();

            lock (playbackGate)
            {
                if (stopping) return;
                if (!active) continue;
            }

            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return;
                Pump();
            }
        }
    }

    /// <summary>Feeder pass: advances MIDI timer and tops up the generator buffer outside the playback lock.</summary>
    void Pump()
    {
        uint now = unchecked((uint)Volatile.Read(ref clockMs)());
        output.OnTimer(now);

        for (int step = 0; step < 16; step++)
        {
            int gen, free, cap;
            bool busy = IsBusy();
            lock (playbackGate)
            {
                if (playback == null || stopping) return;
                if (!busy)
                {
                    if (!idleStopPosted)
                    {
                        idleStopPosted = true;
                        int g = generation;
                        Callable.From(() => StopIfIdle(g)).CallDeferred();
                    }
                    return;
                }
                gen = generation;
                cap = capacity;
                free = playback.GetFramesAvailable();
            }

            int target = Math.Min(TargetLeadFrames, cap);
            int buffered = cap - free;
            if (buffered >= target || free < ChunkFrames) return;

            var floats = MemoryMarshal.Cast<Vector2, float>(chunk.AsSpan());   // perf-ok: MemoryMarshal.Cast is a zero-alloc Span reinterpret, not LINQ
            output.Mix(floats, ChunkFrames);
            RecordPeak(synth.LastPeak);

            lock (playbackGate)
            {
                if (generation != gen || playback == null || stopping) return;
                playback.PushBuffer(chunk);
            }

            if (!IsBusy()) break;
        }
    }

    void RecordPeak(float samplePeak)
    {
        float prev = Volatile.Read(ref peakHeld);
        if (samplePeak > prev) Volatile.Write(ref peakHeld, samplePeak);
    }

    // ---- IInstrumentSound ------------------------------------------------------------------------------------------

    public void ProgramChange(int slot, int program) =>
        output.SendMessage(slot, Ms2.Audio.MidiMessage.ProgramChange(slot, program));

    public void NoteMessage(int slot, int message)
    {
        output.SendMessage(slot, unchecked((uint)message));
        EnsurePlaying();
    }

    public void ClearChannel(int slot) => output.ClearChannel(slot);

    public void RemoveTrack(int key) => output.RemoveTrack(key);

    public void PlayScore(int slot, byte kind, string text, int startTick) { }

    public void SetChannelTrack(int slot, ReadOnlySpan<(uint TimeMs, uint Message)> events)
    {
        output.SetChannelTrack(slot, Convert(events));
        EnsurePlaying();
    }

    public void SetTrack(int key, ReadOnlySpan<(uint TimeMs, uint Message)> events)
    {
        output.SetTrack(key, Convert(events));
        EnsurePlaying();
    }

    public void SetTrackEnabled(int key, bool enabled) => output.SetTrackEnabled(key, enabled);
    public void SetTrackGain(int key, float gain) => output.SetTrackGain(key, gain);

    public void SetVolume(int slot, int volume) =>
        output.SendMessage(slot, Ms2.Audio.MidiMessage.SetVolume(slot, Math.Clamp(volume, 0, 127)));

    public void StartTimer()
    {
        output.StartTimer();
        EnsurePlaying();
    }

    public void StopTimer() => output.StopTimer();

    public void ClearAll() => StopPlayback();

    ReadOnlySpan<MidiEvent> Convert(ReadOnlySpan<(uint TimeMs, uint Message)> src)
    {
        if (convertBuf.Length < src.Length)
            convertBuf = new MidiEvent[Math.Max(src.Length, Math.Max(64, convertBuf.Length * 2))];
        for (int i = 0; i < src.Length; i++)
            convertBuf[i] = new MidiEvent(src[i].TimeMs, src[i].Message);
        return convertBuf.AsSpan(0, src.Length);
    }
}
