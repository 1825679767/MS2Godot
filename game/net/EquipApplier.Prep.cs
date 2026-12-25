using System.Diagnostics;
using System.Threading.Tasks;
using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Net.Packets;

namespace Ms2Godot.Net;

/// <summary>
/// The gear prep of a player about to be dressed (another player's FieldAddUser): the models <see cref="Apply"/> would read
/// for the first time are read and parsed on a worker, and the textures the texture cache lacks decoded there, so that the
/// dress itself only builds nodes. The client reads its nif streams on CNiStreamLoadThread (nifeffectparam.cpp:1392-1500,
/// "Background nif reader": Enqueue @0x141550f90 reads a path on the worker, Get @0x141551140 takes the finished stream or
/// loads it inline). A model the prep failed to read is left to <see cref="Nif"/>, which reads and warns as before.
/// </summary>
public sealed partial class EquipApplier
{
    /// <summary>A read or decode the preps not yet taken share (main thread, but for the worker's fields).</summary>
    internal abstract class GearShared
    {
        /// <summary>The worker's batch that reads it.</summary>
        public Task Work;
        /// <summary>Every prep that listed it let go of it before a take: its worker skips it.</summary>
        public volatile bool Dropped;
        /// <summary>Preps that list it and have not taken or dropped it.</summary>
        public int Refs;
        /// <summary>A take handed it over (its warnings pushed, its model or pixels given to the dress).</summary>
        public bool Taken;
    }

    /// <summary>A gear model a worker reads for the preps that list it: one read however many entering players wear it.</summary>
    internal sealed class GearModel : GearShared
    {
        public string Key, Archive, Entry, KfmEntry, Error;
        public KfmFile Kfm;
        public ModelData Data;
        /// <summary>The model's load warnings, pushed by the first take.</summary>
        public List<string> Warnings;
        /// <summary>The texture files its meshes name (key, pack, entry), found by the worker.</summary>
        public List<(string Key, string Archive, string Entry)> Textures;
        /// <summary>An effect file the worn items play (its xml path): the worker reads its parts' list; the nifs the list names
        /// come as <see cref="FxEntry"/> models of the next batch.</summary>
        public string FxXml;
        public List<Ms2.Formats.World.EffectPart> FxParts;
        /// <summary>An effect nif of the effect archive, read ahead of its first build (<see cref="Ui.EffectNif.ReadOff"/>).</summary>
        public string FxEntry;
        public Ui.EffectNif.Ahead Fx;
        /// <summary>The riding row a player comes in on, for a rider of <see cref="MountGender"/>: its model and first sequences
        /// (<see cref="Mount.ReadOff"/>); 0 for a model that is none.</summary>
        public int RideId, MountGender;
        public Mount.Ahead Mount;
        public IReadOnlyDictionary<string, string> MountActions;
        /// <summary>The read ran to its end (a model the read never reached, its batch failing, is left to the dress).</summary>
        public volatile bool Read;
    }

    /// <summary>A texture's pixels a worker decodes for the preps that need it: one decode however many players draw it.</summary>
    internal sealed class GearTexture : GearShared
    {
        public string Key, Archive, Entry, Warning;
        /// <summary>The pixels, set under <see cref="EngineCalls.Gate"/> unless the texture was dropped meanwhile.</summary>
        public Image Img;
    }

