namespace Ms2.Audio;

/// <summary>One scheduled MIDI event (CMidiOutput Unk_MidiTrack entry, midimessage.h:84): due tick in ms and packed short message.</summary>
public readonly struct MidiEvent
{
    public readonly uint TimeMs;
    public readonly uint Message;

    public MidiEvent(uint timeMs, uint message) { TimeMs = timeMs; Message = message; }
}

/// <summary>
/// General MIDI software synthesizer backing the client's winmm MIDI output (Unk_MidiDevice::SendShort @0x140d75890,
/// midimessage.cpp:201). The client has no sampled instrument banks in Data; it opens General MIDI device 0 via
/// midiOutOpen and sends standard 16-channel GM short messages (channel 9 percussion). This synthesizer renders those
/// messages into stereo PCM with bounded polyphony (<see cref="MaxVoices"/>) and zero per-note or per-frame heap
/// allocation after construction.
/// </summary>
public sealed class MidiSynth
{
    public const int SampleRate = 44100;
    public const int ChannelCount = 16;
    public const int DrumChannel = 9;
    public const int MaxVoices = 64;

    const float TwoPi = MathF.PI * 2f;
    const float InvSampleRate = 1f / SampleRate;
    const float VoiceHeadroom = 0.22f;

    struct ChannelState
    {
        public byte Program;
        public float Volume;
        public bool Sustain;
        public float PitchBendRatio;
    }

    enum EnvStage : byte { Off, Attack, Decay, Sustain, Release }
    enum TimbreKind : byte { Piano, Organ, Plucked, Strings, Brass, Reed, Bell, Drum }

    struct Voice
    {
        public bool Active;
        public bool Sustained;
        public byte Channel;
        public byte Note;
        public byte Program;
        public TimbreKind Timbre;
        public EnvStage Stage;
        public float Phase;
        public float Phase2;
        public float BasePhaseInc;
        public float Env;
        public float AttackInc;
        public float DecayMul;
        public float SustainLevel;
        public float ReleaseMul;
        public float VelocityGain;
        public float Bright;
        public float BrightMul;
        public float PitchDrop;
        public float PitchDropMul;
        public float FilterState;
        public float NoiseMix;
        public uint NoiseState;
        public ulong Age;
    }

    static readonly float[] NoteFreq = BuildNoteFreqTable();

    static float[] BuildNoteFreqTable()
    {
        var t = new float[128];
        for (int i = 0; i < 128; i++)
            t[i] = 440f * MathF.Pow(2f, (i - 69) / 12f);
        return t;
    }

    readonly ChannelState[] channels = new ChannelState[ChannelCount];
    readonly Voice[] voices = new Voice[MaxVoices];
    ulong voiceSeq;
    uint noiseSeed = 0x12345678u;

    /// <summary>Peak absolute sample amplitude produced during the most recent <see cref="Mix"/> call.</summary>
    public float LastPeak { get; private set; }

    /// <summary>Total NoteOn messages processed since creation or reset.</summary>
    public long NotesStarted { get; private set; }

    public MidiSynth()
    {
        ResetAll();
    }

    /// <summary>Resets every channel to GM defaults (program 0, volume 100/127, no sustain, neutral bend) and silences all voices.</summary>
    public void ResetAll()
    {
        for (int i = 0; i < ChannelCount; i++)
        {
            channels[i].Program = 0;
            channels[i].Volume = 100f / 127f;
            channels[i].Sustain = false;
            channels[i].PitchBendRatio = 1f;
        }
        AllSoundOff();
    }

    /// <summary>Silences every active voice immediately (dialog close, field change, logout).</summary>
    public void AllSoundOff()
    {
        for (int i = 0; i < MaxVoices; i++)
        {
            voices[i].Active = false;
            voices[i].Stage = EnvStage.Off;
        }
    }

