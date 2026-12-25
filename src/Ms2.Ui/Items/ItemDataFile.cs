using System.Runtime.InteropServices;
using Ms2.Formats.Text;

namespace Ms2.Ui.Items;

/// <summary>
/// The rows of one itemdata/&lt;nnn&gt;.xml (CItemDataTable::LoadItemDataFile, itemdatatable.cpp:743-765), read from the file's
/// bytes: the file is listed once (<see cref="TableXml"/>, about a millisecond for the largest) and each row is made on its
/// first lookup from its own element; that object is answered from then on. The client makes every row of the file at once.
/// </summary>
sealed class ItemDataFile
{
    // the environment of each item with an available one, the first row of an id kept (std::map::insert)
    readonly Dictionary<int, Row> rows = new();
    readonly Func<int, TableXml.Node, ItemData> make;

    struct Row { public TableXml.Node Environment; public ItemData Data; }

    /// <summary>A file the pack does not have.</summary>
    public static readonly ItemDataFile Absent = new();
    ItemDataFile() { }

    /// <param name="doc">the file, kept by this object</param>
    /// <param name="pick">an item's environment, default when none is available</param>
    /// <param name="make">the row of an id and its environment</param>
    public ItemDataFile(TableXml doc, Func<TableXml.Node, TableXml.Node> pick, Func<int, TableXml.Node, ItemData> make)
    {
        this.make = make;
        foreach (var e in doc.Root.Elements("item"))
            if (int.TryParse(e["id"], out int id) && !rows.ContainsKey(id) && pick(e) is { Exists: true } environment)
                rows[id] = new Row { Environment = environment };
    }

    public int Count => rows.Count;

    /// <summary>The row of <paramref name="id"/>, null when the file has none. Any thread; one object per id.</summary>
    public ItemData Get(int id)
    {
        ref var row = ref CollectionsMarshal.GetValueRefOrNullRef(rows, id);   // the map does not change after the constructor
        if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref row)) return null;
        if (Volatile.Read(ref row.Data) is { } kept) return kept;
        var made = make(id, row.Environment);
        return Interlocked.CompareExchange(ref row.Data, made, null) ?? made;
    }

    /// <summary>Every row, in id order.</summary>
    public IEnumerable<ItemData> All()
    {
        foreach (int id in rows.Keys.Order()) yield return Get(id);
    }
}
