using Ms2.Formats.Pack;

namespace Ms2.Quest;

/// <summary>
/// CQuestNavigationMap's map graph (BuildMapPaths / FindMapPath / GetNextMapOnPath / NearestMap): the shortest paths between
/// fields over their portal links. Index 0 is an unused slot, as in the client. A portal costs 1, 3 into or out of field 52000066.
/// The client works out every pair at the start (Floyd-Warshall) and keeps for each the intermediate map its loop took last. That
/// map is known without the loop: the loop lets one more map be passed through at a time, in index order, so the last one that
/// shortened a pair's way is the smallest index K for which a shortest way passes through maps up to K only. So the row of a
/// start field is worked out when a path from it is asked for (<see cref="Row"/>), and the paths are the client's.
/// </summary>
public sealed class QuestMapGraph
{
    public const int SlowField = 0x3197542;     // 52000066
    const ushort Unreachable = 0x7fff;

    readonly Dictionary<int, short> indexOf = new();
    readonly (short To, short Cost)[][] portals; // index -> the indexes its portals lead to
    readonly short[][] mid;                     // m_78: the intermediate index of the best path, 0 = direct; a start's row when asked for
    readonly Func<int, int, bool> hasPortal;
    readonly int[] mapIds;                      // index -> field id

    public int Count => indexOf.Count;

    /// <summary>The graph of portal lists: HasPortalTarget(a, b) is "b is in a's list" (one entry per listed target, at every
    /// index holding it, index 0 holding field 0).</summary>
    public QuestMapGraph(IReadOnlyList<int> fields, IReadOnlyDictionary<int, List<int>> portalTargets)
    {
        hasPortal = (a, b) => portalTargets.TryGetValue(a, out var l) && l.Contains(b);
        var map = mapIds = Index(fields, indexOf);
        int n = map.Length;
        mid = new short[n][];
        portals = new (short, short)[n][];
        var at = new Dictionary<int, List<short>>();
        for (short i = 0; i < n; i++)
        {
            if (!at.TryGetValue(map[i], out var l)) at[map[i]] = l = new List<short>();
            l.Add(i);
        }
        var to = new List<(short, short)>();
        for (int i = 0; i < n; i++)
        {
            to.Clear();
            if (portalTargets.TryGetValue(map[i], out var targets))
                foreach (int t in targets)
                    if (at.TryGetValue(t, out var js))
                        foreach (short j in js)
                            if (j != i) to.Add((j, Cost(map[i], t)));
            portals[i] = to.ToArray();
        }
    }

    static int[] Index(IReadOnlyList<int> fields, Dictionary<int, short> indexOf)
    {
        var map = new int[fields.Count + 1];
        for (int i = 0; i < fields.Count; i++) { map[i + 1] = fields[i]; indexOf[fields[i]] = (short)(i + 1); }
        return map;
    }

    static short Cost(int from, int to) => from == SlowField || to == SlowField ? (short)3 : (short)1;

    /// <summary>
    /// The intermediate maps of the paths from one field: the fields are walked by their distance (a portal costs 1 or 3, so four
    /// lists hold the ones to come), and each keeps the smallest "highest index passed through" of its shortest ways. The fields
    /// before it on a way are all nearer, so theirs are final when it is reached. 0 for a direct portal, no way, and a way through
    /// the unused index 0, as in the client's table.
    /// </summary>
    short[] Row(int from)
    {
        if (Volatile.Read(ref mid[from]) is { } made) return made;
        int n = mapIds.Length;
        var through = new short[n];
        var distance = new int[n];
        Array.Fill(distance, int.MaxValue);
        distance[from] = 0;
        var next = new List<short>[4];
        for (int i = 0; i < 4; i++) next[i] = new List<short>();
        next[0].Add((short)from);
        for (int d = 0, waiting = 1; waiting > 0; d++)
        {
            var here = next[d & 3];
            waiting -= here.Count;
            foreach (short u in here)
            {
                if (distance[u] != d) continue;                             // reached nearer since
                short highest = u == from ? (short)0 : Math.Max(through[u], u);
                foreach (var (v, cost) in portals[u])
                {
                    int far = d + cost;
                    if (far > distance[v]) continue;
                    if (far == distance[v]) { through[v] = Math.Min(through[v], highest); continue; }
                    distance[v] = far;
                    through[v] = highest;
                    next[far & 3].Add(v);
                    waiting++;
                }
            }
            here.Clear();
        }
        Volatile.Write(ref mid[from], through);
        return through;
    }

    sealed class Built
    {
        public Lazy<FieldMeta> Meta;
        public Lazy<QuestMapGraph> Graph;
    }

    static readonly PackCache<Built> shared = new();

    static Built For(PackSet packs) => shared.GetValue(packs, p =>
    {
        var b = new Built { Meta = new Lazy<FieldMeta>(() => FieldMeta.Load(p)) };
        b.Graph = new Lazy<QuestMapGraph>(() => From(b.Meta.Value));
        return b;
    });

    /// <summary>The field meta table of <paramref name="packs"/>, read once, on the first call (without the map graph).</summary>
    public static FieldMeta SharedMeta(PackSet packs) => For(packs).Meta.Value;

    /// <summary>
    /// The field meta table and its map graph, each made once per pack set, on first use: the quest log, the world map and the
    /// quest guide share them, on any thread (a row two threads work out at once is the same row).
    /// </summary>
    public static (FieldMeta Meta, QuestMapGraph Graph) Shared(PackSet packs)
    {
        var b = For(packs);
        return (b.Meta.Value, b.Graph.Value);
    }

    public static QuestMapGraph From(FieldMeta meta) => new(meta.PortalFields, meta.PortalTargets);

    /// <summary>FindMapPath: the fields from <paramref name="from"/> to <paramref name="to"/> inclusive, or null.</summary>
    public List<int> FindMapPath(int from, int to)
    {
        if (from == to) return new List<int> { from };
        if (!indexOf.TryGetValue(from, out var fi) || !indexOf.TryGetValue(to, out var ti)) return null;
        if (Row(fi)[ti] == 0 && !hasPortal(from, to)) return null;
        var path = new List<int> { from };
        int depth = 0;
        Collect(fi, ti, path, ref depth);
        path.Add(to);
        return path;
    }

    void Collect(short from, short to, List<int> path, ref int depth)
    {
        depth++;
        if (depth > indexOf.Count) return;
        short m = Row(from)[to];
        if (m == 0) return;
        Collect(from, m, path, ref depth);
        path.Add(mapIds[m]);
        Collect(m, to, path, ref depth);
    }

    /// <summary>GetNextMapOnPath: the second field of the path, 0 when none.</summary>
    public int GetNextMapOnPath(int from, int to)
    {
        var p = FindMapPath(from, to);
        return p != null && p.Count > 1 ? p[1] : 0;
    }

    /// <summary>
    /// NearestMap: of the fields, the one with the fewest path entries from <paramref name="current"/> (the last of equals),
    /// 0 when none is reachable. STILL-OPEN: "the last of equals" is in the caller's order (a Dictionary's insertion order
    /// for the trace table's fields); the client walks a CAtlMap in its bucket order, so a tie between two fields at the
    /// same path length may pick the other one.
    /// </summary>
    public int NearestMap(int current, IEnumerable<int> maps)
    {
        int best = int.MaxValue, nearest = 0;
        foreach (int m in maps)
        {
            var p = FindMapPath(current, m);
            if (p != null && best >= p.Count) { best = p.Count; nearest = m; }
        }
        return nearest;
    }
}