    /// <summary>Number of currently active voices (0..<see cref="MaxVoices"/>).</summary>
    public int ActiveVoiceCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < MaxVoices; i++)
                if (voices[i].Active) n++;
            return n;
        }
    }

    /// <summary>Channel CC 7 volume as last set (0..1).</summary>
    public float ChannelVolume(int ch) => (uint)ch < ChannelCount ? channels[ch].Volume : 0f;

    /// <summary>Channel GM program as last set (0..127).</summary>
    public int ChannelProgram(int ch) => (uint)ch < ChannelCount ? channels[ch].Program : 0;

    /// <summary>Processes one packed 24-bit MIDI short message (Unk_MidiDevice::SendShort @0x140d75890). Zero heap allocations.</summary>
    public void SendShort(uint msg)
    {
        uint cmd = msg & 0xf0u;
        int ch = (int)(msg & 0xfu);
        int d1 = (int)((msg >> 8) & 0x7fu);
        int d2 = (int)((msg >> 16) & 0x7fu);

        switch (cmd)
        {
            case 0x90u:
                if (d2 == 0) ReleaseNote(ch, d1);
                else StartNote(ch, d1, d2);
                break;
            case 0x80u:
                ReleaseNote(ch, d1);
                break;
            case 0xc0u:
                channels[ch].Program = (byte)d1;
                break;
            case 0xb0u:
                HandleControlChange(ch, d1, d2);
                break;
            case 0xe0u:
            {
                int bend = ((d2 << 7) | d1) - 8192;
                float semis = bend * (2f / 8192f);
                channels[ch].PitchBendRatio = MathF.Pow(2f, semis / 12f);
                break;
            }
        }
    }

    void HandleControlChange(int ch, int cc, int val)
    {
        switch (cc)
        {
            case 7: // Channel Volume (CMidiMessage::SetVolume)
                channels[ch].Volume = val * (1f / 127f);
                break;
            case 64: // Sustain Pedal
                bool down = val >= 64;
                channels[ch].Sustain = down;
                if (!down)
                {
                    for (int i = 0; i < MaxVoices; i++)
                    {
                        if (voices[i].Active && voices[i].Channel == ch && voices[i].Sustained)
                        {
                            voices[i].Sustained = false;
                            voices[i].Stage = EnvStage.Release;
                        }
                    }
                }
                break;
            case 120: // All Sound Off
                for (int i = 0; i < MaxVoices; i++)
                {
                    if (voices[i].Active && voices[i].Channel == ch)
                    {
                        voices[i].Active = false;
                        voices[i].Stage = EnvStage.Off;
                    }
                }
                break;
            case 121: // Reset All Controllers (CMidiMessage::ResetControllers)
                channels[ch].Sustain = false;
                channels[ch].PitchBendRatio = 1f;
                for (int i = 0; i < MaxVoices; i++)
                {
                    if (voices[i].Active && voices[i].Channel == ch && voices[i].Sustained)
                    {
                        voices[i].Sustained = false;
                        voices[i].Stage = EnvStage.Release;
                    }
                }
                break;
            case 123: // All Notes Off (CMidiMessage::AllNotesOff)
                for (int i = 0; i < MaxVoices; i++)
                {
                    if (voices[i].Active && voices[i].Channel == ch)
                    {
                        voices[i].Sustained = false;
                        voices[i].Stage = EnvStage.Release;
                    }
                }
                break;
        }
    }

    void ReleaseNote(int ch, int note)
    {
        bool sustain = channels[ch].Sustain;
        for (int i = 0; i < MaxVoices; i++)
        {
            if (!voices[i].Active || voices[i].Channel != ch || voices[i].Note != note) continue;
            if (voices[i].Timbre == TimbreKind.Drum) continue;
            if (sustain) voices[i].Sustained = true;
            else if (voices[i].Stage != EnvStage.Release) voices[i].Stage = EnvStage.Release;
        }
    }

    void StartNote(int ch, int note, int vel)
    {
        NotesStarted++;
        int slot = FindVoiceSlot(ch, note);
        ref var v = ref voices[slot];
        v.Active = true;
        v.Sustained = false;
        v.Channel = (byte)ch;
        v.Note = (byte)note;
        v.Program = channels[ch].Program;
        v.Phase = 0f;
        v.Phase2 = 0f;
        v.Env = 0f;
        v.Stage = EnvStage.Attack;
        v.VelocityGain = (vel * (1f / 127f)) * VoiceHeadroom;
        v.Age = ++voiceSeq;
        v.FilterState = 0f;
        v.PitchDrop = 0f;
        v.PitchDropMul = 1f;
        v.NoiseMix = 0f;
        noiseSeed = noiseSeed * 1664525u + 1013904223u;
        v.NoiseState = noiseSeed == 0 ? 0x9e3779b9u : noiseSeed;

        if (ch == DrumChannel)
        {
            ConfigureDrum(ref v, note);
            return;
        }

        v.BasePhaseInc = NoteFreq[note & 0x7f] * InvSampleRate;
        ConfigureMelodic(ref v, v.Program);
    }

    int FindVoiceSlot(int ch, int note)
    {
        int free = -1;
        int oldestReleased = -1;
        ulong oldestReleasedAge = ulong.MaxValue;
        int oldestAny = 0;
        ulong oldestAnyAge = ulong.MaxValue;

        for (int i = 0; i < MaxVoices; i++)
        {
            if (!voices[i].Active) { free = i; break; }
            // Re-trigger same note on same channel in-place to avoid voice buildup on rapid trills
            if (voices[i].Channel == ch && voices[i].Note == note && ch != DrumChannel)
                return i;
            if (voices[i].Stage == EnvStage.Release && voices[i].Age < oldestReleasedAge)
            {
                oldestReleasedAge = voices[i].Age;
                oldestReleased = i;
            }
            if (voices[i].Age < oldestAnyAge)
            {
                oldestAnyAge = voices[i].Age;
                oldestAny = i;
            }
        }
        if (free >= 0) return free;
        return oldestReleased >= 0 ? oldestReleased : oldestAny;
    }

    static void ConfigureMelodic(ref Voice v, byte prog)
    {
        // GM program families (0..127)
        if (prog <= 7) // Piano
        {
            v.Timbre = TimbreKind.Piano;
            v.AttackInc = 1f / (0.004f * SampleRate);
            v.DecayMul = DecayPerSample(1.1f);
            v.SustainLevel = 0.25f;
            v.ReleaseMul = DecayPerSample(0.18f);
            v.Bright = 0.85f;
            v.BrightMul = DecayPerSample(0.35f);
        }
        else if (prog <= 15) // Chromatic Percussion (Xylophone, Vibraphone, Celesta, Glockenspiel, Music Box)
        {
            v.Timbre = TimbreKind.Bell;
            v.AttackInc = 1f / (0.002f * SampleRate);
            v.DecayMul = DecayPerSample(0.75f);
            v.SustainLevel = 0.02f;
            v.ReleaseMul = DecayPerSample(0.16f);
            v.Bright = 0.9f;
            v.BrightMul = DecayPerSample(0.22f);
        }
        else if (prog <= 23) // Organ & Accordion
        {
            v.Timbre = TimbreKind.Organ;
            v.AttackInc = 1f / (0.012f * SampleRate);
            v.DecayMul = DecayPerSample(0.25f);
            v.SustainLevel = 0.85f;
            v.ReleaseMul = DecayPerSample(0.08f);
            v.Bright = 0.7f;
            v.BrightMul = 1f;
        }
        else if (prog <= 39) // Guitar & Bass (plucked)
        {
            v.Timbre = TimbreKind.Plucked;
            v.AttackInc = 1f / (0.003f * SampleRate);
            v.DecayMul = DecayPerSample(prog >= 32 ? 0.9f : 0.7f);
            v.SustainLevel = 0.15f;
            v.ReleaseMul = DecayPerSample(0.12f);
            v.Bright = 0.95f;
            v.BrightMul = DecayPerSample(0.18f);
        }
        else if (prog <= 55) // Strings & Ensemble (Violin, Cello, Harp, Strings)
        {
            if (prog == 46) // Harp
            {
                v.Timbre = TimbreKind.Plucked;
                v.AttackInc = 1f / (0.003f * SampleRate);
                v.DecayMul = DecayPerSample(0.95f);
                v.SustainLevel = 0.08f;
                v.ReleaseMul = DecayPerSample(0.2f);
                v.Bright = 0.75f;
                v.BrightMul = DecayPerSample(0.25f);
            }
            else
            {
                v.Timbre = TimbreKind.Strings;
                v.AttackInc = 1f / (0.045f * SampleRate);
                v.DecayMul = DecayPerSample(0.3f);
                v.SustainLevel = 0.82f;
                v.ReleaseMul = DecayPerSample(0.22f);
                v.Bright = 0.65f;
                v.BrightMul = 1f;
            }
        }
        else if (prog <= 63) // Brass (Trumpet, Trombone, Tuba, French Horn)
        {
            v.Timbre = TimbreKind.Brass;
            v.AttackInc = 1f / (0.028f * SampleRate);
            v.DecayMul = DecayPerSample(0.2f);
            v.SustainLevel = 0.80f;
            v.ReleaseMul = DecayPerSample(0.10f);
            v.Bright = 0.9f;
            v.BrightMul = 1f;
        }
        else if (prog <= 79) // Reed & Pipe (Saxophone, Clarinet, Flute, Ocarina, Pan Flute)
        {
            v.Timbre = TimbreKind.Reed;
            v.AttackInc = 1f / (0.022f * SampleRate);
            v.DecayMul = DecayPerSample(0.2f);
            v.SustainLevel = 0.78f;
            v.ReleaseMul = DecayPerSample(0.11f);
            v.Bright = prog >= 72 ? 0.35f : 0.75f; // Flutes/Ocarina purer than Sax/Clarinet
            v.BrightMul = 1f;
        }
        else if (prog <= 95) // Synth Lead & Pad
        {
            v.Timbre = prog >= 88 ? TimbreKind.Strings : TimbreKind.Brass;
            v.AttackInc = 1f / ((prog >= 88 ? 0.06f : 0.008f) * SampleRate);
            v.DecayMul = DecayPerSample(0.35f);
            v.SustainLevel = 0.75f;
            v.ReleaseMul = DecayPerSample(0.18f);
            v.Bright = 0.8f;
            v.BrightMul = 1f;
        }
        else // Synth FX, Ethnic, Percussive melodic
        {
            v.Timbre = prog >= 112 ? TimbreKind.Bell : TimbreKind.Plucked;
            v.AttackInc = 1f / (0.004f * SampleRate);
            v.DecayMul = DecayPerSample(0.65f);
            v.SustainLevel = 0.1f;
            v.ReleaseMul = DecayPerSample(0.15f);
            v.Bright = 0.8f;
            v.BrightMul = DecayPerSample(0.25f);
        }
    }

    static void ConfigureDrum(ref Voice v, int note)
    {
        v.Timbre = TimbreKind.Drum;
        v.AttackInc = 1f / (0.001f * SampleRate);
        v.SustainLevel = 0f;
        v.ReleaseMul = DecayPerSample(0.05f);
        v.Bright = 1f;
        v.BrightMul = 1f;

        switch (note)
        {
            case 35: case 36: // Bass Drum / Kick
                v.BasePhaseInc = 52f * InvSampleRate;
                v.PitchDrop = 140f * InvSampleRate;
                v.PitchDropMul = DecayPerSample(0.045f);
                v.NoiseMix = 0.08f;
                v.DecayMul = DecayPerSample(0.20f);
                break;
            case 38: case 40: // Snare
                v.BasePhaseInc = 185f * InvSampleRate;
                v.PitchDrop = 90f * InvSampleRate;
                v.PitchDropMul = DecayPerSample(0.03f);
                v.NoiseMix = 0.65f;
                v.DecayMul = DecayPerSample(0.16f);
                break;
            case 42: case 44: // Closed / Pedal Hi-Hat
                v.BasePhaseInc = 3200f * InvSampleRate;
                v.NoiseMix = 0.92f;
                v.DecayMul = DecayPerSample(0.045f);
                break;
            case 46: // Open Hi-Hat
                v.BasePhaseInc = 3400f * InvSampleRate;
                v.NoiseMix = 0.92f;
                v.DecayMul = DecayPerSample(0.28f);
                break;
            case 49: case 51: case 52: case 55: case 57: case 59: // Crash / Ride Cymbals
                v.BasePhaseInc = 2800f * InvSampleRate;
                v.NoiseMix = 0.85f;
                v.DecayMul = DecayPerSample(0.55f);
                break;
            case 41: case 43: case 45: case 47: case 48: case 50: // Toms
            {
                float hz = note switch { 41 => 85f, 43 => 100f, 45 => 125f, 47 => 150f, 48 => 180f, _ => 215f };
                v.BasePhaseInc = hz * InvSampleRate;
                v.PitchDrop = hz * 0.6f * InvSampleRate;
                v.PitchDropMul = DecayPerSample(0.05f);
                v.NoiseMix = 0.12f;
                v.DecayMul = DecayPerSample(0.24f);
                break;
            }
            case 37: case 39: case 54: case 56: // Rimshot, Hand Clap, Tambourine, Cowbell
                v.BasePhaseInc = (note == 56 ? 560f : 900f) * InvSampleRate;
                v.NoiseMix = note == 56 ? 0.15f : 0.72f;
                v.DecayMul = DecayPerSample(note == 54 ? 0.14f : 0.09f);
                break;
            default: // Bongos, Congas, Timbales, Woodblocks, etc.
            {
                float hz = 160f + (note % 16) * 28f;
                v.BasePhaseInc = hz * InvSampleRate;
                v.PitchDrop = hz * 0.35f * InvSampleRate;
                v.PitchDropMul = DecayPerSample(0.03f);
                v.NoiseMix = 0.2f;
                v.DecayMul = DecayPerSample(0.14f);
                break;
            }
        }
    }

    static float DecayPerSample(float secondsToMinus40Db) =>
        MathF.Exp(-4.6051702f / (MathF.Max(0.005f, secondsToMinus40Db) * SampleRate));

    /// <summary>Renders <paramref name="frames"/> stereo frames (interleaved L, R) into <paramref name="dst"/>. Zero heap allocations.</summary>
    public void Mix(Span<float> dst, int frames)
    {
        int total = frames * 2;
        if (total > dst.Length) frames = dst.Length / 2;
        dst.Slice(0, frames * 2).Clear();

        float peak = 0f;
        for (int vi = 0; vi < MaxVoices; vi++)
        {
            ref var v = ref voices[vi];
            if (!v.Active) continue;

            float chVol = channels[v.Channel].Volume;
            float bend = v.Timbre == TimbreKind.Drum ? 1f : channels[v.Channel].PitchBendRatio;
            float phaseInc = v.BasePhaseInc * bend;
            float gain = v.VelocityGain * chVol;

            for (int f = 0; f < frames; f++)
            {
                // Envelope step
                switch (v.Stage)
                {
                    case EnvStage.Attack:
                        v.Env += v.AttackInc;
                        if (v.Env >= 1f) { v.Env = 1f; v.Stage = EnvStage.Decay; }
                        break;
                    case EnvStage.Decay:
                        v.Env = v.SustainLevel + (v.Env - v.SustainLevel) * v.DecayMul;
                        if (v.SustainLevel <= 0.001f && v.Env < 0.0005f) { v.Active = false; v.Stage = EnvStage.Off; goto DoneVoice; }
                        if (v.Timbre == TimbreKind.Drum && v.Env < 0.0008f) { v.Active = false; v.Stage = EnvStage.Off; goto DoneVoice; }
                        break;
                    case EnvStage.Release:
                        v.Env *= v.ReleaseMul;
                        if (v.Env < 0.0005f) { v.Active = false; v.Stage = EnvStage.Off; goto DoneVoice; }
                        break;
                }

                float s;
                if (v.Timbre == TimbreKind.Drum)
                {
                    float inc = v.BasePhaseInc + v.PitchDrop;
                    v.PitchDrop *= v.PitchDropMul;
                    v.Phase += inc;
                    if (v.Phase >= 1f) v.Phase -= 1f;
                    float tone = MathF.Sin(v.Phase * TwoPi);
                    // Xorshift32 noise
                    uint x = v.NoiseState;
                    x ^= x << 13; x ^= x >> 17; x ^= x << 5;
                    v.NoiseState = x;
                    float noise = ((int)x) * (1f / 2147483648f);
                    // Simple high-pass feel for hi-hats/cymbals via difference
                    float hp = noise - v.FilterState * 0.5f;
                    v.FilterState = noise;
                    s = tone * (1f - v.NoiseMix) + hp * v.NoiseMix;
                }
                else
                {
                    v.Phase += phaseInc;
                    if (v.Phase >= 1f) v.Phase -= 1f;
                    float p = v.Phase * TwoPi;
                    v.Bright *= v.BrightMul;

                    switch (v.Timbre)
                    {
                        case TimbreKind.Piano:
                            s = MathF.Sin(p) + v.Bright * (0.45f * MathF.Sin(2f * p) + 0.18f * MathF.Sin(3f * p));
                            s *= 0.68f;
                            break;
                        case TimbreKind.Bell:
                            s = MathF.Sin(p) + v.Bright * (0.5f * MathF.Sin(2.756f * p) + 0.2f * MathF.Sin(5.404f * p));
                            s *= 0.62f;
                            break;
                        case TimbreKind.Organ:
                            s = 0.55f * MathF.Sin(p) + 0.30f * MathF.Sin(2f * p) + 0.15f * MathF.Sin(3f * p) + 0.08f * MathF.Sin(4f * p);
                            break;
                        case TimbreKind.Plucked:
                        {
                            float tri = 1f - 4f * MathF.Abs(v.Phase - 0.5f);
                            float saw = 2f * v.Phase - 1f;
                            s = (1f - v.Bright * 0.6f) * tri + (v.Bright * 0.6f) * saw;
                            break;
                        }
                        case TimbreKind.Strings:
                        {
                            v.Phase2 += phaseInc * 1.0035f;
                            if (v.Phase2 >= 1f) v.Phase2 -= 1f;
                            float saw1 = 2f * v.Phase - 1f;
                            float saw2 = 2f * v.Phase2 - 1f;
                            float raw = 0.5f * (saw1 + saw2);
                            v.FilterState += 0.28f * (raw - v.FilterState);
                            s = v.FilterState;
                            break;
                        }
                        case TimbreKind.Brass:
                        {
                            float saw = 2f * v.Phase - 1f;
                            float raw = 0.65f * saw + 0.35f * MathF.Sin(p);
                            v.FilterState += (0.18f + 0.35f * v.Env) * (raw - v.FilterState);
                            s = v.FilterState;
                            break;
                        }
                        default: // Reed / Flute
                        {
                            float odd = MathF.Sin(p) + v.Bright * (0.35f * MathF.Sin(3f * p) + 0.12f * MathF.Sin(5f * p));
                            s = odd * 0.75f;
                            break;
                        }
                    }
                }

                float sample = s * v.Env * gain;
                int idx = f * 2;
                dst[idx] += sample;
                dst[idx + 1] += sample;
            }
            DoneVoice:;
        }

        // Soft limiter and peak track
        for (int i = 0; i < frames * 2; i++)
        {
            float x = dst[i];
            if (x > 0.95f || x < -0.95f) x = x / (1f + MathF.Abs(x) * 0.25f);
            if (x > 1f) x = 1f;
            else if (x < -1f) x = -1f;
            dst[i] = x;
            float ax = MathF.Abs(x);
            if (ax > peak) peak = ax;
        }
        LastPeak = peak;
    }
}

