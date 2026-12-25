using System;
using System.Collections.Generic;
using Godot;
using Ms2.Audio;

namespace Ms2Godot;

/// <summary>
/// The UI sounds' players for the session: CEffectService::PlaySystemSound @0x1411a5a60 (effectservice.cpp:1288) plays each
/// system sound on its own FMOD channel, and those channels outlive the world. The dialogs a field move closes
/// (WorldUnLoadComplete -> CloseClosableDialogs; UIDialog::vfunc_68 -> vfunc_67 -> FUN_141924190, uidialog.cpp:620/:382)
/// ask for dialog_close while the old field is being freed, so the players live on a node that outlives the field (the
/// flow, or the HUD without one; <see cref="Ensure"/>) instead of the field's <see cref="FieldAudio"/>, and a request
/// between two fields still plays. The field's audio binds the sound bank and the tables at each open
/// (<see cref="Bind"/>); the clips and their decoded streams are kept for the bank.
/// </summary>
public partial class UiAudio : Node
{
    /// <summary>The session's UI audio (null until <see cref="Ensure"/>, and again once its node leaves the tree).</summary>
    public static UiAudio Instance { get; private set; }

    /// <summary>The UI players (FMOD's channels for the system sounds).</summary>
    public const int PlayerCount = 6;

    readonly AudioStreamPlayer[] players = new AudioStreamPlayer[PlayerCount];
    readonly bool[] looping = new bool[PlayerCount];
    /// <summary>The session's one pool of event instances and voices (<see cref="UiEventLimits"/>): the players below, the handle
    /// sounds of <see cref="FieldAudio.PlayEventHandle"/> and the field's 3D effect sounds share it, as the client's one event
    /// system does.</summary>
    internal readonly UiEventLimits EventLimits = new();
    /// <summary>The one clock of <see cref="EventLimits"/>, in seconds: advanced here once a frame, read by both paths.</summary>
    public double AudioClock { get; private set; }
    /// <summary>The <see cref="EventLimits"/> ticket of each player's sound (0: none).</summary>
    readonly int[] playerTicket = new int[PlayerCount];
    /// <summary>Each player's stop for <see cref="UiEventLimits.Bind"/>, made once (a sound's bind makes no closure).</summary>
    readonly Action[] playerStop = new Action[PlayerCount];
    int next;
    SoundLibrary library;
    SystemSoundTable systemSounds;
    Ms2.Formats.World.CooltimeTable cooltimes;
    /// <summary>Each UI event's clips (<see cref="SoundLibrary.ResolveEventClips"/>), resolved at its first play and kept for
    /// the bound bank: a click picks one as <see cref="SoundLibrary.ResolveEvent"/> does without looking the event up again.
    /// A null value keeps an event that resolves to nothing.</summary>
    readonly Dictionary<string, SoundClip[]> clips = new();
    /// <summary>The UI rows' streams by wave, fade-in and loop, decoded for their first play and kept for the bound bank (a
    /// null value keeps a wave that cannot be decoded). Only the short ones (<see cref="KeepsStream"/>) and the ones
    /// <see cref="PredecodeHud"/> decoded ahead, whatever their length.</summary>
    readonly Dictionary<(string, int, bool), AudioStreamWav> streams = new();

    /// <summary>The HUD keys' waves (<see cref="PredecodeHud"/>) decoded on a pool thread, as the main thread's steps
    /// (<see cref="_Process"/>, on only while some are on their way).</summary>
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> predecoded = new();
    /// <summary>The <see cref="streams"/> keys <see cref="PredecodeHud"/> has on the pool thread.</summary>
    readonly HashSet<(string, int, bool)> predecoding = new();
    /// <summary>The keys of <see cref="PredecodeSounds"/>' waves on their way: a play of one waits for the batch's decode
    /// instead of decoding the wave a second time.</summary>
    readonly HashSet<(string, int, bool)> awaited = new();
    /// <summary>A wave on a pool thread for the plays that wait for it (<see cref="WithStream"/>). <see cref="Batch"/>: it is
    /// one of <see cref="awaited"/>'s.</summary>
    sealed class Decoding
    {
        public bool Keep, Batch;
        public readonly List<Action<AudioStreamWav>> Plays = new(1);
        public void Play(AudioStreamWav wav) { foreach (var p in Plays) p(wav); }
    }
    readonly Dictionary<(string, int, bool), Decoding> decodings = new();
    /// <summary>A wave's bytes for <see cref="FieldAudio.EventStream(int, int, byte[], bool, int, int)"/>; no data for a wave that cannot be decoded.</summary>
    readonly record struct Baked(byte[] Data, int Rate, int Channels, int Begin, int End)
    {
        public AudioStreamWav Stream(bool loops) => Data == null ? null : FieldAudio.EventStream(Rate, Channels, Data, loops, Begin, End);
    }
    /// <summary><see cref="PredecodeHud"/>'s batches: a bank change or the leave makes the ones on their way stale, so their
    /// late results are dropped and do not turn <see cref="_Process"/> off while the current batch is on its way.</summary>
    readonly PredecodeBatches batches = new();
    /// <summary>The UI streams <see cref="PredecodeHud"/> decoded ahead, for the checks.</summary>
    internal int StreamsPredecoded;

