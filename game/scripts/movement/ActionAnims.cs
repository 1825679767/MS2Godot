using System.Globalization;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2Godot.Movement;

/// <summary>
/// The client's action ids (ActionType, actioncontainer.cpp) and their sequence names from table/pcactiondata.xml
/// (group 0, the default set). PCBase::vfunc_123(id) resolves an action to its sequence the same way.
/// Animations are added to the AnimationPlayer under the lower-case sequence name.
/// </summary>
public sealed class ActionAnims
{
    public enum Act
    {
        Idle = 0, BattleIdle = 1, JumpDown = 2, JumpLand = 3, JumpUp = 4, JumpFall = 5, JumpDashDown = 6, JumpDashLand = 7,
        LadderLDown = 8, LadderRDown = 9, LadderDownLand = 10, LadderDownTake = 11, LadderIdle = 12,
        LadderLUp = 13, LadderRUp = 14, LadderUpLand = 15, LadderUpTake = 16,
        ClimbIdle = 17, ClimbLUp = 18, ClimbLCenter = 19, ClimbLDown = 20, ClimbRUp = 21, ClimbRCenter = 22,
        ClimbRDown = 23, ClimbUpLand = 24, ClimbUpTake = 25, ClimbDownLand = 26, ClimbDownTake = 27,
        Run = 28, Walk = 29, CrawlIdle = 32, CrawlCrawling = 33, PoleUp = 34, PoleDown = 35, PoleIdle = 36, PoleTurn = 37, PoleTake = 38, Stun = 40, KnockBack = 41, SpecialJumpUp = 42, SpecialJumpDown = 43,
        TalkUp = 45, TalkIdle = 46, ListenIdle = 47,
        WaterIdle = 48, WaterSwim = 49, WaterDash = 50, Revival = 51, Dead = 52, Hit = 53,
        UgcCraftIdle = 54, CraftIdle = 55, CraftRun = 56, CraftWalk = 57, CraftJumpUp = 58, CraftJumpDown = 59, CraftJumpLand = 60,
        HoldIdle = 62, FallDamage = 63, ModePvpDead = 64, ModePvpWin = 65,
        // StateIdle's subs 0xc, 2-5, 0xa, 0x14 and 0x15 (stateidle.cpp:351-454), loaded on demand
        StuntIdle = 30, Bore = 39, FittingIdle = 61, CharacterSelectBore = 73, CharacterSelectBoreIdle = 74,
    }

    static readonly string[] TypeNames =
    {
        "IDLE", "BATTLE_IDLE", "JUMP_DOWN", "JUMP_LAND", "JUMP_UP", "JUMP_FALL", "JUMP_DASH_DOWN", "JUMP_DASH_LAND",
        "LADDER_L_DOWN", "LADDER_R_DOWN", "LADDER_DOWN_LAND", "LADDER_DOWN_TAKE", "LADDER_IDLE", "LADDER_L_UP",
        "LADDER_R_UP", "LADDER_UP_LAND", "LADDER_UP_TAKE", "CLIMB_IDLE", "CLIMB_L_UP", "CLIMB_L_CENTER", "CLIMB_L_DOWN",
        "CLIMB_R_UP", "CLIMB_R_CENTER", "CLIMB_R_DOWN", "CLIMB_UP_LAND", "CLIMB_UP_TAKE", "CLIMB_DOWN_LAND",
        "CLIMB_DOWN_TAKE", "RUN", "WALK", "STUNT_IDLE", "STUNT_WALK", "CRAWL_IDLE", "CRAWL_CRAWLING", "POLE_UP",
        "POLE_DOWN", "POLE_IDLE", "POLE_TURN", "POLE_TAKE", "BORE", "STUN", "KNOCK_BACK", "SPECIAL_JUMP_UP",
        "SPECIAL_JUMP_DOWN", "REGEN", "TALK_UP", "TALK_IDLE", "LISTEN_IDLE", "WATER_IDLE", "WATER_SWIM", "WATER_DASH",
        "REVIVAL", "DEAD", "HIT", "UGC_CRAFT_IDLE", "CRAFT_IDLE", "CRAFT_RUN", "CRAFT_WALK", "CRAFT_JUMP_UP",
        "CRAFT_JUMP_DOWN", "CRAFT_JUMP_LAND", "FITTING_IDLE", "HOLD_IDLE", "FALL_DAMAGE", "MODEPVP_DEAD",
        "MODEPVP_WIN",
        // 66-74 (actioncontainer.cpp:547-566): 66-72 have no Act of their own, so the body does not load them; a mount plays the
        // stunt jump
        "HAPPY", "SKILL", "AUTO_REVIVE", "NUTRIENT", "STUNT_JUMP_UP", "STUNT_JUMP_DOWN", "STUNT_JUMP_LAND",
        "CHARACTER_SELECT_BORE", "CHARACTER_SELECT_BORE_IDLE",
    };

    /// <summary>The pcactiondata type of action <paramref name="act"/> (IDLE, WALK, ...), null past the table.</summary>
    public static string TypeName(int act) => act >= 0 && act < TypeNames.Length ? TypeNames[act] : null;

    readonly Dictionary<Act, string> names = new();
    readonly HashSet<string> missing = new(StringComparer.Ordinal);
    public readonly Dictionary<string, KfAnimation> Kf = new();

    /// <summary>The sequence's own name in its kf (the actor's name of the sequence, AnimActivated's <c>kName</c>), else the
    /// key.</summary>
    public string SequenceName(string key) => key != null && Kf.TryGetValue(key, out var kf) && !string.IsNullOrEmpty(kf.Name) ? kf.Name : key;