/// <summary>
/// CMidiOutput (client/ms2/midimessage.cpp:215-371): 16 per-channel event tracks plus per-key percussion tracks with
/// independent enable flags. <see cref="OnTimer"/> dispatches every event with <c>TimeMs &lt;= nowMs</c> to the synth
/// (or a custom test sink) using pre-sorted flat buffers and advancing indices so playback allocates 0 bytes per tick.
/// </summary>
public sealed class MidiOutput
{
    sealed class TrackBuffer
    {
        public MidiEvent[] Events = Array.Empty<MidiEvent>();
        public int Count;
        public int Cursor;
        public bool Enabled = true;
        /// <summary>Note-on velocity gain (<see cref="SetTrackGain"/>); kept across <see cref="Load"/>.</summary>
        public float Gain = 1f;

        public void Load(ReadOnlySpan<MidiEvent> src)
        {
            if (Events.Length < src.Length) Events = new MidiEvent[Math.Max(src.Length, Math.Max(32, Events.Length * 2))];
            src.CopyTo(Events);
            Count = src.Length;
            Cursor = 0;
            Enabled = true;
            // Stable insertion/shell sort if not already ordered by TimeMs (multimap ordering in C++)
            bool sorted = true;
            for (int i = 1; i < Count; i++)
                if (Events[i].TimeMs < Events[i - 1].TimeMs) { sorted = false; break; }
            if (!sorted) SortByTime(Events, Count);
        }

