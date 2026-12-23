using Ms2.Formats.Pack;

namespace Ms2.Formats.World;

/// <summary>
/// The numbers of the connected server for the tables of one pack set (<see cref="BalanceSet"/>). The tables keep their own rows and
/// lay these over them (<see cref="BalanceView{T}"/>), so <see cref="Clear"/> gives every table its data files' numbers back.
/// </summary>
public sealed class BalanceOverlay
{
    static readonly PackCache<BalanceOverlay> cache = new();

    volatile BalanceSet set = BalanceSet.Empty;

    /// <summary>The pack set's one overlay; an empty one that nothing sets without a pack set.</summary>
    public static BalanceOverlay Of(PackSet packs) => packs == null ? new() : cache.GetOrCreateValue(packs);

    /// <summary>The connected server's numbers, <see cref="BalanceSet.Empty"/> without any. Another object after each change.</summary>
    public BalanceSet Current => set;

    public void Set(BalanceSet numbers) => set = numbers ?? BalanceSet.Empty;

    public void Clear() => set = BalanceSet.Empty;
}

/// <summary>
/// Something made from a table and the server's numbers, made again when these change. Read from any thread: a value is built whole and
/// then published, and two threads that build the same one at once both have a right one.
/// </summary>
public sealed class BalanceView<T> where T : class
{
    sealed record Made(BalanceSet Set, T Value);

    readonly BalanceOverlay overlay;
    readonly Func<BalanceSet, T> make;
    volatile Made made;

    /// <param name="overlay">The numbers to lay over; none for a table that is not of a pack set.</param>
    /// <param name="make">The value for a set; for <see cref="BalanceSet.Empty"/> the table's own.</param>
    public BalanceView(BalanceOverlay overlay, Func<BalanceSet, T> make)
    {
        this.overlay = overlay ?? new();
        this.make = make;
    }

    public T Value
    {
        get
        {
            var now = overlay.Current;
            var m = made;
            if (m == null || !ReferenceEquals(m.Set, now)) made = m = new Made(now, make(now));
            return m.Value;
        }
    }
}