    public string Name(Act a) => Name(a, null);

    /// <summary>
    /// CAnimationManager::PlayAnimation (@0x14099e1a0, animationmanager.cpp:248-265): while weapons are held in battle
    /// stance, PC::vfunc_60 (@0x141658a30, pc.cpp:1737-1749) supplies the weapon action's prefix (e.g. "Sword_",
    /// "LargeSword_") and the animation manager tries prefix + base before falling back to the unprefixed sequence.
    /// </summary>
    public string Name(Act a, string prefix)
    {
        // the resolved key per (action, prefix), made once: a loaded sequence stays loaded and a sequence the body lacks
        // stays missing (both are remembered in `missing`), so a repeat call costs no allocation (the prefixed key, its
        // lower-casing and HasAnimation's StringName were made on every call, 0.2-0.4 MB/s)
        prefix ??= "";
        if (!resolved.TryGetValue(prefix, out var byAct)) resolved[prefix] = byAct = new string[ActCount];
        int slot = (int)a;
        var hit = byAct[slot];
        if (hit == null) byAct[slot] = hit = Resolve(a, prefix) ?? NoSequence;
        return ReferenceEquals(hit, NoSequence) ? null : hit;
    }

    static readonly string NoSequence = new string('\0', 1);

    /// <summary>
    /// The fall states' name rule (StateFall::vfunc_4 @0x1417c6ef0, statefall.cpp:93-130 for JUMP_FALL; StateFallDamage::vfunc_4
    /// @0x1417c7c90, statefalldamage.cpp:51-70 for FALL_DAMAGE): when the equipment has a set name and the body has set name +
    /// the action's name, that is the asked name, then CAnimationManager::PlayAnimation (animationmanager.cpp:238-293) puts the
    /// weapon prefix in front when that exists too. The order is weapon prefix + set + base, set + base, weapon prefix + base,
    /// base. Only these two states read the set name; every other action goes through <see cref="Name(Act, string)"/>.
    /// An empty set name is the plain rule.
    /// </summary>
    public string NameWithSet(Act a, string prefix, string setName)
    {
        if (string.IsNullOrEmpty(setName)) return Name(a, prefix);
        prefix ??= "";
        var key = (prefix, setName, a);
        if (!setResolved.TryGetValue(key, out var name))
            setResolved[key] = name = ResolveWithSet(a, prefix, setName) ?? NoSequence;
        return ReferenceEquals(name, NoSequence) ? null : name;
    }

    readonly Dictionary<(string, string, Act), string> setResolved = new();

    string ResolveWithSet(Act a, string prefix, string setName)
    {
        if (!names.TryGetValue(a, out var baseKey)) return null;
        string asked = Ms2.Ui.SequenceResolve.Asked(baseKey, setName.ToLowerInvariant(), s => Sequence(s) != null);
        return ResolveName(asked, prefix);
    }


    /// <summary>
    /// PCBase::vfunc_123(type) (pcbase.cpp:3494) for an action with several names (the HIT action's Damg_A and Damg_B):
    /// PCActionGroupDefault::RandomName draws rand() % count (<see cref="Ms2.Ui.Skills.PcHitFeedback.RandomIndex"/>), and the
    /// animation manager plays the drawn name with the weapon prefix first (<see cref="Name(Act, string)"/>'s rule). Null when the
    /// body lacks the drawn sequence: the client then plays nothing. An action with one name is <see cref="Name(Act, string)"/>.
    /// </summary>
    public string RandomName(Act a, string prefix, Func<int> rand)
    {
        if (!lists.TryGetValue(a, out var list) || list.Length < 2) return Name(a, prefix);
        int index = Ms2.Ui.Skills.PcHitFeedback.RandomIndex(list.Length, rand);
        if (index <= 0) return Name(a, prefix);
        prefix ??= "";
        var key = (a, prefix, index);
        if (!randomResolved.TryGetValue(key, out var name))
            randomResolved[key] = name = ResolveName(list[index].ToLowerInvariant(), prefix) ?? NoSequence;
        return ReferenceEquals(name, NoSequence) ? null : name;
    }

    readonly Dictionary<(Act, string, int), string> randomResolved = new();

    static readonly int ActCount = Enum.GetValues<Act>().Max(x => (int)x) + 1;
    readonly Dictionary<string, string[]> resolved = new(StringComparer.Ordinal);

    string Resolve(Act a, string prefix) =>
        names.TryGetValue(a, out var baseKey) ? ResolveName(baseKey, prefix) : null;

    string ResolveName(string baseKey, string prefix)
    {
        if (!string.IsNullOrEmpty(prefix))
        {
            string prefKey = prefix.ToLowerInvariant() + baseKey;
            if (!missing.Contains(prefKey))
            {
                if (Sequence(prefKey) is { } loaded) return loaded;
                missing.Add(prefKey);
            }
        }
        if (lib != null && !lib.HasAnimation(baseKey))
        {
            if (missing.Contains(baseKey)) return null;
            if (Sequence(baseKey) == null) { missing.Add(baseKey); return null; }
        }
        return baseKey;
    }

    public bool Has(Act a) => names.ContainsKey(a);

    readonly Dictionary<Act, string[]> lists = new();

