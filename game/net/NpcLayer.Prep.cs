using System.Diagnostics;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.World;

namespace Ms2Godot.Net;

/// <summary>
/// The model prep of the npcs a field can spawn (<see cref="EffectPreload.Npcs"/>: its spawn points' and region spawns'
/// npcs), so that a spawn in play makes only its body's nodes. Workers read each row's kfm and model nif, parse the model
/// and decode the textures the texture cache lacks (no engine call but the decoded pixels, under
/// <see cref="EngineCalls.Gate"/>); while the loading screen covers the field the main thread then takes the model as the
/// row's (<see cref="ModelFor(NpcRow)"/>), builds one body of it (its meshes, materials and textures stay with the model,
/// <see cref="Model.Meshes"/>, which every later body of the row draws) and frees that body, and asks for its bake. The
/// loading screen waits for them as for the npcs' bakes (one hold, one cap). A row spawned before its turn takes its prep
/// as it is (the spawn waits for a worker still on it) and builds its body itself; after the loading screen no model is
/// built ahead. In a live session (<see cref="BodiesOnWorkers"/>) an npc arriving in play whose row has no model yet (one
/// the list does not name, or whose workers still run) gets a prep of its own and waits hidden for it
/// (<see cref="ArrivalPrep"/>, <see cref="ArrivedBodies"/>): its reads and decodes leave the packet's frame, and the body
/// shows a few frames later.
/// </summary>
public sealed partial class NpcLayer
{
    sealed class ModelPrep
    {
        public readonly NpcRow Row;
        public ModelPrep(NpcRow row) { Row = row; }
        /// <summary>0 nothing started, 1 the model read, 2 the pixels, 3 nothing left; the stage's work runs in Work.</summary>
        public int Stage;
        public Task Work;
        public string KfmEntry, Folder, NifEntry, Error;
        public KfmFile Kfm;
        public ModelData Data;
        public List<(string Key, string Archive, string Entry)> Textures, ToDecode;
        public List<(string Key, Image Img)> Images;
        /// <summary>The kfm's companion xml keys (<see cref="CompanionKeys"/>) and its sequences' clips (<see cref="ReadClip"/>),
        /// with the warnings their reads gave.</summary>
        public string CompanionEntry;
        public Dictionary<string, List<(double time, string text)>> Companion;
        public Dictionary<int, ClipData> Clips;
        public KfAnimation Free;
        public float FreeReach;
        public AnimBake Live;
        public List<string> ClipWarnings;
        /// <summary>The row has its model (a step or a spawn took the prep).</summary>
        public bool Taken;
        /// <summary>Started by an npc arriving in play (<see cref="ArrivalPrep"/>), not listed by the field: let go when every
        /// npc waiting for it left before its body came (<see cref="DropArrivalPrep"/>).</summary>
        public bool Arrival;
        /// <summary>Let go before its row took it: its worker disposes the pixels it decodes (read under <see cref="EngineCalls.Gate"/>).</summary>
        public volatile bool Dropped;
    }

    /// <summary>How many preps at the head of the list have their workers running ahead of their steps.</summary>
    const int PrepAhead = 4;
    /// <summary>The main thread time a covered frame gives the prep's body builds (at least one a frame).</summary>
    public const double PrepCoveredMs = 10.0;

    readonly Queue<ModelPrep> prepQueue = new();
    readonly Dictionary<int, ModelPrep> prepByRow = new();
    /// <summary>The texture keys a taken prep staged in the builder (<see cref="ModelBuilder.Stage"/>), let go once the
    /// body that takes them is built.</summary>
    readonly List<string> stagedKeys = new();
    int prepLeft;
    /// <summary>The field left: a worker lets its decoded pixels go (read under <see cref="EngineCalls.Gate"/>).</summary>
    volatile bool prepDropped;