    /// <summary>The largest PCM a kept UI stream may hold. The clicks and the dialog sounds are 9 to 22 KB; the table also
    /// has jingles and event voice lines of 1 to 33 s (up to 5.5 MB of PCM each, about 136 of the 164 MB that one
    /// character's rows would keep), mostly played once: those are decoded for each play, as the voice lines are.</summary>
    internal const int KeptStreamBytes = 256 * 1024;

    /// <summary>Whether <paramref name="clip"/>'s stream is kept: its PCM, by the bank sample's length, rate and channels, is
    /// at most <see cref="KeptStreamBytes"/>.</summary>
    internal static bool KeepsStream(SoundClip clip) =>
        clip.Seconds * clip.Frequency * Math.Max(1, clip.Channels) * 2 <= KeptStreamBytes;

    static (string, int, bool) StreamKey(SoundClip clip) => (clip.Name, clip.Event?.FadeIn ?? 0, clip.Loops);

    public UiAudio()
    {
        Name = "UiAudio";
        ProcessMode = ProcessModeEnum.Always;
        for (int i = 0; i < players.Length; i++)
        {
            players[i] = new AudioStreamPlayer { Name = "Ui" + i };
            AddChild(players[i]);
            int slot = i;
            playerStop[i] = () => { if (IsInstanceValid(players[slot])) players[slot].Stop(); };
            // the sound ended on the mixer's clock: its event instance is free (FMOD frees it when the event stops, not at a
            // length worked out beforehand); a player already taken by a newer sound keeps that sound's ticket
            players[i].Finished += () =>
            {
                if (players[slot].Playing) return;
                EventLimits.Release(playerTicket[slot]);
                playerTicket[slot] = 0;
            };
        }
    }

    /// <summary>The session's UI audio, made as a child of <paramref name="host"/> when there is none. The flow and the HUD
    /// make it as they start; a field's audio opened without either (a check, the probe) makes its own, which goes with it.
    /// Sets the UI's sound player (<see cref="Ms2.Ui.UiSound.Player"/>).</summary>
    public static UiAudio Ensure(Node host)
    {
        if (Instance == null || !IsInstanceValid(Instance))
        {
            Instance = new UiAudio();
            host.AddChild(Instance);
        }
        Ms2.Ui.UiSound.Player = PlayRequest;
        return Instance;
    }

    public override void _Ready() => SetProcess(true);   // the pool's clock runs the whole session

    public override void _ExitTree()
    {
        // the batch on its way stops at its next wave, and what it made is dropped now, not with the node
        batches.Renew();
        predecoded.Clear();
        predecoding.Clear();
        awaited.Clear();
        decodings.Clear();
        if (Instance == this) Instance = null;
    }

    public override void _Process(double delta)
    {
        AudioClock += delta;
        EventLimits.StopDue(AudioClock);   // a doNotStop stop that came due: the owner stops its own sound
        while (predecoded.TryDequeue(out var built)) built();
    }

