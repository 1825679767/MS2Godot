using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// Builds a field's skill effects before they first play, so a first attack or a monster's first skill does not pay the
/// effect's parse and build in its own frame. The list is the skill effect files SkillDataTableCli::PreloadSkill walks
/// (<see cref="SkillFiles"/>), for:
/// <list type="bullet">
/// <item>the npcs the field can spawn, with their own spawn, keep, regen, damage and dead effects: its npc spawn points
/// (all of them, the ones a trigger spawns later too) and the npcs its region spawn rows can pick
/// (<see cref="AddFieldNpcs"/>);</item>
/// <item>the own PC's skill book (<see cref="AddBook"/>) and its level-up effects (<see cref="AddOwnCommon"/>);</item>
/// <item>an npc that arrives without having been listed (<see cref="AddNpc"/>).</item>
/// </list>
/// The field's load works the list through behind the loading screen (<see cref="Step"/>); what comes later is worked
/// through a few milliseconds per frame (<see cref="CoveredBudgetMs"/> while the loading screen is still up and not fading,
/// <see cref="FrameBudgetMs"/> after). Before a file's steps, workers do the part of its work that makes no engine object
/// for the files at the head of the list (<see cref="FilePrep"/>): its parts' list, its nif parts' scenes read and parsed,
/// and the texture pixels of the new scenes decoded. A step then puts a file's scenes into the process's model cache
/// (<see cref="CombatLayer.SharedScene"/>, held by the field's lease at the caster's class) and makes one effect from a new
/// scene: that builds the meshes (kept per scene), the materials and the textures (from the decoded pixels), which every
/// later play takes from those caches. A file of several new scenes takes a step for each. The effect stays in the tree, hidden and
/// not processed, until a frame has drawn the field's camera with it (<see cref="Sweep"/>): the renderer compiles a mesh's
/// shader and pipelines when its instance is first drawn with a camera, hidden or not, so that compile happens behind the
/// loading screen and not in the frame the effect first plays.
/// </summary>
public sealed partial class EffectPreload : Node
{
    readonly PackSet packs;
    readonly ModelBuilder mb;
    readonly EffectTable table;
    /// <summary>The effect table its files are read from (shared per pack set, <see cref="EffectTable.For"/>).</summary>
    public EffectTable Table => table;
    readonly NifCache.Lease lease;
    readonly SkillTable skills;
    readonly NpcTable npcTable;
    readonly Queue<FilePrep> queue = new();
    /// <summary>Each listed file's strongest class so far, and its prep (also after its steps). A file listed again at a
    /// stronger class takes it, as the client's preload lowers a cached file's class on every ask (FindCachedNif,
    /// nifeffectparam.cpp:2376-2428): <see cref="AddFile"/>.</summary>
    readonly Dictionary<string, (NifCache.CacheClass Class, FilePrep Prep)> listed = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Each listed skill and level, and additional effect and level (<see cref="listedBuffs"/>), with the strongest
    /// class it was walked at: a stronger one walks it again, so its chains take that class too.</summary>
    readonly Dictionary<(int, int), NifCache.CacheClass> listedSkills = new();
    readonly HashSet<int> listedNpcs = new();
    /// <summary>The npcs the field can spawn that the list named (its spawn points' and region spawns' npcs).</summary>
    public IEnumerable<int> Npcs => listedNpcs;
    /// <summary>The scene entries this preload's lease holds (the lease adds a hold on every call).</summary>
    readonly Dictionary<string, EffectScene> held = new();
    /// <summary>The scenes an effect was made from once in this process (their meshes are built and kept per scene).</summary>
    static readonly ConditionalWeakTable<EffectScene, object> built = new();
    /// <summary>The effects made by the steps, kept in the tree (hidden, not processed) until a frame has drawn the field's
    /// camera with them, with the frame count they were added at.</summary>
    readonly List<(EffectInstance Fx, long Frame)> warming = new();
    /// <summary>The frame count from which the viewport has had a current camera while effects wait (-1 while it has none,
    /// or none wait: a frame without a camera draws no 3D and compiles nothing).</summary>
    long cameraSince = -1;

