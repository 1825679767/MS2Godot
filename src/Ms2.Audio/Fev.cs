using System.Text;

namespace Ms2.Audio;

/// <summary>One wave entry of a sound definition: the wave's file stem, its bank and sample index, and its weight.</summary>
public struct DefEntry
{
    public int Kind;         // 0 wave, 2 silence, 3 programmer sound
    public int Weight;       // out of the sum of the definition's weights (100, or 10000 for an authored share)
    /// <summary>The wave's file name in the FEV without its folder and extension: the name its FSB sample carries.</summary>
    public string WaveStem;
    public int Type;         // bank index in FevProject.Banks (0..Banks.Count-1)
    public int Bank => Type;
    public int BankIndex;    // index of the sample in its FSB bank
    public int Length;       // length in ms

    /// <summary>A silence: a definition's entry that plays nothing when it is picked.</summary>
    public bool IsSilence => Kind == 2;
}

public sealed class SoundDef
{
    public int NameIndex;
    /// <summary>The definition's record in the property table before the definitions (<see cref="Properties"/>).</summary>
    public int PropertiesIndex;
    /// <summary>How the definition picks and plays its sounds; definitions with the same record share it.</summary>
    public SoundProperties Properties = new();
    public DefEntry[] Entries = Array.Empty<DefEntry>();
    /// <summary>The last entry a play took (-1 before the first): one for all events of the definition, as in FMOD
    /// (fmod_event64 0x1800463d0, the definition's +0x30).</summary>
    internal int LastPick = -1;
    /// <summary>A shuffled definition's order, made at its first play, and the place in it (<see cref="SoundPicker"/>).</summary>
    internal int[] Order;
    internal int Position;
}

/// <summary>One bank entry in the FEV project with its per-language filename suffixes (from the LANG + LGCY bank table).</summary>
public sealed class FevBank
{
    public string Name;
    public uint Flags;
    public uint MaxStreams;
    /// <summary>Filename suffix per language in <see cref="FevProject.Languages"/> order (e.g. "", "_Kor_def", "_jp", "_en", "_cn").</summary>
    public string[] LanguageSuffixes = Array.Empty<string>();
}

/// <summary>A music parameter declared in the FEV interactive music section (comp/prms).</summary>
public sealed class MusicParameterDef
{
    public int Id;
    public string Name;
}

/// <summary>
/// A parameter condition on a music link (comp/lnks/lnk /cond/cprm).
/// FMOD Designer 4 condition ops: 0 equal, 1 not equal, 2 less, 3 less or equal, 4 greater, 5 greater or equal, 6 in range.
/// </summary>
public sealed class MusicCondition
{
    public const int OpEqual = 0;
    public const int OpNotEqual = 1;
    public const int OpLess = 2;
    public const int OpLessOrEqual = 3;
    public const int OpGreater = 4;
    public const int OpGreaterOrEqual = 5;
    public const int OpInRange = 6;

    public int Op;
    public int ParamId;
    public float Value1;
    public float Value2;

    /// <summary>Evaluates this condition against the current parameter value.</summary>
    public bool Matches(float value) => Op switch
    {
        OpEqual => MathF.Abs(value - Value1) <= 1e-4f,
        OpNotEqual => MathF.Abs(value - Value1) > 1e-4f,
        OpLess => value < Value1,
        OpLessOrEqual => value <= Value1,
        OpGreater => value > Value1,
        OpGreaterOrEqual => value >= Value1,
        OpInRange => value >= Value1 && value <= Value2,
        _ => false,
    };
}

/// <summary>An outgoing transition link from a music segment (comp/lnks/lnk  + lfsd).</summary>
public sealed class MusicLink
{
    public const int TransitionEndOfSegment = 4;

    public int Id;
    public int TargetSegmentId;
    public int TransitionType;   // 4 = end of segment
    public MusicCondition Condition;   // null = unconditional transition
}

/// <summary>A music segment: one sample of a bank, with its theme id and outgoing transition links.</summary>
public sealed class MusicSegment
{
    public int Id;
    public int ThemeId;
    public string Bank;      // e.g. "MS2Sound_BGM"
    public int Index;
    public List<MusicLink> OutgoingLinks = new();
}

/// <summary>A music theme (comp/thms/thm ): its start segment, crossfade time and member segments.</summary>
public sealed class MusicTheme
{
    public int Id;
    public int CrossfadeMs;
    public int StartSegmentId;
    public List<MusicSegment> Segments = new();
}

/// <summary>A music cue (CSoundEventMgr::PlayMusic id) with its theme, start segment and segments ordered by segment id.</summary>
public sealed class MusicCue
{
    public int Id;
    public string Name;
    public int Theme;
    public int StartSegmentId;
    public int CrossfadeMs;
    public MusicTheme ThemeInfo;
    public List<MusicSegment> Segments = new();
}

/// <summary>An event category of the FEV project (FMOD::EventCategory): its name, authored volume and pitch, and its
/// sub-categories. A sub-category's volume multiplies with its parents' (FMOD Ex category volumes are hierarchical).</summary>
public sealed class FevCategory
{
    public string Name;
    public float Volume = 1f, Pitch;
    public FevCategory Parent;
    public List<FevCategory> Children = new();
}