    /// <summary>The field audio's bank and tables (FieldAudio.Open): a new bank drops the kept clips and streams.</summary>
    internal void Bind(SoundLibrary bank, SystemSoundTable table, Ms2.Formats.World.CooltimeTable cool)
    {
        if (bank != library)
        {
            clips.Clear(); streams.Clear(); predecoding.Clear(); awaited.Clear(); batches.Renew();
            // a play asked before the change still sounds, but its wave is not kept for the new bank; one that waits for the
            // batch just dropped does not
            foreach (var d in decodings.Values) { d.Keep = false; if (d.Batch) d.Play(null); }
            decodings.Clear();
        }
        library = bank;
        if (table != null) systemSounds = table;
        if (cool != null) cooltimes = cool;
        Ms2.Ui.UiSound.Requested = Ms2Godot.Net.LiveSession.LiveCheck ? LogRequest : null;
        PredecodeHud();
    }

    /// <summary>
    /// The waves of the HUD's own system sounds (<see cref="Ms2.Ui.UiSound.HudKeys"/>: the dialogs' open and close,
    /// the click, the message box's, the quest updates', the low health voice, ...) for the local player's gender and job, decoded on a pool
    /// thread and kept in <see cref="streams"/> as their first play would keep them, so that play does not decode in its
    /// frame. Each field open asks again (the player's job is known from the first field's own user on); a wave kept or on
    /// its way is not decoded twice. A play that comes first has the wave decoded for itself (<see cref="WithStream"/>). The cool time is not used (<see cref="SoundPath"/> uses it at the play).
    /// </summary>
    void PredecodeHud() => PredecodeHud(Ms2.Ui.UiSound.HudKeys);
    internal void PredecodeHud(IReadOnlyList<string> keys) => Predecode(keys, wait: false);

    /// <summary>
    /// The short waves of a field's own system sounds (<paramref name="keys"/>: the sale sign popup's on a field with a sale
    /// post), decoded on the pool thread as <see cref="PredecodeHud"/>'s are. A play that comes before the decode has landed
    /// starts when it lands, so the wave is decoded once.
    /// </summary>
    public void PredecodeSounds(IReadOnlyList<string> keys) => Predecode(keys, wait: true);

    /// <summary><see cref="PredecodeHud"/> and <see cref="PredecodeSounds"/>: the waves of <paramref name="keys"/> not kept or
    /// on their way yet, in one batch; with <paramref name="wait"/> only the short ones, and their plays take the batch's
    /// results.</summary>
    void Predecode(IReadOnlyList<string> keys, bool wait)
    {
        if (library == null || systemSounds == null) return;
        var (gender, job, off) = CurrentOwner();
        List<(SoundClip Clip, (string, int, bool) Key)> todo = null;
        foreach (var name in keys)
        {
            var path = systemSounds.Resolve(name, gender, job, off);
            if (path == null) continue;
            if (!clips.TryGetValue(path, out var found)) clips[path] = found = library.ResolveEventClips(path);
            if (found == null) continue;
            foreach (var clip in found)
            {
                if (clip == null || wait && !KeepsStream(clip)) continue;   // a HUD key's wave is kept at any length
                var key = StreamKey(clip);
                if (streams.ContainsKey(key)) continue;
                if (wait) awaited.Add(key);
                if (predecoding.Add(key)) (todo ??= new()).Add((clip, key));
            }
        }
        if (todo == null) return;
        int batch = batches.Start(todo.Count);
        SetProcess(true);
        System.Threading.Tasks.Task.Run(() =>
        {
            int made = 0;
            foreach (var (clip, key) in todo)
            {
                if (batches.Stale(batch)) break;
                made++;
                var baked = Bake(clip);
                predecoded.Enqueue(() => KeepPredecoded(batch, clip, key, baked));
            }
            int skipped = todo.Count - made;
            if (skipped > 0) predecoded.Enqueue(() => batches.Skip(batch, skipped));
        });
    }

    /// <summary><see cref="PredecodeHud"/>'s main-thread step: the wave's stream into <see cref="streams"/>, unless its batch
    /// went stale since (a bank change: the new bank's own ask decodes its waves; the leave) or a play came first.</summary>
    void KeepPredecoded(int batch, SoundClip clip, (string, int, bool) key, Baked baked)
    {
        if (!batches.Land(batch)) return;
        predecoding.Remove(key);
        awaited.Remove(key);
        if (!streams.TryGetValue(key, out var wav))
        {
            streams[key] = wav = baked.Stream(clip.Loops);
            StreamsPredecoded++;
            if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: ui predecoded {clip.Name}");
        }
        if (decodings.TryGetValue(key, out var d) && d.Batch) { decodings.Remove(key); d.Play(wav); }
    }