    /// <summary>The library key of every name the action table gives the bodies (each name of each action <see cref="Load"/>
    /// takes the table's names of, loaded or not), from the table alone: the sequences the other players' pose bake covers
    /// (RemoteBakes.BaseKeys, and the names RemoteBakes.ExpectPrefix puts a prefix in front of).</summary>
    internal static IEnumerable<string> TableKeys(PackSet packs)
    {
        var table = ActionTable(packs);
        foreach (Act a in Enum.GetValues<Act>())
        {
            int id = (int)a;
            // the idle-only actions (StuntIdle .. CharacterSelectBoreIdle) stay out: the setup's bake keeps its keys, and their
            // sequences bake as seen ones
            if (a is Act.StuntIdle or Act.Bore or Act.FittingIdle or Act.CharacterSelectBore or Act.CharacterSelectBoreIdle) continue;
            if (id >= TypeNames.Length || !table.TryGetValue(TypeNames[id], out var list) || list[0].Length == 0) continue;
            foreach (var n in list)
                if (n.Length > 0) yield return n.ToLowerInvariant();
        }
    }

    /// <summary>
    /// PCBase::FUN_141679170(type, index) (@0x141679170, pcbase.cpp:3508) -> PCActionGroupCustom::Name (actioncontainer.cpp:335):
    /// the action's <paramref name="index"/>-th sequence name, loaded as a one-shot; PCActionList::Name gives "" past the list's
    /// end (actioncontainer.cpp:163-168), and so does a name the body lacks: null.
    /// </summary>
    public string NameAt(Act a, int index)
    {
        if (!lists.TryGetValue(a, out var list) || index < 0 || index >= list.Length || list[index].Length == 0) return null;
        return Sequence(list[index].ToLowerInvariant());
    }

    /// <summary>
    /// <see cref="Prefetch"/> of every entry of the action's list, by the name the table gives (the key <see cref="Played"/>
    /// takes without a prefix). The own body's BORE (<see cref="Act.Bore"/>, loaded on demand) at field entry: the idle picks
    /// one at random every BoreWaitingTickMs, so its first play would otherwise read and sample its kf in that frame.
    /// </summary>
    public int PrefetchAct(Act a) => lists.TryGetValue(a, out var list) ? Prefetch(list) : 0;

    /// <summary>
    /// The text keys of the action's list entries (the names the table gives, as <see cref="PrefetchAct"/> takes them), with
    /// the companion keys, read on a pool thread after this body's queued prefetch: the kfs it read are the pack set's shared
    /// ones by then (<see cref="KfShare"/>), so this reads none again. An entry the body lacks gives no key. The own body's
    /// BORE keys name the face emotions and effects its first idle bore plays (the field preloads them). A body dropped
    /// (<see cref="DropPrefetch"/>) before or while they are read stops reading: no field wants them.
    /// </summary>
    public Task<List<string>> ActTextKeys(Act a)
    {
        if (!lists.TryGetValue(a, out var list) || kfs == null) return Task.FromResult(new List<string>());
        var seqs = list.Where(n => n.Length > 0).ToArray();
        List<string> ReadKeys()
        {
            var keys = new List<string>();
            foreach (var seq in seqs)
            {
                if (prefetchDropped) return keys;   // the field left (DropPrefetch): no kf read for it
                if (SharedKf(seq.ToLowerInvariant(), seq) is { } kf)
                    foreach (var (_, text) in kf.TextKeys) keys.Add(text);
            }
            return keys;
        }
        var after = prefetchWork;
        return after == null || after.IsCompleted ? Task.Run(ReadKeys) : after.ContinueWith(_ => ReadKeys(), TaskScheduler.Default);
    }

    /// <summary>The action's list length (PCActionGroupDefault's count, FUN_141679120's modulus).</summary>
    public int Count(Act a) => lists.TryGetValue(a, out var list) ? list.Length : 0;

    /// <summary>PCBase::FUN_141679170(type, index)'s name as the action table has it (the name a state passes to
    /// PlayAnimation, which puts the weapon prefix in front, <see cref="Played"/>); null past the list's end.</summary>
    public string EntryName(Act a, int index) =>
        lists.TryGetValue(a, out var list) && index >= 0 && index < list.Length && list[index].Length != 0 ? list[index] : null;

    // the body's actor file (female/female.kfm, male/male.kfm: the KFM whose model is the f_body / m_body we load) and its
    // sequence ids by the lower-case kf name, which is the AnimationPlayer key
    KfmFile kfm;
    Dictionary<string, int> seqIds;
    // companion <bodyDir>/<bodyDir>.xml text keys (NiTextKeyExtraData::LoadBinary, NiTextKeyExtraData.cpp:59-75;
    // FUN_1414a90c0 @0x1414a90c0, ms2animationservice.cpp:349-422; installed at ms2memfile.cpp:333)
    Dictionary<string, List<(double time, string text)>> xmlKeys;

    /// <summary>A body's KFM, its sequence ids and its companion xml keys: static data, read and parsed once per pack set and
    /// body and shared, read only, by every load of the body (the KMS2 female.kfm is a 35 MB entry; reading it on each field
    /// load put a large-object array on the GC heap every time).</summary>
    sealed record BodyData(KfmFile Kfm, Dictionary<string, int> SeqIds, Dictionary<string, List<(double time, string text)>> XmlKeys)
    {
        /// <summary>The action table's kfs (<see cref="Load"/>) by entry and sequence name, parsed with the companion xml's
        /// keys appended, read only from then on (null: the body has no such entry or it does not parse; a read error is
        /// not kept). A field change builds the player's
        /// clips from them again (the clip is the field's model's) without reading and parsing the kfs again.</summary>
        public readonly Dictionary<(string Entry, string Seq), KfAnimation> ActionKfs = new();
    }

