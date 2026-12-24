using Godot;
using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// Sound of a loaded field, after CSoundEventMgr::PlayMusic / SetMusicParameter / OnMusicCallback and the fielddata
/// &lt;bgm&gt; entry: the field's table/fielddata.xml entry names a music cue and parameter (&lt;bgm id="35" param="5"/&gt;);
/// MusicController drives the cue's segment graph (intro, loop, bridge/intermission transitions via parameter 5, one-shots)
/// and boss combat BGM switching. Voice banks follow GameOptions.Voice (CSoundService @0x1417aea70, soundservice.cpp:418-433).
/// </summary>
public partial class FieldAudio : Node, World.ITriggerSounds, FieldAudio.IMusicReceiver
{
    public const string UiClickWave = "System_Button_click_01";   // MS2Sound_System.fsb, the client's button click

    /// <summary>The audio of the field in the tree; null from the moment that field leaves it (a field change, the exit)
    /// until the next field's audio opens, so a sound asked for during the load (a party sound, an effect, an option save)
    /// plays nowhere instead of reaching the freed players.</summary>
    public static FieldAudio Instance { get; private set; }

    /// <summary>The music cue playing now, as a next field's load start sees it (<see cref="ReadAheadFieldBgm"/>): the
    /// carried one between two fields' audio (<see cref="CarriedMusic"/>), else the open audio's while its music plays; 0 when
    /// none plays. Stopped music (the launcher's, a field's StopMusic) leaves the session's music controller naming its last
    /// cue, but that cue's next start reads its segment again. Main thread.</summary>
    internal static int PlayingCue() =>
        carriedMusic?.BgmCue ?? (Instance is { } i && IsInstanceValid(i) && i.MusicPlaying ? i.BgmCue : 0);

    public override void _EnterTree()
    {
        lock (poolGate) poolClosed = false;
    }

