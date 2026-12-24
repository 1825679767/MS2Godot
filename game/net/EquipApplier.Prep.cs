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
        /// <summary>0 the models listed, 1 their reads started, 2 the textures' decodes started; past 2 done.</summary>
        internal int Stage;
        internal readonly List<GearModel> Models = new();
        internal readonly List<GearTexture> Textures = new();
        internal readonly HashSet<string> Listed = new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings = new();
        /// <summary>The textures whose pixels the take staged in the builder, let go (or handed back) after the dress.</summary>
        internal readonly List<GearTexture> Staged = new();
        /// <summary>The kfm files the take handed to the dress.</summary>
        internal readonly List<string> Kfms = new();
        internal bool Dropped;
        /// <summary>How many of <see cref="Models"/> the texture stage or the effects' nif listing has looked at.</summary>
        internal int FxListed;
        internal readonly long Started = Stopwatch.GetTimestamp();
        /// <summary>The main thread's time since the prep started.</summary>
        public double Ms => Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
        public bool Empty => Models.Count == 0;
    }

    /// <summary>Gear models workers read and textures workers decoded for a dress; gear models <see cref="Nif"/> read on
    /// the main thread (for logs and checks).</summary>
    public static int GearReadOff, GearDecodedOff, GearMainReads;
    /// <summary>Effect nifs of worn items read by workers and handed to the model cache (for logs and checks).</summary>
    public static int GearFxReadOff;
    /// <summary>The workers' gear model reads and texture decodes (each once, for every prep that needs it; logs and checks).</summary>
    public static int GearWorkerReads, GearWorkerDecodes;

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
    /// <see cref="AddPart"/> takes them) and starts the worker on the ones no other prep reads (main thread: the item tables
    /// are not shared). The effects the dress starts with them are listed too: the items' idle effects out of the battle
    /// stance, and with <paramref name="inBattle"/> also those in it (the player's stance is set right after its dress), and the
    /// weapons' enchant glows.
    /// </summary>
    public GearPrep Prepare(IEnumerable<EquipItem> items, int gender, Ms2.Ui.Hud.PcItemUse.WornRule rule, bool inBattle = false)
    {
        var p = new GearPrep();
        var look = new BuiltLook { Gender = gender, Rule = rule };
        items = WithHeld(look, items, null);
        look.Shown = Drawn(items, look);
        (look.FoldCap, look.HairCap) = FoldCapOf(items, null, look);
        look.Worn = items as List<EquipItem> ?? items.ToList();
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
        if (p.Empty) p.Stage = 3;
        else Advance(p, false);
        return p;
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
        HashSet<string> names = null, keys = null;
        foreach (var m in batch)
        {
            if (m.Dropped) continue;
            try
            {
                if (m.FxXml != null) { m.FxParts = Effects.Get(m.FxXml); m.Read = true; continue; }
                if (m.FxEntry != null)
                {
                    m.Fx = Ui.EffectNif.ReadOff(mb, packs, m.FxEntry);
                    m.Textures = m.Fx.Textures;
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
            catch (Exception ex) { m.Error = ex.Message; m.Data = null; m.Kfm = null; m.Fx = null; m.Read = true; }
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
            try { img = mb.DecodeOffThread(t.Archive, t.Entry); }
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
            else if (m.Read && m.Error == null && m.Key != null && m.FxXml == null)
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