    /// <summary>The time a frame after the load gives the list, and while the loading screen still covers the field (the
    /// own PC's skill book comes with its FieldAddUser, after the build and before the loading screen closes).</summary>
    public double FrameBudgetMs = 3, CoveredBudgetMs = 10;
    /// <summary>The time a frame gives the list while the loading screen waits for it to empty (FieldContents'
    /// settle, <see cref="Queued"/>): the screen shows the full bar then, and that wait is the time these steps take.</summary>
    public const double HeldBudgetMs = 50;
    /// <summary>Effect files worked through, scenes parsed or taken from the cache, effects made from a new scene, and the
    /// time those steps took (and the longest one).</summary>
    public int Files, Scenes, Built;
    /// <summary>The scenes a worker parsed and the textures it decoded for the steps, and the scenes and textures a step
    /// still read and decoded itself in its frame (a worker's prep that failed, or a texture the cache dropped since).</summary>
    public int ParsedOff, DecodedOff, ParsedInStep, DecodedInStep;
    public double Ms, MaxStepMs;
    public int Pending => queue.Count;
    /// <summary>The files and time the frames after the field's load worked through (<see cref="_Process"/>): while the
    /// loading screen covered the field, and in frames of play, with the longest step of play.</summary>
    public int LateFiles;
    public double LateCoveredMs, LatePlayMs, LatePlayMaxStepMs;
    /// <summary>The files queued in every preload in the tree: the field's loading screen stays up while some are
    /// (FieldContents' settle, one hold with the npc bakes' wait, at most its SettleHoldMs), so the effects of what arrives
    /// with the field's entry (the own PC's skill book with its FieldAddUser, the server's npcs) are built behind it and
    /// not in the first frames of play.</summary>
    public static int Queued
    {
        get { int n = 0; for (int i = 0; i < inTree.Count; i++) n += inTree[i].queue.Count; return n; }
    }
    /// <summary>The preloads in the tree, whose lists <see cref="Queued"/> counts: read from the lists themselves, so a
    /// preload freed, or given files while out of the tree, cannot leave a count behind that holds every later settle.</summary>
    static readonly List<EffectPreload> inTree = new();

    public EffectPreload(PackSet packs, ModelBuilder mb, NifCache.Lease lease)
    {
        this.packs = packs; this.mb = mb; this.lease = lease;
        table = EffectTable.For(packs);
        skills = SkillTable.For(packs);
        npcTable = World.FieldContents.Npcs(packs);
        Name = "EffectPreload";
    }