    public override void _ExitTree()
    {
        // close the pool side first: a decode that finishes after this point makes no engine call (see poolGate)
        lock (poolGate) poolClosed = true;
        // the reader stops before its next list or clip; what waits for it or for the main thread is dropped now, not with the node
        toPredecode.Clear();
        predecoded.Clear();
        lock (playedFirst) playedFirst.Clear();
        PlayDecodes.Report("field leave");
        CarryMusic();
        musicSink.Close();
        UnchainAll();
        ReleaseUiHandles();
        GiveCarriedLine();
        FreeVoices3d();
        if (Instance == this) Instance = null;
        // the field's voices free with it, looping ones too: none outlives its field
        int made = made3d;
        Live3dPlayers -= made3d;
        made3d = 0;
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"audio: field audio leaves: {lastPlaying3d} 3d playing on its last frame, {Looping3d} looping, {made} 3d players made, "
                + $"{LoopsStoppedWithNode} loops stopped with their node, {LoopsTaken} loops taken, {Live3dPlayers} 3d players live after");
    }

    SoundLibrary library;
    SystemSoundTable systemSounds;
    HitSoundTable hitSounds;
    PackSet dataPacks;
    EventSoundTable eventSounds;
    PitchSoundTable pitchSounds;
    TriggerVoiceTable triggerVoices;
    Ms2.Formats.World.EffectSkipTable effectSkip => dataPacks != null ? EffectSkip(dataPacks) : null;
    Ms2.Formats.World.CooltimeTable cooltimes;
    float volumeOtherPc = Ms2.Formats.World.EffectSkipTable.VolumeOtherPcDefine;
    /// <summary>VolumeOtherPc times the "other players' volume" option (<see cref="Ms2.Formats.Options.SoundMix.OtherPlayersScale"/>), the
    /// relation-3 factor of every sound event at a place (CEffectService::FUN_1411a5110, effectservice.cpp:1336).</summary>
    float OtherPcVolume => volumeOtherPc * Ms2.Formats.Options.SoundMix.Shared.OtherPlayersScale;
    public SoundLibrary Library => library;
    public MusicController MusicState { get; private set; }
    public BossBgmTracker BossBgm { get; private set; }
    public AmbientSounds Ambient { get; set; }
    public FootstepSounds Footsteps { get; private set; }
    // the music voices and their state are not readonly: the next field's audio takes them (CarryMusic, AdoptMusic)
    MusicVoice[] musicPlayers = new MusicVoice[MusicCrossfade.SlotCount];
    MusicCrossfade crossfade = new();
    MusicPlaybackGuard playbackGuard = new();
    /// <summary>The music segments decoded and built on the pool threads, as the main thread's steps (run first in
    /// <see cref="_Process"/>): the cue map and the play stay on the main thread. Lives on a shared sink so in-flight
    /// decodes transfer cleanly across <see cref="CarryMusic"/> / <see cref="AdoptMusic"/> without capturing a leaving
    /// <see cref="FieldAudio"/> instance.</summary>
    interface IMusicReceiver
    {
        void OnSegmentDecoded(int gen, MusicCue cue, MusicSegment seg, SegmentAudio entry, int crossfadeMs, ulong promptUsec);
        void OnAdvanceDecodeFailed(int gen);
        void OnPredecoded(int gen, int segmentId, SegmentAudio entry);
        void OnOutgoingDecoded(int slot, int slotGen, MusicSegment seg, SegmentAudio entry);
        void OnOutgoingDecodeFailed(int slot, int slotGen);
    }

    sealed class MusicDecodeSink
    {
        public readonly object Gate = new();
        public bool Closed;
        public int Running;
        public readonly System.Collections.Concurrent.ConcurrentQueue<Action<IMusicReceiver>> Ready = new();

        public void Close()
        {
            lock (Gate) Closed = true;
            while (Ready.TryDequeue(out _)) { }
        }
    }

    MusicDecodeSink musicSink = new();
    /// <summary>Guards every engine call a pool thread makes (the stream build, the decode warning): it runs under this lock
    /// only while <see cref="poolClosed"/> is false, and <see cref="_ExitTree"/> sets the flag under the same lock. A decode
    /// still running at the quit then never reaches the engine: before this, one finished into the engine's teardown and
    /// crashed the exit (SIGSEGV, exit 139) about one run in three. Godot leaves the tree (SceneTree::finalize, from
    /// OS_LinuxBSD::run) before Main::cleanup frees the script languages, the servers and the message queue, so once
    /// the flag is set no pool call can follow them.</summary>
    readonly object poolGate = new();
    bool poolClosed;
    SoundMusicEffectState soundMusicFade = new();
    /// <summary>Per music slot: the FEV volume of the segment it plays (one per <see cref="MusicCrossfade.SlotCount"/>).</summary>
    float[] slotSegmentVolume = System.Linq.Enumerable.Repeat(1f, MusicCrossfade.SlotCount).ToArray();
    /// <summary>The session's UI players (<see cref="UiAudio"/>), bound to this field's bank in <see cref="Open"/>.</summary>
    UiAudio ui;
    /// <summary>The UI players (<see cref="UiAudio.PlayerCount"/>).</summary>
    public const int UiPlayerCount = UiAudio.PlayerCount;
    /// <summary>UI player <paramref name="i"/> (null before <see cref="Open"/>), for the checks.</summary>
    internal AudioStreamPlayer UiPlayer(int i) => ui?.Player(i);
    /// <summary>The waves decoded and kept so far: the 3D voices' and the UI rows' (<see cref="UiAudio"/>), for the checks.</summary>
    internal int DecodedStreams => decoded.Count + (ui?.DecodedStreams ?? 0);
    MusicSegment activeSegment;
    double audioClock;
    /// <summary>The real seconds this node has processed (<see cref="GameClock.Real"/>): FMOD's channel runs on the mixer's
    /// time, which the game's time scale does not reach (CMainSystem::SetTimeScale scales the game clock alone,
    /// mainsystem.cpp:218), so a loop's event position is counted on it (<see cref="EventFadeIn.LoopPosition"/>).</summary>
    double loopClock;
    float categoryMusicVolume = 1f;
    string bgmName;
    /// <summary>A music segment ready to play: a bank payload longer than <see cref="StreamOverSeconds"/> as its frames
    /// (<see cref="Mpeg"/>, played as it goes, <see cref="StreamFeed"/>), anything else as its decoded PCM's stream
    /// (<see cref="Wav"/>). Seconds, Rate and Channels are the whole segment's.</summary>
    sealed class SegmentAudio
    {
        public SoundClip Clip;
        public AudioStreamWav Wav;
        public MpegStream Mpeg;
        public bool SelfLoop;
        public double Seconds;
        public int Rate, Channels;
        /// <summary>When the pool thread made it ready (<see cref="System.Diagnostics.Stopwatch"/> ticks): a cue start's log
        /// splits its delay into that pool work and the wait for the main thread's next frame.</summary>
        public long ReadyTicks;

        /// <summary>Starts <paramref name="voice"/> on the segment from <paramref name="from"/> seconds.</summary>
        public void Play(MusicVoice voice, double from = 0)
        {
            if (Mpeg != null) voice.PlayStream(Mpeg, SelfLoop, from);
            else voice.PlayWav(Wav, from);
        }
    }
    /// <summary>The length over which a bank payload plays from its frames: the field's segments (10-30 MB of PCM each, a
    /// tenth of that as frames) hold only their payload, and a cue's voice starts once the frame offsets are read (no
    /// decode ahead; the client streams the segment too). A shorter one is decoded whole.</summary>
    const double StreamOverSeconds = 4.0;
    Dictionary<int, SegmentAudio> cueSegments = new();
    /// <summary>The previous cue's decoded segments while its voices fade out: an outgoing voice whose segment ends in
    /// the fade goes on into its next segment (<see cref="ChainOutgoing"/>), as FMOD's segment player does.</summary>
    Dictionary<int, SegmentAudio> outgoingSegments = new();
    int outgoingGeneration = -1;
    /// <summary>Per music slot: the segment it plays, whether that is the current cue's, whether its Finished goes to
    /// <see cref="OnSlotFinished"/> (a segment that does not loop on itself), its handler (made once in Open), and a
    /// count that drops an outgoing chain's decode once the slot has moved on.</summary>
    MusicSegment[] slotSegment = new MusicSegment[MusicCrossfade.SlotCount];
    bool[] slotCurrentCue = new bool[MusicCrossfade.SlotCount];
    readonly bool[] slotChained = new bool[MusicCrossfade.SlotCount];
    readonly Action[] slotFinished = new Action[MusicCrossfade.SlotCount];
    int[] slotGeneration = new int[MusicCrossfade.SlotCount];
    /// <summary>Per music slot: the decoded segment its player plays (null once the slot is stopped).</summary>
    SegmentAudio[] slotAudio = new SegmentAudio[MusicCrossfade.SlotCount];

    /// <summary>Music category volume, the client's CSoundEventMgr::m_fNowMusicVolume, multiplied onto the FEV-authored cue
    /// volume. The client sets it from the sound options (FUN_14125fe20, gameoptionstruct.cpp:2727: SetCategoryVolume(2,
    /// GetCategoryVolume(sound, 2)), gameoptionstruct.cpp:2757-2783), bgmSoundStep * mainSoundStep / 100 from the option
    /// store (<see cref="GameOptions"/>). Open sets it.</summary>
    public float MusicVolume { get; set; } = 1f;

    /// <summary>The sound options' volumes (FUN_14125fe20, gameoptionstruct.cpp:2727-2752, from the options dialog's save
    /// CGameOptionSoundDefault::vfunc_10 and at startup CGameOption::FUN_141243860, gameoption.cpp:1925): every category's
    /// volume and mute go to <see cref="SoundMix.Shared"/> and its buses (<see cref="SoundBuses"/>), which reach the playing
    /// sounds at once; SetCategoryVolume(2) also sets the music system's volume, applied to the playing cue here.</summary>
    public static void ApplyVolumes(Ms2.Formats.Options.SoundVolumes v)
    {
        Fades.Reapply(v);   // a running fade of 1 and 2 drops, unless a cut scene holds them out (SoundFades.HoldOut)
        VolumesApplied();
    }

    /// <summary>A fade in just started (<see cref="Ms2.Formats.Options.SoundFades.StartFadeIn"/> wrote its first frame, volume 0):
    /// the buses and the playing music take it in the same call, so the category is not heard at its full volume first.</summary>
    public static void FadeStarted() => VolumesApplied();

    static void VolumesApplied()
    {
        SoundBuses.Sync();
        Instance?.ApplyMusicVolume();
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: volumes {SoundBuses.Describe()} music volume {Ms2.Formats.Options.SoundMix.Shared.MusicVolume:F2}");
    }

    void ApplyMusicVolume(bool log = true)
    {
        categoryMusicVolume = Ms2.Formats.Options.SoundMix.Shared.MusicVolume;
        MusicVolume = categoryMusicVolume;
        ApplyPlayerGains();
        if (log) GD.Print($"audio: music volume {MusicVolume:F2}");
    }

    /// <summary>CSoundEventMgr's volume fades (m_mapFades), advanced each frame by <see cref="_Process"/> (CSoundEventMgr::Update
    /// -> UpdateFades, soundeventmgr.cpp:1055-1057).</summary>
    public static readonly Ms2.Formats.Options.SoundFades Fades = new(Ms2.Formats.Options.SoundMix.Shared, Ms2.Formats.Options.SoundFades.SystemClockMs);

    /// <summary>
    /// CSoundEventMgr::FadeInEnvironmentSounds (@0x14177b900, soundeventmgr.cpp:1004-1009, called from WorldService
    /// field load complete at worldservice_1.cpp:6929): ramps category 1 (environment) from 0 to the saved option
    /// volume over 1000 ms so map ambient sounds enter smoothly with no full-volume pop.
    /// </summary>
    public static void FadeInEnvironmentSounds()
    {
        var mix = Ms2.Formats.Options.SoundMix.Shared;
        var saved = Ms2.Formats.Options.SoundVolumes.From(GameOptions.Current.SoundOption, false, mix.AppActive);
        float target = saved.Category[Ms2.Formats.Options.SoundFades.EnvironmentCategory];
        Fades.FadeInEnvironment(target, Ms2.Formats.Options.SoundFades.EnvironmentFadeInMs);
        SoundBuses.Sync();
        if (Ms2Godot.Net.LiveSession.LiveCheck)
            GD.Print($"audio: environment fade in started (target {target:F2}, 1000 ms): {SoundBuses.Describe()}");
    }

    /// <summary>UICutSceneMovie::SetSoundFade's body (@0x14190f270, uicutscenemovie.cpp:197-213): the sound options are applied
    /// again (FUN_14125fe20 of the saved options), then categories 2 (bgm) and 1 (environment) fade out or in over 1000 ms.
    /// The fade out holds them out until the fade in (<see cref="Ms2.Formats.Options.SoundFades.HoldOut"/>): a bgm cue that
    /// starts during the movie, or a volume reapply then, stays silent. Deviation: the client's reapply gives bgm back once the
    /// 1 s fade is over (an instrument release, a map leave, the options apply); the hold keeps it out until the movie ends.
    /// The saved volumes keep bgm out while a nearby instrument plays (FUN_14125fe20's instrument refs, <see cref="InstrumentPlaying"/>).</summary>
    public static void CutSceneSoundFade(bool fade)
    {
        var mix = Ms2.Formats.Options.SoundMix.Shared;
        Fades.CutSceneFade(fade, Ms2.Formats.Options.SoundVolumes.From(GameOptions.Current.SoundOption, InstrumentPlaying(), mix.AppActive));
        VolumesApplied();
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: cut scene sound fade {(fade ? "out" : "in")} started: {SoundBuses.Describe()}");
    }

    /// <summary>A session that leaves with its movie's fade still out (no vfunc_53 ran) gives the categories back at once, so
    /// the next session's bgm is not held silent.</summary>
    public static void EndCutSceneHold()
    {
        if (Fades.EndCutSceneHold(Ms2.Formats.Options.SoundVolumes.From(GameOptions.Current.SoundOption, InstrumentPlaying(), Ms2.Formats.Options.SoundMix.Shared.AppActive)))
            VolumesApplied();
    }

    /// <summary>CInstrumentManager's refs > 0 (FUN_14125fe20 keeps bgm at 0 while a nearby instrument plays and
    /// OffBgmWhilePlayInstrument is on): set by the HUD's instrument watch, false without one.</summary>
    public static System.Func<bool> InstrumentPlaying = static () => false;

    double fadeLogClock;

    bool gateHold;

    /// <summary>
    /// The perf gate's music hold (HudScene.PerfGate.cs, a gate session only): from here on the playing segment never
    /// reaches its end. Where its last <see cref="MusicPlaybackGuard.PredecodeLeadSeconds"/> seconds start (the point the
    /// next segment's decode would start), it goes back to its start, so no segment switch (the next segment's decode on
    /// the pool threads, its first play on the main thread) lands in a measured window. The switch follows the music's
    /// own clock, the audio driver's wall time, not the gate's frames. The per-frame music work runs as before. The seek
    /// to the current position here compiles the seek before any window. The hold covers every busy music voice: an
    /// outgoing one (fading, or holding its gain after the incoming voice ended) goes back to its start the same way, so
    /// it neither chains into its next segment nor frees its slot in a window.
    /// </summary>
    public void GateHoldMusic()
    {
        gateHold = true;
        for (int i = 0; i < musicPlayers.Length; i++)
            if (crossfade.Busy(i) && musicPlayers[i] is { } p && IsInstanceValid(p) && p.Playing) p.PlayFrom(p.Position);
    }

    /// <summary>The gate hold for the voices the playback guard does not track: each outgoing voice, and the active one
    /// while the guard has no segment armed (a cue's decode, or a cue at the voice cap), goes back to its start where its
    /// last <see cref="MusicPlaybackGuard.PredecodeLeadSeconds"/> seconds start. A segment no longer than that lead is left
    /// to play: it would otherwise be sent back to its start every frame. Gate sessions only.</summary>
    void HoldUntrackedVoices()
    {
        bool holdActive = !playbackGuard.IsSegmentActive;
        for (int i = 0; i < musicPlayers.Length; i++)
        {
            if ((i == crossfade.ActiveSlot && !holdActive) || !crossfade.Busy(i)) continue;
            var p = musicPlayers[i];
            if (p == null || !p.Playing || p.Stream == null) continue;
            // the whole segment's length (a streamed voice's generator has none)
            double length = slotAudio[i]?.Seconds ?? p.Stream.GetLength();
            if (length > MusicPlaybackGuard.PredecodeLeadSeconds && p.Position >= length - MusicPlaybackGuard.PredecodeLeadSeconds)
                p.PlayFrom(0);
        }
    }

    public int BgmCue { get; private set; }
    public string BgmName => bgmName;
    public bool MusicPlaying
    {
        get
        {
            foreach (var p in musicPlayers)
                if (p?.Playing ?? false) return true;
            return false;
        }
    }
    public bool MusicCrossfading => crossfade.IsFading;
    public bool SoundMusicFading => soundMusicFade.IsFading;
    public double MusicPosition => musicPlayers[crossfade.ActiveSlot]?.Position ?? 0;

    /// <summary>The scripted live run's music trace (MS2_LIVE_COMBAT_STEP music): while set, every frame of a crossfade, and
    /// the frame it ends on, prints the busy music slots' crossfade gains, segments and play state.</summary>
    public bool TraceMusicGains { get; set; }
    /// <summary>The sound clock the fades run on, in ms (the trace's time).</summary>
    public double AudioClockMs => audioClock * 1000;

    void LogMusicGains()
    {
        var line = new System.Text.StringBuilder($"audio: bgm gains {AudioClockMs:F0} ms active {crossfade.ActiveSlot}");
        for (int i = 0; i < musicPlayers.Length; i++)
            if (crossfade.Busy(i)) line.Append($" | {i} {crossfade.Gain(i):F3} seg {slotSegment[i]?.Id.ToString() ?? "-"} {(musicPlayers[i] is { Playing: true } ? "playing" : "stopped")}");
        GD.Print(line.ToString());
    }

    /// <summary>The Data/Sound folder under the client's Data folder; null when there is none.</summary>
    public bool Open(string dataDir, PackSet packs = null)
    {
        Instance = this;
        ui = UiAudio.Ensure(this);   // the flow's or the HUD's; this node's own only without either
        var dir = PackSet.ResolveDirectory(dataDir, "Sound");
        if (dir == null || PackSet.ResolveFile(dir, "MS2Sound.fev") == null)
        {
            GD.PushWarning("audio: no Sound/MS2Sound.fev under " + dataDir);
            return false;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // the saved volumes, as the client applies them at startup (CGameOption::FUN_141243860, gameoption.cpp:1925)
        var mix = Ms2.Formats.Options.SoundMix.Shared;
        mix.Apply(Ms2.Formats.Options.SoundVolumes.From(GameOptions.Current.SoundOption, false, mix.AppActive));
        Fades.ReassertHolds();   // a field build during a cut scene movie keeps its bgm and environment out (SoundFades.HoldOut)
        SoundBuses.Sync();
        categoryMusicVolume = mix.MusicVolume;
        MusicVolume = categoryMusicVolume;
        library = SoundLibrary.Shared(dir, GameOptions.Voice);
        // One MusicController for the session (CSoundEventMgr singleton; resets only at shutdown, worldservice_1.cpp:10583, soundeventmgr.cpp:1036).
        MusicState = MusicController.Shared(library.Fev);
        // a random part's soundEvent children are made only when FMOD has their event (CSoundEventEffectParam::vfunc_2)
        var fev = library.Fev;
        Ms2.Formats.World.EffectRandom.SoundEventFound = p => EffectSoundParam.Made(fev, p.SoundGroup, p.SoundEvent, p.JobEvents?.Values);
        GD.Print($"audio: MS2Sound.fev ready in {sw.ElapsedMilliseconds} ms: {library.Fev.Banks.Count} banks (voice {library.LanguageName}), {library.Fev.Defs.Count} sound definitions, {library.Fev.EventCount} events in {library.Fev.Groups.Count} groups, {library.Fev.CueIds.Count()} music cues");
        GD.Print($"audio: music volume {MusicVolume:F2}");
        if (packs != null)
        {
            systemSounds = SystemSounds(packs);
            hitSounds = HitSounds(packs);
            dataPacks = packs;
            eventSounds = EventSounds(packs);
            pitchSounds = PitchSounds(packs);
            triggerVoices = TriggerVoices(packs);
            _ = EffectSkip(packs);
            cooltimes = Cooltimes(packs);
            try { volumeOtherPc = World.FieldContents.Constants(packs).Float("VolumeOtherPc", Ms2.Formats.World.EffectSkipTable.VolumeOtherPcDefine); }
            catch (Exception ex) { GD.PushWarning("audio: constants: " + ex.Message); }
        }
        ui.Bind(library, systemSounds, cooltimes);
        for (int i = 0; i < musicPlayers.Length; i++)
        {
            musicPlayers[i] = new MusicVoice { Name = "Music" + (char)('A' + i), Bus = SoundBuses.Music };
            AddChild(musicPlayers[i]);
            int slot = i;
            slotFinished[i] = () => OnSlotFinished(slot);
        }
        AdoptMusic();
        return true;
    }

    /// <summary>
    /// The music of the session, which a field change does not stop. The client's music is CSoundEventMgr's, a singleton
    /// the map load never stops: WorldService::LoadMap starts the new map's music through FUN_141bc7b80(0)
    /// (worldservice_1.cpp:3368, :4852-4873), which calls PlayMusic(bgm, 0, 0x80, 0) only when the map has a bgm, and
    /// PlayMusic (@0x14177c100, soundeventmgr.cpp:1151-1203) prompts a cue only when it is another one (or forced). So the
    /// cue playing goes on through a field change: on its own when the new map's bgm is the same cue (a character switch on
    /// the select screen loads the select map again) or the map has none, into the new cue's crossfade otherwise.
    /// Here each field's audio frees with its field, so the playing voices move out first: a field's audio leaving the
    /// tree with music playing hands its players (parked under <see cref="MusicVoices"/>, where they go on playing) and
    /// their slot state to the next field's audio, which takes them when it opens (<see cref="AdoptMusic"/>).
    /// </summary>
    sealed class CarriedMusic
    {
        public MusicVoice[] Players;
        public MusicCrossfade Crossfade;
        public MusicPlaybackGuard Guard;
        public MusicSegment[] Segment;
        public bool[] CurrentCue;
        public int[] Generation;
        public SegmentAudio[] Audio;
        public float[] Volume;
        public int ChainedMask;
        public Dictionary<int, SegmentAudio> CueSegments, OutgoingSegments;
        public int OutgoingGeneration;
        public MusicSegment ActiveSegment;
        public string BgmName;
        public int BgmCue;
        public bool GateHold;
        public MusicDecodeSink Sink;
        public SoundLibrary Library;
        public MusicController MusicState;
        public SoundMusicEffectState SoundMusicFade;
        public double AudioClock;
        public float CategoryMusicVolume;
        public float MusicVolume;
    }
    static CarriedMusic carriedMusic;

    /// <summary>
    /// Persistent root node that hosts carried music voices while no field is open (during field loads and scene
    /// transitions). Mirrors CSoundEventMgr's process-wide music system (soundeventmgr.cpp:1151-1203, 1369-1386):
    /// steps active crossfades, triggers predecodes within the end lead, drains in-flight decodes, and chains
    /// finished non-looping intro segments into their loops while parked. Zero per-frame allocations.
    /// </summary>
    sealed partial class MusicCarrier : Node, IMusicReceiver
    {
        readonly Action[] slotFinished = new Action[MusicCrossfade.SlotCount];
        readonly bool[] slotChained = new bool[MusicCrossfade.SlotCount];
        /// <summary>The slots whose piece ended before this node joined the tree (it joins at the end of the frame that made it,
        /// <see cref="EnsureMusicVoices"/>): a player outside the tree starts nothing, so their next piece waits for
        /// <see cref="_Ready"/>. They stay chained and stopped, which <see cref="AdoptMusic"/> takes as ended too.</summary>
        int endedOutside;

        public MusicCarrier()
        {
            Name = "MusicVoices";
            for (int i = 0; i < slotFinished.Length; i++)
            {
                int slot = i;
                slotFinished[i] = () => OnSlotFinished(slot);
            }
        }

        public void Attach(CarriedMusic c)
        {
            endedOutside = 0;
            for (int i = 0; i < c.Players.Length; i++)
            {
                if ((c.ChainedMask & (1 << i)) == 0) continue;
                Chain(c, i);
            }
        }

        public void Detach(CarriedMusic c)
        {
            for (int i = 0; i < slotChained.Length; i++) Unchain(c, i);
        }

        public override void _EnterTree()
        {
            musicVoicesQueued = false;
            musicVoicesExited = false;
            DetachMusicRootExit();
        }

        /// <summary>The voices are in the tree with this node: the pieces that ended before go on.</summary>
        public override void _Ready()
        {
            int ended = endedOutside;
            endedOutside = 0;
            for (int i = 0; i < slotChained.Length; i++)
                if ((ended & (1 << i)) != 0 && slotChained[i]) OnSlotFinished(i);
        }

        public override void _ExitTree()
        {
            musicVoicesQueued = false;
            musicVoicesExited = true;
            DetachMusicRootExit();
            DropCarriedMusic();
        }

        public override void _Process(double delta)
        {
            if (carriedMusic is not { } c) return;
            while (c.Sink.Ready.TryDequeue(out var step)) step(this);
            // Re-check in case a queued callback or AdoptMusic cleared carriedMusic
            if (carriedMusic != c) return;
            c.AudioClock += delta;
            bool gainDirty = false;
            float mixVol = Ms2.Formats.Options.SoundMix.Shared.MusicVolume;
            if (mixVol != c.CategoryMusicVolume)
            {
                c.CategoryMusicVolume = mixVol;
                if (!c.SoundMusicFade.IsFading)
                {
                    c.MusicVolume = mixVol;
                    gainDirty = true;
                }
            }
            if (c.SoundMusicFade.IsFading)
            {
                c.SoundMusicFade.Tick(c.AudioClock, c.CategoryMusicVolume, out float fadedVol);
                c.MusicVolume = fadedVol;
                gainDirty = true;
            }
            var ap = c.Players[c.Crossfade.ActiveSlot];
            bool activePlaying = ap != null && IsInstanceValid(ap) && ap.Playing;
            double activePos = activePlaying ? ap.Position : 0.0;
            var tick = MusicCarryState.TickParked(c.Crossfade, c.Guard, (float)delta, activePos, activePlaying, c.GateHold);
            if (tick.StopMask != 0)
            {
                StopPlayers(c, tick.StopMask);
                if (!c.Crossfade.IsFading) { c.OutgoingSegments.Clear(); c.OutgoingGeneration = -1; }
            }
            if (tick.GainsDirty || gainDirty) ApplyGains(c);
            if (tick.RewindGateHold && activePlaying) ap.PlayFrom(0);
            else if (tick.PredecodeNext) PredecodeNext(c);
            if (c.GateHold && (c.Crossfade.HasOutgoing || !c.Guard.IsSegmentActive)) HoldUntracked(c);
        }

        void Chain(CarriedMusic c, int slot)
        {
            if (slotChained[slot] || c.Players[slot] is not { } p || !IsInstanceValid(p)) return;
            p.Ended += slotFinished[slot];
            slotChained[slot] = true;
            c.ChainedMask |= 1 << slot;
        }

        void Unchain(CarriedMusic c, int slot)
        {
            if (!slotChained[slot]) return;
            slotChained[slot] = false;
            if (c.Players[slot] is { } p && IsInstanceValid(p)) p.Ended -= slotFinished[slot];
        }

        void ApplyGains(CarriedMusic c)
        {
            for (int i = 0; i < c.Players.Length; i++)
                if (c.Crossfade.Busy(i)) ApplyGain(c, i);
        }

        static void ApplyGain(CarriedMusic c, int slot)
        {
            var p = c.Players[slot];
            if (p == null || !IsInstanceValid(p)) return;
            float linear = c.Volume[slot] * c.MusicVolume * c.Crossfade.Gain(slot);
            p.VolumeDb = linear <= 1e-6f ? -80f : Mathf.LinearToDb(linear);
        }

        void StopPlayers(CarriedMusic c, int mask)
        {
            for (int i = 0; i < c.Players.Length; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                Unchain(c, i);
                c.ChainedMask &= ~(1 << i);
                c.Segment[i] = null;
                c.CurrentCue[i] = false;
                c.Audio[i] = null;
                c.Generation[i]++;
                if (c.Players[i] is { } p && IsInstanceValid(p)) p.StopVoice();
            }
        }

        void ReleaseSlot(CarriedMusic c, int slot)
        {
            c.Crossfade.Release(slot);
            StopPlayers(c, 1 << slot);
        }

        void HoldUntracked(CarriedMusic c)
        {
            bool holdActive = !c.Guard.IsSegmentActive;
            for (int i = 0; i < c.Players.Length; i++)
            {
                if ((i == c.Crossfade.ActiveSlot && !holdActive) || !c.Crossfade.Busy(i)) continue;
                var p = c.Players[i];
                if (p == null || !IsInstanceValid(p) || !p.Playing || p.Stream == null) continue;
                double length = c.Audio[i]?.Seconds ?? p.Stream.GetLength();
                if (length > MusicPlaybackGuard.PredecodeLeadSeconds && p.Position >= length - MusicPlaybackGuard.PredecodeLeadSeconds)
                    p.PlayFrom(0);
            }
        }

        void OnSlotFinished(int slot)
        {
            if (carriedMusic is not { } c) return;
            if (!IsInsideTree()) { endedOutside |= 1 << slot; return; }
            Unchain(c, slot);
            c.ChainedMask &= ~(1 << slot);
            var action = MusicCarryState.OnParkedSlotFinished(c.CurrentCue[slot], c.Guard);
            if (action == MusicCarryState.ParkedAction.ChainOutgoing)
            {
                if (!ChainOutgoing(c, slot)) ReleaseSlot(c, slot);
                return;
            }
            if (action != MusicCarryState.ParkedAction.AdvanceActive) return;
            if (c.MusicState == null) return;
            var next = c.MusicState.AdvanceSegment();
            if (next == null) { c.ActiveSegment = null; ReleaseSlot(c, c.Crossfade.ActiveSlot); return; }
            if (c.CueSegments.ContainsKey(next.Id))
            {
                PlaySegment(c, c.MusicState.CurrentCue, next, 0);
                return;
            }
            var clip = c.Library?.ResolveSegment(next);
            if (clip == null) { c.ActiveSegment = null; ReleaseSlot(c, c.Crossfade.ActiveSlot); return; }
            int gen = c.Guard.Generation;
            var cue = c.MusicState.CurrentCue;
            DecodeSegmentInto(c.Sink, clip, MusicController.IsUnconditionalSelfLoop(next),
                entry => r => r.OnSegmentDecoded(gen, cue, next, entry, 0, 0),
                () => r => r.OnAdvanceDecodeFailed(gen));
        }

        void PredecodeNext(CarriedMusic c)
        {
            if (c.MusicState == null || c.Library == null) return;
            var next = c.MusicState.PeekNextSegment();
            if (next == null || c.CueSegments.ContainsKey(next.Id)) return;
            var clip = c.Library.ResolveSegment(next);
            if (clip == null) return;
            int gen = c.Guard.Generation;
            DecodeSegmentInto(c.Sink, clip, MusicController.IsUnconditionalSelfLoop(next),
                entry => r => r.OnPredecoded(gen, next.Id, entry), null);
        }

        bool ChainOutgoing(CarriedMusic c, int slot)
        {
            if (c.MusicState == null || c.Library == null || !c.Crossfade.Busy(slot)) return false;
            var next = c.MusicState.NextSegmentOf(c.Segment[slot]);
            if (next == null) return false;
            if (c.OutgoingSegments.TryGetValue(next.Id, out var entry) || c.CueSegments.TryGetValue(next.Id, out entry))
            {
                PlayOutgoing(c, slot, next, entry);
                return true;
            }
            var clip = c.Library.ResolveSegment(next);
            if (clip == null) return false;
            int sg = ++c.Generation[slot];
            DecodeSegmentInto(c.Sink, clip, MusicController.IsUnconditionalSelfLoop(next),
                decoded => r => r.OnOutgoingDecoded(slot, sg, next, decoded),
                () => r => r.OnOutgoingDecodeFailed(slot, sg));
            return true;
        }

        void PlayOutgoing(CarriedMusic c, int slot, MusicSegment seg, SegmentAudio entry)
        {
            var p = c.Players[slot];
            if (p == null || !IsInstanceValid(p)) return;
            c.Generation[slot]++;
            c.Segment[slot] = seg;
            c.Volume[slot] = entry.Clip.Volume;
            c.Audio[slot] = entry;
            ApplyGain(c, slot);
            c.MusicState.OnSegmentStarted();
            if (!MusicController.IsUnconditionalSelfLoop(seg)) Chain(c, slot);
            entry.Play(p);
            GD.Print($"audio: bgm parked outgoing slot {slot} seg {seg.Id} -> {entry.Clip.Name} at gain {c.Crossfade.Gain(slot):F3}{StreamNote(entry)}");
        }

        void PlaySegment(CarriedMusic c, MusicCue cue, MusicSegment seg, int crossfadeMs, ulong promptUsec = 0)
        {
            if (seg == null || !c.CueSegments.TryGetValue(seg.Id, out var entry)) return;
            bool hasActive = c.Crossfade.Busy(c.Crossfade.ActiveSlot);
            var (inSlot, stopMask, isCrossfading) = c.Crossfade.BeginTransition(crossfadeMs, hasActive);
            StopPlayers(c, stopMask);
            if (!isCrossfading) { c.OutgoingSegments.Clear(); c.OutgoingGeneration = -1; }
            if (inSlot < 0) { c.ActiveSegment = null; return; }
            c.ActiveSegment = seg;
            bool selfLoop = MusicController.IsUnconditionalSelfLoop(seg);
            c.Guard.OnSegmentPlaying(entry.Seconds, selfLoop);
            c.Volume[inSlot] = entry.Clip.Volume;
            c.BgmName = entry.Clip.Name;
            c.MusicState.OnSegmentStarted();
            var player = c.Players[inSlot];
            if (player == null || !IsInstanceValid(player)) return;
            Unchain(c, inSlot);
            c.ChainedMask &= ~(1 << inSlot);
            c.Generation[inSlot]++;
            c.Segment[inSlot] = seg;
            c.CurrentCue[inSlot] = true;
            c.Audio[inSlot] = entry;
            ApplyGains(c);
            if (!selfLoop) Chain(c, inSlot);
            entry.Play(player);
            GD.Print($"audio: bgm parked cue {cue.Id} seg {seg.Id} -> {entry.Clip.Name} ({entry.Seconds:F1} s, {entry.Rate} Hz, {entry.Channels} ch, loop={selfLoop}, xfade={crossfadeMs} ms, fading={isCrossfading}), playing={player.Playing}{StartDelay(promptUsec, entry)}{StreamNote(entry)}");
        }

        public void OnSegmentDecoded(int gen, MusicCue cue, MusicSegment seg, SegmentAudio entry, int crossfadeMs, ulong promptUsec)
        {
            if (carriedMusic is not { } c) return;
            if (!c.Guard.AcceptDecode(gen)) return;
            c.CueSegments[seg.Id] = entry;
            PlaySegment(c, cue, seg, crossfadeMs, promptUsec);
        }

        public void OnAdvanceDecodeFailed(int gen)
        {
            if (carriedMusic is not { } c) return;
            if (c.Guard.AcceptDecode(gen)) { c.ActiveSegment = null; ReleaseSlot(c, c.Crossfade.ActiveSlot); }
        }

        public void OnPredecoded(int gen, int segmentId, SegmentAudio entry)
        {
            if (carriedMusic is not { } c) return;
            var route = MusicCarryState.RoutePredecode(c.Guard, gen, c.OutgoingGeneration);
            if (route == MusicCarryState.DecodeRoute.Current) c.CueSegments[segmentId] = entry;
            else if (route == MusicCarryState.DecodeRoute.Outgoing) c.OutgoingSegments[segmentId] = entry;
        }

        public void OnOutgoingDecoded(int slot, int slotGen, MusicSegment seg, SegmentAudio entry)
        {
            if (carriedMusic is not { } c) return;
            if (c.Generation[slot] != slotGen || c.CurrentCue[slot] || !c.Crossfade.Busy(slot)) return;
            c.OutgoingSegments[seg.Id] = entry;
            PlayOutgoing(c, slot, seg, entry);
        }

        public void OnOutgoingDecodeFailed(int slot, int slotGen)
        {
            if (carriedMusic is not { } c) return;
            if (c.Generation[slot] == slotGen && !c.CurrentCue[slot]) ReleaseSlot(c, slot);
        }
    }

    /// <summary>Where the carried music voices play between two fields' audio: a node at the tree root that no scene
    /// change frees (created lazily on the first park in <see cref="CarryMusic"/>).</summary>
    static MusicCarrier musicVoices;
    static bool musicVoicesQueued;
    static bool musicVoicesExited;
    static Window musicVoicesRoot;

    static void DetachMusicRootExit()
    {
        if (musicVoicesRoot != null && IsInstanceValid(musicVoicesRoot))
            musicVoicesRoot.TreeExiting -= OnMusicRootExiting;
        musicVoicesRoot = null;
    }

    static void OnMusicRootExiting()
    {
        DetachMusicRootExit();
        if (!musicVoicesQueued || musicVoices == null || !IsInstanceValid(musicVoices) || musicVoices.IsInsideTree()) return;
        musicVoicesQueued = false;
        var carrier = musicVoices;
        musicVoices = null;
        if (carriedMusic is { } c)
        {
            carriedMusic = null;
            carrier.Detach(c);
            c.Sink?.Close();
        }
        carrier.Free();
    }

    MusicCarrier EnsureMusicVoices()
    {
        if (GetTree()?.Root is not { } root || !root.IsInsideTree()) return null;
        if (musicVoices != null && IsInstanceValid(musicVoices))
        {
            if (musicVoices.IsInsideTree() || musicVoicesQueued) return musicVoices;
            if (musicVoicesExited) return null;   // carrier already exited with root on quit
        }
        musicVoices = new MusicCarrier();
        musicVoicesQueued = true;
        musicVoicesExited = false;
        DetachMusicRootExit();
        musicVoicesRoot = root;
        root.TreeExiting += OnMusicRootExiting;
        root.CallDeferred(Node.MethodName.AddChild, musicVoices);
        return musicVoices;
    }

    /// <summary>
    /// The leave's half of the hand-over at once, while this audio is still in the tree, for the scene changes where the next
    /// audio opens before this one leaves or where no field follows at once. The login screen's audio is one of them: the
    /// client's music has one owner on the routes to and from the login screen too. CSceneStateLogin::OnEnter's
    /// WorldService::LoadMap(1) (scenestatelogin.cpp:92, worldservice_1.cpp:3309-3313) and the select map's LoadMap both
    /// reach FUN_141bc7b80 (worldservice_1.cpp:3368, :4852-4873), and that calls CSoundEventMgr::PlayMusic
    /// (@0x14177c100, soundeventmgr.cpp:1151-1203) on the singleton. PlayMusic prompts a cue only when it is another one, so
    /// the music crossfades into a different cue and goes on through the same one; it is never cut and started from 0.
    /// GameFlow calls this on the scene's audio before the login audio opens (select or a field -> login), and on the login
    /// audio before the select scene's field opens (login -> select). The voices then wait under <see cref="MusicVoices"/>
    /// for the next audio's <see cref="AdoptMusic"/>, as at a field change.
    /// </summary>
    public void HandOverMusic()
    {
        if (IsInsideTree()) CarryMusic();
    }

    /// <summary>The leave's half of the hand-over (<see cref="CarriedMusic"/>), from <see cref="_ExitTree"/>. Carries active
    /// music voices and any in-flight segment decode sink onto <see cref="MusicVoices"/> so playback, predecode and
    /// intro-to-loop chaining continue uninterrupted while the next field loads. Only stays behind when nothing is active
    /// or when there is no voice host (quit).</summary>
    void CarryMusic()
    {
        // a newer audio already holds the music (the login screen's opens before the old scene leaves, GameFlow.Go):
        // this field's voices free with it, else they would go on under the voice node beside the new cue
        if (Instance != this) return;
        // the players left the tree before this node: Godot pauses a player that leaves (StreamPaused), so Playing is false.
        // From HandOverMusic they are still in the tree and playing.
        bool held = false;
        foreach (var p in musicPlayers)
            if (p != null && IsInstanceValid(p) && (p.Playing || p.StreamPaused)) held = true;
        int decoding = System.Threading.Volatile.Read(ref musicSink.Running);
        int queued = musicSink.Ready.Count;
        if (!MusicCarryState.CanCarry(held, crossfade.Busy(crossfade.ActiveSlot), decoding, queued, hasVoiceHost: true))
            return;
        var voices = EnsureMusicVoices();
        if (!MusicCarryState.CanCarry(held, crossfade.Busy(crossfade.ActiveSlot), decoding, queued, voices != null))
        {
            if (held && voices == null)
                GD.Print($"audio: bgm cue {BgmCue} stays with its field: no voice node");
            return;
        }
        int chained = 0;
        for (int i = 0; i < slotChained.Length; i++) if (slotChained[i]) chained |= 1 << i;
        UnchainAll();
        DropCarriedMusic();
        carriedMusic = new CarriedMusic
        {
            Players = musicPlayers, Crossfade = crossfade, Guard = playbackGuard, Segment = slotSegment, CurrentCue = slotCurrentCue,
            Generation = slotGeneration, Audio = slotAudio, Volume = slotSegmentVolume, ChainedMask = chained,
            CueSegments = cueSegments, OutgoingSegments = outgoingSegments, OutgoingGeneration = outgoingGeneration,
            ActiveSegment = activeSegment, BgmName = bgmName, BgmCue = BgmCue, GateHold = gateHold,
            Sink = musicSink, Library = library, MusicState = MusicState, SoundMusicFade = soundMusicFade,
            AudioClock = audioClock, CategoryMusicVolume = categoryMusicVolume, MusicVolume = MusicVolume,
        };
        // the players left the tree with this node (paused, at their position), or leave it here (HandOverMusic); under the
        // voice carrier they play on from that position and keep chaining if a segment ends during the load
        foreach (var p in musicPlayers)
        {
            if (p == null || !IsInstanceValid(p)) continue;
            RemoveChild(p);
            voices.AddChild(p);
        }
        voices.Attach(carriedMusic);
        musicSink = new MusicDecodeSink();
        musicPlayers = new MusicVoice[MusicCrossfade.SlotCount];
        crossfade = new MusicCrossfade();
        playbackGuard = new MusicPlaybackGuard();
        soundMusicFade = new SoundMusicEffectState();
        slotSegment = new MusicSegment[MusicCrossfade.SlotCount];
        slotCurrentCue = new bool[MusicCrossfade.SlotCount];
        slotGeneration = new int[MusicCrossfade.SlotCount];
        slotAudio = new SegmentAudio[MusicCrossfade.SlotCount];
        cueSegments = new();
        outgoingSegments = new();
        activeSegment = null;
        GD.Print($"audio: bgm cue {carriedMusic.BgmCue} goes on past the field change ({carriedMusic.BgmName}, at {carriedMusic.Players[carriedMusic.Crossfade.ActiveSlot]?.Position ?? 0:F2} s)");
    }

    /// <summary>The open's half of the hand-over (<see cref="CarriedMusic"/>): the voices the last field's audio carried
    /// take this node's music slots, their players move here, and any in-flight decodes and active chains continue
    /// seamlessly. The music then follows this field's bgm as PlayMusic does (<see cref="PlayBgm"/>).</summary>
    void AdoptMusic()
    {
        if (carriedMusic is not { } c) return;
        carriedMusic = null;
        if (musicVoices != null && IsInstanceValid(musicVoices)) musicVoices.Detach(c);
        for (int i = 0; i < musicPlayers.Length; i++)
        {
            var own = musicPlayers[i];
            var p = c.Players[i];
            if (p == null || !IsInstanceValid(p)) continue;
            RemoveChild(own);
            own.QueueFree();
            p.GetParent()?.RemoveChild(p);
            AddChild(p);
            musicPlayers[i] = p;
        }
        musicSink.Close();
        musicSink = c.Sink;
        crossfade = c.Crossfade;
        playbackGuard = c.Guard;
        soundMusicFade = c.SoundMusicFade;
        audioClock = c.AudioClock;
        slotSegment = c.Segment;
        slotCurrentCue = c.CurrentCue;
        slotGeneration = c.Generation;
        slotAudio = c.Audio;
        slotSegmentVolume = c.Volume;
        cueSegments = c.CueSegments;
        outgoingSegments = c.OutgoingSegments;
        outgoingGeneration = c.OutgoingGeneration;
        activeSegment = c.ActiveSegment;
        bgmName = c.BgmName;
        BgmCue = c.BgmCue;
        if (c.GateHold) gateHold = true;
        if (soundMusicFade.IsFading) MusicVolume = c.MusicVolume;
        ApplyPlayerGains();
        for (int i = 0; i < musicPlayers.Length; i++)
        {
            if ((c.ChainedMask & (1 << i)) == 0) continue;
            Chain(i);
            if (musicPlayers[i] is { Playing: false }) OnSlotFinished(i);
        }
        GD.Print($"audio: bgm cue {BgmCue} carried over from the last field ({bgmName}, at {MusicPosition:F2} s)");
    }

    /// <summary>Frees carried music no field's audio took (a second leave before an open, or the quit's).</summary>
    public static void DropCarriedMusic()
    {
        if (carriedMusic is not { } c) return;
        carriedMusic = null;
        if (musicVoices != null && IsInstanceValid(musicVoices)) musicVoices.Detach(c);
        c.Sink?.Close();
        foreach (var p in c.Players)
            if (p != null && IsInstanceValid(p)) p.QueueFree();
    }

    static readonly PackCache<SystemSoundTable> systemSoundTables = new();

    /// <summary>table/systemsound.xml, parsed once per pack set: the client reads it once, in SoundPropertyMgr::Load
    /// (soundproperty.cpp:477, called at startup from ms2.cpp:1872), not per field. Null when the table cannot be read
    /// (warned once).</summary>
    static SystemSoundTable SystemSounds(PackSet packs)
    {
        if (systemSoundTables.TryGetValue(packs, out var t)) return t;
        try { t = SystemSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/systemsound.xml"))); }
        catch (Exception ex) { GD.PushWarning("audio: systemsound.xml: " + ex.Message); }
        systemSoundTables.AddOrUpdate(packs, t);
        return t;
    }


    static readonly PackCache<HitSoundTable> hitSoundTables = new();

    /// <summary>table/hitsound.xml, parsed once per pack set (SoundPropertyMgr::LoadHitSound, soundproperty.cpp:513, from the
    /// same startup Load). Null when the table cannot be read (warned once).</summary>
    static HitSoundTable HitSounds(PackSet packs)
    {
        if (hitSoundTables.TryGetValue(packs, out var t)) return t;
        try { t = HitSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/hitsound.xml"))); }
        catch (Exception ex) { GD.PushWarning("audio: hitsound.xml: " + ex.Message); }
        hitSoundTables.AddOrUpdate(packs, t);
        return t;
    }

    static readonly PackCache<TriggerVoiceTable> triggerVoiceTables = new();

    /// <summary>table/triggervoice.xml, parsed once per pack set (SoundPropertyMgr::LoadTriggerVoice, soundproperty.cpp:501, from the
    /// same startup Load). Null when the table cannot be read (warned once): no trigger voice plays.</summary>
    static TriggerVoiceTable TriggerVoices(PackSet packs)
    {
        if (triggerVoiceTables.TryGetValue(packs, out var t)) return t;
        try { t = TriggerVoiceTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/triggervoice.xml"))); }
        catch (Exception ex) { GD.PushWarning("audio: triggervoice.xml: " + ex.Message); }
        triggerVoiceTables.AddOrUpdate(packs, t);
        return t;
    }

    static readonly PackCache<EventSoundTable> eventSoundTables = new();

    /// <summary>table/eventsound.xml, parsed once per pack set (SoundPropertyMgr::LoadEventSound, soundproperty.cpp:591, from
    /// the same startup Load). Null when the table cannot be read (warned once).</summary>
    static EventSoundTable EventSounds(PackSet packs)
    {
        if (eventSoundTables.TryGetValue(packs, out var t)) return t;
        try { t = EventSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/eventsound.xml"))); }
        catch (Exception ex) { GD.PushWarning("audio: eventsound.xml: " + ex.Message); }
        eventSoundTables.AddOrUpdate(packs, t);
        return t;
    }

    static readonly PackCache<PitchSoundTable> pitchSoundTables = new();

    /// <summary>table/pitchsound.xml, parsed once per pack set (SoundPropertyMgr::LoadPitchSound, soundproperty.cpp:565, from the
    /// same startup Load). Null when the table cannot be read (warned once): no voice is pitched.</summary>
    static PitchSoundTable PitchSounds(PackSet packs)
    {
        if (pitchSoundTables.TryGetValue(packs, out var t)) return t;
        try { t = PitchSoundTable.Parse(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/pitchsound.xml"))); }
        catch (Exception ex) { GD.PushWarning("audio: pitchsound.xml: " + ex.Message); }
        pitchSoundTables.AddOrUpdate(packs, t);
        return t;
    }

    // Per-packSet cache of EffectSkipTables indexed by graphic quality (0..7) so live quality changes reload immediately.
    static readonly PackCache<Ms2.Formats.World.EffectSkipTable[]> effectSkipTables = new();
    static readonly PackCache<string> effectOptionXmls = new();

    /// <summary>Table/effectOption.xml for the graphic quality (EffectSkipMgr::LoadOption, effectskipmgr.cpp:181), read once per
    /// pack set as the client reads it once. Null when the table cannot be read (warned once): nothing is skipped by view.</summary>
    // one per data set for the session: a cooldown outlives a field change (CCooltimeManager::GetInstance)
    static readonly PackCache<Ms2.Formats.World.CooltimeTable> cooltimeTables = new();

    static Ms2.Formats.World.CooltimeTable Cooltimes(PackSet packs)
    {
        if (cooltimeTables.TryGetValue(packs, out var t)) return t;
        try
        {
            var root = Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", "table/cooltimetable.xml")).Root;
            t = Ms2.Formats.World.CooltimeTable.From(root == null ? [] : Ms2.Ui.FeatureElements.Collect(packs, root, "v", "cooltimeID"));
        }
        catch (Exception ex) { GD.PushWarning("audio: CooltimeTable.xml: " + ex.Message); }
        cooltimeTables.AddOrUpdate(packs, t);
        return t;
    }

    public static Ms2.Formats.World.EffectSkipTable EffectSkip(PackSet packs)
    {
        if (packs == null) return null;
        int q = System.Math.Clamp(GameOptions.Current.GraphicOption.Quality, 0, 7);
        if (!effectSkipTables.TryGetValue(packs, out var byQuality) || byQuality == null)
        {
            byQuality = new Ms2.Formats.World.EffectSkipTable[8];
            effectSkipTables.AddOrUpdate(packs, byQuality);
        }
        var t = byQuality[q];
        if (t == null)
        {
            if (!effectOptionXmls.TryGetValue(packs, out var xml))
            {
                try { xml = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", "table/effectoption.xml")); }
                catch (Exception ex) { GD.PushWarning("audio: effectOption.xml: " + ex.Message); }
                effectOptionXmls.AddOrUpdate(packs, xml);
            }
            if (xml != null)
            {
                try { t = Ms2.Formats.World.EffectSkipTable.Parse(xml, q); }
                catch (Exception ex) { GD.PushWarning("audio: effectOption.xml: " + ex.Message); }
            }
            byQuality[q] = t;
        }
        if (t != null) t.DistanceScale = Ms2.Formats.Options.ViewDistanceOptions.EffectDistanceScale(Settings.ViewDistance);
        return t;
    }

    /// <summary>
    /// CEffectService::PlayHitSound @0x1411a5580 (effectservice.cpp:1355): the hit sound table's pick for the attack and
    /// defence materials (<paramref name="rand"/> s_random's Tausworthe number), played as "ms2sound/sound/attack/hit/%08d"
    /// at <paramref name="position"/> through FUN_1411a5110's checks (<see cref="Ms2.Formats.World.EffectSkipTable.SoundEventVolume"/>:
    /// the pet options of the object relation <paramref name="kind"/>, the sound row's view distance from
    /// <paramref name="viewer"/>, the camera's actor, and VolumeOtherPc for relation 3) at <paramref name="volume"/>; no id
    /// plays nothing. Returns whether a sound played. CEffectService::IsEnabled is always true here (only the developer
    /// dialog turns it off, uidevelopdialog.cpp:378).
    /// </summary>
    public bool PlayHitSound(int attack, int defence, int kind, Vector3 position, float volume, Vector3? viewer, Func<uint> rand)
    {
        int id = hitSounds?.Get(attack, defence, rand) ?? 0;
        if (id == 0) return false;
        var status = GameOptions.Current?.StatusOption;
        float v = Ms2.Formats.World.EffectSkipTable.SoundEventVolume(effectSkip, kind, ToNumerics(position), viewer is { } e ? ToNumerics(e) : null,
            volume, OtherPcVolume, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideMyPet ?? false);
        if (v < 0 || !PlayEventAt(HitSoundTable.EventPath(id), position, 0, v)) return false;
        HitSoundsPlayed++;
        return true;
    }

    static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// CEffectService::FUN_1411a5110 @0x1411a5110 (effectservice.cpp:1321) at volume 1: the event <paramref name="path"/>
    /// ("group/name") at <paramref name="position"/> through the checks of the object kind <paramref name="kind"/>
    /// (<see cref="Ms2.Formats.World.EffectSkipTable.SoundEventVolume"/>). Returns whether a sound played.
    /// </summary>
    public bool PlaySoundEvent(string path, int kind, Vector3 position, Vector3? viewer)
    {
        var status = GameOptions.Current?.StatusOption;
        float v = Ms2.Formats.World.EffectSkipTable.SoundEventVolume(effectSkip, kind, ToNumerics(position), viewer is { } e ? ToNumerics(e) : null,
            1f, OtherPcVolume, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideMyPet ?? false);
        return v >= 0 && PlayEventAt(path, position, 0, v);
    }

    /// <summary>
    /// CEffectService::FUN_1411a5110 @0x1411a5110 (effectservice.cpp:1321) with no transform (the birthday greeting's call,
    /// uibirthdaycarddialog.cpp, kind 1): the object kind's visibility and the other players' volume scale apply, the view test
    /// does not (it runs only for a transform, :1328-1335), and the event is not placed. The event is a 2D one, neither attenuated
    /// nor panned (<see cref="SetAttenuation"/>), so it plays from the listener (<see cref="Viewer"/>, the origin with none).
    /// </summary>
    public bool PlaySoundEventNoPlace(string path, int kind)
    {
        var status = GameOptions.Current?.StatusOption;
        float v = Ms2.Formats.World.EffectSkipTable.SoundEventVolume(null, kind, System.Numerics.Vector3.Zero, null,
            1f, OtherPcVolume, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideMyPet ?? false);
        return v >= 0 && PlayEventAt(path, Viewer?.Invoke() ?? Vector3.Zero, 0, v);
    }

    /// <summary>
    /// CEffectService::PlayEventVoice @0x1411a5770 (effectservice.cpp:1371): the event voice of <paramref name="type"/> for a
    /// PC of <paramref name="gender"/> and <paramref name="jobGroup"/> (<see cref="EventSoundTable.VoicePath"/>; the job sound
    /// is off with the KR region and the character option's disableJobSound, IsJobSoundDisabled @0x141260470), played through
    /// FUN_1411a5110 at <paramref name="position"/> (the PC's vfunc_18) at volume 1 with the object kind's checks. Returns the
    /// event path asked for, null when the table gives none.
    /// <paramref name="soundPitch"/> is the PC's sound pitch (PCBase::GetSoundPitch, <see cref="Ms2.Ui.Skills.AdditionalBuffList.SoundPitch"/>),
    /// FUN_1411a5110's last argument, the sound effect's object code (SetObjectCode): the voice event's start looks it up in
    /// Table/pitchSound.xml (SoundPropertyMgr::FindPitch, soundeventmgr.cpp:476-480) when the event's group holds
    /// "ms2sound/sound/voice", and the event is started with that pitch and unit (FUN_14177b3d0 :939-967, Event::setPitch;
    /// <see cref="PitchSoundTable.Factor"/>). 0, or an id the table lacks, plays the voice as recorded.
    /// </summary>
    public string PlayEventVoice(int type, int gender, int jobGroup, bool localPlayer, int objectKind, Vector3 position, Vector3? viewer, int soundPitch = 0)
    {
        bool off = (GameOptions.Current?.StatusOption?.RegionKr ?? false) && GameOptions.SoundFlag.DisableJobSound;
        var path = eventSounds?.VoicePath(type, gender, jobGroup, localPlayer, objectKind, off);
        if (path == null) return null;
        var status = GameOptions.Current?.StatusOption;
        float v = Ms2.Formats.World.EffectSkipTable.SoundEventVolume(effectSkip, objectKind, ToNumerics(position), viewer is { } e ? ToNumerics(e) : null,
            1f, OtherPcVolume, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideMyPet ?? false);
        float rate = soundPitch == 0 || pitchSounds == null ? 1f
            : PitchSoundTable.Factor(pitchSounds.ForVoice(soundPitch, path.Substring(0, Math.Max(path.LastIndexOf('/'), 0))));
        bool played = v >= 0 && PlayEventVoice(path, position, 0, v, null, rate) != 0;
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: event voice {type} -> {path} pitch id {soundPitch} rate {rate:F4} played {played}");
        return path;
    }

    /// <summary>The full &lt;bgm&gt; spec of a field's fielddata entry (selected environment; CFieldDataCli::vfunc_1 @0x140a55500, fielddatacli.cpp:240-249).</summary>
    public static FieldBgmSpec FieldBgm(PackSet packs, string xblockName) =>
        FieldBgmSpec.Parse(FieldData.SelectedEnvironment(packs, FieldData.EntryByXBlock(packs, xblockName))?.Element("bgm"));

    /// <summary>The full &lt;bgm&gt; spec of a field by numeric id (including map 1 which may lack an xblock).</summary>
    public static FieldBgmSpec FieldBgmById(PackSet packs, int fieldId)
    {
        var root = FieldData.Document(packs)?.Root;
        if (root == null) return default;
        System.Xml.Linq.XElement match = null;
        foreach (var fd in root.Elements("fieldData"))
            if ((int?)fd.Attribute("id") == fieldId) match = fd;
        return FieldBgmSpec.Parse(FieldData.SelectedEnvironment(packs, match)?.Element("bgm"));
    }


    /// <summary>The bgm cue of a field's fielddata entry (default environment), 0 when the field has none.</summary>
    public static int FieldBgmCue(PackSet packs, string xblockName) => FieldBgm(packs, xblockName).BgmId;

    /// <summary>
    /// Reads the field's music cue's first segment ahead at the start of its load (<see cref="SoundLibrary.ReadAheadCueStart"/>),
    /// for the cue start at the load's end (<see cref="Start"/>): that start's pool work read the payload (Tria 2.95 MB)
    /// and could miss the load-end frame, and the music waited out the field's first frame. On a pool thread: the cue from
    /// the fielddata entry (<see cref="FieldBgmCue"/>), the sound library, the bank open and the payload read. Nothing is
    /// read when the field has no cue or its cue is the one playing (PlayMusic goes on with the same cue: no cue start).
    /// The read ahead's token is taken here, on the main thread, before the pool work is queued
    /// (<see cref="SoundLibrary.BeginReadAhead"/>): a cue start or a later load's read ahead before the pool work ran leaves
    /// it nothing to keep. Returns the token (0 for none), for <see cref="DropReadAhead"/> when the load ends without its
    /// cue start.
    /// </summary>
    public static long ReadAheadFieldBgm(string dataDir, PackSet packs, string fieldName)
    {
        if (string.IsNullOrEmpty(dataDir) || packs == null || string.IsNullOrEmpty(fieldName)) return 0;
        var dir = PackSet.ResolveDirectory(dataDir, "Sound");
        if (dir == null || PackSet.ResolveFile(dir, "MS2Sound.fev") == null) return 0;
        int voice = GameOptions.Voice;
        long token = SoundLibrary.BeginReadAhead();
        int playing = PlayingCue();   // the carried music's (the last field's, the login's) or the open audio's
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int cue = FieldBgmCue(packs, fieldName);
                if (cue == 0 || cue == playing) return;
                SoundLibrary.Shared(dir, voice).ReadAheadCueStart(cue, token);
                EngineCalls.Print($"audio: field music cue {cue} read ahead in {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { EngineCalls.Warn("audio: field music read ahead: " + ex.Message); }   // the cue start reads it
        });
        return token;
    }

    /// <summary>The session's end (LiveSession's session reset, the flow's exit): a music read ahead not taken yet is not
    /// kept for the next login's cue start, which reads its own.</summary>
    public static void ResetSession()
    {
        SoundLibrary.DropReadAhead();
    }

    /// <summary>Drops the music read ahead of <paramref name="token"/> (<see cref="ReadAheadFieldBgm"/>) when it was not
    /// taken or replaced yet: a load that ended without its cue start (freed while it loaded, or failed).</summary>
    public static void DropReadAhead(long token)
    {
        if (token != 0) SoundLibrary.DropReadAhead(token);
    }

    /// <summary>
    /// PlayMusic(cue) with optional field parameter, following WorldService (@0x141bc7b80, worldservice_1.cpp:4866-4872)
    /// and CSoundEventMgr::PlayMusic (@0x14177c100, soundeventmgr.cpp:1151-1203). Decodes on a worker thread and plays the
    /// cue's segment graph (including bridge/intermission and intro-&gt;loop transitions). Returns false when the cue is unknown.
    /// </summary>
    public bool PlayBgm(int cue, int paramId = 0, float paramValue = 0f, uint priority = MusicController.DefaultPriority, bool force = false)
    {
        if (library == null || MusicState == null) return false;
        if (cue == 0)
        {
            // FUN_141bc7b80 calls PlayMusic only when the map has a bgm (worldservice_1.cpp:4866): the cue playing goes on
            if (MusicPlaying) GD.Print($"audio: bgm cue {BgmCue} goes on: the map has no bgm ({bgmName}, at {MusicPosition:F2} s)");
            return false;
        }
        if (!MusicState.PlayMusic(cue, 0f, priority, force))
        {
            if (library.Fev.GetMusicCue(cue) == null)
                GD.PushWarning($"audio: music cue {cue} not found in MS2Sound.fev");
            else if (MusicPlaying && BgmCue == cue)
                GD.Print($"audio: bgm cue {cue} goes on: the same cue ({bgmName}, at {MusicPosition:F2} s)");
            // When a new FieldAudio node attaches after a scene reload on the same cue, resume playback on this node
            // without pushing a duplicate history entry.
            if (!MusicPlaying && MusicState.IsPlaying && MusicState.CurrentCueId == cue)
            {
                if (paramId != 0)
                    MusicState.SetMusicParameter(paramId, paramValue, priority, force);
                return StartCurrentCue();
            }
            return false;
        }
        BgmCue = MusicState.CurrentCueId;
        if (paramId != 0)
            MusicState.SetMusicParameter(paramId, paramValue, priority, force);
        return StartCurrentCue();
    }

    /// <summary>
    /// A trigger sound's BGM event: CSoundEventMgr::PlayMusic(cue, 0, 0x80, 0) (@0x14177c100, soundeventmgr.cpp:1151-1203,
    /// from TriggerObjectSound::vfunc_2, triggeractioncli.cpp:568 and :577). A cue goes on the music history at the default
    /// priority; cue 0 goes back to the cue before the current one. Playback follows when the current cue changed.
    /// </summary>
    public bool PlayTriggerMusic(int cue)
    {
        if (MusicState == null) return false;
        int before = MusicState.CurrentCueId;
        if (!MusicState.PlayMusic(cue, 0f, MusicController.DefaultPriority, false)) return false;
        if (MusicState.CurrentCueId != before) StartCurrentCue();
        return true;
    }

    /// <summary>A trigger sound's AMB event (<see cref="AmbientSounds.SetTriggerSound"/>); nothing without the field's sounds.</summary>
    public void SetTriggerAmbient(FieldEntity e, bool on) => Ambient?.SetTriggerSound(e, on);

    /// <summary>Starts a field's BGM spec and initializes its boss combat BGM tracker.</summary>
    public bool PlayFieldBgm(FieldBgmSpec spec, bool force = false)
    {
        fieldBgm = spec;
        if (MusicState != null)
            BossBgm = new BossBgmTracker(MusicState, spec);
        if (!string.IsNullOrEmpty(spec.EnterSystemSound))
            PlayUi(spec.EnterSystemSound);
        return PlayBgm(spec.BgmId, spec.BgmParam, spec.BgmValue, MusicController.DefaultPriority, force);
    }

    FieldBgmSpec fieldBgm;

    /// <summary>The field stays for another channel: the old channel's bosses leave the boss music, and its music or a trigger's
    /// gives way to the field's own, as a load starts it. The field's own music goes on where it is.</summary>
    internal void ResetForChannel()
    {
        if (BossBgm != null)
        {
            BossBgm = new BossBgmTracker(MusicState, fieldBgm);
            PlayMapBgm(fieldBgm);
        }
        Ambient?.ResetForChannel();
    }

    /// <summary>The field's own music after another cue: WorldService::FUN_141bc7b80(0) (worldservice_1.cpp:4866-4872). A field without
    /// a bgm leaves the cue playing.</summary>
    public bool PlayMapBgm(FieldBgmSpec spec) => PlayBgm(spec.BgmId, spec.BgmParam, spec.BgmValue);

    /// <summary>
    /// Starts the login screen BGM per WorldService::FUN_141bc7b80 (@0x141bc7b80, worldservice_1.cpp:4856-4872):
    /// uses LoginBgBgmTable::GetBgm() when CueId != 0, otherwise falls back to map 1's FieldBgmSpec.
    /// </summary>
    public bool PlayLoginBgm(LoginBgBgmTable table, FieldBgmSpec map1Fallback, Func<int, int> pick = null, bool force = false)
    {
        if (table != null)
        {
            var bgm = table.GetBgm(pick);
            if (bgm.CueId != 0)
                return PlayBgm(bgm.CueId, bgm.ParamId, map1Fallback.BgmValue, MusicController.DefaultPriority, force);
        }
        return PlayFieldBgm(map1Fallback, force);
    }

    /// <summary>Sets a live FMOD music parameter (CSoundEventMgr::SetMusicParameter @0x14177c420).</summary>
    public bool SetMusicParameter(int paramId, float value, uint priority = MusicController.DefaultPriority, bool force = false) =>
        MusicState != null && MusicState.SetMusicParameter(paramId, value, priority, force);

    /// <summary>Reads a live FMOD music parameter (CSoundEventMgr::GetMusicParameter @0x14177c710).</summary>
    public bool TryGetMusicParameter(int paramId, out float value)
    {
        if (MusicState != null) return MusicState.TryGetMusicParameter(paramId, out value);
        value = 0f;
        return false;
    }

    /// <summary>
    /// The boss music's driver (WorldService m_900 / m_910 through <see cref="BossBgm"/>): a boss npc is added at its spawn
    /// (CNpc::vfunc_10, unit_14108e1e0_npcactorandvibrate.cpp:534), measured each frame while it lives (CNpc::vfunc_53, :2354-2359),
    /// removed at its death or removal (CNpc::vfunc_125 :2150, CNpc::vfunc_14 :613), and the world's update gives the field's music
    /// back once no boss is in range (worldservice_1.cpp:9717-9731). A change of cue restarts the music voices on the new one, as
    /// <see cref="PlayTriggerMusic"/> does.
    /// </summary>
    public void BossAdded(ulong id) => BossBgm?.AddBoss(id);
    public void BossRemoved(ulong id) { int before = BgmCueBefore(); if (BossBgm?.RemoveBoss(id) == true) SyncIfCueChanged(before); }
    public void BossDistance(ulong id, float distance, float start, float end)
    {
        int before = BgmCueBefore();
        if (BossBgm?.Update(id, distance, start, end) == true) SyncIfCueChanged(before);
    }
    public void BossTick() { int before = BgmCueBefore(); if (BossBgm?.Tick() == true) SyncIfCueChanged(before); }
    int BgmCueBefore() => MusicState?.CurrentCueId ?? 0;
    void SyncIfCueChanged(int before) { if (MusicState != null && MusicState.CurrentCueId != before) StartCurrentCue(); }

    /// <summary>Syncs Godot audio playback to whatever cue/segment <see cref="MusicState"/> currently holds (e.g. after BossBgm switches cues).</summary>
    public bool SyncMusicToState() => StartCurrentCue();

    /// <summary>
    /// Executes a SoundMusic effect part (effect type 3, CSoundMusicEffect::vfunc_3 @0x1417900e0,
    /// soundmusiceffectparam.cpp:133-156): PlayMusic and SetMusicParameter prompt immediately at creation (not delayed
    /// by StartDelay; CEffect::vfunc_3 effectservice.cpp:365 only shifts m_dStartTime for the linear volume fade).
    /// Defaults <paramref name="casterKind"/> to <see cref="SoundMusicEffectState.CasterOther"/> (rejected at
    /// m_unk_18 &gt; 1) unless the caller passes <see cref="SoundMusicEffectState.CasterSystem"/> (0) or
    /// <see cref="SoundMusicEffectState.CasterMyPc"/> (1).
    /// </summary>
    public bool PlaySoundMusicEffect(in SoundMusicEffectParam param, int casterKind = SoundMusicEffectState.CasterOther)
    {
        if (MusicState == null) return false;
        return ApplySoundMusicEffect(param, casterKind);
    }

    /// <summary>Plays a parsed <see cref="EffectPart"/> of type <c>soundMusic</c>.</summary>
    public bool PlayEffectSoundMusic(EffectPart part, int casterKind = SoundMusicEffectState.CasterOther)
    {
        if (part == null) return false;
        var param = new SoundMusicEffectParam(
            CueId: part.MusicCueId,
            ParamId: part.MusicParamId,
            ParamValue: part.MusicParamValue,
            Priority: part.MusicPriority,
            Volume: part.MusicVolume,
            Duration: part.Duration,
            StartDelay: part.StartDelay,
            Reverb: part.MusicReverb);
        return PlaySoundMusicEffect(param, casterKind);
    }

    bool ApplySoundMusicEffect(in SoundMusicEffectParam param, int casterKind)
    {
        if (casterKind > 1 || MusicState == null) return false;
        var res = soundMusicFade.Apply(MusicState, param, audioClock, MusicVolume, categoryMusicVolume, casterKind);
        if (res.CueChanged) StartCurrentCue();
        return res.CueChanged || res.ParamApplied || res.FadeStarted;
    }

    /// <summary>Stops both music players and clears any in-progress crossfade or SoundMusic volume fade.</summary>
    public void StopMusic()
    {
        playbackGuard.Stop();
        UnchainAll();
        activeSegment = null;
        cueSegments.Clear();
        outgoingSegments.Clear();
        crossfade.StopAll();
        MusicVolume = soundMusicFade.Stop(categoryMusicVolume);
        StopMusicPlayers(-1);
    }

    public override void _Process(double delta)
    {
        while (musicSink.Ready.TryDequeue(out var step)) step(this);
        while (predecoded.TryDequeue(out var built)) built();
        if (following3d > 0) FollowVoices();
        RollOff();
        if (Ms2Godot.Net.LiveSession.LiveCheck) lastPlaying3d = Playing3d;   // the leave's count: the voices stop as they leave first
        audioClock += delta;
        loopClock += GameClock.Real(delta);
        if (Fades.Running)
        {
            if (Fades.Update())
            {
                SoundBuses.Sync();
                ApplyMusicVolume(false);
            }
            if (Ms2Godot.Net.LiveSession.LiveCheck && (!Fades.Running || audioClock - fadeLogClock >= 0.25))
            {
                fadeLogClock = audioClock;
                GD.Print($"audio: sound fade {(Fades.Running ? "running" : "done")}: {SoundBuses.Describe()} music volume {Ms2.Formats.Options.SoundMix.Shared.MusicVolume:F2}");
            }
        }
        bool gainDirty = false;
        if (soundMusicFade.IsFading)
        {
            soundMusicFade.Tick(audioClock, categoryMusicVolume, out float fadedVolume);
            MusicVolume = fadedVolume;
            gainDirty = true;
        }

        if (crossfade.IsFading)
        {
            StopMusicPlayers(crossfade.Step((float)delta));
            if (!crossfade.IsFading) { outgoingSegments.Clear(); outgoingGeneration = -1; }
            gainDirty = true;
            if (TraceMusicGains) LogMusicGains();
        }

        if (gainDirty) ApplyPlayerGains();

        if (playbackGuard.IsSegmentActive)
        {
            var activePlayer = musicPlayers[crossfade.ActiveSlot];
            if (activePlayer != null && activePlayer.Playing)
            {
                double pos = activePlayer.Position;
                if (gateHold) { if (playbackGuard.InEndLead(pos)) activePlayer.PlayFrom(0); }
                else
                {
                    if (playbackGuard.TryBeginPredecode(pos)) PredecodeNextSegment();
                    FollowPauseOption();
                }
            }
        }
        if (gateHold && (crossfade.HasOutgoing || !playbackGuard.IsSegmentActive)) HoldUntrackedVoices();
    }

    /// <summary>The busy slots' volumes; a free slot's player is stopped and gets its volume when a segment takes it.</summary>
    void ApplyPlayerGains()
    {
        for (int i = 0; i < musicPlayers.Length; i++)
            if (crossfade.Busy(i)) ApplyPlayerGain(i);
    }

    /// <summary>A voice's segment ended with nothing to follow: FMOD frees its channel, the other ramps go on.</summary>
    void ReleaseSlot(int slot)
    {
        crossfade.Release(slot);
        StopMusicPlayers(1 << slot);
        if (TraceMusicGains) LogMusicGains();
    }

    /// <summary>Stops the music players whose bits are set in <paramref name="mask"/> (MusicCrossfade's stop masks).</summary>
    void StopMusicPlayers(int mask)
    {
        for (int i = 0; i < musicPlayers.Length; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            Unchain(i);
            slotSegment[i] = null;
            slotCurrentCue[i] = false;
            slotAudio[i] = null;
            slotGeneration[i]++;
            if (musicPlayers[i] is { } p && IsInstanceValid(p)) p.StopVoice();
        }
    }

    void ApplyPlayerGain(int slot)
    {
        var p = musicPlayers[slot];
        if (p == null || !IsInstanceValid(p)) return;
        float linear = slotSegmentVolume[slot] * MusicVolume * crossfade.Gain(slot);
        p.VolumeDb = linear <= 1e-6f ? -80f : Mathf.LinearToDb(linear);
    }

    bool StartCurrentCue()
    {
        var cue = MusicState?.CurrentCue;
        var startSeg = MusicState?.CurrentSegment;
        if (cue == null || startSeg == null) return false;
        ulong promptUsec = Time.GetTicksUsec();
        // the cue's other banks open on a pool thread: its later segments' resolves (the predecode) read no sample table
        var startClip = library.ResolveCueStart(cue, startSeg);
        if (startClip == null)
        {
            // MusicState has already moved to the new cue; stop any previous cue's playback so stale audio does not linger.
            StopMusic();
            BgmCue = cue.Id;
            bgmName = null;
            return false;
        }

        BgmCue = cue.Id;
        bgmName = startClip.Name;

        // Disarm the outgoing cue before the async decode so neither its Finished signal nor the per-frame predecode
        // window can advance or populate against the new cue's MusicState: its voices become outgoing ones, which follow
        // their own segment's links (ChainOutgoing), and its decoded segments move to the outgoing cache.
        for (int i = 0; i < slotCurrentCue.Length; i++) slotCurrentCue[i] = false;
        activeSegment = null;
        outgoingGeneration = playbackGuard.Generation;
        int gen = playbackGuard.BeginCueChange();
        (outgoingSegments, cueSegments) = (cueSegments, outgoingSegments);
        cueSegments.Clear();

        DecodeAndPlaySegment(gen, cue, startSeg, startClip, cue.CrossfadeMs, promptUsec: promptUsec);
        return true;
    }

    /// <param name="advance">The active voice's own next segment (an EndOfSegment advance): if it cannot be decoded, the
    /// voice ends there and frees its slot, as one with nothing to follow. A cue's first segment leaves the slots alone.</param>
    /// <param name="promptUsec">The engine ticks of the cue's prompt, for its first segment: the play logs how long after it the
    /// voice started.</param>
    void DecodeAndPlaySegment(int gen, MusicCue cue, MusicSegment seg, SoundClip clip, int crossfadeMs, bool advance = false, ulong promptUsec = 0)
    {
        DecodeSegmentInto(musicSink, clip, MusicController.IsUnconditionalSelfLoop(seg),
            entry => r => r.OnSegmentDecoded(gen, cue, seg, entry, crossfadeMs, promptUsec),
            advance ? () => r => r.OnAdvanceDecodeFailed(gen) : null);
    }

    /// <summary>
    /// The Sound tab's shorter pause between songs (<see cref="Settings.MusicShortPause"/>), once per frame while a segment
    /// plays: the option reaches the music state, which passes over a long pause at the song's end. On, the segment that
    /// follows (and the playing one, which may be a pause the option came on in) is measured once on a pool thread, and a
    /// pause that plays is left: silence, so nothing is cut, and the song starts from its start. Off, two compares.
    /// </summary>
    void FollowPauseOption()
    {
        if (MusicState == null) return;
        bool on = Settings.MusicShortPause;
        if (MusicState.SkipLongPauses != on) MusicState.SkipLongPauses = on;
        if (!on || library == null) return;
        if (MusicState.ShouldLeavePause)
        {
            if (!playbackGuard.TryAdvanceOnFinished()) return;
            Unchain(crossfade.ActiveSlot);
            AdvanceToNextSegment(0);
            return;
        }
        var playing = MusicState.CurrentSegment;
        if (MusicState.TryBeginMeasure(playing)) MeasurePause(playing);
        var next = MusicState.PeekNextSegment();
        if (MusicState.TryBeginMeasure(next)) MeasurePause(next);
    }

    /// <summary>One segment's <see cref="MusicLongPause.Measure"/> on a pool thread, no engine call. The answer goes to the
    /// music state, which may live on in the next field (<see cref="MusicCarrier"/>), so it is given after this one leaves too.</summary>
    void MeasurePause(MusicSegment seg)
    {
        var state = MusicState;
        var lib = library;
        var ready = cueSegments.TryGetValue(seg.Id, out var entry) ? entry.Clip : null;   // its payload is read already
        System.Threading.Tasks.Task.Run(() =>
        {
            bool pause = false;
            try { pause = MusicLongPause.Measure(ready ?? lib.ResolveSegment(seg)); }
            catch (Exception e) { EngineCalls.Warn($"audio: music segment {seg.Id} not measured: {e.Message}"); }
            state.SetLongPause(seg.Id, pause);
        });
    }

    void PredecodeNextSegment()
    {
        if (MusicState == null || library == null) return;
        var next = MusicState.PeekNextSegment();
        if (next == null || cueSegments.ContainsKey(next.Id)) return;
        var clip = library.ResolveSegment(next);
        if (clip == null) return;
        int gen = playbackGuard.Generation;
        DecodeSegmentInto(musicSink, clip, MusicController.IsUnconditionalSelfLoop(next),
            entry => r => r.OnPredecoded(gen, next.Id, entry), null);
    }

    /// <summary>
    /// Makes a music segment ready on a pool thread into <paramref name="sink"/>: a bank payload longer than
    /// <see cref="StreamOverSeconds"/> as its frames (<see cref="MpegStream.Open"/>: the frame offsets, no decode; the
    /// voice decodes as it plays), anything else decoded whole. Delivered on the main thread to whichever receiver
    /// (<see cref="FieldAudio"/> or <see cref="MusicCarrier"/>) currently owns <paramref name="sink"/>. The clip's payload is
    /// read there too (<see cref="SoundClip.Mp3"/>, 0.7 to 4.5 MB; the login cue's and a field cue's start are read ahead,
    /// <see cref="SoundLibrary.ReadAheadCueStart"/>).
    /// </summary>
    static void DecodeSegmentInto(MusicDecodeSink sink, SoundClip clip, bool selfLoop, Func<SegmentAudio, Action<IMusicReceiver>> onReady, Func<Action<IMusicReceiver>> onFail)
    {
        System.Threading.Interlocked.Increment(ref sink.Running);
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var stream = SafeDecode.Try(clip, () => MpegStream.Open(clip.Mp3), out var failure);
                if (failure == null && stream != null && stream.Seconds > StreamOverSeconds)
                {
                    lock (sink.Gate)
                    {
                        if (sink.Closed) return;
                        var entry = new SegmentAudio
                        {
                            Clip = clip, Mpeg = stream, SelfLoop = selfLoop, Seconds = stream.Seconds, Rate = stream.Rate, Channels = stream.Channels,
                            ReadyTicks = System.Diagnostics.Stopwatch.GetTimestamp(),
                        };
                        sink.Ready.Enqueue(onReady(entry));
                    }
                    return;
                }
                // the whole PCM at once: not a bank payload (NLayer's stream reader), or a short one
                byte[] data = null;
                int rate = 0, channels = 0;
                if (failure == null && stream != null)
                {
                    var run = MpegFrameRun.Open(clip.Mp3);
                    data = SafeDecode.Try(clip, run.Whole, out failure);
                    (rate, channels) = (run.Rate, run.Channels);
                }
                else if (failure == null)
                {
                    var pcm = SafeDecode.Decode(clip, out failure);
                    data = pcm?.ToBytes();
                    rate = pcm?.Rate ?? 0;
                    channels = pcm?.Channels ?? 0;
                }
                lock (sink.Gate)
                {
                    if (sink.Closed) return;
                    if (failure != null) GD.PushWarning(failure);
                    if (data == null || data.Length == 0)   // undecodable segment stays silent
                    {
                        if (onFail != null) sink.Ready.Enqueue(onFail());
                        return;
                    }
                    double seconds = (double)data.Length / (2 * channels * rate);
                    var whole = new SegmentAudio
                    {
                        Clip = clip, Wav = Stream(rate, channels, data, selfLoop), SelfLoop = selfLoop, Seconds = seconds, Rate = rate, Channels = channels,
                        ReadyTicks = System.Diagnostics.Stopwatch.GetTimestamp(),
                    };
                    sink.Ready.Enqueue(onReady(whole));
                }
            }
            finally
            {
                System.Threading.Interlocked.Decrement(ref sink.Running);
            }
        });
    }

    void IMusicReceiver.OnSegmentDecoded(int gen, MusicCue cue, MusicSegment seg, SegmentAudio entry, int crossfadeMs, ulong promptUsec)
    {
        if (!playbackGuard.AcceptDecode(gen))
        {
            GD.Print($"audio: bgm cue {cue.Id} seg {seg.Id}: decoded after a newer cue, dropped");
            return;
        }
        cueSegments[seg.Id] = entry;
        PlaySegment(cue, seg, crossfadeMs, promptUsec);
    }

    void IMusicReceiver.OnAdvanceDecodeFailed(int gen)
    {
        if (playbackGuard.AcceptDecode(gen)) EndActiveVoice();
    }

    void IMusicReceiver.OnPredecoded(int gen, int segmentId, SegmentAudio entry)
    {
        var route = MusicCarryState.RoutePredecode(playbackGuard, gen, outgoingGeneration);
        if (route == MusicCarryState.DecodeRoute.Current) cueSegments[segmentId] = entry;
        else if (route == MusicCarryState.DecodeRoute.Outgoing) outgoingSegments[segmentId] = entry;
    }

    void IMusicReceiver.OnOutgoingDecoded(int slot, int slotGen, MusicSegment seg, SegmentAudio entry)
    {
        if (slotGeneration[slot] != slotGen || slotCurrentCue[slot] || !crossfade.Busy(slot)) return;
        outgoingSegments[seg.Id] = entry;
        PlayOutgoing(slot, seg, entry);
    }

    void IMusicReceiver.OnOutgoingDecodeFailed(int slot, int slotGen)
    {
        if (slotGeneration[slot] == slotGen && !slotCurrentCue[slot]) ReleaseSlot(slot);
    }

    void PlaySegment(MusicCue cue, MusicSegment seg, int crossfadeMs, ulong promptUsec = 0)
    {
        if (seg == null || !cueSegments.TryGetValue(seg.Id, out var entry)) return;
        // the active voice is busy while it plays or its next segment is on the way; its end with nothing to follow
        // frees it (ReleaseSlot)
        bool hasActive = crossfade.Busy(crossfade.ActiveSlot);
        var (inSlot, stopMask, isCrossfading) = crossfade.BeginTransition(crossfadeMs, hasActive);
        StopMusicPlayers(stopMask);
        if (!isCrossfading) { outgoingSegments.Clear(); outgoingGeneration = -1; }
        if (inSlot < 0)
        {
            // FMOD's segment player is at its 10 voices: the cue gets none and the newest voice keeps its ramp
            activeSegment = null;
            GD.Print($"audio: bgm cue {cue.Id} seg {seg.Id}: no music voice free ({MusicCrossfade.SlotCount} fading), not played");
            return;
        }

        activeSegment = seg;
        bool selfLoop = MusicController.IsUnconditionalSelfLoop(seg);
        playbackGuard.OnSegmentPlaying(entry.Seconds, selfLoop);
        slotSegmentVolume[inSlot] = entry.Clip.Volume;
        bgmName = entry.Clip.Name;

        // CSoundEventMgr OnMusicCallback (@0x14177caf0, soundeventmgr.cpp:1369): fires on segment start, toggling param 5 (0 <-> 10).
        MusicState.OnSegmentStarted();
        var player = musicPlayers[inSlot];
        // an audio that handed its voices over (HandOverMusic) and has not left yet has no players: the music is the next audio's
        if (player == null || !IsInstanceValid(player)) return;
        Unchain(inSlot);
        slotGeneration[inSlot]++;
        slotSegment[inSlot] = seg;
        slotCurrentCue[inSlot] = true;
        slotAudio[inSlot] = entry;
        ApplyPlayerGains();
        if (!selfLoop) Chain(inSlot);
        entry.Play(player);
        GD.Print($"audio: bgm cue {cue.Id} seg {seg.Id} -> {entry.Clip.Name} ({entry.Seconds:F1} s, {entry.Rate} Hz, {entry.Channels} ch, loop={selfLoop}, xfade={crossfadeMs} ms, fading={isCrossfading}), playing={player.Playing}{StartDelay(promptUsec, entry)}{StreamNote(entry)}");
    }

    static string StreamNote(SegmentAudio entry) => entry.Mpeg == null ? "" : ", from its frames";

    /// <summary>How long after the cue's prompt its first segment was ready (the pool work: the payload read when it was
    /// not read ahead, the frame scan or decode) and started (the next main-thread frame after that).</summary>
    static string StartDelay(ulong promptUsec, SegmentAudio entry)
    {
        if (promptUsec == 0) return "";
        double started = (Time.GetTicksUsec() - promptUsec) / 1000.0;
        double ready = started - System.Diagnostics.Stopwatch.GetElapsedTime(entry.ReadyTicks).TotalMilliseconds;
        return $", ready {ready:F1} and started {started:F1} ms after the prompt";
    }

    void Chain(int slot)
    {
        if (slotChained[slot] || musicPlayers[slot] is not { } p || !IsInstanceValid(p)) return;
        p.Ended += slotFinished[slot];
        slotChained[slot] = true;
    }

    void Unchain(int slot)
    {
        if (!slotChained[slot]) return;
        slotChained[slot] = false;
        if (musicPlayers[slot] is { } p && IsInstanceValid(p)) p.Ended -= slotFinished[slot];
    }

    void UnchainAll()
    {
        for (int i = 0; i < slotChained.Length; i++) Unchain(i);
    }

    void OnSlotFinished(int slot)
    {
        var end = MusicSegmentHead.OnSlotFinished(slotCurrentCue[slot]);
        Unchain(slot);
        if (end == MusicSegmentHead.SlotEnd.ChainOutgoing)
        {
            if (!ChainOutgoing(slot)) ReleaseSlot(slot);
            return;
        }
        if (!playbackGuard.TryAdvanceOnFinished()) return;
        AdvanceToNextSegment(0);
    }

    /// <summary>
    /// An outgoing voice's segment ended while it fades out: it goes on into the segment its own links pick under the
    /// live parameters, at the fading or held gain of its slot; false when none matches (MusicController.NextSegmentOf),
    /// and the caller frees the slot.
    /// The start fires the segment-start callback like any other (OnMusicCallback toggles parameter 5), which the
    /// incoming cue's links then see: in the client a cue whose intro links on parameter 5 that comes in over a chained
    /// outgoing voice stops after its intro (cue 196 -> 197 in the FMOD probe: silent from 8.9 s).
    /// </summary>
    bool ChainOutgoing(int slot)
    {
        if (MusicState == null || library == null || !crossfade.Busy(slot)) return false;
        var next = MusicState.NextSegmentOf(slotSegment[slot]);
        if (next == null) return false;
        if (outgoingSegments.TryGetValue(next.Id, out var entry) || cueSegments.TryGetValue(next.Id, out entry))
        {
            PlayOutgoing(slot, next, entry);
            return true;
        }
        var clip = library.ResolveSegment(next);
        if (clip == null) return false;
        int sg = ++slotGeneration[slot];
        DecodeSegmentInto(musicSink, clip, MusicController.IsUnconditionalSelfLoop(next),
            decoded => r => r.OnOutgoingDecoded(slot, sg, next, decoded),
            () => r => r.OnOutgoingDecodeFailed(slot, sg));
        return true;
    }

    void PlayOutgoing(int slot, MusicSegment seg, SegmentAudio entry)
    {
        var player = musicPlayers[slot];
        if (player == null || !IsInstanceValid(player)) return;
        slotGeneration[slot]++;
        slotSegment[slot] = seg;
        slotSegmentVolume[slot] = entry.Clip.Volume;
        slotAudio[slot] = entry;
        ApplyPlayerGain(slot);
        MusicState.OnSegmentStarted();
        if (!MusicController.IsUnconditionalSelfLoop(seg)) Chain(slot);
        entry.Play(player);
        GD.Print($"audio: bgm outgoing slot {slot} seg {seg.Id} -> {entry.Clip.Name} at gain {crossfade.Gain(slot):F3}{StreamNote(entry)}");
    }

    void AdvanceToNextSegment(int crossfadeMs)
    {
        if (MusicState == null) return;
        var next = MusicState.AdvanceSegment();
        if (next == null)
        {
            EndActiveVoice();   // one-shot cue or no matching link condition: stop cleanly
            return;
        }
        if (cueSegments.ContainsKey(next.Id))
        {
            PlaySegment(MusicState.CurrentCue, next, crossfadeMs);
            return;
        }
        var clip = library.ResolveSegment(next);
        if (clip == null) { EndActiveVoice(); return; }
        DecodeAndPlaySegment(playbackGuard.Generation, MusicState.CurrentCue, next, clip, crossfadeMs, advance: true);
    }

    /// <summary>The active voice's segment ended with nothing to follow: no segment is active, and its slot is freed.</summary>
    void EndActiveVoice()
    {
        activeSegment = null;
        ReleaseSlot(crossfade.ActiveSlot);
    }

    /// <summary>Play a sound event by name (event volume from the FEV). True too when the event's silence was picked: it played,
    /// with nothing to hear.</summary>
    public bool PlayEvent(string eventName)
    {
        if (library == null || ui == null) return false;
        var clip = library.ResolveEvent(eventName);
        if (clip == null) return library.FindEvent(eventName) != null;
        // an item's own sound, of many: decoded for this play, as before the UI rows were kept; false when its event's limit drops it
        bool played = ui.PlayClip(clip, keep: false) != null;
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: event {eventName} -> {clip.Name} volume {clip.Volume:F2}{(clip.Loops ? " loops" : "")}{(played ? "" : " not played")}");
        return played;
    }

    /// <summary>
    /// CEffectService::PlayTriggerVoice (@0x1411a5d80, effectservice.cpp:1420-1444): the trigger voice of the key (SoundPropertyMgr::FindTriggerVoice,
    /// table/triggervoice.xml) gives the voice tag for the player's gender and job group (TriggerVoiceProperty::GetVoice); a tag the voice
    /// banks have (CSoundService::HasTag) plays through FUN_1411a5110("MS2Sound/Sound/Voice/ko", "1", tag, 1, xform, 1.0f, 0) (:1432-1438):
    /// the event's programmer sound (<see cref="SoundLibrary.ResolveVoiceTag"/>), placed at the local player (the transform's translate
    /// is its vfunc_18, :1437, here <see cref="Viewer"/>, Field's own pc), with the checks of object kind 1 there
    /// (<see cref="Ms2.Formats.World.EffectSkipTable.SoundEventVolume"/>) and on an effect voice like every FUN_1411a5110 sound
    /// (the event's playback limits; it is a 2D event, so it is neither attenuated nor panned, <see cref="SetAttenuation"/>).
    /// Returns the voice for <see cref="StopTriggerVoice"/>, 0 when nothing plays (no key, no voice for the player, no tag, a
    /// skip check). No local player plays nothing: the client reads its position for the transform (:1437).
    /// </summary>
    public int PlayTriggerVoice(string key, int gender, int jobGroup)
    {
        if (Viewer?.Invoke() is not { } at) return 0;
        string tag = triggerVoices?.Find(key)?.Voice(gender, jobGroup);
        if (string.IsNullOrEmpty(tag) || library == null || !library.HasVoiceTag(tag)) return 0;
        var clip = library.ResolveVoiceTag(tag);
        if (clip == null) return 0;
        var status = GameOptions.Current?.StatusOption;
        float v = Ms2.Formats.World.EffectSkipTable.SoundEventVolume(effectSkip, 1, ToNumerics(at), ToNumerics(at),
            1f, OtherPcVolume, status?.DisplayShowOnlyMyPet ?? false, status?.DisplayHideMyPet ?? false);
        if (v < 0) return 0;
        int voice = PlayClipVoice(clip, at, 0, v, null, keep: false);   // a voice line is long and mostly played once: decoded for this play, not kept
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: trigger voice {key} -> {tag} ({clip.Name}, {library.VoiceTagLength(tag)} ms, {library.LanguageName}) voice {voice}");
        return voice;
    }

    /// <summary>CEffectService::FUN_1411a6060 (@0x1411a6060, effectservice.cpp:1448-1460) on a <see cref="PlayTriggerVoice"/> voice: its
    /// effects stop at once (vfunc_5); nothing when the voice has gone to a newer sound.</summary>
    public void StopTriggerVoice(int voice)
    {
        if (voice == 0) return;
        StopEffectSound(voice, false);
        if (Ms2Godot.Net.LiveSession.LiveCheck) GD.Print($"audio: trigger voice {voice} stopped");
    }

    /// <summary>
    /// UICutSceneCinematic FUN_141909880 (uicutscenecinematic.cpp:622-636): FindTriggerVoice, GetVoice for the player's gender and job
    /// group, then CSoundService::GetSoundLength of the tag; the length in ms, 0 when any step gives none (the client's -1 and a
    /// missing voice both leave nSound 0).
    /// </summary>
    public int TriggerVoiceLength(string key, int gender, int jobGroup)
    {
        string tag = triggerVoices?.Find(key)?.Voice(gender, jobGroup);
        if (string.IsNullOrEmpty(tag) || library == null) return 0;
        int ms = library.VoiceTagLength(tag);
        return ms == -1 ? 0 : ms;
    }

    /// <summary>CEffectService::PlaySystemSound @0x1411a5a60 (effectservice.cpp:1288): a UI sound by the client's key, on the
    /// session's UI players (<see cref="UiAudio.Play"/>). Returns false when nothing is played.</summary>
    public bool PlayUi(string key, string arg = "") => ui?.Play(key, arg) == true;

    /// <summary>PlaySystemSound's event path for a key (null when nothing plays), its cool time used.</summary>
    string UiSoundPath(string key, string arg) => ui?.SoundPath(key, arg);

    public bool PlayUiClick() => PlayUi("button_click");

    /// <summary>PlaySystemSound's event path for <paramref name="key"/> (null when nothing plays), for the checks.</summary>
    internal string SystemSoundPath(string key) => UiSoundPath(key, "");

    /// <summary>The field's sound: bgm cue and parameters, ambient sound entities and, when a player is given, footsteps. Never throws.</summary>
    public static FieldAudio Start(Node parent, string dataDir, PackSet packs, string fieldName, FieldMap map, CharacterBody3D player = null, AnimationPlayer anim = null)
    {
        FieldAudio a = null;
        try
        {
            a = new FieldAudio { Name = "FieldAudio" };
            parent.AddChild(a);
            if (player != null && anim != null)
            {
                // the ground effects of a step or a landing play whether or not there is a sound bank (CGroundEffectDataManager::
                // PlayEffects inserts the effect files through CEffectService, groundeffectdata.cpp:275-305); the bank adds the sounds
                var ground = new GroundEffectTable(p => { try { return System.Text.Encoding.UTF8.GetString(packs.Read("Xml", p)); } catch { return null; } });
                a.Footsteps = new FootstepSounds(null, ground, player);
                a.AddChild(a.Footsteps);
            }
            if (!a.Open(dataDir, packs)) return a;
            if (a.Footsteps != null) a.Footsteps.Library = a.library;
            a.PlayFieldBgm(FieldBgm(packs, fieldName));
            FadeInEnvironmentSounds();
            a.Ambient = new AmbientSounds(a.library);
            a.AddChild(a.Ambient);
            a.Ambient.Build(map);
            a.PredecodeFootsteps(map);
            GD.Print($"audio: {a.Ambient.Count} ambient sound entities, {a.Ambient.NotLooping} not looping, {AmbientSounds.Live} ambient players live, {Live3dPlayers} 3d players live");
            return a;
        }
        catch (Exception ex) { GD.PushWarning("audio: " + ex.Message); return a; }   // the footsteps' ground effects stay
    }

    // the client's 100 channels; a voice's player is made at its first sound
    readonly AudioStreamPlayer3D[] voices3d = new AudioStreamPlayer3D[EffectVoiceSlots.ClientChannels];
    // the session's one pool (UiAudio.EventLimits) names each voice's sound: this field's sounds hold the same slots as the UI's,
    // a slot's player is made at its first 3D sound and stays (a slot a UI sound holds has a player that does not play).
    // The ticket each slot's 3D sound took (stale once a newer sound of either path took the slot), and the slot's stop bound to
    // the pool, made once with the player
    readonly int[] tickets3d = new int[EffectVoiceSlots.ClientChannels];
    readonly System.Action[] stopVoice3d = new System.Action[EffectVoiceSlots.ClientChannels];
    readonly Node3D[] followed3d = new Node3D[EffectVoiceSlots.ClientChannels];    // the node a voice follows (attachToNode), null for none
    readonly Vector3[] followOffset3d = new Vector3[EffectVoiceSlots.ClientChannels];
    readonly int[] fadeOutMs3d = new int[EffectVoiceSlots.ClientChannels];             // the playing event's own fade-out (FMOD_EVENTPROPERTY_FADEOUT), ms
    int following3d;
    /// <summary>Event sounds that failed for their event's max playbacks or for no channel (<see cref="EffectVoiceSlots.Start"/>).</summary>
    public int EventSoundsFailed;

    /// <summary>The 3D players of every field's audio now in the tree (made and not yet freed with their field).</summary>
    public static int Live3dPlayers { get; private set; }
    int made3d, lastPlaying3d;

    /// <summary>The slot of a 3D sound of this field still holds it (not taken by a newer sound of either path, not freed).</summary>
    bool Owns3d(int slot) => ui != null && ui.EventLimits.SlotOf(tickets3d[slot]) == slot;

    /// <summary>The 3D voices a looping sound of this field holds now.</summary>
    public int Looping3d
    {
        get
        {
            int n = 0;
            for (int i = 0; i < tickets3d.Length; i++) if (Owns3d(i) && ui.EventLimits.Loops(i)) n++;
            return n;
        }
    }

    /// <summary>The field's audio leaves: every slot its 3D sounds hold goes back to the session's pool (one a UI sound or a
    /// newer sound took is not touched), its stops are dropped, and its players stop with the node.</summary>
    void FreeVoices3d()
    {
        for (int i = 0; i < tickets3d.Length; i++)
        {
            if (Owns3d(i)) ui.EventLimits.Free(i);
            tickets3d[i] = 0;
            stopVoice3d[i] = null;
            repeats3d[i] = null;
        }
    }

    /// <summary>The 3D voices playing now.</summary>
    public int Playing3d
    {
        get
        {
            int n = 0;
            foreach (var v in voices3d) if (v != null && IsInstanceValid(v) && v.Playing) n++;
            return n;
        }
    }

    /// <summary>Looping sounds stopped as the node they followed left the tree.</summary>
    public int LoopsStoppedWithNode;

    /// <summary>
    /// The followed voices to their nodes' places (CSoundEventEffect::vfunc_9's SetPosition, soundeventmgr.cpp:582).
    /// A node that left the tree ends the follow; a one-shot sound stays where it was and plays to its end. A looping sound
    /// stops there: it never ends by itself, and the client's owners stop their kept looping effects as they go (the mount's
    /// loop and run effects in ~Ridee @0x141704240, ridee.cpp:390-407; a skill state's on its end, StateSkill::vfunc_5,
    /// stateskill.cpp:515-567; a buff's keep effect with the buff).
    /// STILL-OPEN: a looping part that is not attached to a node and is played without a kept ticket (CombatLayer's
    /// effect sounds) is not stopped when its actor leaves; it plays until the field ends. The client keys an effect
    /// group by its play id, not by its owner (CEffectService::m_mapGroups), and stops one by that id from whoever kept it
    /// (CEffectService::FUN_1411a6060: keep effects, breakable objects, the avatar's timers); otherwise the group goes with
    /// a finished effect (FUN_1411a6160) or the field (OnShutdown). Whether the skill path keeps its ids and stops them as
    /// its actor leaves is not traced. MS2's looping unattached parts are mostly trigger effects and buff keeps, which are kept.
    /// </summary>
    void FollowVoices()
    {
        for (int i = 0; i < followed3d.Length; i++)
        {
            var n = followed3d[i];
            if (n == null) continue;
            if (IsInstanceValid(n) && n.IsInsideTree() && IsInstanceValid(voices3d[i]))
            {
                if (n is Ms2Godot.Net.EffectDummyNode3D dummy) dummy.Hold();   // a dummy follows its parent only while something hangs on it
                else if (n is Ms2Godot.Net.EffectBoneNode3D bone) bone.Hold();   // an npc's skeleton is posed for a bone node only while it is held
                var at = n.GlobalPosition + followOffset3d[i];
                voices3d[i].GlobalPosition = at;
                gains3d.Move(i, ToNumerics(at));
                continue;
            }
            followed3d[i] = null;
            following3d--;
            if (!Owns3d(i) || !ui.EventLimits.Loops(i)) continue;
            ui.EventLimits.Free(i);
            StopVoice(i);
            LoopsStoppedWithNode++;
        }
    }
    /// <summary>The event voices' sounds by clip, fade-in and loop (a clip can be played by events with different fade-ins, and
    /// by a looping event and a one-shot: <see cref="EventStream"/> bakes both), with a stereo clip's channel correlation
    /// (<see cref="Player3DOutput.Correlation"/>, NaN for a mono one).</summary>
    readonly Dictionary<(string, int, bool), (AudioStreamWav Wav, StereoChannels Stereo)> decoded = new();
    /// <summary>Looping sounds stopped because <see cref="EffectVoiceSlots.MaxLooping"/> voices looped already.</summary>
    public int LoopsTaken;
    public int PositionalPlayed;
    /// <summary>The camera's actor, where the client measures an effect's view distance from (EffectSkipMgr::IsOutOfView,
    /// effectskipmgr.cpp:140-145, CameraMgr::FUN_140a38d60); null when there is none, and then nothing is out of view.</summary>
    public Func<Vector3?> Viewer;
    /// <summary>Effect sounds not played for the view distance (<see cref="PlayEffectSound"/>).</summary>
    public int EffectSoundsOutOfView;
    /// <summary>Effect sounds not made because their cooltimeID was cooling (<see cref="Ms2.Formats.World.CooltimeTable.Use"/>).</summary>
    public int EffectSoundsCooling;
    /// <summary>Effect sounds not made because the "mute all" sound option is on (<see cref="PlayEffectSound"/>).</summary>
    public int EffectSoundsMuted;
    /// <summary>Effect sounds that took a voice (<see cref="PlayEffectSound"/>) and hit sounds played (<see cref="PlayHitSound"/>),
    /// counted for the live check's skill sweep.</summary>
    public int EffectSoundsPlayed, HitSoundsPlayed;
    /// <summary>The field is the music concert (<see cref="EffectPart.IsMusicConcert"/>), set by Field on its build.</summary>
    public bool InMusicConcert;

    /// <summary>
    /// An effect's soundEvent part (CSoundEventEffect::vfunc_3 @0x141776760, soundeventmgr.cpp:456-574) for
    /// <paramref name="owner"/> at <paramref name="at"/>: the event of the owner's job when the part is byJob
    /// (<see cref="EffectPart.SoundEventFor"/>; the character's disableJobSound option keeps the plain event), none when that
    /// is empty, after the job's start delay (<see cref="EffectPart.SoundStartDelayFor"/>). The caller has made the owner tests
    /// (<see cref="EffectPart.SkippedFor"/>); CreateEffect's view test is made here, from <see cref="Viewer"/>
    /// (<see cref="Ms2.Formats.World.EffectSkipTable.SoundEventOutOfView"/>). With attachToNode the sound's root hangs under the owner's node (:514-534) and
    /// vfunc_9 (:577-583) moves the sound to the root's world place each frame, so it follows <paramref name="actor"/> from
    /// where it started; without it, or without an actor, it stays at <paramref name="at"/>.
    /// The part's object code is the bound owner's sound pitch (NoticeMessage::GetObjectCode, :483; <see cref="EffectOwner.SoundPitch"/>),
    /// so a voice group's sound plays at that row's pitch (<see cref="PitchSoundTable.ForVoice"/>). An attached sound follows the
    /// node the part's parentNode names under the actor, the actor itself when none (<see cref="Ms2Godot.Net.EffectAttach.SoundParent"/>).
    /// </summary>
    public int PlayEffectSound(EffectPart part, EffectOwner owner, Vector3 at, Node3D actor = null)
    {
        // CreateEffect's vfunc_7 filter (effectservice.cpp:289) comes before the view test
        if (part.SkipMusicConcert && InMusicConcert) return 0;
        if (Ms2.Formats.World.EffectSkipTable.SoundEventOutOfView(effectSkip, part, owner.Kind, ToNumerics(at),
                Viewer?.Invoke() is { } eye ? ToNumerics(eye) : null)) { EffectSoundsOutOfView++; return 0; }
        // CSoundEventEffect::vfunc_3 (soundeventmgr.cpp:460): with the "mute all" option on (the sound options' first byte,
        // bMuteAll; not the mute while the window is in the background) no sound is made, so no voice is taken and the
        // cooltime below is not used
        if (GameOptions.Current.SoundOption.MuteAll) { EffectSoundsMuted++; return 0; }
        // CSoundEventEffect::vfunc_3 (soundeventmgr.cpp:463): a cooling cooltimeID makes no sound (GetTickCount ms)
        if (part.CooltimeId != 0 && cooltimes?.Use(part.CooltimeId, System.Environment.TickCount64) == false) { EffectSoundsCooling++; return 0; }
        string ev = part.SoundEventFor(owner.JobCode, GameOptions.SoundFlag.DisableJobSound);
        if (string.IsNullOrEmpty(ev)) return 0;
        float rate = owner.SoundPitch == 0 || pitchSounds == null ? 1f : PitchSoundTable.Factor(pitchSounds.ForVoice(owner.SoundPitch, part.SoundGroup));
        var follow = part.AttachToNode ? Ms2Godot.Net.EffectAttach.SoundParent(actor, part.ParentNode) : null;
        // applyNodeTransform (:524-526): the root's local is kXform under the named node, and an effect played on a node has
        // no world transform of its own (Unk_EffectTarget::m_pXform, effectparam.h:37), so the sound starts at that node
        if (follow != null && follow != actor && part.ApplyNodeTransform) at = follow.GlobalPosition;
        string path = part.SoundPathOf(ev);
        // the client plays an effect part's sound at full volume for every owner (no VolumeOtherPc here); only the
        // "other players' volume" option scales another player's (1 at its default, so the default is the client's)
        float gain = Ms2.Formats.Options.SoundMix.Shared.OwnerScale(owner.Kind);
        if (gain <= 0f) return 0;   // another player's sound with their volume at 0: no voice for a silent sound
        int voice = PlayEventVoice(path, at, part.SoundStartDelayFor(owner.JobCode), gain, follow, rate);
        if (voice != 0) EffectSoundsPlayed++;
        if (Ms2Godot.Net.LiveSession.LiveCheck) LogEffectSound(path, owner.Kind, at, voice);
        return voice;
    }

    /// <summary>The live check's line of an effect sound: its event, 2D or 3D, the listener's distance and what its voice plays at.</summary>
    void LogEffectSound(string path, int kind, Vector3 at, int voice)
    {
        var ev = library?.FindEvent(path);   // not a pick: that would count as a play of the event
        string mode = ev == null ? "no event" : ev.Is3D ? "3D" : "2D";
        string dist = HasListener ? ListenerAt.DistanceTo(at).ToString("F0") : "no listener";
        int slot = ui?.EventLimits.SlotOf(voice) ?? -1;
        string state = slot >= 0 && voices3d[slot] is { } v && IsInstanceValid(v)
            ? $"playing {v.Playing} db {v.VolumeDb:F1} attenuation {v.AttenuationModel} max {v.MaxDistance:F0} pan {v.PanningStrength:F2} bus {v.Bus} bus gain {SoundBuses.ChainGain(v.Bus):F2}"
            : "no voice";
        GD.Print($"audio: effect sound {path} kind {kind} {mode} at {at} listener {dist} away, voice {voice}: {state}");
    }

    /// <summary>
    /// The sound of <paramref name="voice"/> (<see cref="PlayEffectSound"/>'s return) stopped with its effect
    /// (CSoundEventEffect::vfunc_5 @0x141777520, soundeventmgr.cpp:612-626): at once, so one still waiting for its start
    /// delay never starts; with <paramref name="doNotStop"/> 10 s later (vfunc_9, :585-590). Nothing when the voice has
    /// gone to a newer sound.
    /// </summary>
    public void StopEffectSound(int voice, bool doNotStop)
    {
        ui?.EventLimits.Stop(voice, doNotStop, ui.AudioClock);   // the owner's bound stop stops the voice
    }

    /// <summary>The shortest fade of <see cref="FadeOutEffectSound"/>: the event's own fade-out is a few ms, which would click.</summary>
    public const double MinFadeOutSeconds = 0.06;

    /// <summary>
    /// A departure from the client, whose stops are immediate (<see cref="Ms2.Audio.SoundEvent.FadeOut"/>): <paramref name="voice"/>
    /// (<see cref="PlayEventVoice"/>'s return) fades out over its event's own fade-out, at least <see cref="MinFadeOutSeconds"/>, and
    /// then stops. Nothing when the voice has gone to a newer sound; a voice that does not play stops at once.
    /// </summary>
    public void FadeOutEffectSound(int voice)
    {
        int slot = ui?.EventLimits.SlotOf(voice) ?? -1;
        if (slot < 0) return;
        if (!Owns3d(slot)) { StopEffectSound(voice, false); return; }   // another audio node's voice (or a UI sound): its owner stops it
        if (Ms2Godot.Net.LiveSession.LiveCheck || LogVoices) GD.Print($"audio: voice {ui.AudioClock:F3} fade out slot {slot}");
        if (voices3d[slot] is not { } v || !IsInstanceValid(v) || !v.Playing) { StopEffectSound(voice, false); return; }
        double seconds = Math.Max(fadeOutMs3d[slot] / 1000.0, MinFadeOutSeconds);
        float from = v.VolumeDb;
        EndRepeats(slot);   // the next sound of a repeating event would come in at its full volume
        var tween = CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!IsInstanceValid(v) || ui.EventLimits.SlotOf(voice) != slot) { tween.Kill(); return; }   // taken by a newer sound
            v.VolumeDb = Mathf.Lerp(from, -60f, t);
            if (t >= 1f) StopEffectSound(voice, false);
        }), 0f, 1f, seconds);
    }

    /// <summary>A one-shot voice played out: no more volume sets for it, and it follows its node no longer (a followed effect
    /// dummy may sleep again).</summary>
    void Played(int slot)
    {
        if (repeats3d[slot] != null) return;   // its event goes on: the next sound is at the node's place too
        if (followed3d[slot] != null) { followed3d[slot] = null; following3d--; }
        gains3d.Clear(slot);
    }

    void StopVoice(int slot)
    {
        EndRepeats(slot);
        if (followed3d[slot] != null) { followed3d[slot] = null; following3d--; }
        gains3d.Clear(slot);
        if (voices3d[slot] is { } v && IsInstanceValid(v)) v.Stop();
    }

    /// <summary>
    /// Play a sound event at a world position (effect soundEvent parts, npc sounds). <paramref name="path"/> is the event name or
    /// "group/name"; <paramref name="delay"/> seconds later, at <paramref name="volume"/> times the event's own volume
    /// (CreateSoundEventEffectParam's volume). Attenuation follows the event's 3D distances. With <paramref name="follow"/> the
    /// sound keeps its offset from that node until the node leaves the tree, the sound plays out or the voice is reused.
    /// </summary>
    public bool PlayEventAt(string path, Vector3 position, float delay = 0, float volume = 1, Node3D follow = null) =>
        PlayEventVoice(path, position, delay, volume, follow) != 0;

    /// <summary><see cref="PlayEventAt"/>, returning the sound's voice for <see cref="StopEffectSound"/> (0 when nothing plays).</summary>
    public int PlayEventVoice(string path, Vector3 position, float delay, float volume, Node3D follow, float rate = 1f)
    {
        var clip = library?.ResolveEvent(path);
        // an event that repeats goes on after a silence: its first sound comes a spawn time later
        if (clip == null && library?.RepeatsOf(path) is { } times)
            for (int turns = 0; clip == null && turns < 100; turns++)
            {
                delay += (float)(times.NextSpawn(Random.Shared) / 1000.0);
                clip = library.ResolveEvent(path);
            }
        return clip == null ? 0 : PlayClipVoice(clip, position, delay, volume, follow, keep: true, rate, path);
    }

    /// <summary>The clips <see cref="PredecodeWork"/> handed to the main thread and <see cref="_Process"/> has not taken yet.</summary>
    int predecodePending;
    /// <summary>Event clips <see cref="Predecode"/> decoded on the pool threads and kept for their first play.</summary>
    public int SoundsPredecoded;
    /// <summary><see cref="Predecode"/>'s main-thread steps (run in <see cref="_Process"/>); apart from the music's
    /// <see cref="decodedSegments"/>, so a clip read ahead does not keep the bgm cue from going on with the next field
    /// (<see cref="CarryMusic"/> waits for that queue only).</summary>
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> predecoded = new();

    /// <summary>
    /// The soundEvent parts' sounds of the effect files <paramref name="xmls"/> as an owner of job code
    /// <paramref name="jobCode"/> plays them (<see cref="PlayEffectSound"/>'s event), decoded ahead on the pool threads
    /// (<see cref="Predecode"/>): an effect the own PC plays without a skill (a level-up, the job change) or an npc's first
    /// cast, hit or death otherwise reads and decodes its sound in that frame. The files are read and their parts listed on
    /// <see cref="PredecodeWork"/>'s pool thread too (<see cref="Ms2.Formats.World.EffectTable.SoundEvents"/>, under the
    /// table's lock), and the events looked up there; the main thread only copies the file names.
    /// </summary>
    public void PredecodeEffectSounds(Ms2.Formats.World.EffectTable table, IEnumerable<string> xmls, int jobCode)
    {
        if (table == null || library == null || xmls == null) return;
        var files = new List<string>();
        foreach (var xml in xmls)
            if (!string.IsNullOrEmpty(xml)) files.Add(xml);
        if (files.Count == 0) return;
        bool jobOff = GameOptions.SoundFlag.DisableJobSound;
        PredecodeEvents(into => table.SoundEvents(files, jobCode, jobOff, into, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
    }

    static readonly object dropSoundGate = new();
    static PackSet dropSoundPacks;
    static string[] dropSoundEvents;

    /// <summary>
    /// The item drops' and picks' sounds (<see cref="ItemDropTable.SoundIds"/>, about ten events), decoded ahead so a field's
    /// first drop or pick does not decode its sound in that frame. The item table is read on the pool thread, once per pack set.
    /// </summary>
    public void PredecodeDropSounds(PackSet packs)
    {
        if (packs == null || library == null) return;
        PredecodeEvents(into =>
        {
            string[] events;
            lock (dropSoundGate) events = dropSoundPacks == packs ? dropSoundEvents : null;
            if (events == null)
            {
                var ids = new ItemDropTable(packs).SoundIds();
                events = new string[ids.Count];
                for (int i = 0; i < ids.Count; i++) events[i] = DropEffects.SoundGroup + "/" + ids[i];
                lock (dropSoundGate) { dropSoundPacks = packs; dropSoundEvents = events; }
            }
            into.AddRange(events);
        });
    }

    /// <summary>The <see cref="Ms2Godot.Net.EffectPreload.NpcFiles"/> already handed to <see cref="PredecodeNpcSounds"/>.</summary>
    int npcFilesQueued;

    /// <summary>
    /// <see cref="PredecodeEffectSounds"/> of the npc effect files <paramref name="preload"/> listed since the last call: the
    /// field's npcs at its load, then an npc the field's list did not name as it spawns (NpcLayer, after
    /// <see cref="Ms2Godot.Net.EffectPreload.AddNpc"/>), so its first cast or hit does not decode the sound in that frame either. An npc
    /// plays its effects' plain events (job code 0). Nothing runs when no file was added.
    /// </summary>
    public void PredecodeNpcSounds(Ms2Godot.Net.EffectPreload preload)
    {
        var files = preload?.NpcFiles;
        if (files == null || files.Count <= npcFilesQueued) return;
        var added = new string[files.Count - npcFilesQueued];
        for (int i = 0; i < added.Length; i++) added[i] = files[npcFilesQueued + i];
        npcFilesQueued = files.Count;
        PredecodeEffectSounds(preload.Table, added, 0);
    }

    /// <summary>
    /// The own PC's step and landing sounds on the field's grounds, decoded ahead (<see cref="Predecode"/>) so its first step
    /// or jump on a ground does not decode in that frame: every MapAttribute the field's entities name, and "default" (a
    /// shape without an entity, <see cref="FootstepSounds.Ground"/>), each ground's every action and effect file
    /// (<see cref="GroundEffectTable.SoundsOfGrounds"/>). The entities are read and the ground files parsed on a pool thread;
    /// <see cref="FootstepSounds"/> takes the streams from here (<see cref="TryPredecoded"/>).
    /// </summary>
    void PredecodeFootsteps(Ms2.Formats.World.FieldMap map)
    {
        if (Footsteps?.Table is not { } table || library == null || map == null) return;
        var entities = map.Entities.ToArray();
        PredecodeEvents(into =>
        {
            var grounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "default" };
            foreach (var e in entities)
                if (e.Get("MapAttribute") is { Length: > 0 } m) grounds.Add(m);
            table.SoundsOfGrounds(grounds, into, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        });
    }

    /// <summary>A step's clip <see cref="Predecode"/> read: the stream <see cref="FootstepSounds"/> makes itself (no fade-in,
    /// no loop), else false.</summary>
    internal bool TryPredecoded(SoundClip clip, out (AudioStreamWav Wav, StereoChannels Stereo) sound)
    {
        sound = default;
        int fade = clip.Event?.FadeIn ?? 0;
        return fade <= 0 && !clip.Loops && decoded.TryGetValue((clip.Name, fade, false), out sound);
    }

    int ownFilesQueued;

    /// <summary>
    /// The own PC's sounds a first cast would otherwise decode in its frame: <see cref="PredecodeEffectSounds"/> of the own
    /// skills' effect files <paramref name="preload"/> listed since the last call (its skill book at the field's load and at
    /// a book change, <see cref="Ms2Godot.Net.EffectPreload.OwnFiles"/>) with the PC's <paramref name="jobCode"/>, and its
    /// skill motions' "skill_action" voice (StateSkill::TextKeyEvent, HudScene's own cast; <see cref="PlayEventVoice"/>'s path
    /// for the PC's <paramref name="gender"/> and job).
    /// </summary>
    public void PredecodeOwnSounds(Ms2Godot.Net.EffectPreload preload, int jobCode, int gender)
    {
        if (preload == null) return;
        var added = Slice(preload.OwnFiles, ref ownFilesQueued);
        if (added.Length > 0) PredecodeEffectSounds(preload.Table, added, jobCode);
        bool off = (GameOptions.Current?.StatusOption?.RegionKr ?? false) && GameOptions.SoundFlag.DisableJobSound;
        if (eventSounds?.VoicePath(EventSoundTable.SkillAction, gender, jobCode, true, SoundMusicEffectState.CasterMyPc, off) is { } voice)
            Predecode(voice);
    }

    /// <summary>The events <see cref="PredecodeEvents"/>' lists named, and their pool time (ms), for the live check (written
    /// by <see cref="PredecodeWork"/>'s thread only).</summary>
    public int EventsListed { get; private set; }
    double eventListMs;

    /// <summary>
    /// Runs <paramref name="work"/> on a pool thread (it reads data tables only: no engine call), then <paramref name="done"/>
    /// with its result and pool time (ms) on the main thread (<see cref="predecoded"/>, drained in <see cref="_Process"/>).
    /// Once the field leaves (<see cref="poolClosed"/>) the work is skipped, and a result made after it is never read; a work
    /// that throws warns and hands nothing.
    /// </summary>
    void OnPool<T>(Func<T> work, Action<T, double> done) where T : class
    {
        System.Threading.Tasks.Task.Run(() =>
        {
            T result = null;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try { if (!System.Threading.Volatile.Read(ref poolClosed)) result = work(); }
            catch (Exception ex) { EngineCalls.Warn("audio: sound list: " + ex.Message); }
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (result != null) predecoded.Enqueue(() => done(result, ms));
        });
    }

    int ownSkillsQueued, npcSkillsQueued, defencesQueued;
    /// <summary>The hit-sound inputs <see cref="PredecodeHitSounds"/> has: the listed npcs' defence materials, the own PC's
    /// attack materials (its skills' attacks, 0 as the worn weapon's) and the npcs' attack materials.</summary>
    readonly HashSet<int> hitDefences = new(), hitOwnAttacks = new(), hitNpcAttacks = new();
    /// <summary>The hit sound ids handed to <see cref="Predecode"/>.</summary>
    readonly HashSet<int> hitIdsQueued = new();
    /// <summary>The own PC's worn weapon's attackMaterial (<see cref="OwnWeaponMaterial"/>), kept across fields.</summary>
    static int hitWeapon;
    bool ownAttackOfWeapon;

    /// <summary>
    /// The hit sounds (table/hitSound.xml, <see cref="PlayHitSound"/>) the field's fights can play, decoded ahead
    /// (<see cref="Predecode"/>), bounded by what <paramref name="preload"/> listed: an npc's attack on the own PC
    /// (its skills' attackMaterial against the PC's defence material 1, RemoteLayer.CombatSounds), the own PC's cast on an
    /// npc (its skills' attackMaterial, 0 taking the worn weapon's, against each listed npc's defenceMaterial,
    /// OwnTagMagics.HitSounds) and a splash's (material 1, owner 0, against each npc's, NpcLayer.PlayHitSound). Each call takes
    /// the skills and npcs listed since the last one; their attack materials are read on a pool thread
    /// (<see cref="Ms2.Ui.Skills.SkillDamageTable.AttackMaterials"/> reads the skill tables the first time), the pairs and
    /// their ids on the main thread. Another PC's attacks and the dots' materials are not read ahead.
    /// </summary>
    public void PredecodeHitSounds(Ms2Godot.Net.EffectPreload preload)
    {
        if (preload == null || hitSounds == null || library == null || dataPacks == null) return;
        var own = Slice(preload.OwnSkills, ref ownSkillsQueued);
        var npc = Slice(preload.NpcSkills, ref npcSkillsQueued);
        var defences = Slice(preload.NpcDefences, ref defencesQueued);
        if (own.Length == 0 && npc.Length == 0 && defences.Length == 0) return;
        if (own.Length == 0 && npc.Length == 0) { HitSoundInputs(Array.Empty<int>(), Array.Empty<int>(), defences); return; }
        var damage = Ms2.Ui.GameTables.Shared(dataPacks, GameOptions.StringLanguage).SkillDamage;
        OnPool(() =>
        {
            var ownMats = new List<int>();
            var npcMats = new List<int>();
            foreach (var (id, level) in own) damage.AttackMaterials(id, level, ownMats);
            foreach (var (id, level) in npc) damage.AttackMaterials(id, level, npcMats);
            return new[] { ownMats, npcMats };
        }, (mats, ms) =>
        {
            eventListMs += ms;
            HitSoundInputs(mats[0], mats[1], defences);
        });
    }

    /// <summary>
    /// The own PC's worn weapon's attackMaterial (HudScene's worn refresh): the material of its attacks of material 0
    /// (<see cref="PredecodeHitSounds"/>), kept across fields; a new one queues its hit sounds against the field's listed npcs.
    /// </summary>
    /// <summary>The own PC's worn weapon's attackMaterial last given to <see cref="OwnWeaponMaterial"/>.</summary>
    public static int OwnWeapon => hitWeapon;

    public static void OwnWeaponMaterial(int material)
    {
        if (material == hitWeapon) return;
        hitWeapon = material;
        if (Instance is { ownAttackOfWeapon: true } audio) audio.HitSoundInputs(new[] { 0 }, Array.Empty<int>(), Array.Empty<int>());
    }

    static T[] Slice<T>(IReadOnlyList<T> list, ref int queued)
    {
        if (list == null || list.Count <= queued) return Array.Empty<T>();
        var added = new T[list.Count - queued];
        for (int i = 0; i < added.Length; i++) added[i] = list[queued + i];
        queued = list.Count;
        return added;
    }

    /// <summary>Adds hit-sound inputs and queues the ids of the pairs they make that no earlier call queued.</summary>
    void HitSoundInputs(IReadOnlyList<int> ownMats, IReadOnlyList<int> npcMats, IReadOnlyList<int> defences)
    {
        foreach (int a in npcMats)
            if (hitNpcAttacks.Add(a)) QueueHitPair(a, Ms2.Ui.Skills.CombatVoice.PcDefenceMaterial);
        foreach (int m in ownMats)
        {
            int a = m;
            if (a == 0) { ownAttackOfWeapon = true; a = hitWeapon; }
            if (hitOwnAttacks.Add(a))
                foreach (int d in hitDefences) QueueHitPair(a, d);
        }
        foreach (int d in defences)
        {
            if (!hitDefences.Add(d)) continue;
            QueueHitPair(1, d);
            foreach (int a in hitOwnAttacks) QueueHitPair(a, d);
        }
    }

    void QueueHitPair(int attack, int defence)
    {
        foreach (int id in hitSounds.Ids(attack, defence))
            if (id != 0 && hitIdsQueued.Add(id)) Predecode(HitSoundTable.EventPath(id));
    }

    /// <summary>The most PCM <see cref="Predecode"/> reads ahead for one field (by the bank sample's length, rate and
    /// channels): a field's npcs name 100-200 sound waves, most of them short.</summary>
    public const long PredecodeBudgetBytes = 48L << 20;
    /// <summary>The most clips <see cref="Predecode"/> reads ahead for one field.</summary>
    public const int PredecodeBudgetClips = 600;
    /// <summary>The event lists waiting for <see cref="PredecodeWork"/>, read on one pool thread in turn.</summary>
    readonly System.Collections.Concurrent.ConcurrentQueue<Action<List<string>>> toPredecode = new();
    int predecodeRunning;
    /// <summary>The clips a play decoded on the main thread first (<see cref="PlayClipVoice"/>, the steps), which
    /// <see cref="PredecodeWork"/> no longer reads.</summary>
    readonly HashSet<(string, int, bool)> playedFirst = new();     // under its own lock
    bool WasPlayedFirst((string, int, bool) key) { lock (playedFirst) return playedFirst.Contains(key); }
    void AddPlayedFirst((string, int, bool) key) { lock (playedFirst) playedFirst.Add(key); }
    // PredecodeWork's own state: its thread only (one reader at a time, predecodeRunning)
    readonly List<string> predecodeList = new();
    readonly HashSet<string> predecodePaths = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<(string, int, bool)> predecodeKeys = new();
    long predecodeBytes;
    /// <summary>The clips <see cref="Predecode"/> has queued for this field (written by <see cref="PredecodeWork"/>'s thread).</summary>
    public int SoundsQueued;
    /// <summary>The clips <see cref="Predecode"/> left to their first play: over the budget (written by
    /// <see cref="PredecodeWork"/>'s thread).</summary>
    public int SoundsOverBudget;
    /// <summary>The pool time of <see cref="Predecode"/>'s decodes (ms), for the live check.</summary>
    double predecodePoolMs;

    /// <summary>
    /// Every clip the event <paramref name="path"/> can pick (<see cref="SoundLibrary.ResolveEventClips"/>), its bank payload
    /// read and decoded on a pool thread and its fade-in baked there, then its stream built on the main thread
    /// (<see cref="_Process"/>, <see cref="predecoded"/>) into <see cref="decoded"/>, where <see cref="PlayClipVoice"/> finds it: the same wave the
    /// play would decode itself. A play that comes first decodes the clip itself, as before. The event is looked up (its
    /// bank opened the first time) on the pool thread too; the main thread only queues the path.
    /// </summary>
    public void Predecode(string path)
    {
        if (!string.IsNullOrEmpty(path)) PredecodeEvents(into => into.Add(path));
    }

    /// <summary>
    /// Queues <paramref name="list"/> for <see cref="PredecodeWork"/>, which runs it on its pool thread (it adds sound event
    /// paths and reads data files only: no engine call), then looks up and decodes every path's clips in turn. The clips are
    /// read one at a time on one pool thread (the field's load keeps the others), up to <see cref="PredecodeBudgetClips"/> and
    /// <see cref="PredecodeBudgetBytes"/> per field; once the field leaves (<see cref="_ExitTree"/>) the rest are dropped.
    /// </summary>
    void PredecodeEvents(Action<List<string>> list)
    {
        if (library == null || list == null) return;
        toPredecode.Enqueue(list);
        if (System.Threading.Interlocked.CompareExchange(ref predecodeRunning, 1, 0) == 0)
            System.Threading.Tasks.Task.Run(PredecodeWork);
    }

    /// <summary><see cref="PredecodeEvents"/>' pool thread: the waiting lists in turn, until none wait or the field leaves.</summary>
    void PredecodeWork()
    {
        for (;;)
        {
            while (!System.Threading.Volatile.Read(ref poolClosed) && toPredecode.TryDequeue(out var list)) PredecodeList(list);
            System.Threading.Volatile.Write(ref predecodeRunning, 0);
            // a list queued after the loop's last look: this thread takes it again unless another has started
            if (System.Threading.Volatile.Read(ref poolClosed) || toPredecode.IsEmpty
                || System.Threading.Interlocked.CompareExchange(ref predecodeRunning, 1, 0) != 0) return;
        }
    }

    /// <summary>One list's paths: each event's clips (<see cref="SoundLibrary.ResolveEventClips"/>, the bank opened the
    /// first time) not read yet, not played first and inside the budget, decoded in turn.</summary>
    void PredecodeList(Action<List<string>> list)
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        predecodeList.Clear();
        try { list(predecodeList); }
        catch (Exception ex) { EngineCalls.Warn("audio: sound list: " + ex.Message); return; }
        EventsListed += predecodeList.Count;
        eventListMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        foreach (var path in predecodeList)
        {
            if (System.Threading.Volatile.Read(ref poolClosed)) return;
            if (string.IsNullOrEmpty(path) || !predecodePaths.Add(path)) continue;
            SoundClip[] clips;
            try { clips = library.ResolveEventClips(path); }
            catch (Exception ex) { EngineCalls.Warn($"audio: predecode {path}: {ex.Message}"); continue; }
            if (clips == null) continue;
            foreach (var clip in clips)
            {
                if (clip == null) continue;
                var key = (clip.Name, clip.Event?.FadeIn ?? 0, clip.Loops);
                if (WasPlayedFirst(key) || predecodeKeys.Contains(key)) continue;
                long bytes = (long)(clip.Seconds * clip.Frequency * Math.Max(1, clip.Channels) * 2);
                if (predecodeKeys.Count >= PredecodeBudgetClips || predecodeBytes + bytes > PredecodeBudgetBytes) { SoundsOverBudget++; continue; }
                predecodeKeys.Add(key);
                predecodeBytes += bytes;
                SoundsQueued++;
                if (System.Threading.Volatile.Read(ref poolClosed)) return;
                PredecodeOne(clip, key);
            }
        }
    }

    void PredecodeOne(SoundClip clip, (string, int, bool) key)
    {
        if (WasPlayedFirst(key)) return;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var pcm = SafeDecode.Decode(clip, out var failure);
        if (failure != null) EngineCalls.Warn(failure);
        if (pcm == null) return;
        var data = EventFadeIn.Bytes(pcm, clip.Event?.FadeIn ?? 0, clip.Loops, out int begin, out int end);
        var stereo = Player3DOutput.Channels(pcm);
        int rate = pcm.Rate, channels = pcm.Channels;
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        System.Threading.Interlocked.Increment(ref predecodePending);
        // the closure keeps the baked bytes only, not the decoded samples too
        predecoded.Enqueue(() =>
        {
            int pending = System.Threading.Interlocked.Decrement(ref predecodePending);
            predecodePoolMs += ms;
            if (decoded.ContainsKey(key)) return;
            decoded[key] = (EventStream(rate, channels, data, clip.Loops, begin, end), stereo);
            SoundsPredecoded++;
            if (Ms2Godot.Net.LiveSession.LiveCheck && pending == 0)
                GD.Print($"audio: predecoded {SoundsPredecoded} clips, {System.Threading.Volatile.Read(ref predecodeBytes) >> 10} KB of PCM, {predecodePoolMs:F0} ms on the pool, {SoundsOverBudget} over the budget, {EventsListed} events listed in {eventListMs:F0} ms on the pool, at {audioClock:F1} s");
        });
    }

    /// <summary>On a pool thread: every wave of the event of <paramref name="path"/>, decoded and handed to the main thread for
    /// the event's play (an ambient event that does not loop, <see cref="AmbientSounds"/>).</summary>
    internal void PredecodeEvent(string path)
    {
        if (library?.ResolveEventClips(path) is not { } waves) return;
        foreach (var clip in waves)
            if (clip != null) PredecodeOne(clip, (clip.Name, clip.Event?.FadeIn ?? 0, clip.Loops));
    }

    /// <summary>A clip a play decoded on the main thread before <see cref="PredecodeWork"/> came to it: the reader skips it
    /// (the main thread keeps the play's own stream).</summary>
    internal void PlayedFirst(SoundClip clip, int fadeIn, bool loops) => AddPlayedFirst((clip.Name, fadeIn, loops));

    /// <summary><paramref name="clip"/>'s decoded sound, with <paramref name="keep"/> kept for the clip's next play.</summary>
    (AudioStreamWav Wav, StereoChannels Stereo) EventSound(SoundClip clip, bool keep)
    {
        var key = (clip.Name, clip.Event?.FadeIn ?? 0, clip.Loops);
        if (keep && decoded.TryGetValue(key, out var sound)) return sound;
        var pcm = PlayDecodes.Decode(clip, keep ? "3d" : "3d once");
        sound = pcm == null ? default : (EventStream(pcm, clip), Player3DOutput.Channels(pcm));   // a looping event loops until stopped
        if (keep) { decoded[key] = sound; AddPlayedFirst(key); }
        return sound;
    }

    /// <summary><see cref="PlayEventVoice"/> of an event clip already resolved. With <paramref name="keep"/> the decoded wave is kept
    /// for the next play of that clip; without it (a voice line) it is decoded for this play only. <paramref name="rate"/> is the
    /// event's pitch as a playback-rate factor (<see cref="PitchSoundTable.Factor"/>): the wave plays that much faster and so
    /// ends that much sooner. The clip's own rate, its definition's (<see cref="SoundClip.Rate"/>), comes on top.
    /// <paramref name="path"/> is the event's, for one that goes on starting sounds (<see cref="BeginRepeats"/>).</summary>
    int PlayClipVoice(SoundClip clip, Vector3 position, float delay, float volume, Node3D follow, bool keep, float rate = 1f, string path = null)
    {
        float own = rate;
        rate *= clip.Rate;
        bool repeats = clip.Repeats != null && path != null;
        var sound = EventSound(clip, keep);
        var wav = sound.Wav;
        if (wav == null) return 0;
        // the event's instance is taken as the effect is made, so it is held through the start delay too
        var ev = clip.Event;
        float audibility = Audibility(clip, clip.Volume * volume, position);
        double length = (clip.Seconds > 0 ? clip.Seconds : wav.GetLength()) / rate;
        if (ui == null) return 0;
        var pool = ui.EventLimits;
        double now = ui.AudioClock;
        bool holds = clip.Loops || repeats;   // sounds until it is stopped
        bool loopsFull = holds && pool.Looping >= pool.MaxLooping;
        // the session's pool: the UI's system sounds' instances and voices count with this one's, and a steal stops its victim
        // through the stop its owner bound
        int ticket = pool.Start(ev, audibility, now, now + delay + length, holds, out bool stolen);
        if (Ms2Godot.Net.LiveSession.LiveCheck || LogVoices)
            GD.Print($"audio: voice {now:F3} {ev?.FullPath ?? clip.Name} max {ev?.MaxPlaybacks} behavior {ev?.MaxPlaybacksBehavior} "
                     + (ticket == 0 ? "failed" : $"slot {pool.SlotOf(ticket)}{(stolen ? " stolen" : "")}") + $" sounding {pool.SoundingCount(now)} of the event {pool.SoundingOf(ev, now)}");
        if (ticket == 0) { EventSoundsFailed++; return 0; }
        int slot = pool.SlotOf(ticket);
        tickets3d[slot] = ticket;
        if (loopsFull && stolen) LoopsTaken++;   // the oldest looping sound gave its voice to a newer one
        var v = voices3d[slot];
        if (v == null)
        {
            v = voices3d[slot] = new AudioStreamPlayer3D { MaxDistance = 3000, UnitSize = 300 };
            int s = slot;
            v.Finished += () => Played(s);
            stopVoice3d[s] = () => StopVoice(s);
            AddChild(v);
            made3d++;
            Live3dPlayers++;
        }
        pool.Bind(ticket, stopVoice3d[slot]);
        EndRepeats(slot);   // an older sound's
        if (followed3d[slot] != null) following3d--;
        followed3d[slot] = follow;
        fadeOutMs3d[slot] = ev?.FadeOut ?? 0;
        if (follow != null)
        {
            // an empty bone node left idle is not posed for the frames after this one: held from the voice's start, not from the
            // first FollowVoices (which may run before this call in the frame)
            if (follow is Ms2Godot.Net.EffectBoneNode3D bone) bone.Hold();
            followOffset3d[slot] = position - follow.GlobalPosition;
            following3d++;
        }
        v.Stream = wav;
        v.PitchScale = rate;   // a reused voice is set back to 1 by the next sound
        LastPitchScale = v.PitchScale;
        v.GlobalPosition = position;
        v.Bus = SoundBuses.Of(clip);
        if (Ms2Godot.Net.LiveSession.LiveCheck) LogGain("3d", clip, clip.Volume * volume, v.Bus);
        SetAttenuation(v, slot, clip, clip.Volume * volume, position, sound.Stereo);
        if (Ms2Godot.Net.LiveSession.LiveCheck) LogRolloff(clip, clip.Volume * volume, position, v.VolumeDb);
        if (repeats) BeginRepeats(path, slot, ticket, clip, volume, own, delay, length);
        // the tree's timer outlives the field: a voice freed with it before the delay ends plays nothing
        // the voice's sound may be stopped, or the voice taken by a newer sound, before the delay ends
        if (delay > 0) TreeTimers.After(GetTree(), delay, () => { if (IsInstanceValid(v) && ui.EventLimits.SlotOf(ticket) == slot) Start3d(v, slot, clip); }); else Start3d(v, slot, clip);
        PositionalPlayed++;
        lastEvent = ev;
        LastEventAt = position;
        return ticket;
    }

    Ms2.Audio.FevEvent lastEvent;
    /// <summary>The last event sound that took a voice, "group/name", and its place (the scene checks read them).</summary>
    public string LastEventPath => lastEvent?.FullPath ?? "";
    public Vector3 LastEventAt { get; private set; }

    /// <summary>The playback rate the last event sound's voice was set to (the scene check of the voice pitch reads it).</summary>
    public float LastPitchScale { get; internal set; } = 1f;

    /// <summary>The sound of <paramref name="voice"/> (<see cref="PlayEventVoice"/>'s return) still holds its voice and plays.</summary>
    public bool VoicePlaying(int voice) =>
        ui?.EventLimits.SlotOf(voice) is int slot and >= 0 && voices3d[slot] is { } v && IsInstanceValid(v) && v.Playing;

    /// <summary>The sound of <paramref name="voice"/> still has its place in the session's pool: not stopped, not taken by a newer
    /// one. A repeating event has it between two of its sounds too.</summary>
    public bool HoldsVoice(int voice) => ui != null && ui.EventLimits.SlotOf(voice) >= 0;

    /// <summary>Print each event sound's voice choice (the play log of the pickup sound check).</summary>
    public static bool LogVoices;

    /// <summary>The new sound's volume at the listener for the quietest choices, measured from the camera's actor where the
    /// listener stands (Field's listener, soundservice.cpp:975-999). That is its gain times its curve's audibility at that
    /// distance (FMOD_EVENT_INFO.audibility: the occlusion blended by the pan level and no pan level gain,
    /// <see cref="DistanceRolloff.AudibilityAt"/>; the curve starts at FMOD's 3D min of 0), a 2D event's gain alone, or
    /// without either times the inverse distance from the event's range (<see cref="SoundClip.AudibilityAt"/>). Without a
    /// viewer it is the gain alone.</summary>
    float Audibility(SoundClip clip, float gain, Vector3 position) =>
        Viewer?.Invoke() is { } at ? clip.AudibilityAt(gain, at.DistanceTo(position)) : gain;

    internal static void LogGain(string player, SoundClip clip, float own, StringName bus)
    {
        float busGain = SoundBuses.ChainGain(bus);
        GD.Print($"audio: play {player} {clip.Name} category {clip.Category} bus {bus} own {own:F2} bus gain {busGain:F2} heard {own * busGain:F2}");
    }

    /// <summary>The gain of every player now (own volume, bus gain, playing), for the live check.</summary>
    public string DescribeGains()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < musicPlayers.Length; i++)
            if (musicPlayers[i] is { } m && IsInstanceValid(m))
                sb.Append($"music{i} own {Mathf.DbToLinear(m.VolumeDb):F2} bus {SoundBuses.BusGain(m.Bus):F2} playing {m.Playing}; ");
        if (ui != null && IsInstanceValid(ui)) ui.DescribeGains(sb);
        int playing = 0;
        foreach (var v in voices3d)
            if (v != null && IsInstanceValid(v) && v.Playing) { playing++; sb.Append($"3d {v.Bus} own {Mathf.DbToLinear(v.VolumeDb):F2} bus {SoundBuses.ChainGain(v.Bus):F2}; "); }
        sb.Append($"{playing} 3d playing, {Looping3d} looping, {Live3dPlayers} 3d players live, {AmbientSounds.Live} ambient players live; buses {SoundBuses.Describe()}");
        return sb.ToString();
    }

    // The banks hold MPEG layer II, which Godot's mp3 decoder rejects: play the decoded PCM.
    static AudioStreamWav Stream(int rate, int channels, byte[] data, bool loop) => new()
    {
        Format = AudioStreamWav.FormatEnum.Format16Bits,
        Stereo = channels == 2,
        MixRate = rate,
        Data = data,
        LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
        LoopBegin = 0,
        LoopEnd = data.Length / (2 * channels),
    };

    /// <summary>The stream of an event's sound: looping as the event does, with the event's fade-in baked into its start
    /// (<see cref="EventFadeIn"/>).</summary>
    internal static AudioStreamWav EventStream(Pcm16 pcm, SoundClip clip) =>
        EventStream(pcm.Rate, pcm.Channels, EventFadeIn.Bytes(pcm, clip.Event?.FadeIn ?? 0, clip.Loops, out int begin, out int end), clip.Loops, begin, end);

    /// <summary><see cref="EventStream(Pcm16, SoundClip)"/> of PCM whose fade-in is already baked (<see cref="EventFadeIn.Bytes"/>
    /// on a pool thread: <paramref name="data"/>, its loop <paramref name="begin"/> and <paramref name="end"/>), by the PCM's
    /// <paramref name="rate"/> and <paramref name="channels"/> alone, so the pool thread's result need not keep the decoded
    /// samples for it.</summary>
    internal static AudioStreamWav EventStream(int rate, int channels, byte[] data, bool loops, int begin, int end)
    {
        var wav = Stream(rate, channels, data, loops);
        wav.LoopBegin = begin;
        wav.LoopEnd = end;
        return wav;
    }
}