    public sealed class GearPrep
    {
        /// <summary>-1 the item tables' reads started, 0 the models listed, 1 their reads started, 2 the textures' decodes
        /// started; past 2 done.</summary>
        internal int Stage = -1;
        /// <summary>The player's worn items and how they are worn, for the listing that follows the tables.</summary>
        internal List<EquipItem> Items;
        internal int Gender, RideId;
        internal Ms2.Ui.Hud.PcItemUse.WornRule Rule;
        internal bool InBattle;
        /// <summary>The item table files this prep waits for (<see cref="ListTables"/>).</summary>
        internal readonly List<Task> Tables = new();
        internal readonly List<GearModel> Models = new();
        internal readonly List<GearTexture> Textures = new();
        internal readonly HashSet<string> Listed = new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings = new();
        /// <summary>The textures whose pixels the take staged in the builder, let go (or handed back) after the dress.</summary>
        internal readonly List<GearTexture> Staged = new();
        /// <summary>The kfm files the take handed to the dress.</summary>
        internal readonly List<string> Kfms = new();
        internal bool Dropped;
        /// <summary>Its player was counted as held past its time.</summary>
        public bool Late;
        /// <summary>How many of <see cref="Models"/> the texture stage or the effects' nif listing has looked at.</summary>
        internal int FxListed;
        internal readonly long Started = Stopwatch.GetTimestamp();
        /// <summary>The main thread's time since the prep started.</summary>
        public double Ms => Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
        public bool Empty => Stage >= 0 && Models.Count == 0;
    }

    /// <summary>Gear models workers read and textures workers decoded for a dress; gear models <see cref="Nif"/> read on
    /// the main thread (for logs and checks).</summary>
    public static int GearReadOff, GearDecodedOff, GearMainReads;
    /// <summary>Effect nifs of worn items read by workers and handed to the model cache (for logs and checks).</summary>
    public static int GearFxReadOff;
    /// <summary>The workers' gear model reads and texture decodes (each once, for every prep that needs it; logs and checks).</summary>
    public static int GearWorkerReads, GearWorkerDecodes;

#if MS2_TESTHOOKS
    /// <summary>Checks only: called by a worker before it reads its models (a slow disk).</summary>
    internal static Action ReadHook;
#endif

    /// <summary>The kfm files a taken prep read, for the dress's <see cref="AttachKfm"/> (let go by <see cref="Release"/>).</summary>
    readonly Dictionary<string, KfmFile> preppedKfms = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The gear models and textures the preps not yet taken share, by key (main thread): a second player wearing
    /// the same gear waits for the first one's read instead of reading it again.</summary>
    readonly Dictionary<string, GearModel> gearModels = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, GearTexture> gearTextures = new(StringComparer.Ordinal);

    /// <summary>An asset path's pack, entry and <see cref="nifs"/> key (<see cref="Nif"/>'s lookup).</summary>
    static (string Archive, string Entry, string Key) NifKey(string xmlPath)
    {
        const string root = "Data/Resource/Model/";
        string archive = ItemArchive, entry = xmlPath.Replace('\\', '/');
        if (entry.StartsWith(root, StringComparison.OrdinalIgnoreCase) && entry.IndexOf('/', root.Length) is int slash and > 0)
        {
            archive = "Resource/Model/" + entry[root.Length..slash];
            entry = entry[(slash + 1)..];
        }
        entry = entry.ToLowerInvariant();
        return (archive, entry, archive == ItemArchive ? entry : archive + "/" + entry);
    }

    /// <summary>
    /// Lists the models <see cref="Apply"/> would read first for <paramref name="items"/> on a <paramref name="gender"/> body
    /// under <paramref name="rule"/> (the drawn items, their gender's assets, the first model's cap variant, the pony kfms, as
    /// <see cref="AddPart"/> takes them) and starts the worker on the ones no other prep reads (main thread). The item table
    /// files the items need and nobody read yet are read by the workers first. The effects the dress starts with them are listed too: the items' idle effects out of the battle
    /// stance, and with <paramref name="inBattle"/> also those in it (the player's stance is set right after its dress), and the
    /// weapons' enchant glows, and the model of the mount <paramref name="rideId"/> the player rides.
    /// </summary>
    public GearPrep Prepare(IEnumerable<EquipItem> items, int gender, Ms2.Ui.Hud.PcItemUse.WornRule rule, bool inBattle = false,
        int rideId = 0)
    {
        var p = new GearPrep { RideId = rideId, Items = items as List<EquipItem> ?? items.ToList(), Gender = gender, Rule = rule, InBattle = inBattle };
        Advance(p, false);
        return p;
    }

