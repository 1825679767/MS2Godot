using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui;

namespace Ms2.Formats.World;

/// <summary>
/// The data that keeps one file per row instead of one table: GMS2's Xml.m2d has map/&lt;id&gt;.xml and npc/&lt;aa&gt;/&lt;bb&gt;/&lt;id&gt;.xml
/// where the KMS tables hold &lt;fieldData id&gt; / &lt;npc id&gt; rows. A file's &lt;ms2&gt; root holds the same &lt;environment&gt; children a
/// table row holds, plus the locale and feature attributes the KMS rows of these tables do not carry.
/// A data-shape adapter: the client reads its own layout (single tables), and the GMS2 client's reader and path rule are
/// not in the restored source (its exe is packed, so unread; STILL-OPEN). The id is the file name's number.
/// A reader that wants one row reads its one file (<see cref="Entries"/>); one that needs a value of every row reads the
/// files side by side (<see cref="Read"/>).
/// </summary>
public static class PerFileTable
{
    /// <summary>The KMS layout where the data has it (its file is read, the per-file folder never touched), else the per-file rows.</summary>
    public static T Choose<T>(bool kmsHas, Func<T> kms, Func<T> perFile) => kmsHas ? kms() : perFile();

    /// <summary>
    /// A table document of the files under <paramref name="folder"/> ("map/", "npc/"): one &lt;<paramref name="row"/> id&gt; per file,
    /// holding a copy of the environment the client picks (FeatureElements.SelectEnvironment, FUN_14028f8d0) with its locale and
    /// feature attributes dropped, which is the shape of the KMS row's single &lt;environment&gt;. A file without an available
    /// environment or a readable name or content has no row. Null when the pack has no such file, so a table that is absent
    /// in this data stays absent. A tree is made of every file on each
    /// call: for a reader that needs a document; the game's tables take <see cref="Read"/>.
    /// </summary>
    public static XDocument Rows(PackSet packs, string folder, string row) => Has(packs, folder) ? Parse(packs, folder, row) : null;

    /// <summary>One file of a folder: its id, its &lt;ms2&gt; root and the environment the client picks of it (not there where none is available).</summary>
    public readonly record struct FileRow(long Id, TableXml.Node File, TableXml.Node Environment);

    /// <summary>
    /// The files under <paramref name="folder"/>, read side by side with the byte reader, in the pack's order. A file whose
    /// content is not readable has no root and no environment. Not kept: the caller takes what it needs of them.
    /// </summary>
    public static FileRow[] Read(PackSet packs, string folder)
    {
        var files = Entries(packs, folder).ToArray();
        var read = new FileRow[files.Length];
        ForEach(files.Length, i =>
        {
            TableXml.Node root = default;
            try { root = TableXml.Read(packs, "Xml", files[i].Value).Root; } catch (System.Xml.XmlException) { }
            read[i] = new FileRow(files[i].Key, root, root.Exists ? FeatureElements.SelectEnvironment(packs, root) : default);
        });
        return read;
    }

    static bool Has(PackSet packs, string folder) => packs.List("Xml").Any(n => n.StartsWith(folder, StringComparison.Ordinal) && n.EndsWith(".xml", StringComparison.Ordinal));

    static XDocument Parse(PackSet packs, string folder, string row) =>
        Build(Files(packs, folder), row, f => FeatureElements.SelectEnvironment(packs, f), folder == "npc/" ? NpcEffectDummy : null);

    /// <summary>
    /// GMS2's npc file keeps its &lt;effectdummy&gt; on the &lt;ms2&gt; root next to the environments (11,325 of 11,343 files, one each,
    /// no locale or feature), where the KMS npcdata row has it inside its &lt;environment&gt; (CNpcData::LoadXml reads it from there,
    /// EffectDummyTable.MergeNpc): the root's goes into the row's environment copy, unless that copy has its own.
    /// STILL-OPEN: the GMS2 client's npc reader is not in the restored source; the placement is read from the data.
    /// </summary>
    internal static void NpcEffectDummy(XElement file, XElement environment)
    {
        if (environment.Element("effectdummy") == null && file.Element("effectdummy") is { } dummies) environment.Add(new XElement(dummies));
    }

    static IEnumerable<(string Name, XElement Root)> Files(PackSet packs, string folder)
    {
        foreach (var name in packs.List("Xml"))
        {
            if (!name.StartsWith(folder, StringComparison.Ordinal) || !name.EndsWith(".xml", StringComparison.Ordinal)) continue;
            XElement root = null;
            if (IdOf(name) != null)
                try { root = PackXml.Parse(packs.Read("Xml", name)).Root; } catch (System.Xml.XmlException) { }
            yield return (name, root);
        }
    }

    /// <summary>The entries of the data that keeps one file per row, by the number in the file's name; empty for a folder the
    /// data does not have. From the pack's list of names, once per pack set and folder.</summary>
    public static IReadOnlyDictionary<long, string> Entries(PackSet packs, string folder) =>
        entries.GetOrCreateValue(packs).GetOrAdd(folder, static (folder, packs) =>
        {
            var index = new Dictionary<long, string>();
            foreach (var name in packs.List("Xml"))
                if (name.StartsWith(folder, StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal) && IdOf(name) is long id) index[id] = name;
            return index;
        }, packs);

    static readonly PackCache<System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyDictionary<long, string>>> entries = new();