        public void Clear() { Count = 0; Cursor = 0; }
        public bool HasPending => Cursor < Count;

        static void SortByTime(MidiEvent[] a, int n)
        {
            // Stable merge-free sort for small/medium tracks: insertion sort on near-sorted MML tracks is O(n) and 0-alloc,
            // fall back to comb/heap-like gap if large; for MML tracks events are already sorted per harmony line, so
            // bottom-up merge or Tim-like pass? Simple in-place shell sort is fast and 0-alloc; to preserve exact insertion
            // order for equal timestamps (e.g. ProgramChange/NoteOn at same tick), compare by (TimeMs, origIndex) — or
            // use a tiny O(n log n) stable sort? Even better: MML tracks have at most a few thousand events (typically < 3000)
            // and are composed of 1..10 already-sorted harmony lines, so insertion sort is O(n * lines) and 100% stable and 0-alloc!
            for (int i = 1; i < n; i++)
            {
                var key = a[i];
                int j = i - 1;
                while (j >= 0 && a[j].TimeMs > key.TimeMs)
                {
                    a[j + 1] = a[j];
                    j--;
                }
                a[j + 1] = key;
            }
        }
    }

    readonly object gate = new();
    readonly TrackBuffer[] channelTracks = new TrackBuffer[MidiSynth.ChannelCount];
    readonly Dictionary<int, TrackBuffer> tracks = new();
    readonly List<int> trackKeys = new();
    readonly Stack<TrackBuffer> pool = new();
    readonly MidiSynth synth;
    readonly Action<uint> customSink;

