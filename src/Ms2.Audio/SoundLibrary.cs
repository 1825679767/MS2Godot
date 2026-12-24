namespace Ms2.Audio;

/// <summary>A decoded-ready sound: the mp3 frame stream of a bank sample plus the bank's loop info and the volume to play at.</summary>
public sealed class SoundClip
{
    public string Name;
    volatile byte[] mp3;   // the first read publishes it to the readers outside payloadLock (Mp3, PayloadRead)
    Fsb5 payloadBank;
    FsbSample payloadSample;
    /// <summary>The clip's mp3 frame stream. An event clip's (<see cref="SoundLibrary.ResolveEvent"/>,
    /// <see cref="SoundLibrary.FromWave"/>) is read from its bank at its first read, so a caller that already holds the clip's
    /// decoded sound never reads the file.</summary>
    public byte[] Mp3
    {
        get
        {
            var data = mp3;
            if (data != null) return data;
            // one read: a second reader (the music's decode of a segment read ahead) waits for the read in progress
            lock (payloadLock)
            {
                data = mp3;
                if (data != null) return data;
                var bank = payloadBank;
                var sample = payloadSample;
                if (bank == null || sample == null) return null;
                return mp3 = bank.ReadPayload(sample);
            }
        }
        set { mp3 = value; payloadBank = null; payloadSample = null; }
    }

    readonly object payloadLock = new();

    /// <summary>The clip's <see cref="Mp3"/> is <paramref name="s"/>'s payload in <paramref name="bank"/>, read when first asked for.</summary>
    internal void PayloadFrom(Fsb5 bank, FsbSample s) { mp3 = null; payloadBank = bank; payloadSample = s; BankFile = bank.FileName; }
    /// <summary>The file name of the bank the clip's payload is in (null for a clip made from its mp3 alone).</summary>
    public string BankFile { get; private set; }
    /// <summary>The clip's payload has been read (or it was given its mp3).</summary>
    internal bool PayloadRead => mp3 != null;
    public int Frequency;
    public int Channels;
    public double Seconds;
    public int LoopStartSample = -1;
    public int LoopEndSample = -1;
    public float Volume = 1f;
    /// <summary>The playback rate the play's definition gave it (<see cref="SoundProperties.NextRate"/>).</summary>
    public float Rate = 1f;
    /// <summary>The definition of an event that plays its next sound by itself until it is stopped, for the time to it
    /// (<see cref="SoundProperties.NextSpawn"/>); null for an event that plays once or loops.</summary>
    public SoundProperties Repeats;
    /// <summary>The event's sound loops until it is stopped (<see cref="FevEvent.DefLoops"/>); a music segment's loop is the cue's.</summary>
    public bool Loops;
    public float MinDistance, MaxDistance;   // 3D events: attenuation range in world units (0 = not 3D)
    /// <summary>The listener distances at which the event's sound starts (<see cref="FevEvent.DefStartDistances"/>); any distance
    /// for a clip with no event.</summary>
    public float StartsFrom = float.NegativeInfinity, StartsTo = float.PositiveInfinity;
    /// <summary>Whether the sound starts with the listener <paramref name="distance"/> away (<see cref="StartsFrom"/>..<see cref="StartsTo"/>).</summary>
    public bool StartsAt(float distance) => distance >= StartsFrom && distance <= StartsTo;
    /// <summary>The event's volume by listener distance (<see cref="FevEvent.Rolloff"/>); null when it has none.</summary>
    public DistanceRolloff Rolloff;
    /// <summary>The client's category slot the event plays in (<see cref="SoundCategories"/>); -1 for none (a music
    /// segment, which the music system plays).</summary>
    public int Category = -1;
    /// <summary>Port extension: the clip is a combat sound of the effect category (<see cref="SoundCategories.IsCombat"/>),
    /// played on the <see cref="SoundCategories.CombatBus"/>, which sends to the effect bus.</summary>
    public bool Combat;
    /// <summary>The event the clip plays (<see cref="SoundLibrary.ResolveEvent"/>), whose playback limits choose its voice;
    /// null for a clip of no event.</summary>
    public FevEvent Event;
    /// <summary>The clip's event is 2D (its mode has FMOD_2D): FMOD neither attenuates nor pans it.</summary>
    public bool Is2D => Event is { Is3D: false };