    /// <summary>Starts the reads of the item table files <see cref="FindItem"/> of the prep's items would read (the items' rows
    /// and models; a row that names another item's model needs that one's file, found once the row is read). False when the
    /// tables have them all.</summary>
    bool ListTables(GearPrep p)
    {
        p.Tables.Clear();
        // the lists of the archives ListGear looks in: the first lookup in one reads its list (6 MB for the effects'); a player
        // who wears nothing looks in none and waits for nothing
        if (p.Items.Exists(i => i.Slot != EquipSlot.SK))
            Done(TableKind.Archives, 0, () => packs.Exists(ItemArchive, "") | packs.Exists(Ui.EffectNif.EffectArchive, ""));
        foreach (var item in p.Items)
        {
            if (item.Slot == EquipSlot.SK) continue;
            int id = item.Id, prefix = id / 100000, model = id;
            bool file = packs.Exists("Xml", $"itemdata/{prefix}.xml");
            if (!file || presets.ContainsKey(prefix) || Done(TableKind.Items, prefix, () => ReadItems(packs, prefix)))
            {
                var byItem = RowsOf(prefix);
                if (!file && !shared.RowsRead.Contains(id) && Done(TableKind.Item, id, () => ReadItem(packs, shared, id))) OwnRow(id, byItem);
                if (byItem.TryGetValue(id, out int preset)) model = preset;
            }
            int models = model / 100000;
            if (!docs.ContainsKey(models) && Done(TableKind.Models, models, () => ReadModels(packs, models))) ModelsOf(models);
        }
        // the item's own data, which the wear rule and the name tag's enchant symbol ask for
        if (p.Rule != null && LiveSession.ItemTable() is { } data)
            foreach (var item in p.Items)
            {
                int id = item.Id, key = packs.Exists("Xml", $"itemdata/{id / 100000}.xml") ? id / 100000 : id;
                if (data.HasLoaded(id)) shared.Reads.Remove((TableKind.Data, key));
                else Done(TableKind.Data, key, () => data.Get(id));   // one that failed stays: the lookup says why
            }
        return p.Tables.Count > 0;

        // whether the file's read ended; started, or waited for with the prep that started it
        bool Done<T>(TableKind kind, int id, Func<T> read)
        {
            if (!shared.Reads.TryGetValue((kind, id), out var t)) { shared.Reads[(kind, id)] = t = Task.Run(read); TableReadsOff++; }
            if (t.IsCompleted) return true;
            if (!p.Tables.Contains(t)) p.Tables.Add(t);
            return false;
        }
    }

    /// <summary>Lists the prep's models and effects (the tables have its items' rows).</summary>
    void ListGear(GearPrep p)
    {
        IEnumerable<EquipItem> items = p.Items;
        if (p.Rule != null && LiveSession.ItemTable() is { } data)
            foreach (var item in p.Items)
                if (!data.HasLoaded(item.Id) && !shared.Reads.ContainsKey((TableKind.Data, item.Id)) && !shared.Reads.ContainsKey((TableKind.Data, item.Id / 100000)))
                    ItemDataMainReads++;   // one read without a result stays in the reads: an id without data
        int gender = p.Gender;
        bool inBattle = p.InBattle;
        var look = new BuiltLook { Gender = gender, Rule = p.Rule };
        items = WithHeld(look, items, null);
        look.Shown = Drawn(items, look);
        (look.FoldCap, look.HairCap) = FoldCapOf(items, null, look);
        look.Worn = items as List<EquipItem> ?? items.ToList();   // perf-ok: once per player who comes into view, only when it is no list yet
        if (p.RideId != 0) ListMount(p);
        bool glows = EnchantGlow && EnchantEffectShown();
        foreach (var item in look.Shown)
        {
            if (item.Slot == EquipSlot.SK || item.Slot == EquipSlot.FD) continue;
            var im = FindItem(item.Id);
            if (im == null) continue;
            if (IdleNamesOf(item.Id, out var idle))
            {
                ListEffect(p, idle.Slot0(false)); ListEffect(p, idle.Character(false));
                if (inBattle) { ListEffect(p, idle.Slot0(true)); ListEffect(p, idle.Character(true)); }
            }
            if (glows) ListEffect(p, EnchantNif(look, item));
            bool first = true;
            foreach (var slot in im.Element("slots")?.Elements("slot") ?? Enumerable.Empty<XElement>())
            {
                XElement asset = null;
                foreach (var a in slot.Elements("asset")) if (ForGender(a, gender)) { asset = a; break; }
                if (asset == null) continue;
                string name = (string)asset.Attribute("name") ?? "";
                if (first) { first = false; name = VariantName(look, item, name); }
                bool attached = !string.IsNullOrEmpty((string)asset.Attribute("targetnode")) || (string)asset.Attribute("replace") == "1";
                if (name.TrimEnd().EndsWith(".nif", StringComparison.Ordinal)) ListNif(p, name);
                else if (attached) ListKfm(p, name);
                foreach (var a in slot.Elements("asset"))
                    if (a != asset && (string)a.Attribute("pony") == "1" && ForGender(a, gender)) ListKfm(p, (string)a.Attribute("name") ?? "");
            }
        }
    }