    /// <summary>Rows whose model a worker read, textures a worker decoded, bodies built under the loading screen, and
    /// rows a spawn took before their step (for logs and checks).</summary>
    public static int PrepReadOff, PrepDecodedOff, PrepBuilt, PrepTakenBySpawn;
    /// <summary>Clips workers read for the prepped models, and those made under the loading screen.</summary>
    public static int PrepClipsRead, PrepClipsMade;
    /// <summary>The prep's main thread time under the loading screen and its longest step.</summary>
    public static double PrepMs, PrepMaxStepMs, PrepClipMaxMs;
    /// <summary>The last covered frame's prep time (its body and clip steps, not the rest of the layer's frame): at most
    /// <see cref="PrepCoveredMs"/> plus one step.</summary>
    public static double PrepFrameMs;
    /// <summary>Npc models read on the main thread (no prep had the row), and the textures a spawn decoded on the main thread.</summary>
    public static int MainThreadModelReads, SpawnDecodes;

    /// <summary>The field's rows whose model is not built yet (the loading screen waits for them).</summary>
    public int ModelsQueued => prepLeft;
    /// <summary>The field's rows not built yet whose workers are done (a spawn of one waits for no worker).</summary>
    public int ModelsReady
    {
        get { int n = 0; foreach (var q in prepQueue) if (!q.Taken && q.Stage == 3) n++; return n; }
    }
    /// <summary>The built models' clips not made yet (a play makes one from its worker read).</summary>
    public int ClipsQueued => clipWarm.Count;

    /// <summary>Lists the rows of <paramref name="npcIds"/> for the prep (a row with its model already, or listed, once).</summary>
    public void PrepareModels(IEnumerable<int> npcIds)
    {
        if (npcIds == null) return;
        foreach (int id in npcIds)
        {
            if (table.Find(id) is not { } row || models.ContainsKey(row.Id) || prepByRow.ContainsKey(row.Id)) continue;
            var p = new ModelPrep(row);
            prepByRow[row.Id] = p;
            prepQueue.Enqueue(p);
            prepLeft++;
        }
    }

    /// <summary>Starts or moves on a prep's workers: false while a stage runs (<paramref name="wait"/> waits for it).</summary>
    bool Prepare(ModelPrep p, bool wait)
    {
        for (;;)
        {
            if (p.Work != null)
            {
                if (!p.Work.IsCompleted)
                {
                    if (!wait) return false;
                    try { p.Work.Wait(); } catch (AggregateException) { }
                }
                if (p.Work.IsFaulted) { p.Error ??= p.Work.Exception?.InnerException?.Message ?? "failed"; p.Stage = 3; }
                p.Work = null;
            }
            switch (p.Stage)
            {
                case 0:
                    p.Stage = 1;
                    p.Work = Task.Run(() => ReadModel(p));
                    break;
                case 1:
                    p.Stage = 2;
                    if (p.Textures == null) continue;
                    var decode = new List<(string, string, string)>();
                    foreach (var t in p.Textures)
                        if (!NifCache.HasTexture(packs, t.Key)) decode.Add(t);
                    if (decode.Count == 0) continue;
                    p.ToDecode = decode;
                    p.Work = Task.Run(() => DecodeTextures(p));
                    break;
                default:
                    p.Stage = 3;
                    return true;
            }
        }
    }

    /// <summary>The worker's model: the row's kfm and its nif read and parsed as <see cref="LoadModel"/> reads them, and
    /// the texture files its meshes name looked up (no engine call).</summary>
    void ReadModel(ModelPrep p)
    {
        try
        {
            string kfmName = p.Row.Kfm;
            if (kfmName == null || !kfmEntries.TryGetValue(kfmName.ToLowerInvariant(), out var kfmEntry)) return;
            string folder = kfmEntry[..kfmEntry.LastIndexOf('/')];
            var kfm = KfmFile.Load(packs, NpcArchive, kfmEntry);
            string nif = KfmFile.Resolve(kfmEntry, kfm.Nif);
            if (!packs.Exists(NpcArchive, nif)) return;
            var md = ModelData.Load(NifFile.Load(mb.Spec, packs.Read(NpcArchive, nif)));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ModelBuilder.TextureNames(md, names);
            var textures = new List<(string, string, string)>();
            var keys = new HashSet<string>();
            foreach (var n in names)
                if (mb.FindQuiet(n) is { Entry: not null } at && keys.Add(ModelBuilder.TextureKey(at.Archive, at.Entry)))
                    textures.Add((ModelBuilder.TextureKey(at.Archive, at.Entry), at.Archive, at.Entry));
            p.KfmEntry = kfmEntry; p.Folder = folder; p.Kfm = kfm; p.NifEntry = nif; p.Textures = textures;
            p.Data = md;
            var read = ReadClips(kfmEntry, folder, md, kfm, null, p.Live = NativePoses.On ? AnimBake.MakeLive(md, kfm.Root) : null);
            if (p.Live is not { Refused: null }) NativeMeshes.Ahead(md);   // a body that plays in the engine has meshes of its own form
            p.CompanionEntry = read.CompanionEntry; p.Companion = read.Companion;
            p.Clips = read.Clips;
            p.Free = read.Free; p.FreeReach = read.FreeReach;
            p.ClipWarnings = read.Warnings;
        }
        catch (Exception ex) { p.Error = ex.Message; }
    }