    /// <summary>The gain the clip's voice puts out <paramref name="distance"/> from the listener when its player's volume is
    /// <paramref name="applied"/> (the volume the player was given, which holds its curve's gain already). A curve player and a 2D
    /// event's player have no attenuation of their own (Godot's model Disabled, max distance 0), so only its 3 dB ceiling applies;
    /// a clip with neither (no event) is Godot's inverse distance from its range (3000 / 300 when it has none).</summary>
    public float OutputGainAt(float applied, float distance)
    {
        float ceiling = MathF.Pow(10f, Player3DOutput.MaxDb / 20f);
        if (Rolloff != null || Is2D) return MathF.Min(applied, ceiling);
        float max = MaxDistance > 0 ? MaxDistance : 3000, unit = MinDistance > 0 ? MinDistance : 300;
        return distance > max ? 0 : MathF.Min(applied * unit / MathF.Max(distance, 1e-3f), ceiling);   // Godot clamps the total, not the distance term
    }

    /// <summary>The volume of the clip's new sound at <paramref name="distance"/> from the listener at <paramref name="gain"/>, for
    /// the quietest voice choice: its gain times its curve's audibility there (<see cref="DistanceRolloff.AudibilityAt"/>); a 2D
    /// event's gain alone at any distance, since FMOD leaves it unattenuated; without either, the inverse distance from the
    /// event's range (3000 / 300 when it has none), silent past its max.</summary>
    public float AudibilityAt(float gain, float distance)
    {
        if (Rolloff is { } curve) return gain * curve.AudibilityAt(distance);
        if (Is2D) return gain;
        float max = MaxDistance > 0 ? MaxDistance : 3000, unit = MinDistance > 0 ? MinDistance : 300;
        return distance >= max ? 0 : distance <= unit ? gain : gain * unit / distance;
    }
}

/// <summary>
/// Summary of a music cue resolved from the FEV segment graph:
/// - OneShot = true: Loop holds the single segment (plays once, no outgoing links).
/// - Intro != null: Intro plays first, then Loop repeats unconditionally.
/// - Bridge != null: Loop and Bridge alternate via parameter 5 (MusicIntermission 0 &lt;-&gt; 10).
/// - Otherwise: Loop repeats unconditionally.
/// </summary>
public sealed class MusicPlan
{
    public int Cue;
    public SoundClip Intro;
    public SoundClip Loop;
    public SoundClip Bridge;
    public bool OneShot;
    public int CrossfadeMs;
}

/// <summary>
/// The client's Data/Sound folder: MS2Sound.fev plus its FSB banks, for a chosen voice language (GetVoice():
/// 0 KR, 1 JP, 2 EN, 3 CN; CSoundService @0x1417aea70, soundservice.cpp:418-433). Resolves music cues/segments,
/// event paths (with full event group disambiguation) and voice programmer-sound tags to mp3 payloads.
/// </summary>
public sealed class SoundLibrary
{
    public FevProject Fev { get; }
    /// <summary>Client voice language id (0 KR, 1 JP, 2 EN, 3 CN; localepath.cpp:400).</summary>
    public int VoiceLanguage { get; }
    /// <summary>FMOD project language name passed to setLanguage ("Korea", "jp", "en", "cn").</summary>
    public string LanguageName => FevProject.VoiceLanguageName(VoiceLanguage);

    readonly string dir;
    Dictionary<string, string> files;
    readonly Dictionary<string, Fsb5> banks = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, (Fsb5 Bank, FsbSample Sample)> voiceTags;
    /// <summary><see cref="ResolveEvent"/>'s path to its event and the samples of its first definition's waves (null when the
    /// path gives nothing to play), made at the path's first call.</summary>
    readonly Dictionary<string, EventWaves> eventWaves = new(StringComparer.Ordinal);

    sealed class EventWaves
    {
        public readonly FevEvent Event;
        public readonly SoundDef Def;
        /// <summary>The definition's waves in their order, each with its sample (null Sample: the wave has none).</summary>
        public readonly (Fsb5 Bank, FsbSample Sample)[] Waves;
        /// <summary>Each entry's index in <see cref="Waves"/>, -1 for a silence; null when every entry is a wave.</summary>
        readonly int[] waveOf;

        public EventWaves(FevEvent ev, SoundDef def, (Fsb5, FsbSample)[] waves)
        {
            Event = ev; Def = def; Waves = waves;
            if (waves.Length == def.Entries.Length) return;
            waveOf = new int[def.Entries.Length];
            for (int i = 0, wave = 0; i < waveOf.Length; i++) waveOf[i] = def.Entries[i].Kind == 0 ? wave++ : -1;
        }

        /// <summary>The event starts sounds again and again until it is stopped: its definition does (<see
        /// cref="SoundProperties.Spawns"/>), and neither a loop nor an event that ends with its first sound stands against it.</summary>
        public bool Repeats => Def.Properties.Spawns && !Event.OneShot && !Event.DefLoops[0];

        public SoundPick Pick(Random rng)
        {
            int entry = SoundPicker.Next(Def, rng);
            int wave = waveOf == null || entry < 0 ? entry : waveOf[entry];
            var how = Def.Properties;
            return wave < 0 ? SoundPick.Nothing : new SoundPick(wave, how.NextVolume(rng), how.NextRate(rng));
        }
    }