    /// <summary>Per pack set: the bodies read so far, table/pcactiondata.xml's group 0 (type to names), read once, and the
    /// body kfs read on demand (<see cref="KfShare"/>).</summary>
    sealed class PackData
    {
        public readonly Dictionary<string, BodyData> Bodies = new(StringComparer.Ordinal);
        public readonly HashSet<string> Warmed = new(StringComparer.Ordinal);   // asked for by WarmBody
        public Dictionary<string, string[]> Table;
        public readonly KfShare Kfs = new();
    }

    /// <summary>
    /// The body kfs read on demand (<see cref="Sequence"/>, <see cref="KfOf"/>, <see cref="Prefetch"/>) by entry, with the
    /// companion xml's keys appended, shared by every ActionAnims of the pack set: the own player of each field,
    /// each remote body, the avatar and portrait views. A bore the own player read, a remote body of the same gender plays
    /// without reading and parsing its kf again. A kept kf is read only. The least recently used leave once the kept ones'
    /// <see cref="KfAnimation.EstimatedBytes"/> pass <see cref="KfShareCapBytes"/> (a body kf is ~60 KB, 210 KB at the 90th
    /// percentile). The entry is the lower-case sequence name's, and that name in any case picks the same sequence of the kf
    /// (exact match first, then any case; no body kf of either data set has two sequences whose names differ only in case),
    /// so the name a caller gives does not split the share. Any thread.
    /// </summary>
    sealed class KfShare
    {
        const long CapBytes = KfShareCapBytes;
        sealed class Kept { public KfAnimation Kf; public long Bytes, Used; }
        readonly Dictionary<string, Kept> kept = new(StringComparer.Ordinal);
        long bytes, tick;

        public KfAnimation Get(string entry)
        {
            lock (kept)
            {
                if (!kept.TryGetValue(entry, out var k)) return null;
                k.Used = ++tick;
                Interlocked.Increment(ref KfShared);
                return k.Kf;
            }
        }

        /// <summary>Keeps <paramref name="kf"/>; the one kept already when another reader got there first.</summary>
        public KfAnimation Put(string entry, KfAnimation kf)
        {
            long b = kf.EstimatedBytes();
            lock (kept)
            {
                if (kept.TryGetValue(entry, out var k)) { k.Used = ++tick; return k.Kf; }
                if (b > CapBytes) return kf;
                kept[entry] = new Kept { Kf = kf, Bytes = b, Used = ++tick };
                bytes += b;
                while (bytes > CapBytes)
                {
                    string old = null;
                    long first = long.MaxValue;
                    foreach (var (key, v) in kept)
                        if (v.Used < first) { first = v.Used; old = key; }
                    bytes -= kept[old].Bytes;
                    kept.Remove(old);
                }
                return kf;
            }
        }

        public long Bytes { get { lock (kept) return bytes; } }
    }

    /// <summary>The estimated bytes the pack set's shared on-demand kfs keep at most (<see cref="KfShare"/>).</summary>
    public const long KfShareCapBytes = 16L << 20;

    /// <summary>On-demand body kfs read from the pack, and taken from the pack set's share instead (all bodies, for the checks).</summary>
    public static int KfRead, KfShared;

    /// <summary>The estimated bytes of the shared on-demand kfs of <paramref name="packs"/> (for the checks).</summary>
    public static long KfShareBytes(PackSet packs) => perPacks.GetValue(packs, _ => new PackData()).Kfs.Bytes;

    static readonly PackCache<PackData> perPacks = new();

    static BodyData ReadBody(PackSet packs, string bodyDir)
    {
        var pd = perPacks.GetValue(packs, _ => new PackData());
        lock (pd)
        {
            if (pd.Bodies.TryGetValue(bodyDir, out var b)) return b;
            KfmFile kfm = null;
            var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var keys = new Dictionary<string, List<(double time, string text)>>(StringComparer.OrdinalIgnoreCase);
            string kfmEntry = $"{bodyDir}/{bodyDir}.kfm";
            if (packs.Exists(ModelBuilder.ModelArchive, kfmEntry))
            {
                kfm = KfmFile.LoadEntry(packs, ModelBuilder.ModelArchive, kfmEntry);
                foreach (var sq in kfm.Sequences)
                    ids.TryAdd(Path.GetFileNameWithoutExtension(sq.KfPath.Replace('\\', '/')), sq.Id);
            }
            string xmlEntry = $"{bodyDir}/{bodyDir}.xml";
            if (packs.Exists(ModelBuilder.ModelArchive, xmlEntry))
            {
                // FirstChild of each kf name (KfCompanionKeys.Parse, ms2animationservice.cpp:395); looked up by the
                // library's lower-case keys, so a later name differing only by case adds nothing
                foreach (var (name, list) in KfCompanionKeys.Parse(PackXml.Parse(packs.Read(ModelBuilder.ModelArchive, xmlEntry))))
                    keys.TryAdd(name, list);
            }
            return pd.Bodies[bodyDir] = new BodyData(kfm, ids, keys);
        }
    }

    /// <summary>The action table's first sequence of <paramref name="a"/> (PCBase::vfunc_123: the action's name, as the body's
    /// load takes list[0]); null when the table has none.</summary>
    public static string ActionSequence(PackSet packs, Act a)
    {
        int id = (int)a;
        if (id < 0 || id >= TypeNames.Length) return null;
        return ActionTable(packs).TryGetValue(TypeNames[id], out var list) && list.Length > 0 && list[0].Length > 0 ? list[0] : null;
    }