    /// <summary>A model's clip reads (<see cref="ReadClips"/>): the kfm's companion xml keys and its sequences' clips, with the
    /// warnings their reads gave.</summary>
    sealed class ClipSet
    {
        public string CompanionEntry;
        public Dictionary<string, List<(double time, string text)>> Companion;
        public Dictionary<int, ClipData> Clips;
        /// <summary>The nif's own controllers beside them (<see cref="KfAnimation.FreeControllers"/>), null for none, and the reach under them.</summary>
        public KfAnimation Free;
        public float FreeReach;
        public List<string> Warnings;
    }

    /// <summary>The clips of every sequence of <paramref name="kfm"/> (<see cref="ReadClip"/>, as BuildAnim reads them), the
    /// companion xml read once first unless <paramref name="companion"/> holds it. No engine call: a worker runs it; a field
    /// left stops it.</summary>
    ClipSet ReadClips(string kfmEntry, string folder, ModelData md, KfmFile kfm, Dictionary<string, List<(double time, string text)>> companion, AnimBake live = null)
    {
        var set = new ClipSet { Warnings = new List<string>(), Clips = new Dictionary<int, ClipData>() };
        string x = set.CompanionEntry = KfCompanionKeys.XmlEntry(kfmEntry);
        set.Companion = companion;
        if (companion == null)
        {
            try { if (packs.Exists(NpcArchive, x)) set.Companion = KfCompanionKeys.Parse(Ms2.Formats.Text.PackXml.Parse(packs.Read(NpcArchive, x))); }
            catch (Exception ex) { set.Warnings.Add($"npc keys {x}: {ex.Message}"); }
        }
        foreach (var seq in kfm.Sequences)
        {
            if (prepDropped) break;
            if (set.Clips.ContainsKey(seq.Id)) continue;
            try { set.Clips[seq.Id] = ReadClip(packs, mb.Spec, folder, md, kfm.Root, seq, set.Companion, live); }
            catch (Exception ex) { set.Clips[seq.Id] = null; set.Warnings.Add($"kf {ClipEntry(folder, seq)}: {ex.Message}"); }
        }
        live?.FillFrom(kfm.ByName("Idle_A")?.Id ?? -1, set.Clips.Keys);
        if (prepDropped || md.Controlled.Count == 0) return set;
        try
        {
            var bodies = new List<KfAnimation>(set.Clips.Count);
            foreach (var c in set.Clips.Values) if (c != null) bodies.Add(c.Kf);
            set.Free = KfAnimation.FreeControllers(packs, mb.Spec, NpcArchive, KfmFile.Resolve(kfmEntry, kfm.Nif), md, bodies);
            live?.SetFree(set.Free);
            if (set.Free != null) set.FreeReach = World.OffscreenAnimation.Reach(md, set.Free);
        }
        catch (Exception ex) { set.Warnings.Add($"{kfmEntry} controllers: {ex.Message}"); }
        return set;
    }

    /// <summary>The worker's pixels (<see cref="ModelBuilder.DecodeOffThread"/>), let go when the field left or the prep was
    /// dropped meanwhile.</summary>
    void DecodeTextures(ModelPrep p)
    {
        var images = new List<(string, Image)>();
        foreach (var (key, archive, entry) in p.ToDecode)
        {
            if (prepDropped || p.Dropped) break;
            if (mb.DecodeOffThread(archive, entry, true) is { } img) images.Add((key, img));
        }
        lock (EngineCalls.Gate)
        {
            if (prepDropped || p.Dropped || EngineCalls.Closed)
            {
                if (!EngineCalls.Closed) foreach (var (_, img) in images) img.Dispose();
                return;
            }
            p.Images = images;
        }
    }