    public SoundLibrary(string soundDir, int voiceLanguage = 0)
        : this(soundDir, LoadSharedFev(soundDir), voiceLanguage) { }

    SoundLibrary(string soundDir, FevProject fev, int voiceLanguage)
    {
        dir = soundDir;
        Fev = fev;
        VoiceLanguage = voiceLanguage;
    }

    static readonly Dictionary<string, FevProject> fevsByDir = new(StringComparer.Ordinal);
    static readonly Dictionary<(string Dir, int Voice), SoundLibrary> shared = new();

    internal static string ResolveFev(string soundDir)
    {
        var direct = Path.Combine(soundDir, "MS2Sound.fev");
        if (File.Exists(direct) || OperatingSystem.IsWindows() || !Directory.Exists(soundDir)) return direct;
        string best = null, bestName = null;
        foreach (var f in Directory.EnumerateFiles(soundDir))
        {
            var name = Path.GetFileName(f);
            if (!string.Equals(name, "MS2Sound.fev", StringComparison.OrdinalIgnoreCase)) continue;
            if (bestName == null || StringComparer.Ordinal.Compare(name, bestName) < 0) { best = f; bestName = name; }
        }
        return best ?? direct;
    }

    static FevProject LoadSharedFev(string soundDir)
    {
        lock (shared)
            return fevsByDir.TryGetValue(soundDir, out var f) ? f : fevsByDir[soundDir] = FevProject.Load(ResolveFev(soundDir));
    }

    /// <summary>
    /// The one library of a (Data/Sound folder, voice language) pair for the process. The client loads MS2Sound.fev once,
    /// at CSoundService init (@0x1417aee20, soundservice.cpp:515-561) with EventSystem::setLanguage(szLanguage) (:550),
    /// and keeps it for every field; banks opened through it stay with it. The table of libraries is under its lock (the
    /// login music's read ahead makes the library on a pool thread); a library itself is read on the pool threads too (the
    /// field audio's predecode reader), its lazy caches under <see cref="gate"/>.
    /// </summary>
    public static SoundLibrary Shared(string soundDir, int voiceLanguage = 0)
    {
        var key = (soundDir, voiceLanguage);
        lock (shared)
        {
            if (shared.TryGetValue(key, out var l)) return l;
            return shared[key] = new SoundLibrary(soundDir, LoadSharedFev(soundDir), voiceLanguage);
        }
    }

    /// <summary>The lock of the lazy caches <see cref="banks"/> and <see cref="eventWaves"/> (<see cref="files"/> and
    /// <see cref="voiceTags"/> are made once and published whole): the main thread and the field audio's predecode reader both resolve events. A bank file is
    /// opened and an event's waves found outside it, so a play on the main thread never waits for another bank's open; when
    /// two threads open the same one, the first kept wins and the other is dropped.</summary>
    readonly object gate = new();

    Dictionary<string, string> Files()
    {
        var known = System.Threading.Volatile.Read(ref files);
        if (known != null) return known;
        var made = ScanBankFiles(dir);
        return System.Threading.Interlocked.CompareExchange(ref files, made, null) ?? made;
    }

