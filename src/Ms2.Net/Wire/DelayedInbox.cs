namespace Ms2.Net.Wire;

/// <summary>
/// A test run's added latency on the incoming side: packets wait a fixed delay after they are taken off the connection, then
/// come out in arrival order. The packets belong to the connection they came from: when the connection changes (a channel or
/// field server change, a disconnect), the ones still waiting are dropped, never handed to the next connection.
/// </summary>
public sealed class DelayedInbox<T>
{
    readonly Queue<(ulong Due, T Item)> waiting = new();
    object from;

    /// <summary>The packets waiting.</summary>
    public int Count => waiting.Count;

    /// <summary>A packet of <paramref name="source"/> taken off at <paramref name="now"/>, due <paramref name="delayMs"/> later.</summary>
    public void Add(object source, T item, ulong now, ulong delayMs)
    {
        Bind(source);
        waiting.Enqueue((now + delayMs, item));
    }

    /// <summary>The oldest packet due at <paramref name="now"/>, while <paramref name="source"/> is still the connection they came from.</summary>
    public bool TryTakeDue(object source, ulong now, out T item)
    {
        Bind(source);
        if (source != null && waiting.Count > 0 && waiting.Peek().Due <= now)
        {
            item = waiting.Dequeue().Item;
            return true;
        }
        item = default;
        return false;
    }

    void Bind(object source)
    {
        if (ReferenceEquals(from, source)) return;
        waiting.Clear();
        from = source;
    }

    /// <summary>Drops all delayed packets and detaches the previous connection (used on disconnect / return to login).</summary>
    public void Clear()
    {
        waiting.Clear();
        from = null;
    }
}