    /// <summary>The row's model from its prep (its workers done first): its load warnings pushed, its decoded pixels staged
    /// for the next build (<see cref="ReleaseStaged"/> lets go of what that build did not take); with
    /// <paramref name="warm"/> one body built and freed and its bake asked for; under the loading screen its clips queued for
    /// the covered frames (<see cref="WarmClip"/>). Null when the row has no model.</summary>
    Model TakePrep(ModelPrep p, bool warm)
    {
        Prepare(p, true);
        p.Taken = true;
        prepByRow.Remove(p.Row.Id);
        prepLeft--;
        if (models.TryGetValue(p.Row.Id, out var have)) { DropImages(p); return have; }
        Model m = null;
        if (p.Error != null) GD.PushWarning($"npc {p.Row.Id} {p.Row.Kfm}: {p.Error}");
        else if (p.Data != null)
        {
            foreach (var w in p.Data.Warnings) GD.PushWarning($"model {NpcArchive}/{p.NifEntry}: {w}");
            m = new Model { Data = p.Data, Kfm = p.Kfm, Folder = p.Folder, Row = p.Row, KfmEntry = p.KfmEntry, Clips = p.Clips, Free = p.Free, FreeReach = p.FreeReach, Live = p.Live };
            PrepReadOff++;
            if (p.ClipWarnings != null) foreach (var w in p.ClipWarnings) GD.PushWarning(w);
            if (p.CompanionEntry != null) companionKeys.TryAdd(p.CompanionEntry, p.Companion);
            PrepClipsRead += p.Clips?.Count ?? 0;
        }
        if (m == null) MissingModels.Add(p.Row.Kfm ?? "?");
        models[p.Row.Id] = m;
        if (p.Images != null)
        {
            foreach (var (key, img) in p.Images) { mb.Stage(key, img); stagedKeys.Add(key); }
            PrepDecodedOff += p.Images.Count;
            p.Images = null;
        }
        if (m == null) return m;
        ListKeyEffects(m);
        bool native = NativePoses.On;
        bool baked = (native ? m.Live is { Refused: null } : Settings.BakedNpcAnimation) && m.Data.Bones.Count > 0;
        if (warm)
        {
            bool live = native && m.Live?.FinishLive(mb) == true;
            mb.Build(m.Data, p.Row.Kfm, live ? m.Live.StandIns : m.Meshes).Free();
            if (baked && !native) Bakes().Get(m.KfmEntry, m.Data, m.Kfm, m.Folder, mb);
            PrepBuilt++;
            ReleaseStaged();
        }
        // a row a spawn takes under the loading screen has its clips made there too, not at their first play
        if ((warm || NpcBakes.Covered()) && m.Clips != null) foreach (int seqId in m.Clips.Keys) clipWarm.Enqueue((m, seqId, baked));
        return m;
    }

    /// <summary>The effects the text keys of the model's clips play (<see cref="StepNpcKeys"/>), listed for the field's
    /// effect preload (<see cref="EffectPreload.AddBodyKeys"/>) at the row's caster kind, and their sounds queued for the
    /// pool threads: a row's first death or regen then reads, parses and decodes none of them in that frame. Under the
    /// loading screen the screen waits for the listed files; a row taken in play builds them a few ms per frame.</summary>
    void ListKeyEffects(Model m)
    {
        if (Preload == null || m.Clips == null || m.Row == null) return;
        int kind = m.Row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
        int before = Preload.NpcFiles.Count;
        foreach (var c in m.Clips.Values)
            if (c != null) Preload.AddBodyKeys(c.Keys, kind);
        KeyEffectFiles += Preload.NpcFiles.Count - before;
        if (Preload.NpcFiles.Count != before) FieldAudio.Instance?.PredecodeNpcSounds(Preload);
    }

    /// <summary>The text keys of the clips the workers read for the row's model (for checks); none before its model is taken.</summary>
    internal IEnumerable<string> ModelClipKeys(int npcId)
    {
        if (!models.TryGetValue(npcId, out var m) || m?.Clips == null) yield break;
        foreach (var c in m.Clips.Values)
            if (c?.Keys != null)
                foreach (var (_, text) in c.Keys) yield return text;
    }

