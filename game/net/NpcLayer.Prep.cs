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
/// built ahead.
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
        public List<string> ClipWarnings;
        /// <summary>The row has its model (a step or a spawn took the prep).</summary>
        public bool Taken;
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
            var read = ReadClips(kfmEntry, folder, md, kfm, null);
            p.CompanionEntry = read.CompanionEntry; p.Companion = read.Companion;
            p.Clips = read.Clips;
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
        public List<string> Warnings;
    }

    /// <summary>The clips of every sequence of <paramref name="kfm"/> (<see cref="ReadClip"/>, as BuildAnim reads them), the
    /// companion xml read once first unless <paramref name="companion"/> holds it. No engine call: a worker runs it; a field
    /// left stops it.</summary>
    ClipSet ReadClips(string kfmEntry, string folder, ModelData md, KfmFile kfm, Dictionary<string, List<(double time, string text)>> companion)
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
            try { set.Clips[seq.Id] = ReadClip(packs, mb.Spec, folder, md, seq, set.Companion); }
            catch (Exception ex) { set.Clips[seq.Id] = null; set.Warnings.Add($"kf {ClipEntry(folder, seq)}: {ex.Message}"); }
        }
        return set;
    }

    /// <summary>The worker's pixels (<see cref="ModelBuilder.DecodeOffThread"/>), let go when the field left meanwhile.</summary>
    void DecodeTextures(ModelPrep p)
    {
        var images = new List<(string, Image)>();
        foreach (var (key, archive, entry) in p.ToDecode)
        {
            if (prepDropped) break;
            if (mb.DecodeOffThread(archive, entry) is { } img) images.Add((key, img));
        }
        lock (EngineCalls.Gate)
        {
            if (prepDropped || EngineCalls.Closed)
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
            m = new Model { Data = p.Data, Kfm = p.Kfm, Folder = p.Folder, Row = p.Row, KfmEntry = p.KfmEntry, Clips = p.Clips };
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
        bool baked = Settings.BakedNpcAnimation && m.Data.Bones.Count > 0;
        if (warm)
        {
            mb.Build(m.Data, p.Row.Kfm, m.Meshes).Free();
            if (baked) Bakes().Get(m.KfmEntry, m.Data, m.Kfm, m.Folder, mb);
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

    /// <summary>The field left: the workers' pixels are let go, and those of the preps not taken.</summary>
    public void DropModelPrep()
    {
        lock (EngineCalls.Gate) prepDropped = true;
        foreach (var p in prepQueue) DropImages(p);
        prepQueue.Clear();
        prepByRow.Clear();
        clipWarm.Clear();
        prepLeft = 0;
        ReleaseStaged();
    }
}