    public MidiSynth Synth => synth;
    public bool TimerRunning { get; private set; }

    public MidiOutput(MidiSynth synth = null, Action<uint> customSink = null)
    {
        this.synth = synth ?? new MidiSynth();
        this.customSink = customSink;
        for (int i = 0; i < channelTracks.Length; i++) channelTracks[i] = new TrackBuffer();
    }

    void Emit(uint msg)
    {
        if (customSink != null) customSink(msg);
        else synth.SendShort(msg);
    }

    /// <summary>True when any channel track or percussion track still has undispatched events.</summary>
    public bool HasPendingEvents
    {
        get
        {
            lock (gate)
            {
                for (int i = 0; i < channelTracks.Length; i++)
                    if (channelTracks[i].HasPending) return true;
                for (int i = 0; i < trackKeys.Count; i++)
                    if (tracks[trackKeys[i]].HasPending) return true;
                return false;
            }
        }
    }

    /// <summary>CMidiOutput::StartTimer @0x140d76360 (midimessage.cpp:267).</summary>
    public void StartTimer() { lock (gate) TimerRunning = true; }

    /// <summary>CMidiOutput::StopTimer @0x140d763d0 (midimessage.cpp:277).</summary>
    public void StopTimer() { lock (gate) TimerRunning = false; }

