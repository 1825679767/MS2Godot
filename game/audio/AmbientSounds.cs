using Godot;
using Ms2.Audio;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The field's sound entities (flat mixin MS2Sound: soundEventID "MS2Sound/Sound/AMB/11100003", SoundRadius): one looped
/// positional player each, at the entity's position, at the event's volume. Its gain by distance is the event's own
/// "(distance)" curve from the listener (<see cref="DistanceRolloff"/>, see FieldAudio.Rolloff.cs), set by <see cref="RollOff"/>;
/// a 2D event (Tria's town ambience AMB/11100015) is not attenuated or panned; a 3D event without a curve keeps Godot's
/// inverse distance from 60 (or its min) to its max (or SoundRadius).
/// The field load creates them for the MS2Sound entities with a sound event that <see cref="EnvironmentSounds.MadeAtLoad"/>
/// accepts (WorldService's entity add, worldservice_1.cpp:10336-10350): not a trigger object, and timeShowEnabled not set.
/// A trigger sound of kind AMB starts only on its Trigger packet event (<see cref="SetTriggerSound"/>).
/// An event that does not loop has no player here: it is played on a voice of the field's, once (an arena's cheers) or again
/// and again (a field's sheep, a machine's sparks), see <see cref="Once"/>.
/// </summary>
public partial class AmbientSounds : Node3D
{
    readonly SoundLibrary library;
    /// <summary>Each loop's decode, by its wave and fade-in, once per field; its emitters share one stream (<see cref="streams"/>).</summary>
    readonly Dictionary<(string Wave, int FadeIn), Task<EventLoopPcm>> decoded = new();
    /// <summary>The loops' streams, made on the main thread from the first decode that comes back (the engine copies the
    /// bytes, and the decode's buffer goes back for the next one).</summary>
    readonly Dictionary<(string Wave, int FadeIn), AudioStreamWav> streams = new();
    public int Count { get; private set; }

    /// <summary>The ambient players of every field now in the tree (made, not yet freed with their field).</summary>
    public static int Live { get; private set; }
    public readonly List<string> Log = new();

    public AmbientSounds(SoundLibrary library) { this.library = library; Name = "AmbientSounds"; }

    sealed class Sound
    {
        public AmbientVoice Player;
        public bool On = true;    // CSoundEvent m_nStopped clear: the manager's update starts it
        public int Index;         // in gains
        public SoundClip Clip;
        public System.Numerics.Vector3 At;
        public float OldMin, OldMax;   // the inverse-distance range a clip without a curve plays with
        public StereoChannels Stereo = StereoChannels.Mono;   // the decoded clip's channels (Player3DOutput.Channels; Mono: mono or not yet decoded)
        public int LoopBegin, LoopEnd, Rate;   // the loop's range in frames and its rate (0: not decoded yet)
        public double StartedAt;   // when its event started (clock): a loop coming back plays where the event is by then
    }

    /// <summary>
    /// An entity whose event does not loop. The client starts it like the others, once (StartEnvironmentSounds, only while
    /// CSoundEvent's started and stopped flags are both clear, soundeventmgr.cpp:1475): FMOD ends an event that plays once with
    /// its sound, and one that repeats goes on (<see cref="SoundClip.Repeats"/>); an on of its trigger starts an ended one again.
    /// It is a sound of the field's voices (<see cref="FieldAudio.PlayEventVoice(string, Vector3, float, float, Node3D, float)"/>),
    /// which know its place on "(distance)" and its max playbacks, and it ends with them.
    /// </summary>
    sealed class Once
    {
        public string Event;
        public Vector3 At;
        public bool On = true, Decoded;
        /// <summary>Set to start at the next frame with a listener.</summary>
        public bool Due = true;
        public int Voice;
    }

    readonly Dictionary<FieldEntity, Once> once = new();
    int due;   // of them, those to start

    /// <summary>The entities whose event does not loop, and the voice of one (0: none, or not started yet).</summary>
    public int NotLooping => once.Count;
    public int VoiceOf(FieldEntity e) => once.TryGetValue(e, out var o) ? o.Voice : 0;

    void SetDue(Once o, bool on)
    {
        if (o.Due == on) return;
        o.Due = on;
        due += on ? 1 : -1;
    }