    internal static Dictionary<string, string> ScanBankFiles(string soundDir)
    {
        var entries = Directory.GetFiles(soundDir, "*.fsb", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive });
        Array.Sort(entries, static (a, b) => StringComparer.Ordinal.Compare(Path.GetFileName(a), Path.GetFileName(b)));
        var made = new Dictionary<string, string>(entries.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var f in entries) made.TryAdd(Path.GetFileName(f), f);   // the data is Windows-cased; deterministic on case-duplicate Linux files
        return made;
    }

    /// <summary>True when the FSB file for <paramref name="name"/> in <paramref name="voiceLanguage"/> exists on disk.</summary>
    public bool HasBankForVoice(string name, int voiceLanguage) =>
        Files().ContainsKey(Fev.BankFileNameForVoice(name, voiceLanguage));

    /// <summary>
    /// Opens the bank file for <paramref name="name"/> using the FEV LANG + bank suffix table for
    /// <see cref="VoiceLanguage"/>. When <paramref name="allowFallback"/> is true and the requested language's bank is not
    /// installed on disk, falls back to the FEV's default language suffix, then the unsuffixed bank name.
    /// </summary>
    public Fsb5 Bank(string name, bool allowFallback = true)
    {
        lock (gate)
            if (banks.TryGetValue(name, out var b)) return b;
        var map = Files();
        string primary = Fev.BankFileNameForVoice(name, VoiceLanguage);
        if (map.TryGetValue(primary, out var p)) return KeepBank(name, new Fsb5(p));
        if (allowFallback)
        {
            string defName = Fev.BankFileName(name, null);
            if (!defName.Equals(primary, StringComparison.OrdinalIgnoreCase) && map.TryGetValue(defName, out p))
                return KeepBank(name, new Fsb5(p));
            string bare = name + ".fsb";
            if (map.TryGetValue(bare, out p)) return KeepBank(name, new Fsb5(p));
        }
        throw new FileNotFoundException($"bank not found: {primary} (for {name}, language {LanguageName})");
    }

    /// <summary><paramref name="opened"/> kept as <paramref name="name"/>'s bank, unless another thread kept one first.</summary>
    Fsb5 KeepBank(string name, Fsb5 opened)
    {
        lock (gate)
        {
            if (banks.TryGetValue(name, out var first)) return first;
            return banks[name] = opened;
        }
    }

    static SoundClip Clip(Fsb5 bank, FsbSample s, float vol) => new()
    {
        Name = s.Name, Mp3 = bank.ReadPayload(s), Frequency = s.Frequency, Channels = s.Channels, Seconds = s.Seconds,
        LoopStartSample = s.LoopStart, LoopEndSample = s.LoopEnd, Volume = vol,
    };

    /// <summary>An event wave's clip: <see cref="Clip"/>'s, with the payload read at its first use (<see cref="SoundClip.Mp3"/>).</summary>
    static SoundClip WaveClip(Fsb5 bank, FsbSample s)
    {
        var clip = new SoundClip
        {
            Name = s.Name, Frequency = s.Frequency, Channels = s.Channels, Seconds = s.Seconds,
            LoopStartSample = s.LoopStart, LoopEndSample = s.LoopEnd, Volume = 1f,
        };
        clip.PayloadFrom(bank, s);
        return clip;
    }

    /// <summary>
    /// Resolves one FEV music segment to its bank sample clip, or null if the bank is missing or index is out of range. The
    /// clip's payload (0.7 to 4.5 MB for a field's music) is read at its first <see cref="SoundClip.Mp3"/> read: the field
    /// music resolves a segment on the main thread and reads it on the pool thread that makes it ready.
    /// </summary>
    public SoundClip ResolveSegment(MusicSegment seg)
    {
        if (seg == null || string.IsNullOrEmpty(seg.Bank)) return null;
        Fsb5 bank;
        try { bank = Bank(seg.Bank); } catch (FileNotFoundException) { return null; }
        if (seg.Index < 0 || seg.Index >= bank.Samples.Count) return null;
        return WaveClip(bank, bank.Samples[seg.Index]);
    }

    /// <summary>
    /// <see cref="ResolveSegment"/> for a cue's first segment (the clip read ahead for it, <see cref="ReadAheadCueStart"/>,
    /// when there is one), and the banks of every segment the cue can reach (its own
    /// segments and their links' targets) opened on a pool thread (<see cref="CueBanksOpening"/>): the later segments'
    /// resolves (the predecode of the next one, on the main thread) find their bank open. A bank's open reads its sample
    /// table (under 3 KB for a music bank); a cue's second bank (BGM3's bridge after BGM2's Tria) was opened by the predecode
    /// mid-play, a cold page wait of up to 50 ms in the frame.
    /// </summary>
    public SoundClip ResolveCueStart(MusicCue cue, MusicSegment start)
    {
        SoundClip clip = null;
        lock (readAheadGate)
        {
            // a cue start ends the read ahead: its segment's clip is taken (its payload read, or the read in progress
            // waited for), another segment's (or another library's) is dropped; a read ahead still resolving then keeps
            // nothing (its token is no longer current)
            if (readAhead.Clip != null && start != null && readAhead.Library == this && readAhead.SegmentId == start.Id)
                clip = readAhead.Clip;
            readAhead = default;
            readAheadEpoch++;
        }
        clip ??= ResolveSegment(start);
        if (clip == null || cue == null) return clip;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (gate)
            foreach (var seg in CueSegments(cue))
                if (!string.IsNullOrEmpty(seg.Bank) && !banks.ContainsKey(seg.Bank)) names.Add(seg.Bank);
        if (names.Count == 0) return clip;
        CueBanksOpening = Task.Run(() =>
        {
            foreach (var name in names)
            {
                try { Bank(name); }
                catch (FileNotFoundException) { }   // its segments resolve to null, as before
            }
        });
        return clip;
    }

    /// <summary>
    /// Reads the first segment of cue <paramref name="cueId"/> ahead, for the next cue start (<see cref="ResolveCueStart"/>):
    /// a cue that starts in a frame that ends a load (the login screen's build, a field's load end), whose payload read (up
    /// to 4.3 MB) the pool thread making it ready did not finish before that frame's end; the next frame (the login screen's
    /// first draw, the field's first) is long, and the music waited for its end. Run on a pool thread while the load goes
    /// on, with the <paramref name="token"/> its caller took (<see cref="BeginReadAhead"/>) before it queued the work: the
    /// cue's start segment resolved (its bank opened) and its payload read once, kept for the next cue start only, which
    /// takes it when it starts that segment and drops it otherwise. A read ahead whose token is no longer current (a cue
    /// start, a later read ahead, or a drop came after its token was taken) keeps nothing and reads no payload.
    /// </summary>
    public void ReadAheadCueStart(int cueId, long token)
    {
        if (!ReadAheadCurrent(token)) return;
        var cue = Fev.GetMusicCue(cueId);
        if (cue == null || cue.Segments.Count == 0) return;
        var start = Fev.GetMusicSegment(cue.StartSegmentId) ?? cue.Segments[0];
        var clip = ResolveSegment(start);
        if (clip == null) return;
        lock (readAheadGate)
        {
            if (readAheadEpoch != token) return;
            readAhead = (this, start.Id, clip);
        }
        // a drop or a cue start between the publish and here: the clip is no longer kept, so its payload is not read
        if (!ReadAheadCurrent(token)) return;
        _ = clip.Mp3;
        Interlocked.Increment(ref readAheadReads);
    }

    /// <summary>The payloads read ahead so far (<see cref="ReadAheadCueStart(int, long)"/>), for the tests.</summary>
    internal static long ReadAheadReads => Interlocked.Read(ref readAheadReads);
    static long readAheadReads;

    /// <summary><see cref="ReadAheadCueStart(int, long)"/> with a token taken now (a caller on the thread that would start
    /// the cue).</summary>
    public void ReadAheadCueStart(int cueId) => ReadAheadCueStart(cueId, BeginReadAhead());

    /// <summary>
    /// Takes the token for a read ahead (<see cref="ReadAheadCueStart(int, long)"/>), on the thread that starts cues, before
    /// the read ahead is queued: a read ahead not yet taken is dropped, and every earlier token stops being current, so a
    /// read ahead from an earlier load still resolving never replaces this one's.
    /// </summary>
    public static long BeginReadAhead()
    {
        lock (readAheadGate)
        {
            readAhead = default;
            return ++readAheadEpoch;
        }
    }

    /// <summary>No cue start, later read ahead or drop came since <paramref name="token"/> was taken.</summary>
    public static bool ReadAheadCurrent(long token)
    {
        lock (readAheadGate) return readAheadEpoch == token;
    }

    /// <summary>Drops the read ahead of <paramref name="token"/> (a load that ended without its cue start): its clip, kept
    /// or still resolving, is not kept. Nothing when a later read ahead or a cue start already replaced it.</summary>
    public static void DropReadAhead(long token)
    {
        lock (readAheadGate)
        {
            if (readAheadEpoch != token) return;
            readAhead = default;
            readAheadEpoch++;
        }
    }

    /// <summary>Drops any read ahead, kept or still resolving (a session's end: the next login reads its own).</summary>
    public static void DropReadAhead()
    {
        lock (readAheadGate)
        {
            readAhead = default;
            readAheadEpoch++;
        }
    }

    /// <summary>The read ahead is process wide (one music plays at a time, from one library at a time).</summary>
    static readonly object readAheadGate = new();
    /// <summary>The segment read ahead (<see cref="ReadAheadCueStart(int, long)"/>), its library and its clip, until the
    /// next cue start.</summary>
    static (SoundLibrary Library, int SegmentId, SoundClip Clip) readAhead;
    /// <summary>Bumped by every token taken, cue start and drop: a read ahead publishes only while its token is the epoch.</summary>
    static long readAheadEpoch;

    /// <summary>The last <see cref="ResolveCueStart"/>'s bank opens (a completed task when there were none to open).</summary>
    public Task CueBanksOpening { get; private set; } = Task.CompletedTask;

    /// <summary>Whether <paramref name="name"/>'s bank is open (its sample table read).</summary>
    public bool BankOpen(string name)
    {
        lock (gate) return banks.ContainsKey(name);
    }

    /// <summary>The segments a cue can play: its own and the targets of their links.</summary>
    public IEnumerable<MusicSegment> CueSegments(MusicCue cue)
    {
        var seen = new HashSet<int>();
        var stack = new Stack<MusicSegment>(cue.Segments);
        while (stack.Count > 0)
        {
            var seg = stack.Pop();
            if (seg == null || !seen.Add(seg.Id)) continue;
            yield return seg;
            foreach (var link in seg.OutgoingLinks) stack.Push(Fev.GetMusicSegment(link.TargetSegmentId));
        }
    }

    /// <summary>
    /// Resolves a music cue (the bgm id of table/fielddata.xml) using the FEV's real segment graph (theme start segment,
    /// outgoing links and parameter 5 conditions) rather than sample-name heuristics.
    /// </summary>
    public MusicPlan ResolveMusic(int cueId)
    {
        var cue = Fev.GetMusicCue(cueId);
        if (cue == null || cue.Segments.Count == 0) return null;
        var startSeg = Fev.GetMusicSegment(cue.StartSegmentId) ?? cue.Segments[0];
        var startClip = ResolveSegment(startSeg);
        if (startClip == null) return null;

        var plan = new MusicPlan { Cue = cueId, Loop = startClip, CrossfadeMs = cue.CrossfadeMs };
        if (startSeg.OutgoingLinks.Count == 0)
        {
            plan.OneShot = true;
            return plan;
        }
        if (MusicController.IsUnconditionalSelfLoop(startSeg))
            return plan;

        // Follow the cue's first outgoing transition (e.g. start -> loop or start -> bridge).
        var nextSeg = Fev.GetMusicSegment(startSeg.OutgoingLinks[0].TargetSegmentId);
        var nextClip = ResolveSegment(nextSeg);
        if (nextSeg == null || nextClip == null || nextSeg.Id == startSeg.Id)
            return plan;

        if (MusicController.IsUnconditionalSelfLoop(nextSeg))
        {
            // Intro (or silence lead-in) -> unconditionally looping main segment.
            plan.Intro = startClip;
            plan.Loop = nextClip;
        }
        else if (nextSeg.OutgoingLinks.Any(l => l.TargetSegmentId == startSeg.Id))
        {
            // Main segment <-> bridge/intermission alternating loop (param 5 toggled 0 <-> 10).
            plan.Loop = startClip;
            plan.Bridge = nextClip;
        }
        return plan;
    }

    /// <summary>
    /// An event to the sound a play of it takes: a wave of its first sound definition, picked as the definition says
    /// (<see cref="Pick"/>), at the event's volume times the definition's and at the definition's playback rate
    /// (<see cref="SoundClip.Rate"/>). <paramref name="path"/> is the event name, or a full "MS2Sound/Sound/group/name" path.
    /// Null when nothing plays: the path names no event with a sound, or the definition picked its silence (many attack and hit
    /// voices speak on some of the plays only). <see cref="FindEvent"/> tells the two apart, and does not count as a play.
    /// The path's event and waves are found at its first call and kept; each call makes a new clip, whose payload is read
    /// from the bank only when the clip's <see cref="SoundClip.Mp3"/> is first read.
    /// </summary>
    public SoundClip ResolveEvent(string path, Random rng = null)
    {
        var found = EventWavesOf(path);
        if (found == null) return null;
        var pick = found.Pick(rng ?? Random.Shared);
        if (!pick.Plays) return null;
        var (bank, sample) = found.Waves[pick.Wave];
        var clip = EventClip(found.Event, bank, sample);
        if (clip == null) return null;
        clip.Volume *= pick.Volume;
        clip.Rate = pick.Rate;
        if (found.Repeats) clip.Repeats = found.Def.Properties;
        return clip;
    }

    /// <summary>The event of <paramref name="path"/> that has a sound to play, null when there is none.</summary>
    public FevEvent FindEvent(string path) => EventWavesOf(path)?.Event;

    /// <summary>The definition of an event that plays its next sound by itself until it is stopped (<see cref="SoundClip.Repeats"/>);
    /// null for any other.</summary>
    public SoundProperties RepeatsOf(string path) => EventWavesOf(path) is { Repeats: true } found ? found.Def.Properties : null;

    /// <summary>
    /// What a play of <paramref name="path"/> takes: the wave's index in <see cref="ResolveEventClips"/> by the definition's play
    /// mode (at random by the entries' weights with or without repeats, shuffled, or in order), its silence among the choices,
    /// with the definition's volume and playback rate. <see cref="SoundPick.Nothing"/> for a silence and for a path that gives
    /// nothing.
    /// </summary>
    public SoundPick Pick(string path, Random rng = null) => EventWavesOf(path) is { } found ? found.Pick(rng ?? Random.Shared) : SoundPick.Nothing;

    /// <summary>
    /// Every clip <see cref="ResolveEvent"/> can pick for <paramref name="path"/>, in the definition's wave order (a null
    /// where that wave has no sample), so a caller that plays the event often keeps them and picks one per play
    /// (<see cref="Pick"/>) without a new clip each time. They are at the event's volume alone: the definition's and the rate
    /// come with each pick. Null when the event has no waves.
    /// </summary>
    public SoundClip[] ResolveEventClips(string path)
    {
        var found = EventWavesOf(path);
        if (found == null) return null;
        var clips = new SoundClip[found.Waves.Length];
        for (int i = 0; i < clips.Length; i++) clips[i] = EventClip(found.Event, found.Waves[i].Bank, found.Waves[i].Sample);
        return clips;
    }

    /// <summary><paramref name="path"/>'s kept <see cref="EventWaves"/>, found at the path's first call.</summary>
    EventWaves EventWavesOf(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        lock (gate)
            if (eventWaves.TryGetValue(path, out var known)) return known;
        var found = FindEventWaves(path);
        lock (gate)
        {
            if (eventWaves.TryGetValue(path, out var first)) return first;
            eventWaves[path] = found;
        }
        return found;
    }

    /// <summary>An event wave's clip at the event's volume, loops, category, distances, start distances and rolloff; null when the
    /// wave has no sample. The sound instance has no volume of its own: its +6 is its length on its layer's parameter
    /// (<see cref="FevEvent.DefStartDistances"/>).</summary>
    SoundClip EventClip(FevEvent ev, Fsb5 bank, FsbSample sample)
    {
        if (sample == null) return null;
        var clip = WaveClip(bank, sample);
        clip.Volume = ev.Volume;
        clip.Loops = ev.DefLoops[0];
        (clip.StartsFrom, clip.StartsTo) = ev.DefStartDistances[0];
        TakeCategory(ev, clip);
        clip.MinDistance = ev.MinDistance;
        clip.MaxDistance = ev.MaxDistance;
        clip.Event = ev;
        clip.Rolloff = ev.Rolloff;
        return clip;
    }

    /// <summary><paramref name="path"/>'s event and its first sound definition's waves with their samples
    /// (<see cref="WaveSample"/>); null when the path names no event, or its definition has no wave.</summary>
    EventWaves FindEventWaves(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        int cut = path.LastIndexOf('/');
        string name = cut < 0 ? path : path[(cut + 1)..];
        string group = cut < 0 ? null : path[..cut];
        var ev = Fev.FindEvent(name, group);
        if (ev == null || ev.Defs.Length == 0) return null;
        var def = Fev.Defs[ev.Defs[0]];
        var entries = def.Entries.Where(e => e.Kind == 0).ToArray();
        return entries.Length == 0 ? null : new EventWaves(ev, def, entries.Select(WaveSample).ToArray());
    }

    /// <summary>
    /// A wave of a sound definition: resolved directly through its FEV bank index (DefEntry.Bank -> Fev.Banks) in the
    /// configured <see cref="VoiceLanguage"/>. Handles language-prefixed sample names (e.g. "en_...") and falls back to
    /// name lookup within that bank when a language FSB's sample order differs from the default bank (as MS2Sound_Voice8_en does).
    /// </summary>
    public SoundClip FromWave(DefEntry w)
    {
        var (bank, s) = WaveSample(w);
        return s == null ? null : WaveClip(bank, s);
    }

    /// <summary><see cref="FromWave"/>'s bank and sample for <paramref name="w"/>; a null Sample when it has none.</summary>
    (Fsb5 Bank, FsbSample Sample) WaveSample(DefEntry w)
    {
        string stem = w.WaveStem;
        string prefix = FevProject.VoiceSamplePrefix(VoiceLanguage);
        if (w.Bank >= 0 && w.Bank < Fev.Banks.Count)
        {
            Fsb5 bank;
            try { bank = Bank(Fev.Banks[w.Bank]); } catch (FileNotFoundException) { bank = null; }
            if (bank != null)
            {
                if (w.BankIndex >= 0 && w.BankIndex < bank.Samples.Count)
                {
                    var s = bank.Samples[w.BankIndex];
                    if (MatchesWaveName(s.Name, stem, prefix))
                        return (bank, s);
                }
                var byName = (prefix.Length > 0 ? bank.Find(prefix + stem) : null) ?? bank.Find(stem);
                if (byName != null) return (bank, byName);
            }
        }
        return (null, null);
    }

    public static bool MatchesWaveName(string sampleName, string stem, string prefix)
    {
        if (string.IsNullOrEmpty(sampleName) || string.IsNullOrEmpty(stem)) return false;
        if (string.Equals(sampleName, stem, StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(prefix) && sampleName.Length == prefix.Length + stem.Length
            && sampleName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && sampleName.EndsWith(stem, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    /// <summary>
    /// Programmer-sound voice tag lookup over MS2Sound_Voice8 and MS2Sound_Voice9 for <see cref="VoiceLanguage"/>, ported
    /// from CSoundService::OpenVoiceStreams (@0x1417aff20, soundservice.cpp:804-848), BuildTagTable (@0x1417afb50, :733-800)
    /// and GetSubSound (@0x1417b0560, :880-903). Note: voice language 1 (JP) returns no streams in the client (:811-812, :755-757).
    /// </summary>
    public bool HasVoiceTag(string tag) => !string.IsNullOrEmpty(tag) && VoiceTags().ContainsKey(tag);

    /// <summary>CSoundService::GetSoundLength (@0x1417b04d0, soundservice.cpp:870-877): the tag's sub sound length in ms (BuildTagTable's
    /// getLength(FMOD_TIMEUNIT_MS), :783-784), or -1 for a tag the voice banks do not have. The length is the sample count over the
    /// sample rate, in whole ms.</summary>
    public int VoiceTagLength(string tag)
    {
        if (string.IsNullOrEmpty(tag) || !VoiceTags().TryGetValue(tag, out var hit)) return -1;
        var s = hit.Sample;
        return s.Frequency > 0 ? (int)(s.Samples * 1000 / s.Frequency) : 0;
    }

    /// <summary>
    /// Resolves a trigger/programmer voice tag (CEffectService::PlayTriggerVoice) in the current voice language. The sound plays as
    /// the programmer sound of the event "MS2Sound/Sound/Voice/ko" "1" (effectservice.cpp:1438), so the clip is that event's
    /// (<see cref="EventClip"/>: its volume, loop, category, 3D mode and distances, playback limits) with the tag's wave; the
    /// event is 2D in both data sets, so FMOD neither attenuates nor pans it. Without the event, a clip of the wave alone.
    /// </summary>
    public SoundClip ResolveVoiceTag(string tag)
    {
        if (string.IsNullOrEmpty(tag) || !VoiceTags().TryGetValue(tag, out var hit)) return null;
        triggerVoice ??= Fev.FindEvent(TriggerVoiceEvent, TriggerVoiceGroup);
        return triggerVoice is { Defs.Length: > 0 } ev ? EventClip(ev, hit.Bank, hit.Sample) : Clip(hit.Bank, hit.Sample, 1f);
    }

    FevEvent triggerVoice;

    /// <summary>The event's category on its clip: the options set the top-level category's volume (the clip's bus), the
    /// authored sub-category volumes stay in the clip's own volume; a combat event's clip is marked for the combat bus.
    /// Resolved once per event.</summary>
    void TakeCategory(FevEvent ev, SoundClip clip)
    {
        int slot = System.Threading.Volatile.Read(ref ev.CategorySlot);
        if (slot == -2)
        {
            slot = SoundCategories.TryResolve(Fev, ev.Category, out int s, out float belowTop) ? s : -1;
            ev.CategoryBelowTop = belowTop;
            ev.CategoryCombat = SoundCategories.IsCombat(slot, ev.Group);
            System.Threading.Volatile.Write(ref ev.CategorySlot, slot);
        }
        clip.Category = slot;
        clip.Combat = ev.CategoryCombat;
        if (slot >= 0) clip.Volume *= ev.CategoryBelowTop;
    }

    /// <summary>The programmer-sound event PlayTriggerVoice plays a voice tag through (effectservice.cpp:1438).</summary>
    public const string TriggerVoiceGroup = "MS2Sound/Sound/Voice/ko", TriggerVoiceEvent = "1";

    Dictionary<string, (Fsb5 Bank, FsbSample Sample)> VoiceTags()
    {
        var known = System.Threading.Volatile.Read(ref voiceTags);
        if (known != null) return known;
        var made = TagTable();
        return System.Threading.Interlocked.CompareExchange(ref voiceTags, made, null) ?? made;
    }

    /// <summary><see cref="VoiceTags"/>' table, built by the first caller (and kept unless another thread kept one first).</summary>
    Dictionary<string, (Fsb5 Bank, FsbSample Sample)> TagTable()
    {
        var table = new Dictionary<string, (Fsb5, FsbSample)>(StringComparer.OrdinalIgnoreCase);
        // CSoundService::OpenVoiceStreams (soundservice.cpp:809-833) & BuildTagTable (:753-764): case 1 (jp) returns early.
        if (VoiceLanguage != 0 && VoiceLanguage != 2 && VoiceLanguage != 3) return table;
        string prefix = FevProject.VoiceSamplePrefix(VoiceLanguage);
        foreach (var bankName in new[] { "MS2Sound_Voice8", "MS2Sound_Voice9" })
        {
            if (!HasBankForVoice(bankName, VoiceLanguage)) continue;
            var bank = Bank(bankName, allowFallback: false);
            foreach (var s in bank.Samples)
            {
                if (string.IsNullOrEmpty(s.Name)) continue;
                string key = prefix.Length > 0 && s.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? s.Name[prefix.Length..]
                    : s.Name;
                table[key] = (bank, s);
            }
        }
        return table;
    }

    /// <summary>A bank sample by its name in the bank, for sounds the client plays without an event.</summary>
    public SoundClip FindSample(string bankName, string sampleName)
    {
        var bank = Bank(bankName);
        var s = bank.Find(sampleName);
        return s == null ? null : Clip(bank, s, 1f);
    }
}
