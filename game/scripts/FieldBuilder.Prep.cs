using System.Threading;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2Godot;

/// <summary>
/// The field's model prep: workers read the models the field's entities name, in entity order (<see cref="ReadAsset"/>,
/// no engine call), and decode the textures their meshes name that the texture cache lacks
/// (<see cref="ModelBuilder.DecodeOffThread"/>, the main thread's decode of the same bytes). The build then takes a model
/// as read (<see cref="LoadAsset"/> makes only its collision shapes) and its textures from the pixels the worker staged in
/// the builder (<see cref="ModelBuilder.Stage"/>). A model no worker has reached yet is read on the main thread as before
/// (the workers skip it); one a worker is on is waited for. The workers stay at most <see cref="PrepAhead"/> models ahead of
/// the build, so the pixels waiting for their texture stay few.
/// </summary>
public sealed partial class FieldBuilder
{
    sealed class PrepSlot
    {
        public string Archive, Entry;
        public int Index;
        /// <summary>0 waiting, 1 a worker on it, 2 read (<see cref="Asset"/>), 3 the main thread took it.</summary>
        public int State;
        public PreppedAsset Asset;
    }

    readonly Dictionary<string, PrepSlot> prepSlots = new();
    readonly List<PrepSlot> prepOrder = new();
    /// <summary>The keys of the pixels staged in the builder, let go at <see cref="DropPrep"/> when no texture load took them.</summary>
    readonly List<string> prepStaged = new();
    /// <summary>Pixels the workers decoded, waiting for the main thread to stage them (under <see cref="prepLock"/>).</summary>
    readonly List<(string Key, Image Img)> prepImages = new();
    readonly object prepLock = new();
    /// <summary>The prep is over: the workers stop and hand over no more pixels (set under <see cref="EngineCalls.Gate"/>).</summary>
    volatile bool prepDropped;
    int prepNext;
    /// <summary>The highest slot index the build has asked for (under <see cref="prepLock"/>): the workers' window start.</summary>
    int prepReached = -1;
    bool prepRunning;

    /// <summary>Workers that read the field's models.</summary>
    const int PrepWorkers = 2;
    /// <summary>How many models past the build's last one a worker reads.</summary>
    const int PrepAhead = 32;

    static readonly string[] FieldSlots = { "base", "dark", "decal0", "glow", "detail" };

    /// <summary>Models the build took from a worker, models read and not taken, textures workers decoded, models the main
    /// thread read itself (perf log).</summary>
    int prepTaken, prepUnused, prepDecoded, prepMainReads;

    /// <summary>Starts the model prep of <paramref name="map"/>'s entities (main thread, before <see cref="BuildSteps"/>):
    /// each model the process's cache lacks, once, in entity order.</summary>
    public void StartPrep(FieldMap map)
    {
        if (prepRunning) return;
        foreach (var e in map.Entities)
        {
            if (Ms2.Ui.FieldCollision.NifLlid(e) is not { } llid) continue;
            var (archive, entry) = assets.Resolve(llid);
            if (archive == null || entry == null) continue;
            string key = (archive + "/" + entry).ToLowerInvariant();
            if (prepSlots.ContainsKey(key) || NifCache.HasModel(packs, key) || !packs.Exists(archive, entry)) continue;
            var s = new PrepSlot { Archive = archive, Entry = entry, Index = prepOrder.Count };
            prepSlots[key] = s;
            prepOrder.Add(s);
        }
        if (prepOrder.Count == 0) return;
        // the texture cache is read here, on the main thread: a worker decodes only what it lacked when the build began
        var decoded = new HashSet<string>(NifCache.TextureKeys(packs));
        prepRunning = true;
        for (int i = 0, n = Math.Min(PrepWorkers, prepOrder.Count); i < n; i++)
            System.Threading.Tasks.Task.Run(() => PrepLoop(decoded));
    }