    /// <summary>CMidiOutput::SendMessage @0x140d764e0 (midimessage.cpp:309): stamps channel bits and sends immediately.</summary>
    public void SendMessage(int ch, uint msg)
    {
        lock (gate) Emit(MidiMessage.SetChannel(msg, ch));
    }

    /// <summary>CMidiOutput::ClearChannel @0x140d76550 (midimessage.cpp:318): AllNotesOff, ResetControllers, clear channel track.</summary>
    public void ClearChannel(int ch)
    {
        if ((uint)ch >= MidiSynth.ChannelCount) return;
        lock (gate)
        {
            Emit(MidiMessage.AllNotesOff(ch));
            Emit(MidiMessage.ResetControllers(ch));
            channelTracks[ch].Clear();
        }
    }

    /// <summary>CMidiOutput::RemoveTrack @0x140d76640 (midimessage.cpp:333): removes percussion track by performer key.</summary>
    public void RemoveTrack(int key)
    {
        lock (gate)
        {
            if (tracks.Remove(key, out var tb))
            {
                tb.Clear();
                pool.Push(tb);
                trackKeys.Remove(key);
            }
        }
    }

    /// <summary>CMidiOutput::SetChannelTrack @0x140d766c0 (midimessage.cpp:341): ClearChannel then load track.</summary>
    public void SetChannelTrack(int ch, ReadOnlySpan<MidiEvent> events)
    {
        if ((uint)ch >= MidiSynth.ChannelCount) return;
        lock (gate)
        {
            Emit(MidiMessage.AllNotesOff(ch));
            Emit(MidiMessage.ResetControllers(ch));
            channelTracks[ch].Load(events);
        }
    }