    static Dictionary<string, string[]> ActionTable(PackSet packs)
    {
        var pd = perPacks.GetValue(packs, _ => new PackData());
        lock (pd)
        {
            if (pd.Table != null) return pd.Table;
            var table = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            var x = PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
            var group = x.Root?.Elements("group").FirstOrDefault(g => (string)g.Attribute("groupID") == "0");
            foreach (var v in group?.Elements("v") ?? Enumerable.Empty<XElement>())
                table[(string)v.Attribute("type")] = Array.ConvertAll(((string)v.Attribute("names") ?? "").Split(','), n => n.Trim());
            return pd.Table = table;
        }
    }

    void AppendXmlKeys(string key, KfAnimation kf)
    {
        if (xmlKeys.TryGetValue(key, out var extra)) kf.TextKeys.AddRange(extra);
    }

    /// <summary>
    /// A sequence played outside the action table (a cast's &lt;sequence&gt;.kf, added to the library as
    /// <paramref name="name"/>): its text keys with the companion xml's keys of <paramref name="seq"/>, in time order as
    /// NiControllerSequence throws them, so <see cref="TextKey"/> and the body's text key pass see them.
    /// </summary>
    public void AddSequenceKeys(string name, string seq, KfAnimation kf)
    {
        AppendXmlKeys(seq, kf);
        AddSortedKeys(name, kf);
    }

    /// <summary><see cref="AddSequenceKeys"/> of a kf whose companion keys a prefetch already appended (<see cref="TakePrefetched"/>).
    /// A kf whose keys are out of time order is kept as a copy with them in order (<see cref="KfAnimation.WithTextKeys"/>):
    /// a prefetched kf may be the pack set's shared one (<see cref="KfShare"/>), which another body holds as it is.</summary>
    public void AddSortedKeys(string name, KfAnimation kf)
    {
        var keys = kf.TextKeys;
        bool inOrder = true;
        for (int i = 1; i < keys.Count && inOrder; i++) inOrder = keys[i - 1].time <= keys[i].time;
        // stable: keys of one time keep their order
        Kf[name] = inOrder ? kf : kf.WithTextKeys(keys.OrderBy(k => k.time).ToList());
    }

    /// <summary>
    /// The KFM transition NiActorManager takes from one sequence to the next (NiKFMTool::GetTransition(cur, desired),
    /// NiActorManager.cpp:624), or null when either sequence is not in the body's KFM.
    /// </summary>
    public KfmFile.Transition Transition(string from, string to)
    {
        if (kfm == null || from == null || to == null || !seqIds.TryGetValue(from, out int a) || !seqIds.TryGetValue(to, out int b)) return null;
        return kfm.GetTransition(a, b);
    }

    /// <summary>The transition of a body that has no <see cref="ActionAnims"/> (character creation's preview), the KFM's
    /// DEFAULT_NONSYNC for a sequence it does not list; null without a KFM.</summary>
    public static KfmFile.Transition TransitionOf(PackSet packs, string bodyDir, string from, string to)
    {
        var body = ReadBody(packs, bodyDir);
        if (body.Kfm == null) return null;
        return from != null && to != null && body.SeqIds.TryGetValue(from, out int a) && body.SeqIds.TryGetValue(to, out int b)
            ? body.Kfm.GetTransition(a, b) : body.Kfm.DefaultNonSync;
    }

    /// <summary>Reads a body's KFM on a pool thread, once per data set; a <see cref="TransitionOf"/> before its end waits for it.</summary>
    public static void WarmBody(PackSet packs, string bodyDir)
    {
        var pd = perPacks.GetValue(packs, _ => new PackData());
        lock (pd.Warmed) if (!pd.Warmed.Add(bodyDir)) return;
        Task.Run(() =>
        {
            try { ReadBody(packs, bodyDir); }
            catch (Exception) { }   // the use reads it again and gets the exception
        });
    }

    /// <summary>The KFM's DEFAULT_NONSYNC transition (the one a row without its own transition uses).</summary>
    public KfmFile.Transition DefaultTransition => kfm?.DefaultNonSync;

    /// <summary>Reads the action table and loads each movement sequence the body has (female/&lt;name&gt;.kf).</summary>
#if MS2_TESTHOOKS
    /// <summary>Test seam (tests/action_kf_fault.tscn): the exception a kf read of the entry throws instead of reading it,
    /// or null to read it.</summary>
    internal static Func<string, Exception> KfReadFault;
#endif