    /// <summary>A wave decoded with its fade-in, for a pool thread: the baked bytes only, not the decoded samples too. No data
    /// for a wave that cannot be decoded, so whatever waits for it goes on.</summary>
    static Baked Bake(SoundClip clip)
    {
        try
        {
            var pcm = SafeDecode.Decode(clip, out var failure);
            if (failure != null) EngineCalls.Warn(failure);
            if (pcm == null) return default;
            var data = EventFadeIn.Bytes(pcm, clip.Event?.FadeIn ?? 0, clip.Loops, out int begin, out int end);
            return new Baked(data, pcm.Rate, pcm.Channels, begin, end);
        }
        catch (Exception e)
        {
            EngineCalls.Warn($"ui decode {clip.Name}: {e.Message}");
            return default;
        }
    }

    /// <summary>
    /// <paramref name="play"/> on the main thread with <paramref name="clip"/>'s stream once a pool thread has decoded it, as
    /// FMOD loads an event's wave beside the game: the asking frame does not decode, the sound starts a frame or two later (a
    /// long line after its decode). Null for a wave that cannot be decoded. The plays of a wave on its way share its one
    /// decode; with <paramref name="keep"/> the stream stays in <see cref="streams"/>.
    /// </summary>
    internal void WithStream(SoundClip clip, bool keep, Action<AudioStreamWav> play)
    {
        var key = StreamKey(clip);
        if (decodings.TryGetValue(key, out var d)) { d.Keep |= keep; d.Plays.Add(play); return; }
        decodings[key] = d = new Decoding { Keep = keep, Batch = awaited.Contains(key) };
        d.Plays.Add(play);
        if (d.Batch) { StreamsTaken++; return; }   // the batch's decode lands it (KeepPredecoded)
        if (keep) StreamsDecodedForPlay++;
        System.Threading.Tasks.Task.Run(() =>
        {
            var baked = Bake(clip);
            predecoded.Enqueue(() => LandDecoding(clip, key, d, baked));
        });
    }

    /// <summary><see cref="WithStream"/>'s main-thread step: the stream kept when it is to be, then the plays.</summary>
    void LandDecoding(SoundClip clip, (string, int, bool) key, Decoding d, Baked baked)
    {
        if (decodings.TryGetValue(key, out var now) && now == d) decodings.Remove(key);
        if (!d.Keep) d.Play(baked.Stream(clip.Loops));
        else
        {
            if (!streams.TryGetValue(key, out var wav)) streams[key] = wav = baked.Stream(clip.Loops);   // a batch may have kept it since
            d.Play(wav);
        }
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: ui decoded {clip.Name} for {d.Plays.Count} play(s)");
    }

    /// <summary>Takes the main thread's steps until no play waits for its wave, for the checks.</summary>
    internal void LandPlays()
    {
        while (decodings.Count > 0)
            if (predecoded.TryDequeue(out var built)) built();
            else System.Threading.Thread.Sleep(1);
    }

    /// <summary>The plays that waited for a <see cref="PredecodeSounds"/> decode still on its way, for the checks.</summary>
    internal int StreamsTaken;
    /// <summary>The kept waves decoded for a play that found none, for the checks.</summary>
    internal int StreamsDecodedForPlay;

    /// <summary>The local player's gender and job group for the system sound rows (gender 0 and job 1 without one), and
    /// whether the job sounds are off (the KR region's disableJobSound, IsJobSoundDisabled @0x141260470).</summary>
    static (int Gender, int Job, bool JobSoundOff) CurrentOwner()
    {
        var me = Ms2Godot.Net.LiveSession.Instance?.Me.User;
        return (me?.Gender ?? 0, me?.JobCode ?? 1,
            (GameOptions.Current?.StatusOption?.RegionKr ?? false) && GameOptions.SoundFlag.DisableJobSound);
    }