    /// <summary>CMidiOutput::SetTrack @0x140d76760 (midimessage.cpp:351): RemoveTrack then load percussion track (enabled).</summary>
    public void SetTrack(int key, ReadOnlySpan<MidiEvent> events)
    {
        lock (gate)
        {
            if (!tracks.TryGetValue(key, out var tb))
            {
                tb = pool.Count > 0 ? pool.Pop() : new TrackBuffer();
                tb.Gain = 1f;
                tracks[key] = tb;
                trackKeys.Add(key);
            }
            tb.Load(events);
        }
    }

    /// <summary>CMidiOutput::SetTrackEnabled @0x140d76800 (midimessage.cpp:360): enables or mutes a percussion track.</summary>
    public void SetTrackEnabled(int key, bool enabled)
    {
        lock (gate)
        {
            if (tracks.TryGetValue(key, out var tb)) tb.Enabled = enabled;
        }
    }

    /// <summary>Scales percussion track <paramref name="key"/>'s note-on velocities by <paramref name="gain"/> (0..1; 1 =
    /// as scored). The drums of every performer share channel 9 and its CC 7, so a per-track volume is a velocity scale
    /// (a port option: the "other players' volume"). A new track starts at 1.</summary>
    public void SetTrackGain(int key, float gain)
    {
        lock (gate)
        {
            if (tracks.TryGetValue(key, out var tb)) tb.Gain = Math.Clamp(gain, 0f, 1f);
        }
    }