/// <summary>A sound event: its group path, category, volume, 3D distances and sound definitions.</summary>
public sealed class FevEvent
{
    public string Name;
    public string Group;      // full FMOD event group path, e.g. "MS2Sound/Sound/Skill/Berserker"
    public string FullPath => string.IsNullOrEmpty(Group) ? Name : Group + "/" + Name;
    public string Category;   // the event's own category: "effect", "environment", "UISound", "npcVoice/..."
    public bool IsSimple;     // true for simple events (type 0x10), false for complex events (type 0x08)
    public float Volume = 1f;
    /// <summary>The record's mode at +0x34 has FMOD_3D (0x10; a 2D event has FMOD_2D, 0x08).</summary>
    public bool Is3D;
    /// <summary>The record's mode word at +0x34 (FMOD_MODE bits: 3D / 2D, and the rolloff, <see cref="RolloffModel"/>).</summary>
    public int Mode;
    /// <summary>The rolloff the mode asks for: custom (0x04000000), else linear square (0x00400000), else linear (0x00200000),
    /// else inverse (0x00100000, FMOD's default). No MS2Sound.fev event sets two of them, and none sets linear square.</summary>
    public RolloffModel RolloffModel => (Mode & FevProject.CustomRolloff) != 0 ? RolloffModel.Custom
        : (Mode & FevProject.LinearSquareRolloff) != 0 ? RolloffModel.LinearSquare
        : (Mode & FevProject.LinearRolloff) != 0 ? RolloffModel.Linear : RolloffModel.Inverse;
    /// <summary>3D min and max distance of a complex 3D event, from its record's +0x38 and +0x3c (FMOD_EVENTPROPERTY_3D_MINDISTANCE,
    /// _3D_MAXDISTANCE; a 2D event holds FMOD's 1 / 10000 there). The min is 0 in every MS2Sound.fev 3D event. 0 / 0 when
    /// the event has no range (2D, simple, or a record holding 1 / 1).</summary>
    public float MinDistance, MaxDistance;
    /// <summary>The volume by listener distance of a 3D event (<see cref="DistanceRolloff"/>): a complex one's built-in volume
    /// envelope (effect 0xc) on the "(distance)" parameter with its 3D Pan Level and direct Occlusion envelopes there; flat
    /// (gain 1) for a custom rolloff event without that volume envelope (every simple 3D event); null for 2D events.</summary>
    public DistanceRolloff Rolloff;
    /// <summary>The event's 3D pan level property, record +0x9c (FMOD_EVENTPROPERTY_3D_PANLEVEL; fmod_event64's event
    /// loader 0x180014168 reads it into event+0x168 after the fields of +0x6c..+0x98, read in order). 1 on every
    /// MS2Sound.fev 3D event.</summary>
    public float PanLevel = 1f;
    public int[] Defs = Array.Empty<int>();
    /// <summary>The listener distances at which the sound starts (parallel to <see cref="Defs"/>): a sound instance sits on its
    /// layer's parameter from its start (+10) over its length (+6), both fractions of the parameter's range, and FMOD starts it
    /// only while the parameter is inside. On a layer driven by "(distance)" that is a distance range checked when the event
    /// starts: the FMOD Designer runtime (fmod_event.dll, the game's own) leaves Ride_Claxon (System/02100036, length 0.1907 of
    /// 0..3750) silent when it starts 720 or more away and plays it at channel volume 1 times its curve from 715 in, and a one-shot
    /// started inside plays on past the end. Any distance (negative to positive infinity) for a sound on another layer, which
    /// nothing moves, and for a simple event's.</summary>
    public (float From, float To)[] DefStartDistances = Array.Empty<(float From, float To)>();
    /// <summary>Whether the sound loops until the event is stopped (parallel to <see cref="Defs"/>): a sound instance's loop
    /// mode (<see cref="FevProject.LoopModeOneShot"/> plays once, the other two loop).</summary>
    public bool[] DefLoops = Array.Empty<bool>();
    /// <summary>The event has a looping sound, so it plays until stopped (FMOD_EVENT_INFO.lengthms is -1 for it).</summary>
    public bool Loops => Array.IndexOf(DefLoops, true) >= 0;
    /// <summary>The event ends when its sounds have played out (FMOD_EVENTPROPERTY_ONESHOT, as fmod_event64 reports it): a
    /// layered event's flag 0x80000 at +0x48, and a simple event whose sound neither loops nor starts again by itself.</summary>
    public bool OneShot;
    /// <summary>The client's category slot of <see cref="Category"/> (<see cref="SoundCategories.TryResolve"/>), resolved
    /// at the event's first play: -2 until then, -1 for none.</summary>
    internal int CategorySlot = -2;
    internal float CategoryBelowTop = 1f;
    /// <summary>The event plays on the combat bus (<see cref="SoundCategories.IsCombat"/>), resolved with <see cref="CategorySlot"/>.</summary>
    internal bool CategoryCombat;
    /// <summary>The event's playback limits from its record (laid out against the FMOD Designer 4.44 example project's
    /// .fdp and .fev): +0x28 priority (0 the most important), +0x2c max playbacks, +0x78 max playbacks behavior
    /// (FMOD_EVENTPROPERTY_PRIORITY, _MAX_PLAYBACKS, _MAX_PLAYBACKS_BEHAVIOR, fmod_event.h:185-187).</summary>
    public int Priority, MaxPlaybacks, MaxPlaybacksBehavior;
    /// <summary>The event's fade-in and fade-out in milliseconds, record +0x8c and +0x90 (FMOD_EVENTPROPERTY_FADEIN, _FADEOUT,
    /// fmod_event.h, ints). These match what the client's fmod_event64 runtime reports for property indexes 36 / 37, for
    /// example 5 / 5 for the meso pickup event (MS2Sound/Sound/Item/09200002). The fade-in is baked into the sound's start
    /// (<see cref="EventFadeIn"/>). The fade-out is unused because the client's stops are immediate.</summary>
    public int FadeIn, FadeOut;
}