    /// <summary>UI player <paramref name="i"/>, for the checks.</summary>
    internal AudioStreamPlayer Player(int i) => players[i];
    /// <summary>The FEV event a system sound key plays (cooltime not used), for the checks; null when nothing plays.</summary>
    internal Ms2.Audio.FevEvent EventOf(string key, string arg = "")
    {
        var p = systemSounds?.Find(key, arg);
        if (p == null || library == null) return null;
        var (gender, job, off) = CurrentOwner();
        var path = systemSounds.Resolve(key, gender, job, off, arg);
        return path == null ? null : library.FindEvent(path);
    }
    /// <summary>The kept stream of a system sound key's first wave (cooltime not used), for the checks; null when none is
    /// kept.</summary>
    internal AudioStreamWav KeptStream(string key)
    {
        if (systemSounds?.Find(key, "") == null || library == null) return null;
        var (gender, job, off) = CurrentOwner();
        var path = systemSounds.Resolve(key, gender, job, off, "");
        var clip = path == null ? null : library.ResolveEventClips(path)?[0];
        return clip != null && streams.TryGetValue(StreamKey(clip), out var wav) ? wav : null;
    }
    /// <summary>The UI rows' streams decoded and kept so far, for the checks.</summary>
    internal int DecodedStreams => streams.Count;

    /// <summary>
    /// PlaySystemSound by the client's key (table/systemsound.xml: button_click, dialog_open, system_notice_error_warningBag, ...).
    /// The row's sound is the local player's gender and job group's (gender 0 and job 1 without one; SystemSoundTable.Resolve),
    /// with the job sounds off under the KR region's disableJobSound (IsJobSoundDisabled @0x141260470); a row with a
    /// cooltimeID plays only when CooltimeManager::Use lets it. Returns false when nothing is played.
    /// An event with a looping sound loops (FMOD keeps it until its handle is stopped); without a handle here it loops until
    /// the next UI sound takes its player (<see cref="Slot"/> takes a looping one first). Of the table's looping rows only the
    /// gacha machine's rolling sound is played, by <see cref="FieldAudio.PlayUiHandle"/>, which keeps its handle and stops
    /// it. The client keeps a looping sound playing whose handle was dropped; no looping row reaches this method, so that case
    /// cannot come up here.
    /// </summary>
    public bool Play(string key, string arg = "")
    {
        if (library == null || SoundPath(key, arg) is not { } path) return false;
        if (!clips.TryGetValue(path, out var found)) clips[path] = found = library.ResolveEventClips(path);
        var pick = found == null ? SoundPick.Nothing : library.Pick(path);
        var clip = pick.Plays ? found[pick.Wave] : null;
        if (clip == null) return found != null && !pick.Plays;   // its silence was picked: played, with nothing to hear
        // a sound the event's limit fails plays nothing and returns false, as the client's PlaySystemSound returns 0 when the
        // event cannot be had (getEvent fails, so the effect is not made)
        bool played = PlayClip(clip, keep: KeepsStream(clip) || streams.ContainsKey(StreamKey(clip)), pick.Volume, pick.Rate);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: event {path} -> {clip.Name} volume {clip.Volume * pick.Volume:F2} rate {pick.Rate:F3}{(clip.Loops ? " loops" : "")}{(played ? "" : " not played")}");
        return played;
    }

    /// <summary>PlaySystemSound's event path for a key (null when nothing plays), its cool time used.</summary>
    internal string SoundPath(string key, string arg)
    {
        var p = systemSounds?.Find(key, arg);
        if (p == null) return null;
        var (gender, job, off) = CurrentOwner();
        var path = systemSounds.Resolve(key, gender, job, off, arg);
        if (path == null) return null;
        if (p.CooltimeId != 0 && cooltimes != null && !cooltimes.Use((int)p.CooltimeId, System.Environment.TickCount64)) return null;
        return path;
    }

    /// <summary>A 2D sound on a UI player. With <paramref name="keep"/> its stream is decoded once per wave and kept, so a
    /// repeated click neither decodes nor makes a stream; without it (a voice line, mostly played once) it is decoded for
    /// this play only. A wave not kept yet plays when its decode lands (<see cref="WithStream"/>). <paramref name="volume"/>
    /// and <paramref name="rate"/> are the play's own, on top of the clip's (a kept clip's pick). False when nothing plays.</summary>
    internal bool PlayClip(SoundClip clip, bool keep, float volume = 1f, float rate = 1f)
    {
        volume *= clip.Volume;
        rate *= clip.Rate;
        int ticket = AdmitEvent(clip, volume, rate);
        if (ticket == 0) return false;
        if (keep && streams.TryGetValue(StreamKey(clip), out var wav)) return PlayStream(wav, clip, ticket, volume, rate);
        return PlayWhenDecoded(clip, keep, ticket, volume, rate);
    }

