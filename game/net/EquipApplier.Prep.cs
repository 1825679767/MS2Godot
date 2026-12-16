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
    public sealed class GearPrep
    {
        internal sealed class Model
        {
            public string Key, Archive, Entry, KfmEntry, Error;
            public KfmFile Kfm;
            public ModelData Data;
        }

        /// <summary>0 the models read, 1 the pixels, 2 done; the stage's work runs in Work.</summary>
        internal int Stage;
        internal Task Work;
        internal readonly List<Model> Models = new();
        internal readonly HashSet<string> Listed = new(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Warnings = new();
        internal List<(string Key, string Archive, string Entry)> Textures, ToDecode;
        internal List<(string Key, Image Img)> Images;
        /// <summary>The texture keys the take staged in the builder, let go once the dress has taken them.</summary>
        internal readonly List<string> Staged = new();
        internal volatile bool Dropped;
        internal readonly long Started = Stopwatch.GetTimestamp();
        /// <summary>The main thread's time since the prep started.</summary>
        public double Ms => Stopwatch.GetElapsedTime(Started).TotalMilliseconds;
        public bool Empty => Models.Count == 0;
    }

    /// <summary>Gear models workers read and textures workers decoded for a dress; gear models <see cref="Nif"/> read on
    /// the main thread (for logs and checks).</summary>
    public static int GearReadOff, GearDecodedOff, GearMainReads;

    /// <summary>The kfm files a taken prep read, for the dress's <see cref="AttachKfm"/> (let go by <see cref="Release"/>).</summary>
    readonly Dictionary<string, KfmFile> preppedKfms = new(StringComparer.OrdinalIgnoreCase);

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
    /// <see cref="AddPart"/> takes them) and starts the worker on them (main thread: the item tables are not shared).
    /// </summary>
    public GearPrep Prepare(IEnumerable<EquipItem> items, int gender, Ms2.Ui.Hud.PcItemUse.WornRule rule)
    {
        var p = new GearPrep();
        var look = new BuiltLook { Gender = gender, Rule = rule };
        items = WithHeld(look, items, null);
        look.Shown = Drawn(items, look);
        (look.FoldCap, look.HairCap) = FoldCapOf(items, null, look);
        foreach (var item in look.Shown)
        {
            if (item.Slot == EquipSlot.SK || item.Slot == EquipSlot.FD) continue;
            var im = FindItem(item.Id);
            if (im == null) continue;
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
        if (p.Empty) p.Stage = 2;
        else Advance(p, false);
        return p;
    }

    void ListNif(GearPrep p, string name)
    {
        var (archive, entry, key) = NifKey(name);
        if (nifs.ContainsKey(key) || !p.Listed.Add(key) || !packs.Exists(archive, entry)) return;
        // as Nif: a model pack other than the item one is searched for its textures too
        if (Array.IndexOf(mb.TextureArchives, archive) < 0) mb.TextureArchives = [.. mb.TextureArchives, archive];
        p.Models.Add(new GearPrep.Model { Key = key, Archive = archive, Entry = entry });
    }

    void ListKfm(GearPrep p, string name)
    {
        string kfmName = name.Replace("urn:gamebryo-animation:", "").Replace("urn:", "");
        string kfmEntry = packs.FindByFileName(ItemArchive, kfmName.ToLowerInvariant() + ".kfm");
        if (kfmEntry == null || !p.Listed.Add(kfmEntry)) return;
        p.Models.Add(new GearPrep.Model { Archive = ItemArchive, KfmEntry = kfmEntry });
    }

    /// <summary>Moves a prep's workers on: false while a stage runs (<paramref name="wait"/> waits for it).</summary>
    public bool Advance(GearPrep p, bool wait)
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
                // a worker's own failure (the reads and decodes catch theirs) is kept as a warning; the stage's work is left
                // to the dress's own reads
                if (p.Work.IsFaulted) p.Warnings.Add($"gear prep: {p.Work.Exception?.InnerException?.Message}");
                p.Work = null;
            }
            switch (p.Stage)
            {
                case 0:
                    p.Stage = 1;
                    p.Work = Task.Run(() => ReadGear(p));
                    break;
                case 1:
                    p.Stage = 2;
                    if (p.Textures == null) continue;
                    List<(string, string, string)> decode = null;
                    foreach (var t in p.Textures)
                        if (!NifCache.HasTexture(packs, t.Key)) (decode ??= new()).Add(t);
                    if (decode == null) continue;
                    p.ToDecode = decode;
                    p.Work = Task.Run(() => DecodeGear(p));
                    break;
                default:
                    return true;
            }
        }
    }

    /// <summary>The worker's models: each kfm read for its nif, each nif read and parsed as <see cref="Nif"/> reads it, and
    /// the texture files their meshes name looked up (no engine call).</summary>
    void ReadGear(GearPrep p)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>();
        var textures = new List<(string, string, string)>();
        foreach (var m in p.Models)
        {
            if (p.Dropped) return;
            try
            {
                if (m.KfmEntry != null)
                {
                    var kfm = KfmFile.Load(packs, ItemArchive, m.KfmEntry);
                    m.Entry = m.KfmEntry[..(m.KfmEntry.LastIndexOf('/') + 1)] + System.IO.Path.GetFileName(kfm.Nif.Replace('\\', '/')).ToLowerInvariant();
                    m.Key = m.Entry;
                    m.Kfm = kfm;
                    if (!packs.Exists(ItemArchive, m.Entry)) continue;
                }
                m.Data = mb.ReadModelOff(m.Archive, m.Entry, p.Warnings);
                names.Clear();
                ModelBuilder.TextureNames(m.Data, names);
                foreach (var n in names)
                    if (mb.FindQuiet(n) is { Entry: not null } at && keys.Add(ModelBuilder.TextureKey(at.Archive, at.Entry)))
                        textures.Add((ModelBuilder.TextureKey(at.Archive, at.Entry), at.Archive, at.Entry));
            }
            catch (Exception ex) { m.Error = ex.Message; m.Data = null; m.Kfm = null; }
        }
        p.Textures = textures;
    }

    /// <summary>The worker's pixels (<see cref="ModelBuilder.DecodeOffThread"/>), let go when the prep was dropped meanwhile.
    /// A texture that fails to read or decode is left to the dress (which warns); the pixels decoded before a failure are
    /// kept, and pixels never handed to the prep are let go.</summary>
    void DecodeGear(GearPrep p)
    {
        var images = new List<(string, Image)>();
        bool handed = false;
        try
        {
            foreach (var (key, archive, entry) in p.ToDecode)
            {
                if (p.Dropped) break;
                try { if (mb.DecodeOffThread(archive, entry) is { } img) images.Add((key, img)); }
                catch (Exception ex) { p.Warnings.Add($"gear prep: {archive}/{entry}: {ex.Message}"); }
            }
            lock (EngineCalls.Gate)
            {
                if (p.Dropped || EngineCalls.Closed) return;
                p.Images = images;
                handed = true;
            }
        }
        finally
        {
            if (!handed && images.Count > 0)
                lock (EngineCalls.Gate)
                    if (!EngineCalls.Closed) foreach (var (_, img) in images) img.Dispose();
        }
    }

    /// <summary>Takes a prep before its dress (main thread; waits for a worker still on it): its models become
    /// <see cref="Nif"/>'s, its pixels wait in the builder for the dress's textures.</summary>
    public void Take(GearPrep p)
    {
        Advance(p, true);
        foreach (var w in p.Warnings) GD.PushWarning(w);
        p.Warnings.Clear();
        foreach (var m in p.Models)
        {
            // a model the worker failed on, or a kfm it could not read, is left to the dress's own read (which warns)
            if (m.Error != null || m.Key == null) continue;
            if (m.Kfm != null) preppedKfms[m.KfmEntry] = m.Kfm;
            if (nifs.ContainsKey(m.Key)) continue;
            nifs[m.Key] = m.Data == null ? null : mb.Adopt(m.Archive, m.Entry, m.Data);
            if (m.Data != null) GearReadOff++;
        }
        if (p.Images != null)
        {
            foreach (var (key, img) in p.Images) { mb.Stage(key, img); p.Staged.Add(key); }
            GearDecodedOff += p.Images.Count;
            p.Images = null;
        }
    }

    /// <summary>After the dress: the staged pixels no texture took and the kfm files no part read are let go.</summary>
    public void Release(GearPrep p)
    {
        if (p.Staged.Count > 0) { mb.DropStaged(p.Staged); p.Staged.Clear(); }
        foreach (var m in p.Models) if (m.KfmEntry != null) preppedKfms.Remove(m.KfmEntry);
    }

    /// <summary>A prep no dress takes (the layer left): its worker stops and its pixels are let go.</summary>
    public static void Drop(GearPrep p)
    {
        lock (EngineCalls.Gate) p.Dropped = true;
        if (p.Images == null) return;
        foreach (var (_, img) in p.Images) img.Dispose();
        p.Images = null;
    }
}
