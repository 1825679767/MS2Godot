using System.Xml.Linq;
using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;
using Ms2.Formats.Text;

namespace Ms2Godot;

/// <summary>
/// A mount's model read ahead by a worker (another player who comes into view on it): the files <see cref="Load"/> and the
/// first played sequences would read are read, parsed and sampled there, and the load only makes the nodes and the clips.
/// </summary>
public sealed partial class Mount
{
    /// <summary>What a worker read of a riding row's model; no engine object.</summary>
    public sealed class Ahead
    {
        internal string Key;
        internal Model Model;
        internal readonly List<(string Clip, List<(double time, string text)> Keys)> TextKeys = new();
        internal string XmlEntry;
        internal Dictionary<string, List<(double, string)>> XmlKeys;
        /// <summary>The model's load warnings, for the main thread to push (<see cref="Adopt"/>).</summary>
        internal readonly List<string> Warnings = new();
        /// <summary>The texture files the model's meshes load (key, pack, entry).</summary>
        public readonly List<(string Key, string Archive, string Entry)> Textures = new();
    }

    /// <summary>Mount models workers read and the model cache took (for logs and checks).</summary>
    public static int ModelsReadOff;

    /// <summary>The action types whose sequences are read ahead: what a mount plays as it comes in, standing or moving.</summary>
    static readonly string[] FirstActions = { "IDLE", "RUN" };

    // the model cache's key of a riding row's model, by row and gender, as loads found it (main thread)
    static readonly PackCache<Dictionary<(int RideId, int Gender), string>> modelKeys = new();

    /// <summary>Whether <see cref="Load"/> of the row reads no model file (its model is kept, as far as a load named it).
    /// Main thread.</summary>
    public static bool Kept(PackSet packs, int rideId, int gender) =>
        modelKeys.GetOrCreateValue(packs).TryGetValue((rideId, gender), out var key) && NifCache.HasModel(packs, key);

    /// <summary>The action table for <see cref="ReadOff"/>, parsed once (main thread).</summary>
    public static IReadOnlyDictionary<string, string> ActionTable(PackSet packs) => Actions(packs);

    static string ModelKey(string archive, string kfmEntry, string nifEntry) => "mount:" + archive.ToLowerInvariant() + "/" + (kfmEntry ?? nifEntry);

    /// <summary>The row's model files read and parsed as <see cref="Load"/> does, with the first sequences (no engine call: a
    /// worker runs it). Throws what the load would.</summary>
    public static Ahead ReadOff(ModelBuilder mb, PackSet packs, IReadOnlyDictionary<string, string> actions, int rideId, int gender)
    {
        var (archive, kfmEntry, nifEntry) = FilesOf(packs, RideData.Load(packs, rideId), gender);
        var a = new Ahead { Key = ModelKey(archive, kfmEntry, nifEntry) };
        var kfm = kfmEntry == null ? null : KfmFile.Load(packs, archive, kfmEntry);
        var md = mb.ReadModelOff(archive, kfm == null ? nifEntry : KfmNif(kfmEntry, kfm), a.Warnings);
        NativeMeshes.Ahead(md);
        a.Model = new Model { Spec = mb.Spec, Kfm = kfm, Md = md };
        if (kfm != null)
        {
            a.XmlEntry = KfCompanionKeys.XmlEntry(kfmEntry);
            a.XmlKeys = ReadXmlKeys(packs, archive, a.XmlEntry);
            foreach (var type in FirstActions)
            {
                if (!actions.TryGetValue(type, out var seq) || string.IsNullOrEmpty(seq)) continue;
                string clip = kfmEntry + "/" + seq.ToLowerInvariant();
                if (a.Model.Sampled.ContainsKey(clip)) continue;
                if (ReadSequence(packs, mb.Spec, archive, kfmEntry, kfm, md, seq, a.XmlKeys) is not { } s) continue;
                a.Model.Sampled[clip] = ModelBuilder.SampleBones(s.Kf, md);
                if (s.Keys.Count > 0) a.TextKeys.Add((clip, s.Keys));
            }
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        ModelBuilder.TextureNames(md, names);
        var archives = Searching(mb.TextureArchives, archive);
        foreach (var n in names)
            if (ModelBuilder.FindTexture(packs, archives, n) is { Entry: not null } at && ModelBuilder.TextureKey(at.Archive, at.Entry) is var key && keys.Add(key))
                a.Textures.Add((key, at.Archive, at.Entry));
        return a;
    }

    /// <summary>Puts what a worker read into the model cache, unless a load did meanwhile (main thread).</summary>
    public static void Adopt(PackSet packs, int rideId, int gender, Ahead a)
    {
        foreach (var w in a.Warnings) GD.PushWarning(w);
        a.Warnings.Clear();
        modelKeys.GetOrCreateValue(packs)[(rideId, gender)] = a.Key;
        if (NifCache.HasModel(packs, a.Key)) return;
        NifCache.Model(packs, a.Key, NifCache.CacheClass.DependTime, null, () => a.Model);
        ModelsReadOff++;
        if (a.XmlEntry != null) XmlKeyCache.TryAdd(a.XmlEntry, a.XmlKeys);
        foreach (var (clip, keys) in a.TextKeys) KeyCache.TryAdd(clip, keys);
    }
}