/// <summary>
/// Reader of MS2Sound.fev (FMOD Designer 4.x project, version 0x45): language table, bank names and per-language suffixes,
/// event group hierarchy, sound definitions (index = the value an event's sound refers to), and the interactive music
/// system (parameters, cues, themes, segments and conditional transition links).
/// </summary>
public sealed class FevProject
{
    byte[] d;
    int lgcy, lgcyEnd;
    string projName = "";
    string[] strr = Array.Empty<string>();
    readonly List<string> languages = new();
    int defaultLanguageIndex;
    readonly List<string> banks = new();
    readonly List<FevBank> bankTable = new();
    readonly Dictionary<string, FevBank> banksByName = new(StringComparer.OrdinalIgnoreCase);
    readonly List<SoundDef> defs = new();
    readonly List<MusicParameterDef> musicParameters = new();
    readonly Dictionary<int, string> cueNames = new();
    readonly Dictionary<int, int> cueToTheme = new();
    readonly Dictionary<int, MusicSegment> segmentsById = new();
    readonly Dictionary<int, MusicTheme> themesById = new();
    readonly Dictionary<int, List<MusicSegment>> themeSegments = new();
    sealed class PairIgnoreCase : IEqualityComparer<(string Group, string Name)>
    {
        public static readonly PairIgnoreCase Instance = new();
        public bool Equals((string Group, string Name) x, (string Group, string Name) y) =>
            string.Equals(x.Group, y.Group, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string Group, string Name) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Group ?? ""),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name ?? ""));
    }

    FevCategory rootCategory;
    readonly List<string> groups = new();
    readonly Dictionary<string, List<FevEvent>> eventsByGroup = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string Group, string Name), FevEvent> eventsByGroupAndName = new(PairIgnoreCase.Instance);
    readonly Dictionary<string, FevEvent[]> events = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Languages => languages;
    public int DefaultLanguageIndex => defaultLanguageIndex;
    public IReadOnlyList<string> Banks => banks;
    public IReadOnlyList<FevBank> BankTable => bankTable;
    public IReadOnlyList<SoundDef> Defs => defs;
    public IReadOnlyList<MusicParameterDef> MusicParameters => musicParameters;
    public IReadOnlyCollection<int> CueIds => cueToTheme.Keys;
    public IReadOnlyList<string> Groups => groups;
    public int EventCount => eventsByGroupAndName.Count;
    /// <summary>The project's event category tree (the root is FMOD's "master").</summary>
    public FevCategory RootCategory => rootCategory;
    /// <summary>The category at <paramref name="path"/> ("npcVoice/npcMaidVoiceMonologue/Arita"), from the root's
    /// children down; null when a step names no category. Names compare as FMOD does, case-insensitively.</summary>
    public FevCategory FindCategory(string path)
    {
        if (rootCategory == null || string.IsNullOrEmpty(path)) return null;
        var c = rootCategory;
        int start = 0;
        while (start <= path.Length)
        {
            int end = path.IndexOf('/', start);
            if (end < 0) end = path.Length;
            var step = path.AsSpan(start, end - start);
            FevCategory next = null;
            foreach (var k in c.Children)
                if (step.Equals(k.Name, StringComparison.OrdinalIgnoreCase)) { next = k; break; }
            if (next == null) return null;
            c = next;
            start = end + 1;
        }
        return c;
    }

    /// <summary>Every event of the project, in group order.</summary>
    public IEnumerable<FevEvent> AllEvents => eventsByGroupAndName.Values;
    public IEnumerable<string> EventNames => events.Keys;
    public IReadOnlyList<FevEvent> EventsNamed(string name) => events.TryGetValue(name, out var l) ? l : Array.Empty<FevEvent>();

    public static FevProject Load(string path)
    {
        var p = new FevProject { d = File.ReadAllBytes(path) };
        p.Parse();
        p.d = null;
        // the string table, the shared-value pools and the per-event scratch are only read while parsing
        p.strr = null;
        p.pool = null;
        p.rolloffs = null;
        return p;
    }

    /// <summary>
    /// Maps the client's voice language id (GetVoice(), localepath.cpp:400; 0 KR, 1 JP, 2 EN, 3 CN) to the FMOD project
    /// language name passed to EventSystem::setLanguage (CSoundService init @0x1417aea70, soundservice.cpp:418-433).
    /// </summary>
    public static string VoiceLanguageName(int voiceIndex) => voiceIndex switch
    {
        1 => "jp",
        2 => "en",
        3 => "cn",
        _ => "Korea",
    };

    /// <summary>
    /// Sample name prefix stripped by CSoundService::BuildTagTable (@0x1417afb50, soundservice.cpp:752-764) and carried by
    /// non-Korean voice FSB sub-sounds (empty for Korean).
    /// </summary>
    public static string VoiceSamplePrefix(int voiceIndex) => voiceIndex switch
    {
        1 => "jp_",
        2 => "en_",
        3 => "cn_",
        _ => "",
    };

    /// <summary>
    /// Bank filename suffix from the FEV LANG + bank table for <paramref name="languageName"/> (e.g. "Korea" -> "_Kor_def",
    /// "en" -> "_en", "jp" -> "_jp", "cn" -> "_cn" for voice banks; "" for non-voice banks). Falls back to the project's
    /// default language index when the language name is absent.
    /// </summary>
    public string BankSuffix(string bankName, string languageName)
    {
        if (!banksByName.TryGetValue(bankName, out var bank) || bank.LanguageSuffixes.Length == 0) return "";
        int li = FindLanguageIndex(languageName);
        if (li < 0 || li >= bank.LanguageSuffixes.Length)
            li = defaultLanguageIndex >= 0 && defaultLanguageIndex < bank.LanguageSuffixes.Length ? defaultLanguageIndex : 0;
        return bank.LanguageSuffixes[li] ?? "";
    }

    /// <summary>The FSB file name for a bank in a project language (e.g. "MS2Sound_Voice_en.fsb").</summary>
    public string BankFileName(string bankName, string languageName) => bankName + BankSuffix(bankName, languageName) + ".fsb";

    /// <summary>The FSB file name for a bank given the client's voice index (0 KR, 1 JP, 2 EN, 3 CN).</summary>
    public string BankFileNameForVoice(string bankName, int voiceIndex) => BankFileName(bankName, VoiceLanguageName(voiceIndex));

    int FindLanguageIndex(string languageName)
    {
        if (string.IsNullOrEmpty(languageName)) return -1;
        for (int i = 0; i < languages.Count; i++)
            if (string.Equals(languages[i], languageName, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    int U32(int o) => BitConverter.ToInt32(d, o);
    uint U32U(int o) => BitConverter.ToUInt32(d, o);
    ushort U16(int o) => BitConverter.ToUInt16(d, o);
    float F32(int o) => BitConverter.ToSingle(d, o);

    /// <summary>The count or byte length at <paramref name="o"/>, of things of at least <paramref name="each"/> bytes that lie
    /// after it. A damaged file's value that is negative or more than the rest of the file can hold is refused: taken as it is,
    /// it moves the reader back (or past the largest position) and the parse reads the same bytes for ever.</summary>
    int Size(int o, int each)
    {
        int n = U32(o);
        if (n < 0 || n > (d.Length - o - 4) / each) throw new InvalidDataException($"FEV: bad size {n} at {o}");
        return n;
    }

    /// <summary>The length of a text that counts its closing zero, so it is never 0.</summary>
    int TextSize(int o) => Size(o, 1) is > 0 and var n ? n : throw new InvalidDataException($"FEV: bad size 0 at {o}");

    /// <summary>The deepest category or group nesting read (the projects of both data sets load under it); a damaged
    /// file's must not run the thread out of stack, which no catch would stop.</summary>
    const int DeepestNesting = 64;
    static void CheckNesting(int depth)
    {
        if (depth > DeepestNesting) throw new InvalidDataException($"FEV: nested more than {DeepestNesting} deep");
    }

    void Parse()
    {
        if (Encoding.ASCII.GetString(d, 0, 4) != "RIFF" || Encoding.ASCII.GetString(d, 8, 4) != "FEV ")
            throw new InvalidDataException("not an FEV file");
        int strrOff = -1, obct = -1, langOff = -1, eprpOff = -1;
        int o = 36;   // inside LIST PROJ (RIFF 12, FMT 12, LIST header 12)
        int end = d.Length;
        while (o + 8 <= end)
        {
            string tag = Encoding.ASCII.GetString(d, o, 4);
            int size = Size(o + 4, 1);
            if (tag == "LGCY") { lgcy = o + 8; lgcyEnd = o + 8 + size; }
            else if (tag == "STRR") strrOff = o + 8;
            else if (tag == "OBCT") obct = o + 8;
            else if (tag == "LANG") langOff = o + 8;
            else if (tag == "EPRP") eprpOff = o + 8;
            o += 8 + size + (size & 1);
        }
        if (lgcy == 0 || strrOff < 0) throw new InvalidDataException("FEV without LGCY / STRR");
        ReadStrings(strrOff);
        if (langOff >= 0) ReadLanguages(langOff);
        int afterBanks = ReadBanks();
        int defCount = ObjectCount(obct, 17);
        ReadDefs(defCount, out int defsEnd);
        ReadMusic(defsEnd);
        if (eprpOff >= 0) ReadEnvelopePoints(eprpOff);
        int groupsStart = ReadCategoryTree(afterBanks, null);
        ReadEventGroups(groupsStart);
    }

    /// <summary>The effect id of an event's volume envelope.</summary>
    const int EnvelopeVolume = 0xc;
    /// <summary>The envelope flags word's bits (fmod_event64's per-layer envelope loop 0x180025590): disabled, 3D Pan Level
    /// (0x400, to set3DPanLevel at 0x180026614), Occlusion (0x2000, to set3DOcclusion at 0x18002599f: sub-index 0 the direct
    /// occlusion, 1 the reverb one). The volume envelope's word is 0xc.</summary>
    const int EnvelopeDisabled = 0x1, EnvelopePanLevel = 0x400, EnvelopeOcclusion = 0x2000;
    float[] envX, envY;
    int[] envShape;

    // EPRP: u32 count, then 12-byte envelope points (f32 x as a fraction of the parameter's range, f32 value, u32 shape: the
    // segment's curve, DistanceRolloff.PointCurve / PointLinear).
    void ReadEnvelopePoints(int o)
    {
        int n = Size(o, 12);
        envX = new float[n];
        envY = new float[n];
        envShape = new int[n];
        for (int i = 0; i < n; i++) { envX[i] = F32(o + 4 + 12 * i); envY[i] = F32(o + 8 + 12 * i); envShape[i] = U32(o + 12 + 12 * i); }
    }

    /// <summary>An envelope's points as distances (its x is a fraction of the parameter's range <paramref name="min"/>..<paramref name="max"/>)
    /// values and shapes; false when there is none or a point index is out of the EPRP table.</summary>
    bool Points(int env, float min, float max, out float[] dist, out float[] value, out int[] shape)
    {
        dist = value = null;
        shape = null;
        if (env < 0 || envX == null || !(max > min)) return false;
        int n = Size(env + 20, 4);
        var dd = new float[n];
        var vv = new float[n];
        var ss = new int[n];
        for (int i = 0; i < n; i++)
        {
            int k = U32(env + 24 + 4 * i);
            if ((uint)k >= (uint)envX.Length) return false;
            dd[i] = min + envX[k] * (max - min);
            vv[i] = envY[k];
            ss[i] = envShape[k];
        }
        dist = dd;
        value = vv;
        shape = ss;
        return true;
    }

    void ReadStrings(int o)
    {
        int n = Size(o, 4);
        strr = new string[n];
        int bas = o + 4 + 4 * n;
        for (int i = 0; i < n; i++)
        {
            int s = bas + U32(o + 4 + 4 * i);
            int e = Array.IndexOf(d, (byte)0, s);
            strr[i] = Encoding.UTF8.GetString(d, s, e - s);
        }
    }

    // LANG: u32 count, count x (u32 len, ascii+NUL), u32 defaultLanguageIndex.
    void ReadLanguages(int o)
    {
        int n = Size(o, 4);
        int p = o + 4;
        for (int i = 0; i < n; i++)
        {
            int len = Size(p, 1);
            languages.Add(len > 1 ? Encoding.ASCII.GetString(d, p + 4, len - 1) : "");
            p += 4 + len;
        }
        defaultLanguageIndex = U32(p);
    }

    // OBCT: object count, then (kind, count) pairs; kind 17 counts the sound definitions.
    int ObjectCount(int obct, int kind)
    {
        int n = Size(obct, 8);
        for (int i = 0; i < n; i++)
            if (U32(obct + 4 + i * 8) == kind) return U32(obct + 8 + i * 8);
        throw new InvalidDataException("FEV: no sound definition count");
    }

    // LGCY header: 8 bytes, project name (u32 len + chars), u32 bankCount, u32 langCount, then per bank:
    // u32 flags, u32 maxStreams, langCount x (u64 hash, u32 suffixStrIndex), u32 nameLen + chars.
    int ReadBanks()
    {
        int o = lgcy + 8;
        int len = TextSize(o);
        projName = Encoding.ASCII.GetString(d, o + 4, len - 1);
        o += 4 + len;
        int count = Size(o, 12);
        int langCount = Size(o + 4, 12);
        int p = o + 8;
        for (int i = 0; i < count; i++)
        {
            uint flags = U32U(p);
            uint maxStreams = U32U(p + 4);
            p += 8;
            var suffixes = new string[langCount];
            for (int l = 0; l < langCount; l++)
            {
                int suffixIdx = U32(p + 8);
                suffixes[l] = suffixIdx >= 0 && suffixIdx < strr.Length ? strr[suffixIdx] : "";
                p += 12;
            }
            int nlen = TextSize(p);
            string name = Encoding.ASCII.GetString(d, p + 4, nlen - 1);
            p += 4 + nlen;
            var fb = new FevBank { Name = name, Flags = flags, MaxStreams = maxStreams, LanguageSuffixes = suffixes };
            banks.Add(name);
            bankTable.Add(fb);
            banksByName[name] = fb;
        }
        return p;
    }

    // Category tree immediately after the bank table: len-prefixed name, f32 volume, f32 pitch, u32 maxPlay, u32 steal, u32 nSub, sub...
    int ReadCategoryTree(int p, FevCategory parent, int depth = 0)
    {
        CheckNesting(depth);
        int len = Size(p, 1);
        var c = new FevCategory
        {
            Name = len > 1 ? Encoding.UTF8.GetString(d, p + 4, len - 1) : "",
            Volume = F32(p + 4 + len),
            Pitch = F32(p + 8 + len),
            Parent = parent,
        };
        if (parent == null) rootCategory = c; else parent.Children.Add(c);
        p += 4 + len + 16;
        int nSub = Size(p, 24);
        p += 4;
        for (int i = 0; i < nSub; i++) p = ReadCategoryTree(p, c, depth + 1);
        return p;
    }

    int SkipUserProps(int p)
    {
        int n = Size(p, 12);
        p += 4;
        for (int i = 0; i < n; i++)
        {
            int len = Size(p, 1);
            p += 4 + len;
            int type = U32(p);
            p += 4;
            if (type == 0 || type == 1) p += 4;
            else if (type == 2) { int slen = Size(p, 1); p += 4 + slen; }
            else throw new InvalidDataException($"FEV: unknown user property type {type}");
        }
        return p;
    }

    // EventGroup hierarchy: u32 numTopGroups, then recursively:
    // u32 nameIdx, userProps, u32 numSubGroups, u32 numEvents, subGroups[], events[].
    void ReadEventGroups(int p)
    {
        int topCount = Size(p, 16);
        p += 4;
        for (int i = 0; i < topCount; i++)
            p = ParseGroup(p, projName);
    }

    int ParseGroup(int p, string prefix, int depth = 0)
    {
        CheckNesting(depth);
        int nameIdx = U32(p);
        p += 4;
        string gname = strr[nameIdx];
        string gpath = string.IsNullOrEmpty(prefix) ? gname : prefix + "/" + gname;
        p = SkipUserProps(p);
        int nSub = Size(p, 16);
        int nEv = Size(p + 4, EventHead);
        p += 8;
        groups.Add(gpath);
        var groupList = new List<FevEvent>(nEv);
        eventsByGroup[gpath] = groupList;
        for (int i = 0; i < nSub; i++)
            p = ParseGroup(p, gpath, depth + 1);
        for (int i = 0; i < nEv; i++)
            p = ParseEvent(p, gpath, groupList);
        return p;
    }

    /// <summary>A fade time from the record (ms); 0 for anything past a minute, which no event has.</summary>
    static int Ms(int v) => v is > 0 and <= 60000 ? v : 0;

    /// <summary>One instance per distinct string of the project (categories, wave stems) while parsing.</summary>
    Dictionary<string, string> pool = new(StringComparer.Ordinal);
    string Pooled(string v)
    {
        if (pool.TryGetValue(v, out var have)) return have;
        pool[v] = v;
        return v;
    }

    /// <summary>One instance per distinct curve while parsing: a rolloff never changes, and thousands of events share theirs.</summary>
    Dictionary<DistanceRolloff, DistanceRolloff> rolloffs = new(SameRolloff.Instance);
    sealed class SameRolloff : IEqualityComparer<DistanceRolloff>
    {
        public static readonly SameRolloff Instance = new();
        public bool Equals(DistanceRolloff x, DistanceRolloff y) => x.SameAs(y);
        public int GetHashCode(DistanceRolloff r) => r.ContentHash();
    }
    DistanceRolloff Shared(DistanceRolloff r)
    {
        if (rolloffs.TryGetValue(r, out var have)) return have;
        rolloffs[r] = r;
        return r;
    }

    /// <summary>The event being read's defs, loops and start distances, frozen into its arrays (<see cref="FreezeDefs"/>).</summary>
    readonly List<int> evDefs = new();
    readonly List<bool> evLoops = new();
    readonly List<(float From, float To)> evStarts = new();
    void FreezeDefs(FevEvent ev)
    {
        if (evDefs.Count == 0) return;
        ev.Defs = evDefs.ToArray();
        ev.DefLoops = evLoops.ToArray();
        ev.DefStartDistances = evStarts.ToArray();
    }

    const int OneShotFlag = 0x80000;

    /// <summary>The bytes of an event record before what its type adds.</summary>
    const int EventHead = 0xa8;

    int ParseEvent(int p, string groupPath, List<FevEvent> groupList)
    {
        int start = p;
        int etype = U32(p);
        int nameIdx = U32(p + 4);
        string name = strr[nameIdx];
        float vol = F32(p + 24);
        if (!(vol >= 0 && vol <= 8)) vol = 1f;
        var ev = new FevEvent
        {
            Name = name,
            Group = groupPath,
            IsSimple = etype == 0x10,
            Volume = vol,
            Priority = U32(p + 0x28),
            MaxPlaybacks = U32(p + 0x2c),
            MaxPlaybacksBehavior = U32(p + 0x78),
            FadeIn = Ms(U32(p + 0x8c)),
            FadeOut = Ms(U32(p + 0x90)),
        };
        ev.Mode = U32(p + 0x34);
        ev.Is3D = (ev.Mode & 0x10) != 0;
        ev.OneShot = (U32(p + 0x48) & OneShotFlag) != 0;
        if (etype == 8 && ev.Is3D)
        {
            float a = F32(p + 0x38), b = F32(p + 0x3c);
            if (a >= 0 && b > a && b < 1e6f) { ev.MinDistance = a; ev.MaxDistance = b; }
        }
        float pan = F32(p + 0x9c);
        if (pan >= 0 && pan <= 1) ev.PanLevel = pan;   // set3DPanLevel takes 0..1 only
        p = start + EventHead;
        evDefs.Clear();
        evLoops.Clear();
        evStarts.Clear();
        if (etype == 0x10)
        {
            // Simple event: u32 flags, then one 54-byte sound entry (u32 defIdx, u16 flags, f32 length, f32 start, u32 at +14 the
            // loop mode, ...); it has no parameter, so the sound always starts.
            p += 4;
            AddEventDef(ev, U32(p), U32(p + 14), -1, 0, 1);
            p += 54;
            FreezeDefs(ev);
            ev.OneShot = ev.Defs.Length > 0 && !ev.DefLoops[0] && !defs[ev.Defs[0]].Properties.Spawns;
            // no envelopes: a custom rolloff 3D one is heard at gain 1 at every distance (DistanceRolloff)
            if (ev.Is3D && ev.RolloffModel == RolloffModel.Custom) ev.Rolloff = Shared(new DistanceRolloff(Array.Empty<float>(), Array.Empty<float>(), panLevel: ev.PanLevel));
        }
        else if (etype == 8)
        {
            volumeEnvs.Clear();
            defPlaces.Clear();
            panEnvs.Clear();
            occlusionEnvs.Clear();
            int nLayers = Size(p, 10);
            p += 4;
            for (int l = 0; l < nLayers; l++)
            {
                // layer: u32 flags, u16 the parameter that drives the layer's envelopes (an index into the event's
                // parameters; the event system's layer load reads it into the layer's +0x40), u16 sounds, u16 envelopes
                int layerParam = U16(p + 4);
                int nSnd = U16(p + 6);
                int nEnv = U16(p + 8);
                p += 10;
                for (int s = 0; s < nSnd; s++)
                {
                    // the 58-byte sound instance, laid out as the simple one: +6 its length and +10 its start on the layer's parameter
                    AddEventDef(ev, U32(p), U32(p + 14), layerParam, F32(p + 10), F32(p + 6));
                    p += 58;
                }
                for (int e = 0; e < nEnv; e++)
                {
                    int nPts = Size(p + 20, 4);
                    // u32 unit (-1 built-in, else a DSP unit), u32 name length (0 here), u32 sub-index (the occlusion's
                    // direct 0 / reverb 1), u32 effect, u32, u32 point count, the points; the envelope's parameter is its layer's
                    if (ev.Is3D && U32(p) == -1 && U32(p + 12) == EnvelopeVolume && nPts > 0) volumeEnvs.Add((p, layerParam));
                    int flags = U32(p + 12);
                    if (ev.Is3D && nPts > 0 && (flags & EnvelopePanLevel) != 0 && (flags & EnvelopeDisabled) == 0) panEnvs.Add((p, layerParam));
                    // any Occlusion envelope is built-in whatever its unit says (fmod_event64's loader 0x1800229c9 makes an
                    // envelope a DSP parameter only with none of 0x1f8 / 0xffff3e00 in its flags)
                    if (ev.Is3D && nPts > 0 && (flags & EnvelopeOcclusion) != 0 && (flags & EnvelopeDisabled) == 0 && U32(p + 8) == 0)
                        occlusionEnvs.Add((p, layerParam));
                    p += 24 + 4 * nPts + 8;
                }
            }
            int nParams = Size(p, 32);
            // 32-byte parameters: u32 name (STRR), u32, f32 min, f32 max, ...
            // the curve is the first volume envelope of a layer driven by the "(distance)" parameter
            // and the pan level and direct occlusion the first 3D Pan Level / Occlusion envelope of such a layer
            float[] vd = null, vg = null, pd = null, pv = null, od = null, ov = null;
            bool distance = false;
            for (int q = 0; q < nParams && defPlaces.Count > 0; q++)
            {
                int r = p + 4 + 32 * q;
                if (strr[U32(r)] != "(distance)") continue;
                float min = F32(r + 8), max = F32(r + 12);
                foreach (var (at, param, from, length) in defPlaces)
                    if (ev.Is3D && param == q && max > min) evStarts[at] = (min + from * (max - min), min + (from + length) * (max - min));
                break;
            }
            FreezeDefs(ev);
            int[] vs = null, ps = null, os = null;
            for (int q = 0; q < nParams && volumeEnvs.Count + panEnvs.Count + occlusionEnvs.Count > 0; q++)
            {
                int r = p + 4 + 32 * q;
                if (strr[U32(r)] != "(distance)") continue;
                float min = F32(r + 8), max = F32(r + 12);
                foreach (var (env, param) in volumeEnvs)
                    if (param == q) { Points(env, min, max, out vd, out vg, out vs); break; }
                foreach (var (env, param) in panEnvs)
                    if (param == q) { Points(env, min, max, out pd, out pv, out ps); break; }
                foreach (var (env, param) in occlusionEnvs)
                    if (param == q) { Points(env, min, max, out od, out ov, out os); break; }
                distance = true;
                break;
            }
            // without a "(distance)" parameter (Voice/ko/Monster/60000700's is named "6000") nothing moves the envelopes: they hold
            // their first point, the value at the parameter's start. FMOD plays that one at pan level 0 (probe render, channel pan3d 0);
            // its volume envelope holds 1 there, as the render's channel vol, so only the pan level is taken.
            float heldPan = 1;
            if (!distance && ev.Is3D && panEnvs.Count > 0 && Points(panEnvs[0].Offset, 0, 1, out _, out var hp, out _)) heldPan = hp[0];
            p += 4 + 32 * nParams;
            // custom: the "(distance)" volume envelope, or gain 1 without one; a linear, linear square or inverse event: FMOD's
            // model on its range, times that envelope when it has one
            // a looping first sound with an end on "(distance)" is silent past it (DistanceRolloff.PlaysTo)
            float playsTo = ev.DefLoops.Length > 0 && ev.DefLoops[0] ? ev.DefStartDistances[0].To : float.PositiveInfinity;
            if (ev.Is3D && ev.RolloffModel == RolloffModel.Custom)
                ev.Rolloff = Shared(new DistanceRolloff(vd ?? Array.Empty<float>(), vg ?? Array.Empty<float>(), shape: vs, panLevel: ev.PanLevel * heldPan,
                    panDistance: pd, panValue: pv, panShape: ps, occlusionDistance: od, occlusionValue: ov, occlusionShape: os, playsTo: playsTo));
            else if (ev.Is3D && ev.MaxDistance > ev.MinDistance)
                ev.Rolloff = Shared(new DistanceRolloff(vd ?? Array.Empty<float>(), vg ?? Array.Empty<float>(), ev.RolloffModel, ev.MinDistance, ev.MaxDistance,
                    ev.PanLevel, pd, pv, vs, ps, od, ov, os, playsTo));
        }
        else
        {
            throw new InvalidDataException($"FEV: unknown event type 0x{etype:x} in {groupPath}");
        }
        p = SkipUserProps(p);
        int nCats = Size(p, 4);
        p += 4;
        string cat = "";
        for (int c = 0; c < nCats; c++)
        {
            int clen = Size(p, 1);
            if (c == 0 && clen > 1) cat = Pooled(Encoding.UTF8.GetString(d, p + 4, clen - 1));
            p += 4 + clen;
        }
        ev.Category = cat;
        groupList.Add(ev);
        eventsByGroupAndName[(groupPath, name)] = ev;
        // nearly every name is one event's: an array of one, grown on the few shared names
        events[ev.Name] = events.TryGetValue(ev.Name, out var named) ? [.. named, ev] : [ev];
        return p;
    }

    /// <summary>A sound instance's loop mode (its u32 at +14): FMOD Designer's three, one-shot and the two loops. Every voice
    /// and hit sound of the KMS2 and GMS2 projects is a one-shot; the keep, remain, idle and loop sounds are 0 or 2 (2 only in
    /// layered events). A loop plays until the event stops, which is what FMOD's own lengthms of -1 reports.</summary>
    public const int LoopModeOneShot = 1;

    /// <summary>The rolloff bits of an event's mode word (FMOD_3D_INVERSEROLLOFF, _LINEARROLLOFF, _LINEARSQUAREROLLOFF,
    /// _CUSTOMROLLOFF; fmod.h).</summary>
    public const int InverseRolloff = 0x00100000, LinearRolloff = 0x00200000, LinearSquareRolloff = 0x00400000, CustomRolloff = 0x04000000;

    /// <summary>The 3D volume envelopes of the event being read, with their layer's parameter.</summary>
    readonly List<(int Offset, int Param)> volumeEnvs = new(), panEnvs = new(), occlusionEnvs = new();

    /// <summary>The instances read by loop mode: [0], [1], [2] for the three modes, [3] for any other value (counted as a loop).</summary>
    public readonly int[] LoopModeCounts = new int[4];

    /// <summary>The event being read: each new def's index in <see cref="FevEvent.Defs"/> with its instance's layer parameter, start
    /// and length, made a distance range once the parameters are read.</summary>
    readonly List<(int At, int Param, float Start, float Length)> defPlaces = new();

    /// <summary>A sound instance: its def <paramref name="ord"/>, loop mode, and its place on its layer's parameter
    /// <paramref name="param"/> (-1 none) from <paramref name="start"/> over <paramref name="length"/>. A def the event already has
    /// keeps its first instance's place.</summary>
    void AddEventDef(FevEvent ev, int ord, int loopMode, int param, float start, float length)
    {
        LoopModeCounts[loopMode is >= 0 and <= 2 ? loopMode : 3]++;
        if (ord < 0 || ord >= defs.Count || defs[ord].Entries.Length == 0) return;
        bool loops = loopMode != LoopModeOneShot;
        int at = evDefs.IndexOf(ord);
        if (at < 0)
        {
            evDefs.Add(ord);
            evLoops.Add(loops);
            evStarts.Add((float.NegativeInfinity, float.PositiveInfinity));
            // a place the runtime could not hold (outside 0..1) is left as anywhere
            if (param >= 0 && start >= 0 && length > 0 && start + length <= 1.0001f && !(start == 0 && length >= 1))
                defPlaces.Add((evDefs.Count - 1, param, start, length));
        }
        else if (loops) evLoops[at] = true;
    }

    bool PlainName(int o, out int len)
    {
        len = U32(o + 8);
        if (len < 2 || len > 400 || o + 12 + len > d.Length || d[o + 11 + len] != 0) return false;
        for (int i = 0; i < len - 1; i++) if (d[o + 12 + i] < 0x20 || d[o + 12 + i] > 0x7e) return false;
        return true;
    }

    // Sound definition table: count, then per definition (name index, property record, entry count) and its entries.
    // Entry: kind 0 = wave: (0, weight, length, name, bankIndex, sampleIndex, lengthMs); kind 2 = silence (2, weight);
    // kind 3 = programmer sound (3, weight).
    // The property records stand right before it, after their own u32 count (which the object counts do not give): the search
    // goes by that count, so it passes the file once, and bytes that only read like a definition table are not taken.
    void ReadDefs(int count, out int end)
    {
        for (int at = lgcy; at + 12 <= lgcyEnd; at++)
        {
            int n = U32(at);
            if (n < 0 || n == 0 && count > 0) continue;
            long start = at + 4 + (long)n * SoundProperties.Size;
            if (start + 8 > lgcyEnd || U32((int)start) != count) continue;
            if (TryDefs((int)start + 4, count, out end))
            {
                int highest = -1;
                foreach (var def in defs) highest = Math.Max(highest, def.PropertiesIndex);
                if (highest < n) { ReadProperties((int)start, highest); return; }
            }
            defs.Clear();
        }
        throw new InvalidDataException("FEV: sound definition table not found");
    }

    /// <summary>Gives the definitions their property records, which end at the definition table's start <paramref name="end"/>.
    /// Bytes further back can read like a count of theirs too: it is the least one above the definitions' highest index.</summary>
    void ReadProperties(int end, int highest)
    {
        if (highest < 0) return;
        int n = highest + 1;
        while (U32(end - n * SoundProperties.Size - 4) != n) n++;   // ends at the count the search came from
        var table = new SoundProperties[n];
        for (int i = 0; i < table.Length; i++) table[i] = ReadProperty(end + (i - n) * SoundProperties.Size);
        foreach (var def in defs) def.Properties = table[def.PropertiesIndex];
    }

    /// <summary>One record (<see cref="SoundProperties"/>). A number FMOD could not play by (a damaged file's) keeps the
    /// record's default.</summary>
    SoundProperties ReadProperty(int o)
    {
        var r = new SoundProperties();
        if (U32(o) is >= 0 and <= 15 and var mode) r.PlayMode = mode;
        int min = U32(o + 4), max = U32(o + 8), most = U32(o + 12);
        if (min >= 0 && max >= min) { r.SpawnMin = min; r.SpawnMax = max; }
        if (most > 0) r.MaxSpawned = most;
        if (F32(o + 16) is >= 0 and <= 1 and var volume) r.Volume = volume;
        if (F32(o + 32) is >= 0 and <= 1 and var lowest) r.VolumeRandom = lowest;
        if (F32(o + 36) is >= -1 and <= 1 and var pitch) r.Pitch = pitch;
        if (F32(o + 52) is >= 0 and <= 1 and var spread) r.PitchRandom = spread;
        return r;
    }

    bool TryDefs(int p, int count, out int end)
    {
        end = 0;
        // the parse's scratch: a local, so the largest definition's run is not kept once the table is read
        var defEntries = new List<DefEntry>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                if (p + 12 > lgcyEnd) return false;
                var df = new SoundDef { NameIndex = U32(p), PropertiesIndex = U32(p + 4) };
                int cnt = U32(p + 8); p += 12;
                if (df.NameIndex < 0 || df.NameIndex >= strr.Length || df.PropertiesIndex < 0 || cnt < 0 || cnt > 20000) return false;
                defEntries.Clear();
                for (int k = 0; k < cnt; k++)
                {
                    int kind = U32(p);
                    var e = new DefEntry { Kind = kind, Weight = 100 };
                    if (kind == 0)
                    {
                        e.Weight = U32(p + 4);
                        if (!PlainName(p, out int l)) return false;
                        e.WaveStem = Pooled(Path.GetFileNameWithoutExtension(Encoding.ASCII.GetString(d, p + 12, l - 1)));
                        int q = p + 12 + l;
                        e.Type = U32(q); e.BankIndex = U32(q + 4); e.Length = U32(q + 8);
                        p = q + 12;
                    }
                    else if (kind is 2 or 3) { e.Weight = U32(p + 4); p += 8; }
                    else return false;
                    defEntries.Add(e);
                }
                if (defEntries.Count > 0) df.Entries = defEntries.ToArray();
                defs.Add(df);
            }
        }
        catch (ArgumentException) { return false; }
        end = p;
        return true;
    }

    // Interactive music container ('comp' chunk ending at lgcyEnd):
    // subchunks: 'sett', 'cues' ('entl'), 'prms' ('prmd' + 'entl'), 'lnks' ('lnk ' -> 'lnkd'+'cond'/'cprm', 'lfsd'),
    // 'tlns', 'sgms' ('sgmd' -> 'smp '), 'thms' ('thm ' -> 'thmd'), 'scns' ('scnd': cue id -> theme id).
    void ReadMusic(int from)
    {
        int comp = FindCompChunk(from);
        if (comp < 0) return;
        int compEnd = comp + U32(comp);
        var linksById = new Dictionary<int, MusicLink>();
        var lfsBySeg = new Dictionary<int, List<int>>();

        int p = comp + 8;
        while (p + 8 <= compEnd)
        {
            int sz = U32(p);
            if (sz < 8 || sz > compEnd - p) break;
            string tag = Encoding.ASCII.GetString(d, p + 4, 4);
            int subEnd = p + sz;
            if (tag == "cues") ReadMusicEntityListSection(p + 8, subEnd, (id, name) => cueNames[id] = name);
            else if (tag == "prms") ReadMusicEntityListSection(p + 8, subEnd, (id, name) => musicParameters.Add(new MusicParameterDef { Id = id, Name = name }));
            else if (tag == "lnks") ReadMusicLinks(p + 8, subEnd, linksById, lfsBySeg);
            else if (tag == "sgms") ReadMusicSegments(p + 8, subEnd);
            else if (tag == "thms") ReadMusicThemes(p + 8, subEnd);
            else if (tag == "scns") ReadMusicScenes(p + 8, subEnd);
            p += sz;
        }

        // Attach outgoing links to segments, and segments to themes.
        foreach (var (segId, linkIds) in lfsBySeg)
        {
            if (!segmentsById.TryGetValue(segId, out var seg)) continue;
            foreach (var lid in linkIds)
                if (linksById.TryGetValue(lid, out var link)) seg.OutgoingLinks.Add(link);
        }
        foreach (var l in themeSegments.Values) l.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var (tid, theme) in themesById)
            if (themeSegments.TryGetValue(tid, out var segs)) theme.Segments.AddRange(segs);
    }

    int FindCompChunk(int from)
    {
        int p = from;
        while (true)
        {
            int i = IndexOf("comp", p);
            if (i < 4) return -1;
            int sz = U32(i - 4);
            if (sz > 8 && i - 4 + sz == lgcyEnd) return i - 4;
            p = i + 4;
        }
    }

    void ReadMusicEntityListSection(int p, int end, Action<int, string> onEntry)
    {
        while (p + 8 <= end)
        {
            int sz = U32(p);
            if (sz < 8 || sz > end - p) break;
            if (Encoding.ASCII.GetString(d, p + 4, 4) == "entl")
            {
                int q = p + 8;
                int count = U16(q);
                int strOff = q + 4 + 4 * count;
                for (int i = 0; i < count; i++)
                {
                    int id = U32(q + 4 + 4 * i);
                    int nul = Array.IndexOf(d, (byte)0, strOff);
                    if (nul < 0 || nul > p + sz) break;
                    string name = Encoding.UTF8.GetString(d, strOff, nul - strOff);
                    strOff = nul + 1;
                    onEntry(id, name);
                }
            }
            p += sz;
        }
    }

    void ReadMusicLinks(int p, int end, Dictionary<int, MusicLink> linksById, Dictionary<int, List<int>> lfsBySeg)
    {
        while (p + 8 <= end)
        {
            int sz = U32(p);
            if (sz < 8 || sz > end - p) break;
            string tag = Encoding.ASCII.GetString(d, p + 4, 4);
            if (tag == "lnk ")
            {
                MusicLink link = null;
                int q = p + 8, qEnd = p + sz;
                while (q + 8 <= qEnd)
                {
                    int csz = U32(q);
                    if (csz < 8 || csz > qEnd - q) break;
                    string ctag = Encoding.ASCII.GetString(d, q + 4, 4);
                    if (ctag == "lnkd" && csz >= 20)
                    {
                        link = new MusicLink { Id = U32(q + 8), TargetSegmentId = U32(q + 12), TransitionType = U32(q + 16) };
                    }
                    else if (ctag == "cond" && link != null)
                    {
                        int r = q + 8, rEnd = q + csz;
                        while (r + 8 <= rEnd)
                        {
                            int rsz = U32(r);
                            if (rsz < 8 || rsz > rEnd - r) break;
                            if (Encoding.ASCII.GetString(d, r + 4, 4) == "cprm" && rsz >= 22)
                            {
                                link.Condition = new MusicCondition
                                {
                                    Op = U16(r + 8),
                                    ParamId = U32(r + 10),
                                    Value1 = F32(r + 14),
                                    Value2 = F32(r + 18),
                                };
                            }
                            r += rsz;
                        }
                    }
                    q += csz;
                }
                if (link != null) linksById[link.Id] = link;
            }
            else if (tag == "lfsd" && sz >= 14)
            {
                int segId = U32(p + 8);
                int count = U16(p + 12);
                var list = new List<int>(count);
                for (int i = 0; i < count && p + 14 + 4 * i + 4 <= p + sz; i++)
                    list.Add(U32(p + 14 + 4 * i));
                lfsBySeg[segId] = list;
            }
            p += sz;
        }
    }

    void ReadMusicSegments(int p, int end)
    {
        while (p + 8 <= end)
        {
            int sz = U32(p);
            if (sz < 8 || sz > end - p) break;
            if (Encoding.ASCII.GetString(d, p + 4, 4) == "sgmd" && sz >= 16)
            {
                int segId = U32(p + 8);
                int themeId = U32(p + 12);
                int k = IndexOf("smp ", p + 8, p + sz);
                if (k > 0)
                {
                    int l = TextSize(k + 4);
                    var seg = new MusicSegment
                    {
                        Id = segId,
                        ThemeId = themeId,
                        Bank = Encoding.ASCII.GetString(d, k + 8, l - 1),
                        Index = U32(k + 8 + l),
                    };
                    segmentsById[segId] = seg;
                    if (!themeSegments.TryGetValue(themeId, out var lst)) themeSegments[themeId] = lst = new();
                    lst.Add(seg);
                }
            }
            p += sz;
        }
    }

    void ReadMusicThemes(int p, int end)
    {
        while (p + 8 <= end)
        {
            int sz = U32(p);
            if (sz < 8 || sz > end - p) break;
            if (Encoding.ASCII.GetString(d, p + 4, 4) == "thm ")
            {
                int q = p + 8, qEnd = p + sz;
                while (q + 8 <= qEnd)
                {
                    int csz = U32(q);
                    if (csz < 8 || csz > qEnd - q) break;
                    if (Encoding.ASCII.GetString(d, q + 4, 4) == "thmd" && csz >= 27)
                    {
                        int tid = U32(q + 8);
                        int crossfadeMs = U32(q + 8 + 11);
                        int nStart = U16(q + 8 + 17);
                        int startSeg = nStart > 0 && q + 8 + 19 + 4 <= q + csz ? U32(q + 8 + 19) : 0;
                        themesById[tid] = new MusicTheme { Id = tid, CrossfadeMs = crossfadeMs, StartSegmentId = startSeg };
                    }
                    q += csz;
                }
            }
            p += sz;
        }
    }

    void ReadMusicScenes(int p, int end)
    {
        while (p + 8 <= end)
        {
            int sz = U32(p);
            if (sz < 8 || sz > end - p) break;
            if (Encoding.ASCII.GetString(d, p + 4, 4) == "scnd" && sz >= 14)
            {
                int n = U16(p + 12);
                for (int i = 0; i < n && p + 14 + 8 * i + 8 <= p + sz; i++)
                    cueToTheme[U32(p + 14 + 8 * i)] = U32(p + 18 + 8 * i);
            }
            p += sz;
        }
    }

    int IndexOf(string tag, int from, int limit = -1)
    {
        if (limit < 0) limit = lgcyEnd;
        var t = Encoding.ASCII.GetBytes(tag);
        return d.AsSpan(from, limit - from).IndexOf(t) is var r && r >= 0 ? from + r : -1;
    }

    public MusicTheme GetMusicTheme(int themeId) => themesById.TryGetValue(themeId, out var t) ? t : null;
    public MusicSegment GetMusicSegment(int segmentId) => segmentsById.TryGetValue(segmentId, out var s) ? s : null;
    /// <summary>Every music segment of the project, in no set order.</summary>
    internal IEnumerable<MusicSegment> MusicSegments => segmentsById.Values;

    public MusicCue GetMusicCue(int cueId)
    {
        if (!cueToTheme.TryGetValue(cueId, out var themeId)) return null;
        themesById.TryGetValue(themeId, out var theme);
        var c = new MusicCue
        {
            Id = cueId,
            Name = cueNames.TryGetValue(cueId, out var nm) ? nm : "",
            Theme = themeId,
            ThemeInfo = theme,
            StartSegmentId = theme?.StartSegmentId ?? 0,
            CrossfadeMs = theme?.CrossfadeMs ?? 0,
        };
        if (themeSegments.TryGetValue(themeId, out var l)) c.Segments.AddRange(l);
        if (c.StartSegmentId == 0 && c.Segments.Count > 0) c.StartSegmentId = c.Segments[0].Id;
        return c;
    }

    /// <summary>
    /// Events directly in the given FMOD event group (exact match or '/'-bounded suffix match, case-insensitive;
    /// matches CSoundEventMgr::GetEventGroup @0x14177d6e0, soundeventmgr.cpp:1540).
    /// </summary>
    public IReadOnlyList<FevEvent> EventsInGroup(string groupPath)
    {
        var g = NormalizePath(groupPath);
        if (string.IsNullOrEmpty(g)) return Array.Empty<FevEvent>();
        if (eventsByGroup.TryGetValue(g, out var exact)) return exact;
        string suffix = "/" + g;
        foreach (var (path, list) in eventsByGroup)
            if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return list;
        return Array.Empty<FevEvent>();
    }

    /// <summary>
    /// Resolves an event by name and optional group path. Matches the client's full event group path first
    /// (CSoundEventMgr::GetEventGroup + EventGroup::getEvent / EventSystem::getEvent, soundeventmgr.cpp:940-1001), then a
    /// '/'-bounded group suffix (e.g. "ko/Npc" -> "MS2Sound/Sound/Voice/ko/Npc", "Skill/Berserker" ->
    /// "MS2Sound/Sound/Skill/Berserker"), and falls back to category only when no group path matches.
    /// </summary>
    public FevEvent FindEvent(string name, string group = null)
    {
        if (string.IsNullOrEmpty(name)) return null;
        name = name.Replace('\\', '/').Trim('/');
        if (group == null)
        {
            int cut = name.LastIndexOf('/');
            if (cut >= 0) { group = name[..cut]; name = name[(cut + 1)..]; }
        }
        group = NormalizePath(group);
        if (!string.IsNullOrEmpty(group))
        {
            if (eventsByGroupAndName.TryGetValue((group, name), out var exact)) return exact;
            if (!events.TryGetValue(name, out var candidates)) return null;
            string suffix = "/" + group;
            foreach (var ev in candidates)
                if (ev.Group.Equals(group, StringComparison.OrdinalIgnoreCase) || ev.Group.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return ev;
            // Fallback for callers that pass an informal category hint rather than an FEV group path.
            string want = CategoryHint(group);
            return candidates.FirstOrDefault(e => e.Category.StartsWith(want, StringComparison.OrdinalIgnoreCase)) ?? candidates[0];
        }
        if (!events.TryGetValue(name, out var l)) return null;
        if (l.Length == 1) return l[0];
        return l.FirstOrDefault(e => e.Category.StartsWith("effect", StringComparison.OrdinalIgnoreCase)) ?? l[0];
    }

    static string NormalizePath(string path) => string.IsNullOrEmpty(path) ? "" : path.Replace('\\', '/').Trim('/');

    static string CategoryHint(string group)
    {
        var g = group.ToLowerInvariant();
        if (g.EndsWith("/system") || g == "system") return "UISound";
        if (g.Contains("/voice") || g == "voice") return "npcVoice";
        if (g.EndsWith("/amb") || g.Contains("/amb/") || g == "amb") return "environment";
        return "effect";
    }
}