    /// <summary>The effect files SkillDataTableCli::PreloadSkill (@0x140aae720, skilldatatablecli.cpp:102-190) walks for a
    /// skill's level, each once: per motion its motion, splash, loop and end effects, the tag effects, then per attack the
    /// arrow's effect, effectRemain, effectDestroy and targetKeepEffect and the damage's effectHit and effectRemain
    /// (<see cref="SkillMotion.AttackEffects"/>). The skills and additional effects it hands on are <see cref="AddSkill"/>'s.
    /// Two files per motion are deliberate extras PreloadSkill does not load: the loop keep and loop end effects
    /// (loopKeepEffect, loopEndEffect), which a cast plays too; listed here they are built before the cast at the preload's
    /// class instead of in the cast's frame.</summary>
    public static IEnumerable<string> SkillFiles(SkillTable skills, int id, int level)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0, n = skills.MotionCount(id, level); i < n; i++)
        {
            var mo = skills.Motion(id, level, i);
            if (mo == null) continue;
            foreach (var f in new[] { mo.MotionEffect, mo.SplashInvokeEffect, mo.LoopEffect, mo.EndEffect, mo.SplashEndEffect,
                         mo.SplashDurationCastEffect, mo.LoopKeepEffect, mo.LoopEndEffect })
                if (!string.IsNullOrEmpty(f) && seen.Add(f)) yield return f;
            if (mo.TagEffects != null)
                foreach (var f in mo.TagEffects.Values)
                    if (!string.IsNullOrEmpty(f) && seen.Add(f)) yield return f;
            foreach (var f in mo.AttackEffects)
                if (seen.Add(f)) yield return f;
            foreach (var f in mo.HitEffects)
                if (!string.IsNullOrEmpty(f) && seen.Add(f)) yield return f;
        }
    }

    /// <summary>
    /// A skill's level at <paramref name="casterKind"/>'s class: its files (<see cref="SkillFiles"/>), then what PreloadSkill
    /// hands on: each attack's &lt;actionSkill&gt; skills but the skill itself, queued for their own preload
    /// (CFilePreload::FUN_141210540, skilldatatablecli.cpp:163-174), each attack's &lt;actionAdditional&gt; effects (:175-180) and
    /// the level's (:184-185) through <see cref="AddBuff"/>. Each skill and level once, so a chain that comes back ends.
    /// </summary>

    public void AddSkill(int id, int level, int casterKind)
    {
        if (id <= 0) return;
        // the own pc's and the npcs' skills are kept for their hit sounds (FieldAudio.PredecodeHitSounds); another player's
        // (RemoteLayer's cast prefetch) are listed for their effects only
        if (casterKind == Ms2.Audio.SoundMusicEffectState.CasterMyPc) { if (ownSkillSet.Add((id, level))) ownSkills.Add((id, level)); }
        else if (casterKind != Ms2.Audio.SoundMusicEffectState.CasterOtherPc && npcSkillSet.Add((id, level))) npcSkills.Add((id, level));
        if (!Stronger(listedSkills, (id, level), casterKind)) return;
        int lv = Math.Max(1, level);
        foreach (var f in SkillFiles(skills, id, lv)) AddFile(f, casterKind);
        for (int i = 0, n = skills.MotionCount(id, lv); i < n; i++)
        {
            if (skills.Motion(id, lv, i) is not { } mo) continue;
            foreach (var (skill, skillLevel) in mo.ActionSkills)
                if (skill != id) AddSkill(skill, skillLevel, casterKind);
            foreach (var (buff, buffLevel) in mo.ActionAdditionals) AddBuff(buff, buffLevel, casterKind);
        }
        foreach (var (buff, buffLevel) in skills.LevelAdditionals(id, lv)) AddBuff(buff, buffLevel, casterKind);
    }

    public void AddFile(string xml, int casterKind)
    {
        if (string.IsNullOrEmpty(xml)) return;
        if (casterKind == Ms2.Audio.SoundMusicEffectState.CasterMyPc && ownFileSet.Add(xml)) ownFiles.Add(xml);
        var cls = CombatLayer.ClassOf(casterKind);
        if (listed.TryGetValue(xml, out var was))
        {
            if (cls >= was.Class) return;
            // listed again at a stronger class: the steps still to come take it, the scenes already held take it now
            listed[xml] = (cls, was.Prep);
            was.Prep.Kind = casterKind;
            if (was.Prep.Part > 0 && table.Get(xml) is { } parts)   // steps ran: a step to come touches its held parts itself
                foreach (var part in parts)
                    if (NifEntry(part) is { } entry && held.TryGetValue(entry, out var sc) && sc != null)
                        NifCache.Touch(packs, CombatLayer.SceneKey(entry), cls);
            return;
        }
        var prep = new FilePrep(xml, casterKind);
        listed[xml] = (cls, prep);
        queue.Enqueue(prep);
        if (casterKind != Ms2.Audio.SoundMusicEffectState.CasterMyPc) npcFiles.Add(xml);
    }

    /// <summary>Records <paramref name="key"/> at <paramref name="casterKind"/>'s class: true when it was not listed or only
    /// at a weaker class (a walk to do).</summary>
    static bool Stronger(Dictionary<(int, int), NifCache.CacheClass> seen, (int, int) key, int casterKind)
    {
        var cls = CombatLayer.ClassOf(casterKind);
        if (seen.TryGetValue(key, out var was) && was <= cls) return false;
        seen[key] = cls;
        return true;
    }

    readonly HashSet<(int, int)> ownSkillSet = new(), npcSkillSet = new();
    readonly List<(int Skill, int Level)> ownSkills = new(), npcSkills = new();
    readonly List<int> npcDefences = new();
    /// <summary>The own PC's listed skills and levels (<see cref="AddBook"/>), in listing order: the field's audio decodes the
    /// hit sounds of their attacks ahead (<see cref="FieldAudio.PredecodeHitSounds"/>).</summary>
    public IReadOnlyList<(int Skill, int Level)> OwnSkills => ownSkills;
    /// <summary>The listed skills and levels of the field's npcs, in listing order (their attacks' hit sounds on the own PC).</summary>
    public IReadOnlyList<(int Skill, int Level)> NpcSkills => npcSkills;
    /// <summary>The distinct defenceMaterial of the listed npcs, in listing order (the hit sounds of the own PC's attacks on them).</summary>
    public IReadOnlyList<int> NpcDefences => npcDefences;

    readonly HashSet<string> ownFileSet = new();
    readonly List<string> ownFiles = new();
    /// <summary>The listed effect files of the own PC's skills, in listing order, also those an npc listed first: the field's
    /// audio decodes their sounds ahead with the PC's job (<see cref="FieldAudio.PredecodeOwnSounds"/>).</summary>
    public IReadOnlyList<string> OwnFiles => ownFiles;

    readonly List<string> npcFiles = new();
    /// <summary>The listed effect files of the field's npcs (every caster but the own PC), in listing order: the field's
    /// audio decodes their sounds ahead (<see cref="FieldAudio.PredecodeEffectSounds"/>).</summary>
    public IReadOnlyList<string> NpcFiles => npcFiles;

    /// <summary>An npc's own effects as NpcLayer plays them, as a boss's or an npc's effects: first those its spawn plays (its
    /// keep and create effects, and the effects of the additional effects it has from its spawn, &lt;additionalEffect&gt;,
    /// npcdata.cpp:1571-1577: the server applies them as the npc spawns and the npc's buff list plays their start and keep
    /// effects in that frame), then its regen effect, the damage effect of a hit and the dead effect, then its skills at the
    /// row's levels (the &lt;skill ids&gt; and &lt;skill levels&gt; pairs PreloadNpcData @0x1410917a0 hands to PreloadSkill).
    /// The spawn's files come first so an npc arriving in play has them built before its body shows (<see cref="SpawnReady"/>).</summary>
    public void AddNpc(int npcId)
    {
        if (!listedNpcs.Add(npcId) || npcTable.Find(npcId) is not { } row) return;
        if (!npcDefences.Contains(row.DefenceMaterial)) npcDefences.Add(row.DefenceMaterial);
        int kind = row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
        List<FilePrep> spawn = null;
        void Spawn(string xml)
        {
            if (!string.IsNullOrEmpty(xml) && listed.TryGetValue(xml, out var l) && !l.Prep.Done) (spawn ??= new()).Add(l.Prep);
        }
        AddFile(row.KeepEffect, kind); Spawn(row.KeepEffect);
        AddFile(row.CreateEffect, kind); Spawn(row.CreateEffect);
        for (int i = 0; i < row.BuffIds.Length; i++)
        {
            AddBuff(row.BuffIds[i], row.BuffLevel(i), kind);
            foreach (var f in BuffFiles(BuffLevel(row.BuffIds[i], row.BuffLevel(i)))) Spawn(f);
        }
        if (spawn != null) spawnFiles[npcId] = spawn;
        AddFile(row.RegenEffect, Ms2.Audio.SoundMusicEffectState.CasterSystem);
        AddFile(row.DamageEffect, kind);
        AddFile(row.DeadEffect, kind);
        for (int i = 0; i < row.SkillIds.Length; i++) AddSkill(row.SkillIds[i], row.SkillLevel(i), kind);
    }

    /// <summary>Each listed npc's spawn files (<see cref="AddNpc"/>) whose steps had not run when it was listed.</summary>
    readonly Dictionary<int, List<FilePrep>> spawnFiles = new();

    /// <summary>Whether the effects an npc's spawn plays (its keep and create effects, its spawn buffs' effects) are built:
    /// true when the npc was never listed here or its files' steps all ran, so playing them parses and decodes nothing.</summary>
    public bool SpawnReady(int npcId)
    {
        if (!spawnFiles.TryGetValue(npcId, out var files)) return true;
        files.RemoveAll(static f => f.Done);
        if (files.Count > 0) return false;
        spawnFiles.Remove(npcId);
        return true;
    }

    Ms2.Ui.Skills.AdditionalLevelData BuffLevel(int id, int level)
    {
        if (id <= 0) return null;
        buffs ??= Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        return buffs.GetLevel((uint)id, (ushort)Math.Max(1, level));
    }

    Ms2.Ui.Skills.AdditionalTable buffs;

    /// <summary>The effect files an additional effect's level plays (its start, keep, stop and invoke effects and its
    /// overlap keep rows), each once. The overlap keep rows' start, keep and end effects are deliberate extras
    /// PreloadAdditional does not load: the buff list plays them as the stack count changes, so listed here they are built
    /// before that frame, at the preload's class.</summary>
    public static IEnumerable<string> BuffFiles(Ms2.Ui.Skills.AdditionalLevelData lv)
    {
        if (lv == null) yield break;
        foreach (var f in new[] { lv.StartEffect, lv.KeepEffect, lv.StopEffect, lv.InvokeEffect })
            if (!string.IsNullOrEmpty(f)) yield return f;
        if (lv.OverlapKeep is { } o)
            foreach (var rows in new[] { o.Start, o.Keep, o.End })
                if (rows != null)
                    foreach (var (_, f) in rows)
                        if (!string.IsNullOrEmpty(f)) yield return f;
    }

    readonly Dictionary<(int, int), NifCache.CacheClass> listedBuffs = new();

    /// <summary>
    /// An additional effect's level at <paramref name="casterKind"/>'s class, as SkillDataTableCli::PreloadAdditional
    /// (@0x140aaf190, skilldatatablecli.cpp:194-232): its files (<see cref="BuffFiles"/>), its &lt;Skill&gt; skills queued for their
    /// own preload (:215-221, <see cref="AddSkill"/>) and its &lt;Additional&gt; effects but itself (:222-231). Each effect and level
    /// once, so a chain that comes back ends.
    /// </summary>
    public void AddBuff(int id, int level, int casterKind)
    {
        if (id <= 0) return;
        int lv = Math.Max(1, level);
        if (!Stronger(listedBuffs, (id, lv), casterKind)) return;
        var data = BuffLevel(id, lv);
        if (data == null) return;
        foreach (var f in BuffFiles(data)) AddFile(f, casterKind);
        foreach (var (skill, skillLevel) in data.Skills) AddSkill((int)skill, skillLevel, casterKind);
        foreach (var (buff, buffLevel) in data.Additionals)
            if (buff != (uint)id) AddBuff((int)buff, buffLevel, casterKind);
    }

    /// <summary>The npcs a field can spawn: every npc spawn point's npc list (a trigger spawns some of them later), and the
    /// npcs the field's region spawn rows pick (FindSpawnResult, <see cref="RegionSpawnTable.Candidates"/>).</summary>
    public void AddFieldNpcs(FieldMap map, RegionSpawnTable regions, int fieldId)
    {
        foreach (var e in map.Entities)
        {
            if (e.HasMixin("SpawnPointNPC"))
                foreach (int id in World.FieldNpcs.NpcIds(e)) AddNpc(id);
            else if (regions != null && fieldId != 0 && e.HasMixin("MS2RegionSpawnBase") && int.TryParse(e.Get("SpawnPointID"), out int sp)
                     && regions.Find(fieldId, sp) is { Population: > 0 } r)
                foreach (var (id, _) in regions.Candidates(r)) AddNpc(id);
        }
    }

    /// <summary>The own PC's learned skills at their levels.</summary>
    public void AddBook(SkillBook book)
    {
        if (book == null) return;
        foreach (var s in book.Skills)
            if (s.Level > 0) AddSkill(s.SkillId, s.Level, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    }

    /// <summary>The commonResource.xml keys of the effects the own PC plays without a skill: OnLevelUp's and OnPrestige kind
    /// 2's (<see cref="LiveSession.LevelUpEffectKey"/>, <see cref="LiveSession.AdventureLevelUpEffectKey"/>) and the Job
    /// packet mode 2's (<see cref="LiveSession.JobChangeEffectKey"/>, which otherwise reads and builds EFF_ChangeJobs.xml in
    /// the frame the job changes).</summary>
    public static readonly string[] OwnCommonEffectKeys = { LiveSession.LevelUpEffectKey, LiveSession.AdventureLevelUpEffectKey, LiveSession.JobChangeEffectKey };

    /// <summary>The own PC's common effects (<see cref="OwnCommonEffectKeys"/>, their paths from
    /// <paramref name="commonResource"/>), as the own PC's: a level-up plays the effect in the frame its packet comes, which
    /// otherwise reads and builds the effect and compiles its pipelines there.</summary>
    public void AddOwnCommon(Func<string, string> commonResource)
    {
        if (commonResource == null) return;
        foreach (var key in OwnCommonEffectKeys) AddFile(commonResource(key), Ms2.Audio.SoundMusicEffectState.CasterMyPc);
    }

    /// <summary>
    /// The own PC's effects that the text keys of its body's sequences play (PCBase::TextKeyEvent, pcbase.cpp:1009-1039, as
    /// Player.BodyTextKeys hands them on), as the own PC's: an emo_ key's emotion effect files in <paramref name="group"/>
    /// (the face item's group, <see cref="Ms2.Ui.FaceEmotion.TextKey"/> then Play) and an effect_ or ani_eff_ key's file
    /// (<see cref="Ms2.Net.Replay.PcEffectKeys"/>). The field lists its idle bore's keys (ActionAnims.ActTextKeys): the first
    /// bore otherwise reads, builds and voices Bore_A's emotion effect in its frame (the voice from the Emotion bank). Only
    /// the own body's group: no other emotion group is listed.
    /// </summary>
    public void AddOwnBodyKeys(IEnumerable<string> keys, EmotionGroup group)
    {
        if (keys == null) return;
        foreach (var key in keys)
        {
            if (string.IsNullOrEmpty(key)) continue;
            if (key.Length > 4 && key.StartsWith("emo_", StringComparison.Ordinal))
            {
                if (group?.Find(key[4..]) is { } emotion)
                    foreach (var file in emotion.Effects) AddFile(file, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
            }
            else AddKeyEffect(key, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        }
    }

    /// <summary>
    /// An npc body's effects that its sequences' text keys play (PCBase::TextKeyEvent on the npc, NpcLayer.StepNpcKeys): an
    /// effect_ or ani_eff_ key's file at <paramref name="casterKind"/>, for every sequence's keys of a model the npc layer's
    /// workers read (its regen pillar, body effects and dead effects among them). Without them the first death or regen of
    /// a row read the effect's parts list from the pack, parsed its scenes and decoded its sound in that frame.
    /// </summary>
    public void AddBodyKeys(List<(double time, string text)> keys, int casterKind)
    {
        if (keys == null) return;
        foreach (var (_, key) in keys)
            if (!string.IsNullOrEmpty(key)) AddKeyEffect(key, casterKind);
    }

    /// <summary>An "effect_&lt;xml&gt;" or "ani_eff_&lt;xml&gt;" key's file (<see cref="Ms2.Net.Replay.PcEffectKeys"/>) at
    /// <paramref name="casterKind"/>; any other key lists nothing.</summary>
    void AddKeyEffect(string key, int casterKind)
    {
        if (key.StartsWith(Ms2.Net.Replay.PcEffectKeys.EffectPrefix, StringComparison.Ordinal))
            AddFile(key[Ms2.Net.Replay.PcEffectKeys.EffectPrefix.Length..], casterKind);
        else if (key.StartsWith(Ms2.Net.Replay.PcEffectKeys.KeptPrefix, StringComparison.Ordinal))
            AddFile(key[Ms2.Net.Replay.PcEffectKeys.KeptPrefix.Length..], casterKind);
    }

    /// <summary>
    /// A listed effect file and the work workers do for it before its steps, none of which makes an engine object but the
    /// decoded pixels (under <see cref="EngineCalls.Gate"/>): its parts' list (EffectTable takes its lock), then the scenes
    /// of its nif parts that neither this preload nor the model cache holds, read and parsed with their texture names looked
    /// up, then the pixels of those textures the texture cache lacks, decoded. Each stage starts from the main thread, which
    /// reads the caches (they are the main thread's) between them.
    /// </summary>
    sealed class FilePrep
    {
        public readonly string Xml;
        /// <summary>The caster kind of the strongest class the file was listed at (a later listing may lower it).</summary>
        public int Kind;
        public FilePrep(string xml, int kind) { Xml = xml; Kind = kind; }
        /// <summary>0 nothing started, 1 the parts' list, 2 the scenes, 3 the pixels; the stage's work runs in Work.</summary>
        public int Stage;
        public Task Work;
        public List<EffectPart> Parts;
        public List<string> Entries;
        public Dictionary<string, EffectScene> Parsed;
        public List<(string Key, string Archive, string Entry)> Textures, ToDecode;
        public List<(string Key, Image Img)> Images;
        /// <summary>The next part a step looks at, and whether the pixels went to the builder (<see cref="ModelBuilder.Stage"/>).</summary>
        public int Part;
        public bool Staged;
        /// <summary>Its steps all ran (taken off the list).</summary>
        public bool Done;
    }

    /// <summary>How many files at the head of the list have their prep running ahead of their steps.</summary>
    const int PrepAhead = 6;
    /// <summary>The field left: a worker lets its decoded pixels go (read under <see cref="EngineCalls.Gate"/>).</summary>
    volatile bool dropped;

    /// <summary>Starts or moves on the prep of a file: false while a stage runs (<paramref name="wait"/> waits for it).</summary>
    bool Prepare(FilePrep f, bool wait)
    {
        for (;;)
        {
            if (f.Work != null)
            {
                if (!f.Work.IsCompleted)
                {
                    if (!wait) return false;
                    try { f.Work.Wait(); } catch (AggregateException) { }
                }
                if (f.Work.IsFaulted)
                {
                    // the steps do what the prep left undone themselves
                    GD.PushWarning($"effect preload {f.Xml}: {f.Work.Exception?.InnerException?.Message}");
                    f.Stage = 3;
                }
                f.Work = null;
            }
            switch (f.Stage)
            {
                case 0:
                    f.Stage = 1;
                    f.Work = Task.Run(() => f.Parts = table.Get(f.Xml));
                    break;
                case 1:
                    f.Stage = 2;
                    if (f.Parts == null) continue;
                    var entries = new List<string>();
                    foreach (var part in f.Parts)
                        if (NifEntry(part) is { } entry && !held.ContainsKey(entry) && !entries.Contains(entry)
                            && !NifCache.HasModel(packs, CombatLayer.SceneKey(entry)))
                            entries.Add(entry);
                    if (entries.Count == 0 && !f.Parts.Exists(part => OverrideEntry(part) != null)) continue;
                    f.Entries = entries;
                    f.Work = Task.Run(() => ParseScenes(f));
                    break;
                case 2:
                    f.Stage = 3;
                    if (f.Textures == null) continue;
                    var decode = new List<(string, string, string)>();
                    foreach (var t in f.Textures)
                        if (!NifCache.HasTexture(packs, t.Key)) decode.Add(t);
                    if (decode.Count == 0) continue;
                    f.ToDecode = decode;
                    f.Work = Task.Run(() => DecodeTextures(f));
                    break;
                default:
                    return true;
            }
        }
    }

    /// <summary>The kfm of an effect object part (a nif part with an effectObjectKfmName), else null.</summary>
    static string EffectObjectKfm(EffectPart part) =>
        part.Type == "nif" && !string.IsNullOrEmpty(part.EffectObjectKfm) ? part.EffectObjectKfm : null;

    /// <summary>The effect object models a step loaded (<see cref="EffectObjectModel"/>), each once.</summary>
    readonly HashSet<string> objectModels = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>How many effect object models the preload built.</summary>
    public int ObjectModels;

    /// <summary>The texture of a textureoverride part that makes an effect on an owner (<see cref="EffectTextureOverride.Makes"/>,
    /// <see cref="EffectTextureOverride.Resolve"/>), else null: the one texture of an effect file that is no nif's.</summary>
    static (string Archive, string Entry)? OverrideEntry(EffectPart part) =>
        EffectTextureOverride.Makes(part, true) ? EffectTextureOverride.Resolve(part.OverrideTexture) : null;
    /// <summary>How many textureoverride parts' textures the steps made.</summary>
    public int Overrides;
    /// <summary>The textureoverride textures the steps made, held while the field is in the tree: no material holds one
    /// before its cast, so the cache's sweep would drop it after its lifetime (NifCache.LifetimeSec, the texture's
    /// DependTime class) or at the next field load, and a cast after that decoded it in its frame again. The Godot array
    /// holds a reference the sweep sees (a managed list does not); let go in <see cref="_ExitTree"/>.</summary>
    readonly Godot.Collections.Array<Texture2D> overrideTextures = new();
    readonly HashSet<string> overrideKeys = new();
    /// <summary>The cache keys of the textureoverride textures held (the test's view).</summary>
    public IReadOnlyCollection<string> OverrideKeys => overrideKeys;

    /// <summary>The lower-case entry of a part's nif (null for another kind of part).</summary>
    static string NifEntry(EffectPart part) =>
        part.Type != "nif" || string.IsNullOrEmpty(part.FilePath) || !part.FilePath.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)
            ? null : part.FilePath.Replace('\\', '/').ToLowerInvariant();

    /// <summary>The worker's scenes: read and parsed, and their texture names looked up (no engine call).</summary>
    void ParseScenes(FilePrep f)
    {
        var parsed = new Dictionary<string, EffectScene>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in f.Entries)
        {
            var sc = parsed[entry] = CombatLayer.ParseScene(packs, mb.Spec, entry, "effect scene");
            if (sc != null) TextureNames(sc, names);
        }
        var textures = new List<(string, string, string)>();
        var keys = new HashSet<string>();
        foreach (var n in names)
            if (mb.FindQuiet(n) is { Entry: not null } at && keys.Add(ModelBuilder.TextureKey(at.Archive, at.Entry)))
                textures.Add((ModelBuilder.TextureKey(at.Archive, at.Entry), at.Archive, at.Entry));
        foreach (var part in f.Parts)
            if (OverrideEntry(part) is { } ov && keys.Add(ModelBuilder.TextureKey(ov.Archive, ov.Entry)))
                textures.Add((ModelBuilder.TextureKey(ov.Archive, ov.Entry), ov.Archive, ov.Entry));
        f.Parsed = parsed;
        f.Textures = textures;
    }

    /// <summary>Every texture file a scene's effect can load (EffectInstance's texture loads: the meshes' and the systems'
    /// maps, the lent maps, the flipbooks' frames and the systems' textures); a name it does not load costs only a decode.</summary>
    internal static void TextureNames(EffectScene sc, HashSet<string> names)
    {
        void Mesh(EffectMesh em)
        {
            if (em?.Mesh == null) return;
            foreach (var t in em.Mesh.Textures.Values) if (!string.IsNullOrEmpty(t)) names.Add(t);
            if (em.Lent != null) foreach (var t in em.Lent.Values) if (!string.IsNullOrEmpty(t)) names.Add(t);
            foreach (var fl in em.Flips)
                if (fl.Sources != null) foreach (var t in fl.Sources) if (!string.IsNullOrEmpty(t)) names.Add(t);
        }
        foreach (var em in sc.Meshes) Mesh(em);
        foreach (var d in sc.Systems)
        {
            if (!string.IsNullOrEmpty(d.Texture)) names.Add(d.Texture);
            Mesh(d.Material);
            if (d.Material?.Mesh != null)
                foreach (var m in d.Material.Mesh.Maps.Values) if (!string.IsNullOrEmpty(m.File)) names.Add(m.File);
        }
    }

    /// <summary>The worker's pixels (<see cref="ModelBuilder.DecodeOffThread"/>), let go when the field left meanwhile.</summary>
    void DecodeTextures(FilePrep f)
    {
        var images = new List<(string, Image)>();
        foreach (var (key, archive, entry) in f.ToDecode)
        {
            if (dropped) break;
            if (mb.DecodeOffThread(archive, entry) is { } img) images.Add((key, img));
        }
        lock (EngineCalls.Gate)
        {
            if (dropped || EngineCalls.Closed)
            {
                if (!EngineCalls.Closed) foreach (var (_, img) in images) img.Dispose();
                return;
            }
            f.Images = images;
        }
    }

    static void DropImages(FilePrep f)
    {
        if (f.Images == null) return;
        foreach (var (_, img) in f.Images) img.Dispose();
        f.Images = null;
    }

    /// <summary>Works through the list's head: puts its file's scenes into the cache and makes one effect from a new scene,
    /// waiting for the file's prep first; false when the list is empty.</summary>
    public bool Step() => Step(true);

    /// <summary><see cref="Step()"/>; without <paramref name="wait"/> also false while the head's prep still runs.</summary>
    bool Step(bool wait)
    {
        if (queue.Count == 0) return false;
        int ahead = 0;
        foreach (var q in queue)
        {
            if (++ahead > PrepAhead) break;
            Prepare(q, false);
        }
        var f = queue.Peek();
        if (!Prepare(f, wait)) return false;
        long t0 = Stopwatch.GetTimestamp();
        if (!f.Staged)
        {
            f.Staged = true;
            if (f.Images != null) { foreach (var (key, img) in f.Images) mb.Stage(key, img); f.Images = null; DecodedOff += f.ToDecode.Count; }
            if (f.Parsed != null) ParsedOff += f.Parsed.Count;
        }
        var parts = f.Parts ?? table.Get(f.Xml);   // a prep that failed read no list
        var cls = CombatLayer.ClassOf(f.Kind);
        int decodes0 = mb.Decodes;
        while (parts != null && f.Part < parts.Count)
        {
            var part = parts[f.Part++];
            // an effect object part: its kfm model, every sequence and the meshes, so the cast builds none; a part with a nif
            // file of its own comes again on the next step for that
            if (EffectObjectKfm(part) is { } kfm && objectModels.Add(kfm) && EffectObjectModel.Get(packs, mb, kfm) is { } model)
            {
                model.BuildAll(packs, mb);
                mb.Build(model.Data, "EffectObjectWarm", model.Meshes).Free();
                ObjectModels++;
                if (NifEntry(part) != null) f.Part--;
                break;                                 // one model a step
            }
            // a textureoverride part: its texture made from the worker's pixels (TextureOverrideEffect.Make takes it from the
            // cache at the cast), held for the field (overrideTextures)
            if (OverrideEntry(part) is { } ov)
            {
                if (mb.TextureEntry(ov.Archive, ov.Entry) is { } ovTex && overrideKeys.Add(ModelBuilder.TextureKey(ov.Archive, ov.Entry)))
                    overrideTextures.Add(ovTex);
                Overrides++;
                continue;
            }
            if (NifEntry(part) is not { } entry) continue;
            if (!held.TryGetValue(entry, out var sc))
            {
                if (f.Parsed != null && f.Parsed.TryGetValue(entry, out var parsed))
                    sc = CombatLayer.SharedScene(packs, mb, entry, cls, lease, "effect scene", () => parsed);
                else
                {
                    bool cached = NifCache.HasModel(packs, CombatLayer.SceneKey(entry));
                    sc = CombatLayer.SharedScene(packs, mb, entry, cls, lease, "effect scene");
                    if (!cached && sc != null) ParsedInStep++;
                }
                held[entry] = sc;
                if (sc != null) Scenes++;
            }
            else if (sc != null) NifCache.Touch(packs, CombatLayer.SceneKey(entry), cls);   // another file's part: this one's class too
            if (sc == null || built.TryGetValue(sc, out _)) continue;
            built.Add(sc, null);
            var inst = new EffectInstance(sc, mb, 1f, 0, part.UseLighting, true, part.Duration <= 0)
                { Visible = false, ProcessMode = ProcessModeEnum.Disabled };
            AddChild(inst);
            warming.Add((inst, Engine.GetFramesDrawn()));
            Built++;
            break;                                     // one effect a step: the next part takes the next step
        }
        DecodedInStep += mb.Decodes - decodes0;
        if (parts == null || f.Part >= parts.Count)
        {
            queue.Dequeue().Done = true;
            Files++;
            mb.DropStaged();                           // the file's pixels no load took (the cache had their textures)
        }
        double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        Ms += ms;
        MaxStepMs = Math.Max(MaxStepMs, ms);
        return true;
    }

    /// <summary>Effects still waiting for their frame (<see cref="warming"/>).</summary>
    public int Warming => warming.Count;

    /// <summary>Frees the effects a frame has drawn the viewport's camera with since they were made.</summary>
    void Sweep()
    {
        long now = Engine.GetFramesDrawn();
        if (GetViewport()?.GetCamera3D() == null) { cameraSince = -1; return; }
        if (cameraSince < 0) cameraSince = now;
        int keep = 0;
        for (int i = 0; i < warming.Count; i++)   // by index: the compaction writes into the list it walks
        {
            var w = warming[i];
            if (Math.Max(w.Frame, cameraSince) < now) w.Fx.Free();
            else warming[keep++] = w;
        }
        warming.RemoveRange(keep, warming.Count - keep);
        if (warming.Count > 0) return;
        cameraSince = -1;
        GD.Print($"MS2Godot effect preload: made effects drawn with the camera and freed (frame {now})");
    }

    public override void _Process(double delta)
    {
        if (warming.Count > 0) Sweep();
        if (queue.Count == 0) return;
        long t0 = Stopwatch.GetTimestamp();
        // the loading screen's fade-out shows the field: its frames get the in-play budget and count as play
        // (FieldContents.CoverOpaque, as the npc bakes' covered share)
        bool covered = World.FieldContents.CoverOpaque;
        double budget = World.FieldContents.SettleHeldForPreload ? HeldBudgetMs : covered ? CoveredBudgetMs : FrameBudgetMs;
        while (Stopwatch.GetElapsedTime(t0).TotalMilliseconds < budget)
        {
            long s0 = Stopwatch.GetTimestamp();
            int files0 = Files;
            if (!Step(false)) break;       // the list is empty, or its head's prep still runs: the next frame goes on
            double ms = Stopwatch.GetElapsedTime(s0).TotalMilliseconds;
            LateFiles += Files - files0;
            if (covered) LateCoveredMs += ms;
            else { LatePlayMs += ms; LatePlayMaxStepMs = Math.Max(LatePlayMaxStepMs, ms); }
        }
        if (queue.Count == 0)
            GD.Print($"MS2Godot effect preload after the load: {LateFiles} effect files, {Built} built in all, {LateCoveredMs:0} ms covered, {LatePlayMs:0} ms in frames of play (longest step {LatePlayMaxStepMs:0} ms); workers parsed {ParsedOff} scenes and decoded {DecodedOff} textures, the steps {ParsedInStep} and {DecodedInStep}");
    }

    public override void _EnterTree()
    {
        inTree.Add(this);
        dropped = false;
    }

    public override void _ExitTree()
    {
        inTree.Remove(this);
        // the decoded pixels no step took: a worker still decoding sees the drop under the gate and lets its own go
        lock (EngineCalls.Gate)
        {
            dropped = true;
            foreach (var f in queue) DropImages(f);
        }
        mb.DropStaged();
        overrideTextures.Clear();
        overrideKeys.Clear();
    }
}