    /// <summary>Runs <paramref name="one"/> for each of <paramref name="count"/> files on a few threads (a pack is read and a file
    /// listed on any thread): the files of a folder are thousands of small ones.</summary>
    public static void ForEach(int count, Action<int> one) =>
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, Math.Max(count, 1), Math.Max(count / 64, 16)), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 8) },
            range => { for (int i = range.Item1; i < range.Item2 && i < count; i++) one(i); });

    static long? IdOf(string name)
    {
        int slash = name.LastIndexOf('/');
        return long.TryParse(name.AsSpan(slash + 1, name.Length - slash - 5), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ? id : null;
    }

    /// <summary>The rows of the files (entry name, parsed root or null), each file's environment picked by <paramref name="pick"/>;
    /// <paramref name="fromFile"/> (file, environment copy) adds what the file keeps outside its environments.</summary>
    internal static XDocument Build(IEnumerable<(string Name, XElement Root)> files, string row, Func<XElement, XElement> pick,
        Action<XElement, XElement> fromFile = null)
    {
        XElement root = null;
        foreach (var (name, file) in files)
        {
            if (IdOf(name) is not long id) continue;
            root ??= new XElement("ms2");
            if (file == null || pick(file) is not { } env) continue;
            var copy = new XElement(env);
            copy.SetAttributeValue("locale", null);
            copy.SetAttributeValue("feature", null);
            fromFile?.Invoke(file, copy);
            root.Add(new XElement(row, new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), copy));
        }
        return root == null ? null : new XDocument(root);
    }

    /// <summary>
    /// GMS2's itemmodel: itempreset/&lt;a&gt;/&lt;bb&gt;/&lt;id&gt;.xml, one file per model whose &lt;ms2&gt; root holds the children of the KMS
    /// itemmodel/&lt;id / 100000&gt;.xml &lt;ItemModel id&gt; row (slots with their assets, customize). The rows of one prefix file, or null
    /// when the pack has no preset of that prefix. Read only. The customize element is the file's own. The client reads
    /// colorPalette from it (itemdatastruct.cpp:936); 262 of the 7079 customize elements of the GMS2 presets have one (hair 10200001
    /// has colorPalette="2"), the others carry colordetail / ch0 / ch2 only. STILL-OPEN: whether the KMS rows of those others had
    /// a colorPalette the GMS2 data dropped, and where their default dye then comes from.
    /// </summary>
    public static XDocument ItemModels(PackSet packs, int prefix)
    {
        var cache = presets.GetOrCreateValue(packs);
        lock (cache)
        {
            cache.Index ??= PresetIndex(packs.List("Xml"));
            if (!cache.Index.TryGetValue(prefix, out var names)) return null;
            if (cache.Docs.TryGetValue(prefix, out var d)) return d;
            var root = new XElement("ms2");
            foreach (var (id, name) in names)
            {
                XElement file;
                try { file = PackXml.Parse(packs.Read("Xml", name)).Root; } catch (System.Xml.XmlException) { continue; }
                if (file != null) root.Add(new XElement("ItemModel", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), file.Elements()));
            }
            return cache.Docs[prefix] = new XDocument(root);
        }
    }

    /// <summary>
    /// The &lt;ItemModel id&gt; row of one GMS2 preset, the shape <see cref="ItemModels"/> gives it: the itempreset file of
    /// <paramref name="id"/> alone (one file, where the prefix document reads every preset of the prefix: 140 files for the
    /// first item tooltip's prefix). Null when the pack has no such preset or its file does not parse. Not kept: the
    /// caller keeps what it builds from the row.
    /// </summary>
    public static XElement ItemModel(PackSet packs, long id)
    {
        var cache = presets.GetOrCreateValue(packs);
        string name;
        lock (cache)
        {
            cache.Index ??= PresetIndex(packs.List("Xml"));
            if (!cache.Index.TryGetValue((int)(id / 100000), out var names)) return null;
            int i = names.BinarySearch((id, null), PresetOrder);
            if (i < 0) return null;
            name = names[i].Name;
        }
        XElement file;
        try { file = PackXml.Parse(packs.Read("Xml", name)).Root; } catch (System.Xml.XmlException) { return null; }
        return file == null ? null : new XElement("ItemModel", new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)), file.Elements());
    }

    static readonly Comparer<(long Id, string Name)> PresetOrder = Comparer<(long Id, string Name)>.Create((a, b) => a.Id.CompareTo(b.Id));

    sealed class Presets { public Dictionary<int, List<(long Id, string Name)>> Index; public readonly Dictionary<int, XDocument> Docs = new(); }
    static readonly PackCache<Presets> presets = new();

    /// <summary>prefix (id / 100000) -> the itempreset files of it, in id order.</summary>
    internal static Dictionary<int, List<(long Id, string Name)>> PresetIndex(IEnumerable<string> names)
    {
        var index = new Dictionary<int, List<(long, string)>>();
        foreach (var n in names)
        {
            if (!n.StartsWith("itempreset/", StringComparison.Ordinal) || !n.EndsWith(".xml", StringComparison.Ordinal) || IdOf(n) is not long id) continue;
            int prefix = (int)(id / 100000);
            if (!index.TryGetValue(prefix, out var l)) index[prefix] = l = new();
            l.Add((id, n));
        }
        foreach (var l in index.Values) l.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return index;
    }
}