    /// <summary>The effect files the prepped models' text keys listed (<see cref="ListKeyEffects"/>), for logs and checks.</summary>
    public static int KeyEffectFiles;

    /// <summary>The built models' clips the covered frames make next (<see cref="WarmClip"/>).</summary>
    readonly Queue<(Model M, int SeqId, bool Baked)> clipWarm = new();

    /// <summary>Under the loading screen: a clip a worker read is made, as <see cref="Anim"/> makes it for the route the
    /// model's bodies take (on the baked route with no bone track), so the sequence's first play in the field makes none.
    /// The read stays on the model for the other route's clip (a body that is not baked yet).</summary>
    void WarmClip(Model m, int seqId, bool baked)
    {
        if ((baked ? m.PoseFree : m.Anims).ContainsKey(seqId) || m.Clips == null || !m.Clips.TryGetValue(seqId, out var c)) return;
        var a = MakeClip(m, seqId, c, !baked);
        if (!baked || a == null) m.Anims[seqId] = a;
        else m.PoseFree[seqId] = a;
        PrepClipsMade++;
    }

    static void DropImages(ModelPrep p)
    {
        if (p.Images == null) return;
        foreach (var (_, img) in p.Images) img.Dispose();
        p.Images = null;
    }

    /// <summary>Lets go of the pixels a taken prep staged that its build did not take (their texture was cached meanwhile).</summary>
    void ReleaseStaged()
    {
        if (stagedKeys.Count == 0) return;
        mb.DropStaged(stagedKeys);
        stagedKeys.Clear();
    }

    /// <summary>At the start of the layer's frame: the workers of the first <see cref="PrepAhead"/> rows not done move on
    /// (a row whose workers are done frees its place, in play too, where no step takes it: a later spawn of any listed row
    /// then waits for no worker); under the loading screen the head's rows take their model and build their body,
    /// <see cref="PrepCoveredMs"/> a frame (at least one).</summary>
    void PrepFrame()
    {
        ReleaseStaged();
        while (prepQueue.Count > 0 && prepQueue.Peek().Taken) prepQueue.Dequeue();
        if (prepQueue.Count == 0 && clipWarm.Count == 0) return;
        int ahead = 0;
        foreach (var q in prepQueue)
        {
            if (q.Taken || q.Stage == 3 || Prepare(q, false)) continue;
            if (++ahead >= PrepAhead) break;
        }
        if (!NpcBakes.Covered()) return;            // in play no body is built ahead: a spawn builds its own
        long t0 = Stopwatch.GetTimestamp();
        int built = 0;
        while (prepQueue.Count > 0)
        {
            var p = prepQueue.Peek();
            if (p.Taken) { prepQueue.Dequeue(); continue; }
            if (!Prepare(p, false)) break;
            if (Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= PrepCoveredMs) break;
            prepQueue.Dequeue();
            long s0 = Stopwatch.GetTimestamp();
            TakePrep(p, true);
            built++;
            double ms = Stopwatch.GetElapsedTime(s0).TotalMilliseconds;
            PrepMs += ms;
            PrepMaxStepMs = Math.Max(PrepMaxStepMs, ms);
        }
        // then the built models' clips in the rest of the budget, one at least in a frame that built no body: a frame
        // goes over the budget by one step at most
        bool one = built == 0;
        while (clipWarm.Count > 0 && (one || Stopwatch.GetElapsedTime(t0).TotalMilliseconds < PrepCoveredMs))
        {
            one = false;
            long s0 = Stopwatch.GetTimestamp();
            var (m, seqId, baked) = clipWarm.Dequeue();
            WarmClip(m, seqId, baked);
            double ms = Stopwatch.GetElapsedTime(s0).TotalMilliseconds;
            PrepMs += ms;
            PrepClipMaxMs = Math.Max(PrepClipMaxMs, ms);
        }
        PrepFrameMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        if (prepLeft == 0 && clipWarm.Count == 0)
            GD.Print($"MS2Godot npc model prep: workers read {PrepReadOff} models with {PrepClipsRead} clips and decoded {PrepDecodedOff} textures; {PrepBuilt} bodies built and {PrepClipsMade} clips made under the loading screen in {PrepMs:0} ms (longest body {PrepMaxStepMs:0} ms, clip {PrepClipMaxMs:0.0} ms), {PrepTakenBySpawn} rows taken by a spawn first; their text keys listed {KeyEffectFiles} effect files");
    }