    void ListNif(GearPrep p, string name)
    {
        var (archive, entry, key) = NifKey(name);
        if (nifs.ContainsKey(key) || !p.Listed.Add(key)) return;
        if (gearModels.TryGetValue(key, out var shared)) { Ref(p, shared); return; }
        if (!packs.Exists(archive, entry)) return;
        // as Nif: a model pack other than the item one is searched for its textures too
        if (Array.IndexOf(mb.TextureArchives, archive) < 0) mb.TextureArchives = [.. mb.TextureArchives, archive];
        Ref(p, gearModels[key] = new GearModel { Key = key, Archive = archive, Entry = entry });
    }

    void ListKfm(GearPrep p, string name)
    {
        string kfmName = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "");
        string kfmEntry = packs.FindByFileName(ItemArchive, kfmName.ToLowerInvariant() + ".kfm");
        if (kfmEntry == null || !p.Listed.Add(kfmEntry)) return;
        string key = "kfm:" + kfmEntry;
        if (!gearModels.TryGetValue(key, out var m)) gearModels[key] = m = new GearModel { Archive = ItemArchive, KfmEntry = kfmEntry };
        Ref(p, m);
    }

    void ListMount(GearPrep p)
    {
        if (mb.Keeps || Mount.Kept(packs, p.RideId, p.Gender)) return;
        string key = $"mount:{p.RideId}:{p.Gender}";
        if (!p.Listed.Add(key)) return;
        if (!gearModels.TryGetValue(key, out var m))
            gearModels[key] = m = new GearModel { Key = key, RideId = p.RideId, MountGender = p.Gender, MountActions = Mount.ActionTable(packs) };
        Ref(p, m);
    }

    /// <summary>An effect file: its parts' list, read by the worker when this data set has not read it yet.</summary>
    void ListEffect(GearPrep p, string xml)
    {
        if (string.IsNullOrEmpty(xml)) return;
        string key = "fxml:" + xml;
        if (!p.Listed.Add(key)) return;
        Ui.EffectNif.SearchEffects(mb);
        if (!gearModels.TryGetValue(key, out var m)) gearModels[key] = m = new GearModel { Key = key, FxXml = xml };
        Ref(p, m);
    }

    /// <summary>The nifs of the prep's effect files whose lists are read, those the model cache lacks: a second batch of its
    /// first stage. False when none is new.</summary>
    bool ListEffectNifs(GearPrep p)
    {
        int had = p.Models.Count;
        for (; p.FxListed < had; p.FxListed++)
        {
            if (p.Models[p.FxListed].FxParts is not { } parts) continue;
            foreach (var part in parts)
            {
                if (part.Type != "nif" || string.IsNullOrEmpty(part.FilePath)) continue;
                if (Ms2.Formats.World.EffectLod.PartSkipped(part.LodSkipLevel, Ms2.Formats.World.EffectLod.Step)) continue;
                string entry = Ui.EffectNif.EntryOf(part.FilePath), key = "fx:" + entry;
                if (!p.Listed.Add(key) || Ui.EffectNif.Kept(packs, entry) || !packs.Exists(Ui.EffectNif.EffectArchive, entry)) continue;
                if (!gearModels.TryGetValue(key, out var m)) gearModels[key] = m = new GearModel { Key = key, FxEntry = entry };
                Ref(p, m);
            }
        }
        return p.Models.Count > had;
    }

    static void Ref(GearPrep p, GearModel m) { m.Refs++; p.Models.Add(m); }

    /// <summary>Moves a prep's workers on: false while a read or decode it needs runs (<paramref name="wait"/> waits for
    /// them; another prep's worker may be the one reading them).</summary>
    public bool Advance(GearPrep p, bool wait)
    {
        for (;;)
        {
            switch (p.Stage)
            {
                case -1:
                    foreach (var t in p.Tables)
                    {
                        if (t.IsCompleted) continue;
                        if (!wait) return false;
                        try { t.Wait(); } catch (AggregateException) { }   // read again by the lookup, which throws
                    }
                    if (ListTables(p)) continue;
                    ListGear(p);
                    p.Stage = p.Models.Count == 0 ? 3 : 0;
                    continue;
                case 0:
                    // the models no worker reads yet are this prep's batch
                    p.Stage = 1;
                    List<GearModel> batch = null;
                    foreach (var m in p.Models) if (m.Work == null) (batch ??= new()).Add(m);
                    if (batch == null) continue;
                    var read = Task.Run(() => ReadGear(batch));
                    foreach (var m in batch) m.Work = read;
                    continue;
                case 1:
                    if (!Done(p.Models, wait, p)) return false;
                    if (ListEffectNifs(p)) { p.Stage = 0; continue; }
                    p.Stage = 2;
                    // the textures no cache holds and no worker decodes yet are this prep's batch; the others are waited for
                    List<GearTexture> decode = null;
                    foreach (var m in p.Models)
                    {
                        if (m.Textures == null) continue;
                        foreach (var t in m.Textures)
                        {
                            if (!p.Listed.Add(t.Key) || NifCache.HasTexture(packs, t.Key)) continue;
                            if (!gearTextures.TryGetValue(t.Key, out var gt))
                            {
                                gearTextures[t.Key] = gt = new GearTexture { Key = t.Key, Archive = t.Archive, Entry = t.Entry };
                                (decode ??= new()).Add(gt);
                            }
                            gt.Refs++;
                            p.Textures.Add(gt);
                        }
                    }
                    if (decode != null)
                    {
                        var work = Task.Run(() => DecodeGear(decode));
                        foreach (var t in decode) t.Work = work;
                    }
                    continue;
                case 2:
                    if (!Done(p.Textures, wait, p)) return false;
                    p.Stage = 3;
                    continue;
                default:
                    return true;
            }
        }
    }

    /// <summary>Whether the batches reading <paramref name="items"/> are done; <paramref name="wait"/> waits for them. A
    /// batch's own failure (the reads and decodes catch theirs) is kept as a warning; its items are left to the dress.</summary>
    static bool Done(IReadOnlyList<GearShared> items, bool wait, GearPrep p)
    {
        foreach (var item in items)
        {
            if (item.Work == null || item.Work.IsCompleted) continue;
            if (!wait) return false;
            try { item.Work.Wait(); } catch (AggregateException) { }
        }
        Task faulted = null;
        foreach (var item in items) if (item.Work is { IsFaulted: true } && item.Work != faulted)
            p.Warnings.Add($"gear prep: {(faulted = item.Work).Exception?.InnerException?.Message}");
        return true;
    }

    /// <summary>The worker's models: each kfm read for its nif, each nif read and parsed as <see cref="Nif"/> reads it, and
    /// the texture files their meshes name looked up (no engine call). A model every prep let go meanwhile is skipped.</summary>
    void ReadGear(List<GearModel> batch)
    {
#if MS2_TESTHOOKS
        ReadHook?.Invoke();
#endif
        HashSet<string> names = null, keys = null;
        foreach (var m in batch)
        {
            if (m.Dropped) continue;
            try
            {
                if (m.FxXml != null)
                {
                    m.FxParts = Effects.Get(m.FxXml);
                    m.Read = true;
                    continue;
                }
                if (m.FxEntry != null)
                {
                    m.Fx = Ui.EffectNif.ReadOff(mb, packs, m.FxEntry);
                    m.Textures = m.Fx.Textures;
                    m.Read = true;
                    continue;
                }
                if (m.RideId != 0)
                {
                    m.Mount = Mount.ReadOff(mb, packs, m.MountActions, m.RideId, m.MountGender);
                    m.Textures = m.Mount.Textures;
                    m.Read = true;
                    continue;
                }
                if (m.KfmEntry != null)
                {
                    var kfm = KfmFile.Load(packs, ItemArchive, m.KfmEntry);
                    m.Entry = m.KfmEntry[..(m.KfmEntry.LastIndexOf('/') + 1)] + System.IO.Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant();
                    m.Key = m.Entry;
                    m.Kfm = kfm;
                    if (!packs.Exists(ItemArchive, m.Entry)) { m.Read = true; continue; }
                }
                var warnings = new List<string>();
                m.Data = mb.ReadModelOff(m.Archive, m.Entry, warnings);
                if (warnings.Count > 0) m.Warnings = warnings;
                NativeMeshes.Ahead(m.Data);
                System.Threading.Interlocked.Increment(ref GearWorkerReads);
                (names ??= new(StringComparer.OrdinalIgnoreCase)).Clear();
                (keys ??= new(StringComparer.Ordinal)).Clear();
                ModelBuilder.TextureNames(m.Data, names);
                var textures = new List<(string, string, string)>(names.Count);
                foreach (var n in names)
                    if (mb.FindQuiet(n) is { Entry: not null } at && ModelBuilder.TextureKey(at.Archive, at.Entry) is var key && keys.Add(key))
                        textures.Add((key, at.Archive, at.Entry));
                m.Textures = textures;
                m.Read = true;
            }
            catch (Exception ex) { m.Error = ex.Message; m.Data = null; m.Kfm = null; m.Fx = null; m.Mount = null; m.Read = true; }
        }
    }

    /// <summary>The worker's pixels (<see cref="ModelBuilder.DecodeOffThread"/>), each set on its texture under the gate; a
    /// texture every prep let go meanwhile is skipped, or its pixels let go. A texture that fails to read or decode is left
    /// to the dress (which warns).</summary>
    void DecodeGear(List<GearTexture> batch)
    {
        foreach (var t in batch)
        {
            if (t.Dropped) continue;
            Image img = null;
            try { img = mb.DecodeOffThread(t.Archive, t.Entry, true); }
            catch (Exception ex) { t.Warning = $"gear prep: {t.Archive}/{t.Entry}: {ex.Message}"; }
            if (img == null) continue;
            System.Threading.Interlocked.Increment(ref GearWorkerDecodes);
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return;
                if (t.Dropped) img.Dispose();
                else t.Img = img;
            }
        }
    }

    /// <summary>Takes a prep before its dress (main thread; waits for a worker still on it): its models become
    /// <see cref="Nif"/>'s, its pixels wait in the builder for the dress's textures. A model or texture an earlier take of
    /// another player already handed over is in the builder's caches then.</summary>
    public void Take(GearPrep p)
    {
        Advance(p, true);
        foreach (var w in p.Warnings) GD.PushWarning(w);
        p.Warnings.Clear();
        foreach (var m in p.Models)
        {
            if (!m.Taken)
            {
                m.Taken = true;
                if (m.Warnings != null) foreach (var w in m.Warnings) GD.PushWarning(w);
            }
            // a model the worker failed on or never reached, or a kfm it could not read, is left to the dress's own read
            // (which warns)
            if (m.Fx != null) { if (!Ui.EffectNif.Kept(packs, m.FxEntry)) { Ui.EffectNif.Adopt(packs, m.FxEntry, m.Fx); GearFxReadOff++; } }
            else if (m.Mount != null) { if (!Mount.Kept(packs, m.RideId, m.MountGender)) Mount.Adopt(packs, m.RideId, m.MountGender, m.Mount); }
            else if (m.Read && m.Error == null && m.Key != null && m.FxXml == null && m.RideId == 0)
            {
                if (m.Kfm != null) { preppedKfms[m.KfmEntry] = m.Kfm; p.Kfms.Add(m.KfmEntry); }
                if (!nifs.ContainsKey(m.Key))
                {
                    nifs[m.Key] = m.Data == null ? null : mb.Adopt(m.Archive, m.Entry, m.Data);
                    if (m.Data != null) GearReadOff++;
                }
            }
            Unref(m);
        }
        p.Models.Clear();
        foreach (var t in p.Textures)
        {
            if (!t.Taken)
            {
                t.Taken = true;
                if (t.Warning != null) { GD.PushWarning(t.Warning); t.Warning = null; }
                if (t.Img != null) { mb.Stage(t.Key, t.Img); t.Img = null; p.Staged.Add(t); GearDecodedOff++; }
            }
            Unref(t);
        }
        p.Textures.Clear();
    }

    /// <summary>After the dress: the staged pixels no texture took and the kfm files no part read are let go. Pixels this
    /// dress did not take (it threw, or no longer wears the item) go back to their texture while another prep still needs
    /// it and the texture cache does not hold it, so that prep's take stages them instead of its dress decoding them on the
    /// main thread.</summary>
    public void Release(GearPrep p)
    {
        foreach (var t in p.Staged)
        {
            var img = mb.Unstage(t.Key);
            if (img == null) continue;   // the dress took them
            if (t.Refs > 0 && !NifCache.HasTexture(packs, t.Key))
            {
                t.Img = img; t.Taken = false;
                GearDecodedOff--;   // the next take counts them
            }
            else img.Dispose();
        }
        p.Staged.Clear();
        foreach (var k in p.Kfms) preppedKfms.Remove(k);
        p.Kfms.Clear();
    }

    /// <summary>A prep no dress takes (its player left, or the layer): the models and textures no other prep needs stop
    /// and their pixels are let go.</summary>
    public void Drop(GearPrep p)
    {
        if (p.Dropped) return;
        p.Dropped = true;
        foreach (var m in p.Models) Unref(m);
        p.Models.Clear();
        foreach (var t in p.Textures) Unref(t);
        p.Textures.Clear();
    }

    /// <summary>A prep is done with a model: the last one lets it go (its worker skips it when not yet read).</summary>
    void Unref(GearModel m)
    {
        if (--m.Refs > 0) return;
        string key = m.KfmEntry != null ? "kfm:" + m.KfmEntry : m.Key;
        if (gearModels.TryGetValue(key, out var cur) && cur == m) gearModels.Remove(key);
        if (!m.Taken) m.Dropped = true;
    }

    /// <summary>A prep is done with a texture: the last one lets it go, and its pixels no take handed to the builder.</summary>
    void Unref(GearTexture t)
    {
        if (--t.Refs > 0) return;
        if (gearTextures.TryGetValue(t.Key, out var cur) && cur == t) gearTextures.Remove(t.Key);
        // a taken texture's pixels are the builder's, and its worker is done
        if (t.Taken) return;
        lock (EngineCalls.Gate)
        {
            t.Dropped = true;
            if (t.Img != null && !EngineCalls.Closed) t.Img.Dispose();
            t.Img = null;
        }
    }
}
