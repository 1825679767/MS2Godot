using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Formats.World;

namespace Ms2.Ui.Items;

/// <summary>
/// The item and item model rows of a pack set, which the item tables, the worn models and the character create page read:
/// KMS keeps them in itemdata/&lt;id / 100000&gt;.xml (&lt;item id&gt;) and itemmodel/&lt;id / 100000&gt;.xml (&lt;ItemModel id&gt;,
/// CItemDataTable::LoadModelFile, itemdatatable.cpp:1569); GMS2 keeps one file per item (item/&lt;a&gt;/&lt;bb&gt;/&lt;id&gt;.xml) and per
/// model (itempreset/&lt;a&gt;/&lt;bb&gt;/&lt;id&gt;.xml, whose &lt;ms2&gt; root holds the children of an &lt;ItemModel&gt; row). A file is
/// listed at the first question about one of its rows (some milliseconds for the largest KMS file, a fraction of one for a
/// GMS2 file) and kept; its rows as elements are kept while they are in use. The KMS files are read where the pack has them, so the KMS data never touches the per-file folders. A
/// data-shape adapter: the GMS2 client's reader is unread (STILL-OPEN). Any thread; the elements are shared and read only.
/// </summary>
public sealed class ItemFiles
{
    static readonly PackCache<ItemFiles> shared = new();
    /// <summary>The pack set's rows, one object for the session.</summary>
    public static ItemFiles Of(PackSet packs) => shared.GetValue(packs, static p => new ItemFiles(p));

    readonly PackSet packs;
    // each file is read once: a thread that asks for it while it is read waits for that read
    readonly ConcurrentDictionary<int, Lazy<(TableXml File, Dictionary<int, TableXml.Node> Rows)>> dataFiles = new(), modelFiles = new();
    readonly ConcurrentDictionary<int, Lazy<TableXml.Node>> ownItems = new(), ownModels = new();     // GMS2, by id
    // the same rows as elements, several times the size: held while someone uses them
    readonly ConcurrentDictionary<int, WeakReference<XElement>> items = new(), models = new();
    readonly Lazy<Dictionary<int, string>> itemIndex;

    public ItemFiles(PackSet packs)
    {
        this.packs = packs;
        itemIndex = new(() => ItemDataTable.PerItemIndex(packs.List("Xml")));
    }

    // the file in arrays of its own size: it stays for the session. None for one that can not be read
    static TableXml Kept(PackSet packs, string entry)
    {
        try { return TableXml.Read(packs, "Xml", entry).Keep(); }
        catch (Exception bad) when (TableXml.Unreadable(bad)) { return null; }
    }

    // the rows by id; of two rows with one id the item tables keep the first, the models the last (LoadModelFile)
    (TableXml File, Dictionary<int, TableXml.Node> Rows) Read(string entry, string row, bool last)
    {
        if (!packs.Exists("Xml", entry)) return default;
        if (Kept(packs, entry) is not { } file) return default;
        var rows = new Dictionary<int, TableXml.Node>();
        foreach (var e in file.Root.Elements(row))
            if (int.TryParse(e["id"], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                if (last) rows[id] = e;
                else rows.TryAdd(id, e);
        return (file, rows);
    }

    (TableXml File, Dictionary<int, TableXml.Node> Rows) Data(int prefix) => dataFiles.GetOrAdd(prefix, static (p, self) =>
        new(() => self.Read($"itemdata/{p:000}.xml", "item", false)), this).Value;

    Dictionary<int, TableXml.Node> ModelRows(int prefix) => modelFiles.GetOrAdd(prefix, static (p, self) =>
        new(() => self.Read($"itemmodel/{p}.xml", "ItemModel", true)), this).Value.Rows;

    /// <summary>itemdata/&lt;prefix&gt;.xml, null when the pack has no such file (GMS2). Kept: do not dispose of it.</summary>
    public TableXml DataFile(int prefix) => Data(prefix).File;

    /// <summary>Whether the pack keeps the items of <paramref name="id"/>'s prefix in one file (KMS).</summary>
    public bool HasDataFile(int id) => DataFile(id / 100000) != null;

    /// <summary>The item's row (KMS: its &lt;item&gt;; GMS2: the available &lt;environment&gt; of its file), default when the data has none.</summary>
    public TableXml.Node ItemRow(int id)
    {
        if (id < 0) return default;
        if (Data(id / 100000).Rows is { } rows) return rows.GetValueOrDefault(id);
        if (!itemIndex.Value.TryGetValue(id, out var entry)) return default;
        return ownItems.GetOrAdd(id, static (_, a) => new(() => Kept(a.packs, a.entry) is { } file ? FeatureElements.SelectEnvironment(a.packs, file.Root) : default), (packs, entry)).Value;
    }

    /// <summary>The item model's row (KMS: its &lt;ItemModel&gt;; GMS2: the root of its file, which has no id), default when the data has none.</summary>
    public TableXml.Node ModelRow(int id)
    {
        if (id < 0) return default;
        if (ModelRows(id / 100000) is { } rows) return rows.GetValueOrDefault(id);
        if (!PerFileTable.Entries(packs, "itempreset/").TryGetValue(id, out var entry)) return default;
        return ownModels.GetOrAdd(id, static (_, a) => new(() => Kept(a.packs, a.entry)?.Root ?? default), (packs, entry)).Value;
    }

    /// <summary><see cref="ItemRow"/> as an element, null when the data has none.</summary>
    public XElement Item(int id) => Held(items, id, ItemRow(id), static (_, row) => row.ToXElement());

    /// <summary><see cref="ModelRow"/> as an &lt;ItemModel id&gt; element, null when the data has none.</summary>
    public XElement Model(int id) => Held(models, id, ModelRow(id), ModelElement);

    // one element for all who hold it at a time
    static XElement Held(ConcurrentDictionary<int, WeakReference<XElement>> all, int id, TableXml.Node row, Func<int, TableXml.Node, XElement> make)
    {
        if (!row.Exists) return null;
        var held = all.GetOrAdd(id, static _ => new WeakReference<XElement>(null));
        if (held.TryGetTarget(out var e)) return e;
        lock (held)
        {
            if (!held.TryGetTarget(out e)) held.SetTarget(e = make(id, row));
            return e;
        }
    }

    static XElement ModelElement(int id, TableXml.Node row)
    {
        var e = row.ToXElement();
        if (e.Name == "ItemModel") return e;
        e.Name = "ItemModel";
        e.ReplaceAttributes(new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)));
        return e;
    }

    /// <summary>Every item model row of an id prefix (id / 100000; 102 hair, 113 caps), for the checks.</summary>
    public IEnumerable<XElement> Models(int prefix) =>
        (ModelRows(prefix) is { } rows ? rows.Keys : PerFileTable.Entries(packs, "itempreset/").Keys.Where(id => id / 100000 == prefix).Order().Select(id => (int)id))
        .Select(Model).Where(e => e != null);

    /// <summary>The &lt;customize&gt; an item is dyed by (<see cref="ItemModelTable.ForItem"/>'s rule on the elements): the model
    /// row's when it names a palette, else the item row's own when that does (GMS2), else the model row's. The item row is
    /// only asked for when the model names no palette.</summary>
    public static XElement ColourHead(XElement model, Func<XElement> item)
    {
        var c = model?.Element("customize");
        if (HasPalette(c)) return c;
        var own = item?.Invoke()?.Descendants("customize").FirstOrDefault();
        return HasPalette(own) ? own : c;
    }

    static bool HasPalette(XElement customize) => ItemData.Atoi((string)customize?.Attribute("colorPalette") ?? "0") != 0;
}