    /// <summary>Whether an npc arriving in play whose row has no model yet waits for its prep's workers (<see cref="ArrivalPrep"/>)
    /// instead of reading and decoding its model in the packet's frame; null or false: the body is built at once.</summary>
    public Func<bool> BodiesOnWorkers;
    /// <summary>Ours, not the client's (it uses 1, 2, 5 and 10): the npc is hidden while its body is pending, as by the
    /// client's reasons (root, name tag, simple shadow).</summary>
    public const int BodyLoadingHideReason = 30;
    /// <summary>The main thread time a frame gives the arrived bodies' builds (at least one a frame).</summary>
    public const double ArrivalBodyMs = 4.0;
    /// <summary>Npcs whose body waited for workers, those built, and the longest wait from the packet to the body (ms and
    /// layer frames; also logged per npc in a live check).</summary>
    public static int BodiesDeferred, BodiesArrived;
    public static double BodyWaitMaxMs;
    public static long BodyWaitMaxFrames;
    /// <summary>How long a body whose model is ready waits for the effects its spawn plays (<see cref="EffectPreload.SpawnReady"/>:
    /// the keep and create effects, the spawn buffs' effects) to be built, so they come with it and parse nothing in its frame;
    /// past this it comes anyway and they build as they play.</summary>
    public const double SpawnEffectWaitMs = 500;
    /// <summary>Bodies held for their spawn effects, those that came at <see cref="SpawnEffectWaitMs"/>, and the longest hold
    /// (ms and layer frames past the model's readiness).</summary>
    public static int SpawnWaits, SpawnWaitCapped;
    public static double SpawnWaitMaxMs;
    public static long SpawnWaitMaxFrames;

    /// <summary>Whether the npc is here with its body still pending (<see cref="ArrivalPrep"/>): its buffs' effects wait for it.</summary>
    public bool BodyPending(int id) => inst.TryGetValue(id, out var i) && i.Pending != null;

    readonly List<(int ObjectId, Inst I)> pendingBodies = new();

    /// <summary>The prep an npc arriving in play waits for: its row's (started now when it has none), or null when the body is
    /// built at once (not asked, under the loading screen, a kfm other than the row's, or the model there or the prep's workers
    /// done with the row's spawn effects built).</summary>
    ModelPrep ArrivalPrep(NpcRow row, string kfm)
    {
        if (BodiesOnWorkers?.Invoke() != true || NpcBakes.Covered()) return null;
        if (!string.Equals(kfm, row.Kfm, StringComparison.OrdinalIgnoreCase)) return null;
        // the model here (or the prep done): the body builds in the add, unless the row's spawn effects still build; the body
        // waits for them, as a body whose prep runs does in ArrivedBodies (with the model here, a prep taken already)
        if (models.TryGetValue(row.Id, out var have))
            return have != null && Preload?.SpawnReady(row.Id) == false ? new ModelPrep(row) { Stage = 3, Taken = true } : null;
        if (prepByRow.TryGetValue(row.Id, out var p)) return Prepare(p, false) && Preload?.SpawnReady(row.Id) != false ? null : p;
        p = new ModelPrep(row) { Arrival = true };
        prepByRow[row.Id] = p;
        prepQueue.Enqueue(p);
        prepLeft++;
        Prepare(p, false);
        return p;
    }

    /// <summary>A named play asked while the body is pending: the last one plays when it comes.</summary>
    static void PendPlay(Inst i, string name, float speed, bool force)
    {
        if (string.IsNullOrEmpty(name)) return;
        i.PendingPlay = name; i.PendingSpeed = speed; i.PendingForce = force;
    }