    /// <summary>The first play of a wave: on its way it holds its event instance; one stolen or stopped meanwhile stays silent.
    /// (Apart from <see cref="PlayClip"/>, whose kept plays make no closure.)</summary>
    bool PlayWhenDecoded(SoundClip clip, bool keep, int ticket, float volume, float rate)
    {
        if (!IsInsideTree()) { EventLimits.Release(ticket); return false; }
        WithStream(clip, keep, wav => { if (EventLimits.SlotOf(ticket) >= 0) PlayStream(wav, clip, ticket, volume, rate); });
        return true;
    }

    bool PlayStream(AudioStreamWav wav, SoundClip clip, int ticket, float volume, float rate)
    {
        if (wav == null) { EventLimits.Release(ticket); return false; }
        int slot = Slot();
        if (slot < 0) { EventLimits.Release(ticket); return false; }
        var player = players[slot];
        EventLimits.Release(playerTicket[slot]);   // the sound this player was cut off from
        playerTicket[slot] = ticket;
        EventLimits.Bind(ticket, playerStop[slot]);
        looping[slot] = clip.Loops;   // a looping event plays until the next UI sound takes its player
        player.Stream = wav;
        player.VolumeDb = Mathf.LinearToDb(volume);
        player.PitchScale = rate;
        player.Bus = SoundBuses.Of(clip);
        if (Ms2Godot.Net.LiveSession.LiveCheck) FieldAudio.LogGain("ui", clip, volume, player.Bus);
        player.Play();
        return true;
    }

    /// <summary>The <see cref="EventLimits"/> ticket of a new UI sound at <paramref name="volume"/> and playback rate
    /// <paramref name="rate"/>, 0 when its event's limit fails it.</summary>
    internal int AdmitEvent(SoundClip clip, float volume, float rate)
    {
        var ev = clip.Event;
        double now = AudioClock;
        // the sound's own end (its player's Finished, a stop, a newer sound taking the player) frees the instance; the clip length
        // plus UiEventLimits.Backstop only frees one whose end never came
        int ticket = EventLimits.Admit(ev, volume, clip.Seconds / rate + UiEventLimits.Backstop, clip.Loops, now);
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"audio: ui event {ev?.FullPath ?? clip.Name} max {ev?.MaxPlaybacks} behavior {ev?.MaxPlaybacksBehavior} "
                     + (ticket == 0 ? "failed" : "plays") + $", {EventLimits.SoundingOf(ev, now)} of the event sounding");
        return ticket;
    }

    /// <summary>The UI player the next sound takes: one holding a looping sound first, then a free one, then the oldest;
    /// -1 while this node is out of the tree.</summary>
    int Slot()
    {
        if (!IsInsideTree()) return -1;
        for (int i = 0; i < players.Length; i++)
            if (looping[i] && players[i].Playing) return i;
        for (int i = 0; i < players.Length; i++)
        {
            int k = (next + i) % players.Length;
            if (!players[k].Playing) { next = (k + 1) % players.Length; return k; }
        }
        int oldest = next;
        next = (oldest + 1) % players.Length;
        return oldest;
    }

    /// <summary>The gains of the UI players playing now, for the live check.</summary>
    internal void DescribeGains(System.Text.StringBuilder sb)
    {
        foreach (var u in players)
            if (u.Playing) sb.Append($"ui bus {u.Bus} {SoundBuses.BusGain(u.Bus):F2}; ");
    }

    /// <summary>The UI's PlaySystemSound (<see cref="Ms2.Ui.UiSound.Player"/>): the session's <see cref="Play"/>.</summary>
    static readonly Func<string, string, bool> PlayRequest = (key, arg) => Instance?.Play(key, arg) == true;

    /// <summary>The live check's log of every UI sound request (<see cref="Ms2.Ui.UiSound.Requested"/>).</summary>
    static readonly Action<string, string> LogRequest = (key, arg) =>
        GD.Print($"audio: ui sound request {key}{(arg.Length == 0 ? "" : $" ({arg})")}{(Ms2.Ui.UiSound.Dialog is { } d ? $" from {d}" : "")}");
}