    /// <summary>Its event is not over: the sound of one that plays once still plays, one that repeats still has its voice (between
    /// two of its sounds too; a newer sound may have taken it).</summary>
    bool GoesOn(Once o) => GetParent() is FieldAudio fa && (library.RepeatsOf(o.Event) == null ? fa.VoicePlaying(o.Voice) : fa.HoldsVoice(o.Voice));

    /// <summary>The field stays for another channel of its map. The client loads the map again there, which starts its sounds
    /// again (WorldService's load, StartEnvironmentSounds): here the loops and what else still goes on are left as they are, and
    /// one whose event is over starts again. A trigger's sound that is off stays off.</summary>
    public void ResetForChannel()
    {
        foreach (var o in once.Values)
            if (o.On && !GoesOn(o)) SetDue(o, true);
    }

    /// <summary>The decoded ones that are due start, once there is a listener to measure their distance from.</summary>
    void StartOnce()
    {
        if (GetParent() is not FieldAudio { HasListener: true } fa) return;
        foreach (var o in once.Values)
        {
            if (!o.Due || !o.Decoded) continue;
            SetDue(o, false);
            o.Voice = fa.PlayEventVoice(o.Event, o.At, 0, 1, null);
        }
    }

    void CreateOnce(FieldEntity e, string id, Vector3 at)
    {
        var o = once[e] = new Once { Event = id, At = at };
        due++;
        Log.Add($"{e.Name} at {at} -> {id}, not looping");
        var fa = GetParent() as FieldAudio;
        Task.Run(() =>
        {
            try { if (!closed) fa?.PredecodeEvent(id); }
            catch (Exception ex) { EngineCalls.Warn($"audio: {id}: {ex.Message}"); }   // its play decodes it
            started.Enqueue(() => o.Decoded = true);
        });
    }

    readonly List<Sound> rolled = new();
    readonly RolloffGains gains = new(16);

    /// <summary>The curve gain of every playing ambient player with one, for a listener at <paramref name="listener"/> whose
    /// right is <paramref name="right"/> and up <paramref name="up"/>; the volume is set only when it moves.</summary>
    public void RollOff(System.Numerics.Vector3 listener, System.Numerics.Vector3 right, System.Numerics.Vector3 up)
    {
        for (int i = 0; i < rolled.Count; i++)
        {
            var s = rolled[i];
            if (gains.Update(s.Index, listener, right, up, out float db)) s.Player.VolumeDb = db;
            if (gains.PanChanged(s.Index, out float pan)) s.Player.PanningStrength = pan;
            if (gains.PastSilentChanged(s.Index, out bool past))
            {
                // a loop: stopped while silent, played again on the way back
                if (past) s.Player.StopVoice();
                // FMOD's event kept running while virtual: back where it is by now, at its full level (EventFadeIn.LoopPosition)
                else if (s.On && s.Player.Stream != null)
                    s.Player.PlayFrom(EventFadeIn.LoopPosition((clock - s.StartedAt) * s.Clip.Rate, s.LoopBegin, s.LoopEnd, s.Rate));
            }
        }
    }