    /// <summary><paramref name="message"/> with its note-on velocity scaled by <paramref name="gain"/>; 0 when the scaled
    /// velocity is below 1 (the note is not sent: a velocity 0 note-on would be a note-off). Other messages pass unchanged.</summary>
    public static uint ScaleNoteOn(uint message, float gain)
    {
        if (gain >= 1f || (message & 0xF0) != 0x90) return message;
        uint vel = (message >> 16) & 0x7F;
        if (vel == 0) return message;
        uint scaled = (uint)(vel * gain);
        if (scaled < 1) return 0;
        return (message & ~0x7F0000u) | (scaled << 16);
    }

    /// <summary>Clears every channel and percussion track and silences all voices.</summary>
    public void ClearAll()
    {
        lock (gate)
        {
            for (int i = 0; i < channelTracks.Length; i++) channelTracks[i].Clear();
            for (int i = 0; i < trackKeys.Count; i++)
            {
                var tb = tracks[trackKeys[i]];
                tb.Clear();
                pool.Push(tb);
            }
            tracks.Clear();
            trackKeys.Clear();
            TimerRunning = false;
            synth.AllSoundOff();
        }
    }

    /// <summary>
    /// CMidiOutput::OnTimer @0x140d75fc0 (midimessage.cpp:228-264): dispatches all events with <c>TimeMs &lt;= nowMs</c>
    /// across the 16 channel tracks and all percussion tracks (advancing past disabled percussion events without emitting
    /// them). Zero heap allocations.
    /// </summary>
    public int OnTimer(uint nowMs)
    {
        int sent = 0;
        lock (gate)
        {
            for (int i = 0; i < channelTracks.Length; i++)
            {
                var tb = channelTracks[i];
                while (tb.Cursor < tb.Count && tb.Events[tb.Cursor].TimeMs <= nowMs)
                {
                    Emit(tb.Events[tb.Cursor].Message);
                    tb.Cursor++;
                    sent++;
                }
            }
            for (int i = 0; i < trackKeys.Count; i++)
            {
                var tb = tracks[trackKeys[i]];
                bool enabled = tb.Enabled;
                float gain = tb.Gain;
                while (tb.Cursor < tb.Count && tb.Events[tb.Cursor].TimeMs <= nowMs)
                {
                    if (enabled)
                    {
                        uint msg = gain < 1f ? ScaleNoteOn(tb.Events[tb.Cursor].Message, gain) : tb.Events[tb.Cursor].Message;
                        if (msg != 0) { Emit(msg); sent++; }
                    }
                    tb.Cursor++;
                }
            }
        }
        return sent;
    }

    /// <summary>Renders <paramref name="frames"/> stereo samples under the output lock. Zero heap allocations.</summary>
    public void Mix(Span<float> interleavedStereo, int frames)
    {
        lock (gate) synth.Mix(interleavedStereo, frames);
    }
}