    /// <summary>The pending npcs whose prep's workers are done get their body, <see cref="ArrivalBodyMs"/> a frame (at least
    /// one); npcs gone meanwhile are dropped.</summary>
    void ArrivedBodies()
    {
        if (pendingBodies.Count == 0) return;
        long t0 = Stopwatch.GetTimestamp();
        bool any = false;
        for (int k = 0; k < pendingBodies.Count; k++)
        {
            var (id, i) = pendingBodies[k];
            if (inst.TryGetValue(id, out var cur) && cur == i && i.Pending != null)
            {
                var p = i.Pending;
                var row = i.Talk?.Row ?? p.Row;
                if (!models.ContainsKey(row.Id) && !p.Taken && !Prepare(p, false)) continue;   // its workers still run
                if (Preload != null && !Preload.SpawnReady(row.Id))
                {
                    if (i.SpawnWaitSince == 0) { i.SpawnWaitSince = Stopwatch.GetTimestamp(); i.SpawnWaitFrame = frame; SpawnWaits++; }
                    if (Stopwatch.GetElapsedTime(i.SpawnWaitSince).TotalMilliseconds < SpawnEffectWaitMs) continue;   // its spawn effects still build
                    SpawnWaitCapped++;
                }
                if (any && Stopwatch.GetElapsedTime(t0).TotalMilliseconds >= ArrivalBodyMs) break;
                var m = models.TryGetValue(row.Id, out var have) ? have : p.Taken ? ModelFor(row) : TakePrep(p, false);
                // a model change asked while pending (ChangeModel): the body of its kfm; a kfm the packs lack keeps the row's body,
                // as ChangeModel keeps the old one, built with the row's kfm (its animations)
                if (i.Kfm.Length > 0 && !string.Equals(i.Kfm, row.Kfm, StringComparison.OrdinalIgnoreCase))
                {
                    if (ModelFor(row, i.Kfm) is { } changed) m = changed;
                    else i.Kfm = row.Kfm;
                }
                BodyArrived(i, m, row);
                any = true;
            }
            pendingBodies.RemoveAt(k--);
        }
    }

