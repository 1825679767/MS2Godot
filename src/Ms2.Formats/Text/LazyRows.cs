using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ms2.Formats.Text;

/// <summary>
/// The rows of one table file, read from its bytes: the file is listed once (<see cref="TableXml"/>, some milliseconds for the
/// largest) and each row is made from its own element on its first lookup; that object is answered from then on.
/// </summary>
public sealed class LazyRows<T> where T : class
{
    readonly Dictionary<int, Row> rows = new();
    readonly Func<int, TableXml.Node, T> make;

    struct Row { public TableXml.Node Element; public T Made; }

    /// <summary>A file the pack does not have.</summary>
    public static readonly LazyRows<T> None = new();
    LazyRows() { }

    /// <param name="elements">the file's row elements; their file is kept by this object</param>
    /// <param name="pick">the element a row is made from (its environment), default when it has none: no row</param>
    /// <param name="make">the row of an id and that element, called on any thread</param>
    /// <param name="last">of two rows with one id the last counts, not the first</param>
    public LazyRows(TableXml.Children elements, Func<TableXml.Node, TableXml.Node> pick, Func<int, TableXml.Node, T> make, bool last = false)
    {
        this.make = make;
        foreach (var e in elements)
            if (int.TryParse(e["id"], out int id) && (last || !rows.ContainsKey(id)) && pick(e) is { Exists: true } picked)
                rows[id] = new Row { Element = picked };
    }

    public int Count => rows.Count;

    /// <summary>The ids that have a row, in the file's order.</summary>
    public IReadOnlyCollection<int> Ids => rows.Keys;

    /// <summary>The row of <paramref name="id"/>, null when the file has none. Any thread; one object per id.</summary>
    public T Get(int id)
    {
        ref var row = ref CollectionsMarshal.GetValueRefOrNullRef(rows, id);   // the map does not change after the constructor
        if (Unsafe.IsNullRef(ref row)) return null;
        if (Volatile.Read(ref row.Made) is { } kept) return kept;
        var made = make(id, row.Element);
        return Interlocked.CompareExchange(ref row.Made, made, null) ?? made;
    }
}