    void PrepLoop(HashSet<string> decoded)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!prepDropped)
        {
            int i = Interlocked.Increment(ref prepNext) - 1;
            if (i >= prepOrder.Count) return;
            lock (prepLock)
                while (!prepDropped && i > prepReached + PrepAhead) Monitor.Wait(prepLock);
            var s = prepOrder[i];
            lock (s) { if (s.State != 0) continue; s.State = 1; }
            PreppedAsset a = null;
            try
            {
                a = ReadAsset(builder.Spec, packs, s.Archive, s.Entry, DayNight, GlowBrightness);
                // the model's textures before the model is handed over: the build makes them right after it takes it
                if (a.Asset != null) PrepTextures(a.Asset.Data, names, decoded);
            }
            catch (Exception ex) { EngineCalls.Warn($"field model prep {s.Archive}:{s.Entry}: {ex.Message}"); }
            finally { lock (s) { s.Asset = prepDropped ? null : a; s.State = 2; Monitor.PulseAll(s); } }
        }
    }

    void PrepTextures(ModelData md, HashSet<string> names, HashSet<string> decoded)
    {
        names.Clear();
        // the names a field mesh's materials load with Texture (ModelBuilder.BuildMaterial's field form and GlowMaterial): the
        // base, dark, decal, glow and detail maps, and the environment map with its gloss map; a slot only the character
        // material reads (normal, shader maps, a gloss map without an environment map) is left to the main thread
        foreach (var m in md.Meshes)
        {
            foreach (var slot in FieldSlots)
                if (m.Textures.TryGetValue(slot, out var t) && !string.IsNullOrEmpty(t)) names.Add(t);
            if (string.IsNullOrEmpty(m.EnvMap)) continue;
            names.Add(m.EnvMap);
            if (m.Textures.TryGetValue("gloss", out var g) && !string.IsNullOrEmpty(g)) names.Add(g);
        }
        foreach (var n in names)
        {
            if (prepDropped) return;
            if (builder.FindQuiet(n) is not { Entry: not null } at) continue;
            string key = ModelBuilder.TextureKey(at.Archive, at.Entry);
            lock (decoded) if (!decoded.Add(key)) continue;
            var img = builder.DecodeOffThread(at.Archive, at.Entry, true);
            if (img == null) continue;
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return;
                if (prepDropped) { img.Dispose(); return; }
                lock (prepLock) prepImages.Add((key, img));
            }
        }
    }

    /// <summary>The prepped read of a model, or null when the prep does not have it (the caller reads it itself): a model
    /// a worker is on is waited for. The pixels decoded so far are staged in the builder.</summary>
    PreppedAsset TakePrepped(string key)
    {
        if (!prepRunning || !prepSlots.TryGetValue(key, out var s)) return null;
        lock (prepLock)
        {
            if (s.Index > prepReached) { prepReached = s.Index; Monitor.PulseAll(prepLock); }
        }
        PreppedAsset a = null;
        lock (s)
        {
            if (s.State == 0) { s.State = 3; return null; }
            while (s.State == 1) Monitor.Wait(s);
            if (s.State == 2) { a = s.Asset; s.Asset = null; s.State = 3; }
        }
        if (a != null) prepTaken++;
        DrainPrep();
        return a;
    }

    /// <summary>Whether the prep's read of the model <paramref name="key"/> names is done, or the prep does not have it (main
    /// thread): moves the workers' window up to it and waits a few milliseconds for the worker on it. The night-lamp pass asks
    /// before it takes a model (<see cref="AddNightLamps"/>) and gives the frame back until it is, so the workers read the
    /// field's models, not the main thread; <see cref="TakePrepped"/> then hands the read over.</summary>
    bool PrepReady(string key)
    {
        if (!prepRunning || !prepSlots.TryGetValue(key, out var s)) return true;
        lock (prepLock)
        {
            if (s.Index > prepReached) { prepReached = s.Index; Monitor.PulseAll(prepLock); }
        }
        lock (s)
        {
            if (s.State < 2) Monitor.Wait(s, PrepReadyWaitMs);
            return s.State >= 2;
        }
    }

    /// <summary>How long <see cref="PrepReady"/> waits for a worker before the pass gives the frame back.</summary>
    const int PrepReadyWaitMs = 4;

    /// <summary>Stages the pixels the workers decoded so far in the builder (main thread).</summary>
    void DrainPrep()
    {
        lock (prepLock)
        {
            foreach (var (key, img) in prepImages)
            {
                builder.Stage(key, img);
                prepStaged.Add(key);
                prepDecoded++;
            }
            prepImages.Clear();
        }
    }

    /// <summary>Ends the prep (the field's models are built, or the load stopped): the workers stop (main thread). The pixels
    /// decoded so far stay staged for the rest of the load: the field's effects and animated props load textures of the
    /// same models after the build (<see cref="DropPrep"/> lets go of the ones no load took).</summary>
    public void EndPrep()
    {
        if (!prepRunning) return;
        prepRunning = false;
        // a worker still on a model finishes it and stops; it hands over no pixels after this
        lock (EngineCalls.Gate) prepDropped = true;
        lock (prepLock) Monitor.PulseAll(prepLock);
        DrainPrep();
        foreach (var s in prepOrder) lock (s) { if (s.Asset != null) prepUnused++; s.Asset = null; }
    }

    /// <summary>Lets go of the prepped pixels no texture load took (main thread, at the end of the field's load or when it
    /// stopped).</summary>
    public void DropPrep()
    {
        if (prepStaged.Count == 0) return;
        int left = builder.DropStaged(prepStaged);
        prepStaged.Clear();
        if (Ui.PerfLog.On)
            GD.Print($"MS2Godot field model prep: workers read {prepTaken} models ({prepUnused} not used) and decoded {prepDecoded} textures ({left} not used); {prepMainReads} models read on the main thread");
    }
}