    /// <summary>
    /// The body of a pending npc (<see cref="ArrivalPrep"/>) in place of its empty stand-in, as <see cref="ChangeModel"/> puts
    /// a new one over a placeholder: turned to its yaw, its shadow, name tag, talk body and kept effects on it, what attached to
    /// the stand-in meanwhile moved over; then shown (<see cref="BodyLoadingHideReason"/> off) with the spawn fade, and the
    /// named play asked meanwhile (or its death, or Idle_A) started. A row with no model after all gets the capsule marker.
    /// </summary>
    void BodyArrived(Inst i, Model model, NpcRow row)
    {
        var stand = i.Visual;
        i.Pending = null;
        if (model != null)
        {
            i.Model = model;
            i.Placeholder = false;
            i.Sequence = -1; i.Playing = "";
            int decodes0 = mb.Decodes;
            BuildBody(i, model, row);
            SpawnDecodes += mb.Decodes - decodes0;
            ReleaseStaged();
            SetYaw(i, i.Yaw);
            FieldShadows.Character(i.Root, i.Visual, FieldShadows.NpcKind(row), row.ShadowScale, 1f);
        }
        else
        {
            NoModel++;
            i.Visual = new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 30, Height = 120 }, Position = new Godot.Vector3(0, 60, 0) };
            i.Root.AddChild(i.Visual);
        }
        if (stand != null && GodotObject.IsInstanceValid(stand))
        {
            for (int n = stand.GetChildCount(); n > 0; n--) { var c = stand.GetChild(0); stand.RemoveChild(c); i.Visual.AddChild(c); }
            i.Root.RemoveChild(stand);
            stand.QueueFree();
        }
        i.VisualBase = i.Visual.Position;
        if (i.Talk != null) i.Talk.Body = i.Visual;
        // a death shown while pending (Die): its effect and sound now, on the body as the client shows them (before its kept
        // effect would come back on it)
        if (i.PendingDeathShow) { i.PendingDeathShow = false; ShowDeath(i, row); }
        int kind = row.IsBoss ? Ms2.Audio.SoundMusicEffectState.CasterBoss : Ms2.Audio.SoundMusicEffectState.CasterNpc;
        if (i.KeepEffectId != 0) { StopKeepEffect(i); i.KeepEffectId = SpawnKept(row.KeepEffect, i.Visual, kind); }
        if (i.CorpseEffectId != 0) { StopCorpseEffect(i); StartCorpseEffect(i, row); }
        if (i.PendingRowEffects && !i.Dead) StartRowEffects(i, row);
        i.PendingRowEffects = false;
        if (Tags != null && model != null) { Tags.AddNpc(i.Root, i.Visual, row, i.PetAdd, i.TamingMax, i.Talk?.MaidUid ?? 0); if (i.Dead) Tags.Died(i.Root); }
        SetHideReason(i, BodyLoadingHideReason, false);
        if (model != null)
        {
            if (!i.Dead && Ms2.Net.Replay.NpcSpawnFade.Fades(row.SpawnAlphaAnimation)) StartFade(i, Ms2.Net.Replay.AlphaFade.In(Now));
            var asked = i.PendingPlay != null ? model.Kfm.ByName(i.PendingPlay) : null;
            if (i.Dead) PlayDeadSequence(i, row);
            else if (asked != null) Play(i, asked.Id, i.PendingSpeed, i.PendingForce);
            else if (model.Kfm.ByName("Idle_A") is { } idle) Play(i, idle.Id);
            // a player added this frame first processes in the next one: posed now, the body is never drawn in its rest pose
            if (i.Player != null && i.Player.IsPlaying()) i.Player.Advance(0);
        }
        i.PendingPlay = null;
        BodiesArrived++;
        double waitMs = Stopwatch.GetElapsedTime(i.PendingSince).TotalMilliseconds;
        long waitFrames = frame - i.PendingFrame;
        BodyWaitMaxMs = Math.Max(BodyWaitMaxMs, waitMs);
        BodyWaitMaxFrames = Math.Max(BodyWaitMaxFrames, waitFrames);
        double spawnMs = 0; long spawnFrames = 0;
        if (i.SpawnWaitSince != 0)
        {
            spawnMs = Stopwatch.GetElapsedTime(i.SpawnWaitSince).TotalMilliseconds;
            spawnFrames = frame - i.SpawnWaitFrame;
            SpawnWaitMaxMs = Math.Max(SpawnWaitMaxMs, spawnMs);
            SpawnWaitMaxFrames = Math.Max(SpawnWaitMaxFrames, spawnFrames);
        }
        if (LiveSession.LiveCheck) GD.Print($"live: npc {i.NpcId} body after {waitFrames} frames, {waitMs:0} ms (spawn effects {spawnFrames} frames, {spawnMs:0} ms)");
    }

    /// <summary>
    /// A pending npc removed before its body came: the prep its arrival started (not a row the field listed, whose prep stays
    /// for the field's spawns) is let go when no other pending npc waits for it, so the row is not left counted in
    /// <see cref="ModelsQueued"/> nor its decoded pixels held until the field leaves; a later npc of the row starts a new one.
    /// </summary>
    void DropArrivalPrep(Inst i)
    {
        var p = i.Pending;
        if (p == null || !p.Arrival || p.Taken) return;
        foreach (var (id, o) in pendingBodies)
            if (o != i && o.Pending == p && inst.TryGetValue(id, out var cur) && cur == o) return;
        if (prepByRow.TryGetValue(p.Row.Id, out var cur2) && cur2 == p) prepByRow.Remove(p.Row.Id);
        p.Taken = true;                            // dequeued by PrepFrame as the queue's head
        prepLeft--;
        lock (EngineCalls.Gate) p.Dropped = true;
        DropImages(p);
        ArrivalPrepsDropped++;
    }

    /// <summary>Preps let go by <see cref="DropArrivalPrep"/> (checks).</summary>
    public static int ArrivalPrepsDropped;

    /// <summary>The field left: the workers' pixels are let go, and those of the preps not taken, and the face frames' preloads
    /// (<see cref="ModelBuilder.DropPreloads"/>).</summary>
    public void DropModelPrep()
    {
        lock (EngineCalls.Gate) prepDropped = true;
        mb.DropPreloads();
        foreach (var p in prepQueue) DropImages(p);
        prepQueue.Clear();
        prepByRow.Clear();
        clipWarm.Clear();
        pendingBodies.Clear();
        prepLeft = 0;
        ReleaseStaged();
    }
}