    /// <summary>The nearest <paramref name="n"/> ambient players by the listener, with the gain now and the gain of the
    /// old falloff (Godot's inverse distance from 60 or the min, measured from the camera), for the live check.</summary>
    public string DescribeRolloff(System.Numerics.Vector3 listener, System.Numerics.Vector3 camera, int n)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in sounds.Values.OrderBy(s => System.Numerics.Vector3.Distance(listener, s.At)).Take(n))
        {
            float d = System.Numerics.Vector3.Distance(listener, s.At), dc = System.Numerics.Vector3.Distance(camera, s.At);
            float now = s.Clip.Rolloff != null ? s.Clip.Volume * s.Clip.Rolloff.GainAt(d) : s.Clip.Is2D ? s.Clip.Volume : float.NaN;
            var m = Ms2Godot.World.FieldPortals.ToMs2(s.Player.GlobalPosition);
            var ev = s.Clip.Event;
            sb.Append($"{s.Player.Name} {ev?.FullPath ?? s.Clip.Name} {(ev == null ? "?" : ev.Is3D ? "3d" : "2d")}{(ev?.IsSimple == true ? " simple" : "")} {s.Clip.Name} [{m.X:F0} {m.Y:F0} {m.Z:F0}] at {d:F0} (camera {dc:F0}): gain {now:F3} applied {Mathf.DbToLinear(s.Player.VolumeDb):F3}{(s.Clip.Rolloff != null && GetParent() is FieldAudio fa ? $" out {fa.Output(s.Player):F3}" : "")}{(s.Clip.Rolloff != null && s.On && gains.IsPast(s.Index) ? " stopped past silent" : "")}, "
                + $"old {s.Clip.Volume * FieldAudio.OldFalloff(dc, s.OldMin, s.OldMax):F3}; ");
        }
        return sb.ToString();
    }

    readonly Dictionary<FieldEntity, Sound> sounds = new();

    public void Build(FieldMap map)
    {
        foreach (var e in map.Entities)
        {
            if (!EnvironmentSounds.MadeAtLoad(e)) continue;
            Create(e);
        }
    }

    /// <summary>
    /// A trigger sound's AMB event (CSoundEventMgr::FUN_14177ce30 @0x14177ce30, soundeventmgr.cpp:1412-1460, from
    /// TriggerObjectSound::vfunc_2, triggeractioncli.cpp:583-589): an entity without a sound yet gets one when on (created,
    /// placed and left for the manager's update to start, StopOrReset(1)); one it has is stopped when off (StopOrReset(0))
    /// and set to start again when on. An entity's event name does not change here, so the branch that replaces a sound
    /// whose name differs (:1443-1451) is not reached.
    /// </summary>
    public void SetTriggerSound(FieldEntity e, bool on)
    {
        if (once.TryGetValue(e, out var o))
        {
            // one whose event still goes on stays as it is at a second on; one that ended or lost its voice starts again (StopOrReset(1))
            if (on) SetDue(o, !o.On || o.Due || !GoesOn(o));
            else { SetDue(o, false); (GetParent() as FieldAudio)?.StopEffectSound(o.Voice, false); o.Voice = 0; }
            o.On = on;
            return;
        }
        if (!sounds.TryGetValue(e, out var s))
        {
            if (on) Create(e);
            return;
        }
        // Off then on starts the event again. An on while it is already on reaches the client's event->start() too
        // (StopOrReset(1), soundeventmgr.cpp:733-736, then :1474-1478), but FMOD Ex leaves a playing event as it is: no
        // callbacks, the same channel and position, and the render the same as one without the second start until the
        // event's own random choices part the two (as they part two renders without it). So the player and its clock are kept.
        if (on && !s.On) s.StartedAt = clock;
        s.On = on;
        if (s.Clip.Rolloff is { } curve)
        {
            if (on) { gains.Set(s.Index, curve, s.Clip.Volume, s.At, stopsPastSilent: true, stereoCorrelation: s.Stereo.Correlation, leftShare: s.Stereo.LeftShare); Place(s); }
            else gains.Clear(s.Index);
        }
        if (!on) s.Player.StopVoice();
        else if (s.Player.Stream != null && !s.Player.Playing && !Past(s)) s.Player.PlayFrom(0);
    }

    /// <summary>Whether the entity has a sound and it is set to play (null: no sound).</summary>
    public bool? SoundOn(FieldEntity e) => sounds.TryGetValue(e, out var s) ? s.On : once.TryGetValue(e, out var o) ? o.On : null;

    /// <summary>The entity's player, or null.</summary>
    public AudioStreamPlayer3D PlayerOf(FieldEntity e) => sounds.TryGetValue(e, out var s) ? s.Player : null;

    void Create(FieldEntity e)
    {
        var id = e.Get("soundEventID");
        if (string.IsNullOrEmpty(id)) return;
        var ev = library.FindEvent(id);
        if (ev == null) { Log.Add($"{e.Name}: event {id} not found"); return; }
        var pos = FieldBuilder.ToGodotPoint(e.Position);
        if (ev.DefLoops is { Length: > 0 } loops && !loops[0]) { CreateOnce(e, id, pos); return; }
        var clip = library.ResolveEvent(id);
        if (clip == null) return;   // a silence picked: the loop is of nothing
        float max = clip.MaxDistance > 0 ? clip.MaxDistance : (float)e.Number("SoundRadius", 1500);
        float min = clip.MinDistance > 0 ? clip.MinDistance : 60;
        var player = new AmbientVoice
        {
            Name = e.Name, Position = pos, VolumeDb = Mathf.LinearToDb(clip.Volume), PitchScale = clip.Rate, Bus = SoundBuses.Of(clip),
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance, UnitSize = min, MaxDistance = max,
        };
        var sound = sounds[e] = new Sound { Player = player, Clip = clip, At = new(pos.X, pos.Y, pos.Z), OldMin = min, OldMax = max };
        if (clip.Rolloff is { } curve)
        {
            // Godot's attenuation, max distance fade and filter off: the curve is the gain, and the loop is stopped past its
            // silent distance (FieldAudio.Rolloff.cs)
            player.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled;
            player.MaxDistance = Player3DOutput.CurveMaxDistance(curve);
            player.AttenuationFilterDb = Player3DOutput.CurveFilterDb;
            sound.Index = rolled.Count;
            gains.Set(sound.Index, curve, clip.Volume, sound.At, stopsPastSilent: true);
            rolled.Add(sound);
            Place(sound);
        }
        else if (clip.Is2D)
        {
            // a 2D event: FMOD neither attenuates nor pans it, and the client starts every environment sound with no range
            // check (CSoundEventMgr::StartEnvironmentSounds @0x14177d230, soundeventmgr.cpp:1465-1481), so it is heard
            // across the field at its own volume
            player.AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled;
            player.MaxDistance = 0;
            player.AttenuationFilterDb = 0;   // Godot shelves the highs by the volume too (Player3DOutput)
            player.PanningStrength = 0;
        }
        // else Godot's inverse distance and pan: a 3D event with no curve, which MS2's data has none of (DistanceRolloffTests)
        AddChild(player);
        Count++;
        Live++;
        Log.Add($"{e.Name} at {pos} -> {id} = {clip.Name} vol {clip.Volume:F2} range {min}..{max}");
        var key = (clip.Name, clip.Event?.FadeIn ?? 0);
        if (!decoded.TryGetValue(key, out var task)) decoded[key] = task = Task.Run(() =>
        {
            var pcm = SafeDecode.Try(clip, () => EventLoopPcm.Open(clip.Mp3, key.Item2), out var failure);
            if (failure != null) EngineCalls.Warn(failure);
            return pcm;
        });
        task.ContinueWith(t =>
        {
            if (t.IsFaulted || t.Result == null) return;
            var pcm = t.Result;
            if (closed) { pcm.Release(); return; }   // the field left while it decoded: no start will take its bytes
            started.Enqueue(() => Start(sound, key, pcm));
        });
    }

    /// <summary>The clips decoded on the pool threads, started on the main thread (<see cref="_Process"/>): a pool thread makes
    /// no engine call, since one finishing during the quit reached the engine's teardown (see FieldAudio).</summary>
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> started = new();

    /// <summary>Persistent root host that ramps outgoing field ambient players down smoothly on field leave instead of
    /// hard-killing them mid-waveform (worldservice_1.cpp:10008, soundeventmgr.cpp:1014-1025). Zero per-frame allocations.</summary>
    sealed partial class FadeOutHost : Node
    {
        struct DyingVoice
        {
            public AmbientVoice Voice;
            public float StartLinear;
            public float Elapsed;
            public float Duration;
        }

        readonly List<DyingVoice> dying = new();

        public FadeOutHost() { Name = "AmbientFadeOut"; }

        public void Adopt(AmbientVoice voice, float startLinear, float duration)
        {
            voice.Bus = SoundBuses.Master;
            voice.VolumeDb = startLinear <= 1e-6f ? -80f : Mathf.LinearToDb(startLinear);
            AddChild(voice);
            dying.Add(new DyingVoice { Voice = voice, StartLinear = startLinear, Elapsed = 0f, Duration = duration });
        }

        public void DropAll()
        {
            for (int i = 0; i < dying.Count; i++)
            {
                var v = dying[i].Voice;
                if (v != null && IsInstanceValid(v)) { v.StopVoice(); v.QueueFree(); }
            }
            dying.Clear();
        }

        public override void _EnterTree()
        {
            fadeHostQueued = false;
            fadeHostExited = false;
            DetachFadeRootExit();
        }

        public override void _ExitTree()
        {
            fadeHostQueued = false;
            fadeHostExited = true;
            DetachFadeRootExit();
            DropAll();
        }

        public void StopAllNow()
        {
            for (int i = 0; i < dying.Count; i++)
            {
                var v = dying[i].Voice;
                if (v != null && IsInstanceValid(v)) v.StopVoice();
            }
            dying.Clear();
        }

        public override void _Process(double delta)
        {
            if (dying.Count == 0) return;
            float dt = (float)GameClock.Real(delta);
            bool muted = Ms2.Formats.Options.SoundMix.Shared.Muted(Ms2.Formats.Options.SoundFades.EnvironmentCategory);
            for (int i = dying.Count - 1; i >= 0; i--)
            {
                var d = dying[i];
                if (d.Voice == null || !IsInstanceValid(d.Voice))
                {
                    dying.RemoveAt(i);
                    continue;
                }
                d.Elapsed += dt;
                if (Ms2.Formats.Options.SoundFades.StepExitRamp(d.StartLinear, d.Elapsed, d.Duration, muted, out float linear))
                {
                    d.Voice.VolumeDb = Mathf.LinearToDb(linear);
                    dying[i] = d;
                }
                else
                {
                    d.Voice.StopVoice();
                    d.Voice.QueueFree();
                    dying.RemoveAt(i);
                }
            }
        }
    }

    static FadeOutHost fadeHost;
    static bool fadeHostQueued;
    static bool fadeHostExited;
    static Window fadeHostRoot;

    static void DetachFadeRootExit()
    {
        if (fadeHostRoot != null && IsInstanceValid(fadeHostRoot))
            fadeHostRoot.TreeExiting -= OnFadeRootExiting;
        fadeHostRoot = null;
    }

    static void OnFadeRootExiting()
    {
        DetachFadeRootExit();
        if (!fadeHostQueued || fadeHost == null || !IsInstanceValid(fadeHost) || fadeHost.IsInsideTree()) return;
        fadeHostQueued = false;
        var host = fadeHost;
        fadeHost = null;
        host.StopAllNow();
        host.Free();
    }

    static FadeOutHost EnsureFadeOutHost(Window root)
    {
        if (fadeHost != null && IsInstanceValid(fadeHost))
        {
            if (fadeHost.IsInsideTree() || fadeHostQueued) return fadeHost;
            if (fadeHostExited) return null;   // host already exited with root on quit
        }
        fadeHost = new FadeOutHost();
        fadeHostQueued = true;
        fadeHostExited = false;
        DetachFadeRootExit();
        fadeHostRoot = root;
        root.TreeExiting += OnFadeRootExiting;
        root.CallDeferred(Node.MethodName.AddChild, fadeHost);
        return fadeHost;
    }

    /// <summary>Stops and frees any dying ambient voices carried from a previous field (e.g. warmup cleanup or quit).</summary>
    public static void DropFading()
    {
        if (fadeHost != null && IsInstanceValid(fadeHost)) fadeHost.DropAll();
    }

    /// <summary>On field leave, carry playing ambient voices onto <see cref="FadeOutHost"/> for a smooth fade-out
    /// (CSoundEventMgr::FadeOutEnvironmentSounds @0x14177b940, worldservice_1.cpp:10008), instead of hard-cutting
    /// mid-waveform. <see cref="FadeOutHost"/> is created lazily on the first leave with a playing voice; on quit
    /// (root no longer in tree), voices free directly with the field.</summary>
    public override void _ExitTree()
    {
        Live -= Count;
        Count = 0;
        // a loop no emitter started (its players left, or its start was still queued) gives its buffer back to the shelf
        // instead of to the GC; a decode still running gives it back when it ends (closed)
        closed = true;
        FadeOutOnLeave();
        foreach (var task in decoded.Values)
            if (task.IsCompletedSuccessfully) task.Result?.Release();
        decoded.Clear();
    }

    /// <summary>The level a leaving ambient voice starts its fade at on Master: its own volume times its bus chain
    /// (environment, or combat then effect for an effect-slot combat sound). Master's background scale goes on applying
    /// after the move to Master, so it is not counted here.</summary>
    public static float FadeStartLinear(float volumeDb, StringName bus) => Mathf.DbToLinear(volumeDb) * SoundBuses.ChainGain(bus);

    void FadeOutOnLeave()
    {
        if (GetTree()?.Root is not { } root || !root.IsInsideTree()) return;
        FadeOutHost host = null;
        int carried = 0;
        foreach (var s in sounds.Values)
        {
            var p = s.Player;
            if (p == null || !IsInstanceValid(p) || p.Stream == null || !s.On || Past(s)) continue;
            if (!p.Playing && !p.StreamPaused) continue;
            float startLinear = FadeStartLinear(p.VolumeDb, p.Bus);
            if (startLinear <= 1e-6f) continue;
            host ??= EnsureFadeOutHost(root);
            if (host == null) return;
            RemoveChild(p);
            host.Adopt(p, startLinear, Ms2.Formats.Options.SoundFades.EnvironmentFadeOutSeconds);
            carried++;
        }
        if (carried > 0 && Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"audio: fading out {carried} ambient players over {Ms2.Formats.Options.SoundFades.EnvironmentFadeOutSeconds * 1000:F0} ms");
    }

    /// <summary>Set when the node left with its field: a decode that ends after it gives its buffer straight back.</summary>
    volatile bool closed;

    /// <summary>The real seconds this node has processed, for where a loop's event is (<see cref="Sound.StartedAt"/>): FMOD's
    /// channel runs on the mixer's time, which the game's time scale does not reach (<see cref="GameClock.Real"/>).</summary>
    double clock;

    public override void _Process(double delta)
    {
        clock += GameClock.Real(delta);
        while (started.TryDequeue(out var start)) start();
        if (due > 0) StartOnce();
    }

    /// <summary>A curve sound's volume for the listener now, and which side of its silent distance it is on.</summary>
    void Place(Sound s)
    {
        if (GetParent() is FieldAudio fa && fa.HasListener && gains.Update(s.Index, new(fa.ListenerAt.X, fa.ListenerAt.Y, fa.ListenerAt.Z),
            new(fa.ListenerRight.X, fa.ListenerRight.Y, fa.ListenerRight.Z), new(fa.ListenerUp.X, fa.ListenerUp.Y, fa.ListenerUp.Z), out float db))
            s.Player.VolumeDb = db;
        if (gains.PanChanged(s.Index, out float pan)) s.Player.PanningStrength = pan;   // FMOD's pan level (Player3DOutput)
    }

    /// <summary>A curve sound past its silent distance: not played until the listener comes back.</summary>
    bool Past(Sound s) => s.Clip.Rolloff != null && gains.IsPast(s.Index);

    /// <summary>The decoded loop played: <paramref name="pcm"/>'s bytes with the event's fade-in on its first pass, looping
    /// over its loop range (<see cref="EventFadeIn"/>), in the one stream of its <paramref name="key"/>; a long loop from its
    /// frames (<see cref="EventLoopPcm.Stream"/>), the same samples, each emitter reading its own place. A stereo clip's
    /// curve volume and panning strength are set again for its channels (Player3DOutput).</summary>
    void Start(Sound s, (string, int) key, EventLoopPcm pcm)
    {
        var p = s.Player;
        if (!GodotObject.IsInstanceValid(p) || !p.IsInsideTree()) return;   // the field changed or quit while the clip decoded
        AudioStreamWav wav = null;
        if (pcm.Stream == null && !streams.TryGetValue(key, out wav))
        {
            streams[key] = wav = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = pcm.Channels == 2, MixRate = pcm.Rate,
                LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopBegin = pcm.LoopBegin, LoopEnd = pcm.LoopEnd,
            };
            WavData.Set(wav, pcm.Bytes);
            pcm.Release();   // the stream holds its own copy; the loop's other emitters take the stream
        }
        var stereo = pcm.Stereo;
        s.Stereo = stereo;
        (s.LoopBegin, s.LoopEnd, s.Rate, s.StartedAt) = (pcm.LoopBegin, pcm.LoopEnd, pcm.Rate, clock);
        if (s.Clip.Rolloff != null && !float.IsNaN(stereo.Correlation) && gains.Has(s.Index)) { gains.SetStereo(s.Index, stereo.Correlation, stereo.LeftShare); Place(s); }
        bool play = s.On && !Past(s);
        if (pcm.Stream is { } loop)
        {
            if (play) p.PlayLoop(loop, pcm.FadeFrames);
            else p.HoldLoop(loop, pcm.FadeFrames);
        }
        else if (play) p.PlayWav(wav);
        else p.Stream = wav;
    }
}