    public static ActionAnims Load(PackSet packs, ModelBuilder builder, ModelData md, AnimationPlayer player, string bodyDir)
    {
        var aa = Body(packs, builder, md, player, bodyDir);
        var body = ReadBody(packs, bodyDir);
        var table = ActionTable(packs);

        var lib = aa.lib;
        foreach (Act a in Enum.GetValues<Act>())
        {
            int id = (int)a;
            if (id >= TypeNames.Length || !table.TryGetValue(TypeNames[id], out var list) || list[0].Length == 0) continue;
            aa.lists[a] = list;
            string key = list[0].ToLowerInvariant();
            // loaded on demand (battle stance, NameAt, the cube mode's carry and build motions, the grabbed body's STUN, another
            // PC's StatePush KNOCK_BACK)
            if (a is Act.BattleIdle or Act.Stun or Act.KnockBack or Act.CrawlIdle or Act.CrawlCrawling or Act.ModePvpDead or Act.ModePvpWin or (>= Act.UgcCraftIdle and <= Act.CraftJumpLand)
                || a is Act.StuntIdle or Act.Bore or Act.FittingIdle or Act.CharacterSelectBore or Act.CharacterSelectBoreIdle) { aa.names[a] = key; continue; }
            // the library's name for the key, let go at the block's end (a string argument leaves its StringName to the finalizer,
            // one per action each load of a body)
            using (var name = new StringName(key))
            if (!lib.HasAnimation(name))
            {
                var at = ($"{bodyDir}/{key}.kf", list[0]);
                KfAnimation kf;
                bool kept;
                lock (body.ActionKfs) kept = body.ActionKfs.TryGetValue(at, out kf);
                if (!kept)
                {
                    try
                    {
#if MS2_TESTHOOKS
                        if (KfReadFault?.Invoke(at.Item1) is { } fault) throw fault;
#endif
                        kf = builder.LoadKf(at.Item1, at.Item2);
                    }
                    // a read error on an entry the pack has: not kept, the next load (the next field) reads it again
                    catch (System.IO.IOException) when (packs.Exists(ModelBuilder.ModelArchive, at.Item1)) { continue; }
                    catch (Exception) { kf = null; }   // the body has no such entry, or it does not parse: kept as none
                    if (kf != null) aa.AppendXmlKeys(key, kf);
                    lock (body.ActionKfs)
                        if (!body.ActionKfs.TryAdd(at, kf)) kf = body.ActionKfs[at];
                }
                if (kf == null) continue;
                lib.AddAnimation(name, ClipCache.Build(kf, md));
                aa.Kf[key] = kf;
            }
            aa.names[a] = key;
        }
        return aa;
    }

    /// <summary>The body's sequences without the action table: the KFM's ids and the companion xml's keys, each sequence
    /// loaded on first use (<see cref="Sequence"/>). The skill preview's avatar plays only its emotion's sequences.</summary>
    public static ActionAnims Body(PackSet packs, ModelBuilder builder, ModelData md, AnimationPlayer player, string bodyDir)
    {
        var b = ReadBody(packs, bodyDir);
        return new ActionAnims { builder = builder, md = md, lib = player?.GetAnimationLibrary(""), bodyDir = bodyDir, kfm = b.Kfm, seqIds = b.SeqIds, xmlKeys = b.XmlKeys,
            kfs = perPacks.GetValue(packs, _ => new PackData()).Kfs };
    }

    ModelBuilder builder;
    KfShare kfs;

    /// <summary>The body's kf of <paramref name="seq"/> (lower case <paramref name="key"/>) with its companion keys: the pack
    /// set's shared one (<see cref="KfShare"/>), else read and shared; null when the body has none or it does not parse. Any
    /// thread.</summary>
    KfAnimation SharedKf(string key, string seq)
    {
        string entry = BodySequences.Entry(bodyDir, key);
        if (kfs.Get(entry) is { } kf) return kf;
        try { kf = builder.LoadKf(entry, seq); }
        catch (Exception) { return null; }
        Interlocked.Increment(ref KfRead);
        AppendXmlKeys(key, kf);
        return kfs.Put(entry, kf);
    }
    ModelData md;
    /// <summary>The body's animation library (the load's player's): the remote layer shares one ActionAnims and its library
    /// among the PCs of a body, so the player the load came with is freed when its PC leaves while the library lives on.</summary>
    AnimationLibrary lib;
    string bodyDir;
    /// <summary>The body folder the sequences come from ("male" or "female").</summary>
    public string BodyDir => bodyDir;

    /// <summary>The name of the body actor's sequence of a KFM id (NiActorManager::GetSequenceData(id)->GetName()); null when
    /// the body has no sequence of the id. The sequence data comes from the id's kf: a named row picks the kf's sequence of
    /// that name, an unnamed row loads the kf's top object 0 (NiActorManager::AddSequenceData, NiActorManager.cpp:293-329), so
    /// the name is the KFM's when the row has one, else the kf's. For the pc bodies that is the kf's file name, which the
    /// body's library holds it under (KfmUnnamedSequenceTests.PcBodyUnnamedRowsAreNamedAsTheirKfs pins it). The pc bodies leave the name empty for their basic
    /// sequences (Idle_A, Walk_A, Run_A, Jump_Down_A among them), the keys a trigger's walk along a path sends.</summary>
    public string SequenceName(int id) => kfm?.ById(id) is not { } s ? null
        : s.Name.Length > 0 ? s.Name : Path.GetFileNameWithoutExtension(s.KfPath.Replace('\\', '/'));

    /// <summary>
    /// The body's key of the sequence CAnimationManager::PlayAnimation (animationmanager.cpp:248-265) plays for
    /// <paramref name="seq"/> with the weapon prefix <paramref name="prefix"/>: <see cref="Ms2.Ui.SequenceResolve.Resolve"/>'s
    /// prefix + name when the body has it, else the name; null when the body lacks the name. Remembered per (prefix, name):
    /// a repeat play allocates nothing and does not look a missing kf up again.
    /// </summary>
    public string Played(string seq, string prefix)
    {
        if (string.IsNullOrEmpty(seq)) return null;
        prefix ??= "";
        if (played.TryGetValue((prefix, seq), out var key)) return key;
        hasSequence ??= s => Sequence(s) != null;
        string name = Ms2.Ui.SequenceResolve.Resolve(seq, prefix, hasSequence);
        key = name != null ? Sequence(name) : null;
        played[(prefix, seq)] = key;
        return key;
    }

    readonly Dictionary<(string Prefix, string Name), string> played = new();

    /// <summary>
    /// FUN_14166de90(type, current) (pcbase.cpp:3515-3534): <paramref name="key"/> is one of the action's names as
    /// <see cref="Played"/> plays it under <paramref name="prefix"/> (a state that plays the action's sequence by name, as
    /// StateCrawl plays Prostrate_Crawl_A, still reads as that action). Allocation-free once each name was played.
    /// </summary>
    public bool IsActionSequence(Act a, string key, string prefix)
    {
        if (key == null || !lists.TryGetValue(a, out var list)) return false;
        foreach (var n in list)
            if (n.Length > 0 && PlayedKey(n, prefix) == key) return true;
        return false;
    }

    /// <summary>
    /// The key <see cref="Played"/> gives for <paramref name="seq"/> under <paramref name="prefix"/>, without building a clip:
    /// Played's own answer once it ran, else the same resolve over <see cref="HasSequence"/>. An action list names sequences
    /// the remote PC may never play (each bore, the ladder's four ways), and asking which action the current sequence belongs
    /// to built each one's clip from its kf. Remembered per (prefix, name) as Played is.
    /// </summary>
    string PlayedKey(string seq, string prefix)
    {
        if (string.IsNullOrEmpty(seq)) return null;
        prefix ??= "";
        if (played.TryGetValue((prefix, seq), out var key) || named.TryGetValue((prefix, seq), out key)) return key;
        hasKf ??= HasSequence;
        key = Ms2.Ui.SequenceResolve.Resolve(seq, prefix, hasKf)?.ToLowerInvariant();
        named[(prefix, seq)] = key;
        return key;
    }

    readonly Dictionary<(string Prefix, string Name), string> named = new();
    Func<string, bool> hasKf;

    /// <summary>
    /// Whether <see cref="Sequence"/> finds <paramref name="seq"/>, without loading it: the library holds it, or the body's
    /// pack has its kf (one already found missing or unreadable answers no). A kf the pack has that does not parse would
    /// answer yes here and no in Sequence; every kf of both data sets parses (KfReadDirectTests).
    /// </summary>
    public bool HasSequence(string seq)
    {
        if (string.IsNullOrEmpty(seq) || lib == null) return false;
        string key = seq.ToLowerInvariant();
        if (Kf.ContainsKey(key)) return true;
        using (var name = new StringName(key))
            if (lib.HasAnimation(name)) return true;
        return !noKf.Contains(key) && builder.HasKf(BodySequences.Entry(bodyDir, key));
    }
    /// <summary>Keys whose kf the body's pack lacks: a repeat <see cref="Sequence"/> of one does not read the pack and throw again.</summary>
    readonly HashSet<string> noKf = new(StringComparer.Ordinal);
    Func<string, bool> hasSequence;

    /// <summary>A sequence by its name (the body's &lt;name&gt;.kf), loaded on first use; null when the body has none. The clip
    /// runs by its kf's own cycle (<see cref="ClipCache"/>), as PCBase::PlayAnimation plays every sequence: a state that
    /// moves on at its end reads <see cref="SequencePass"/>.</summary>
    public string Sequence(string seq)
    {
        if (string.IsNullOrEmpty(seq) || lib == null) return null;
        string key = seq.ToLowerInvariant();
        // the library's name for the key, let go at the return (a string argument leaves its StringName to the finalizer)
        using var name = new StringName(key);
        if (lib.HasAnimation(name)) return key;
        if (noKf.Contains(key)) return null;
        if (TakePrefetched(key, out var ready))
        {
            lib.AddAnimation(name, ClipCache.Build(ready, md));
            Kf[key] = ready.Kf;
            return key;
        }
        var kf = SharedKf(key, seq);
        if (kf == null) { noKf.Add(key); return null; }
        lib.AddAnimation(name, ClipCache.Build(kf, md));
        Kf[key] = kf;
        return key;
    }

    /// <summary>The kf of a sequence the library holds without its kf (the body's own Idle_A the model build plays): the same read and
    /// companion keys as <see cref="Sequence"/>, kept in <see cref="Kf"/>; null when the body has none.</summary>
    public KfAnimation KfOf(string seq)
    {
        if (string.IsNullOrEmpty(seq)) return null;
        string key = seq.ToLowerInvariant();
        if (Kf.TryGetValue(key, out var kf)) return kf;
        if (noKf.Contains(key)) return null;
        kf = SharedKf(key, seq);
        if (kf == null) { noKf.Add(key); return null; }
        Kf[key] = kf;
        return kf;
    }

    /// <summary>A prefetched sequence: its kf (the companion keys appended) and its bone tracks, published by the worker under
    /// its own lock; an entry the main thread gave up on (<see cref="Abandoned"/>) is not published.</summary>
    sealed class Prefetched
    {
        public ModelBuilder.ClipSamples Samples;
        public bool Failed, Abandoned;
    }

    /// <summary>The sequences <see cref="Prefetch"/> queued, by lower-case name (main thread only); each leaves at its take.</summary>
    readonly Dictionary<string, Prefetched> prefetched = new(StringComparer.Ordinal);
    Task prefetchWork;
    volatile bool prefetchDropped;

    /// <summary>Prefetched sequences read and sampled by the workers, taken by a first play, and found not ready at it (all
    /// bodies, for the checks).</summary>
    public static int PrefetchRead, PrefetchTaken, PrefetchLate;
    /// <summary>Prefetched sequences not read because the held bytes were at <see cref="PrefetchCapBytes"/> (all bodies): their
    /// first play reads them as before.</summary>
    public static int PrefetchCapped;
    /// <summary>The bytes of the prefetched sequences published and not taken yet (all bodies): the packed key floats and an
    /// estimate of the kf each keeps (<see cref="ModelBuilder.ClipSamples.Bytes"/>), the memory the prefetch holds. A worker
    /// reads no further sequence while this is over <see cref="PrefetchCapBytes"/>.</summary>
    public static long PrefetchHeldBytes => Interlocked.Read(ref prefetchHeld);
    static long prefetchHeld;
    /// <summary>The bytes the workers allocated reading, parsing and sampling the prefetched sequences (all bodies).</summary>
    public static long PrefetchWorkerBytes => Interlocked.Read(ref prefetchWorkerBytes);
    static long prefetchWorkerBytes;
    public const long PrefetchCapBytes = 32L << 20;

    /// <summary>
    /// Reads, parses and samples the body's &lt;seq&gt;.kf of each of <paramref name="seqs"/> on a pool thread
    /// (<see cref="ModelBuilder.SampleBones"/>; no engine call), one sequence after another in the order given, so a first
    /// play takes the ready kf and tracks (<see cref="TakePrefetched"/>) instead of reading and sampling the kf in its frame.
    /// A sequence already in the library, queued or known missing is skipped. Main thread; returns the count queued.
    /// </summary>
    public int Prefetch(IEnumerable<string> seqs)
    {
        if (lib == null || prefetchDropped) return 0;   // a dropped body (its field left) takes no new prefetch
        List<(string Key, string Seq, Prefetched P)> work = null;
        foreach (var seq in seqs)
        {
            if (string.IsNullOrEmpty(seq)) continue;
            string key = seq.ToLowerInvariant();
            if (noKf.Contains(key) || prefetched.ContainsKey(key)) continue;
            using (var name = new StringName(key))
                if (lib.HasAnimation(name)) continue;
            var p = new Prefetched();
            prefetched[key] = p;
            (work ??= new()).Add((key, seq, p));
        }
        if (work == null) return 0;
        var m = md;
        void Run()
        {
            foreach (var (key, seq, p) in work)
            {
                if (prefetchDropped) return;
                if (Interlocked.Read(ref prefetchHeld) >= PrefetchCapBytes) { lock (p) p.Failed = true; Interlocked.Increment(ref PrefetchCapped); continue; }
                ModelBuilder.ClipSamples s = null;
                long at = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    if (SharedKf(key, seq) is { } kf) s = ModelBuilder.SampleBones(kf, m);
                }
                catch (Exception) { }   // the play reads it again as before and keeps the miss (noKf)
                Interlocked.Add(ref prefetchWorkerBytes, GC.GetAllocatedBytesForCurrentThread() - at);
                lock (p)
                {
                    if (s == null) { p.Failed = true; continue; }
                    if (p.Abandoned) continue;
                    p.Samples = s;
                    Interlocked.Increment(ref PrefetchRead);
                    Interlocked.Add(ref prefetchHeld, s.Bytes);
                }
            }
        }
        prefetchWork = prefetchWork == null || prefetchWork.IsCompleted ? Task.Run(Run)
            : prefetchWork.ContinueWith(_ => Run(), TaskScheduler.Default);
        return work.Count;
    }

    /// <summary>The prefetched kf and bone tracks of <paramref name="seq"/> when its worker finished it (<see cref="Prefetch"/>);
    /// false when it was not queued, failed or is still being read: the caller then reads the kf in this frame as before (no
    /// wait). The sequence leaves the queue either way. Main thread.</summary>
    public bool TakePrefetched(string seq, out ModelBuilder.ClipSamples samples)
    {
        samples = null;
        if (prefetched.Count == 0 || !prefetched.Remove(seq.ToLowerInvariant(), out var p)) return false;
        lock (p)
        {
            samples = p.Samples;
            if (samples == null)
            {
                if (!p.Failed) PrefetchLate++;
                p.Abandoned = true;
                return false;
            }
            p.Samples = null;
        }
        Interlocked.Add(ref prefetchHeld, -samples.Bytes);
        PrefetchTaken++;
        return true;
    }

    /// <summary>No prefetch of this body is running or queued on the worker (the checks wait for it).</summary>
    public bool PrefetchIdle => prefetchWork == null || prefetchWork.IsCompleted;

    /// <summary>The queued sequences not read yet are dropped and the ready ones let go (the body's field left: the remotes'
    /// layer and the field's own player, so the held bytes do not outlive the body). Later prefetches of this body queue
    /// nothing. Main thread.</summary>
    public void DropPrefetch()
    {
        prefetchDropped = true;
        foreach (var p in prefetched.Values)
            lock (p)
            {
                if (p.Samples != null) Interlocked.Add(ref prefetchHeld, -p.Samples.Bytes);
                p.Samples = null;
                p.Abandoned = true;
            }
        prefetched.Clear();
    }

    /// <summary>Time of a text key ("begin", "end", ...) in a sequence, or -1.</summary>
    public float TextKey(string anim, string text)
    {
        if (anim == null || !Kf.TryGetValue(anim, out var kf)) return -1;
        foreach (var (t, s) in kf.TextKeys)
            if (string.Equals(s, text, StringComparison.OrdinalIgnoreCase)) return (float)t;
        return -1;
    }

    /// <summary>PC::vfunc_115 (pc.cpp:4347), the gait rate times the scale rate: <see cref="Ms2.Net.Replay.RemotePcStates.GaitRate"/>.</summary>
    public static float GaitRate(float a, float b, float c, float scale, out bool isRun) =>
        Ms2.Net.Replay.RemotePcStates.GaitRate(a, b, c, scale, out isRun);
}
