using System.Text.Json.Nodes;
using Ms2.Swf;
using Ms2.Swf.Abc;

namespace Ms2.Avm2.Flash;

/// <summary>
/// Loads a UI movie for the AS3 runtime: its layout, the ABC of the movies it imports (the shared CLIK / scaleform.ms2
/// library lives in commonresource), then its own ABC. Parsed movies and ABC blocks are cached across movies.
/// One source may be shared by threads (the tests' fixtures run side by side on one source per data folder): each cache entry
/// is built outside the lock and the first one stored is the one every caller gets; the builds are pure, so a second build
/// of the same entry is only wasted work.
/// With a <see cref="Budget"/> the movies opened (not the libraries) are let go least recently used first once they hold
/// more than it; a movie let go is read again by its next open.
/// </summary>
public sealed class MovieSource
{
    readonly Func<string, SwfMovie> parse;
    readonly Func<string, SwfMovie> full;
    // where the libraries come from: this source, or the one a scoped source was made from (see Scoped)
    readonly MovieSource libSource;
    readonly Dictionary<string, SwfMovie> movies = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<(string Name, AbcFile Abc)>> abcs = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="read">Bytes of a movie by key without extension ("uilogindialog"); null when absent.</param>
    public MovieSource(Func<string, byte[]> read) { parse = k => read(k) is { } b ? SwfMovie.Parse(b) : null; }

    MovieSource(Func<string, SwfMovie> parsed, Func<string, SwfMovie> full) { parse = parsed; this.full = full; }

    MovieSource(MovieSource libraries) { parse = libraries.parse; full = libraries.full; libSource = libraries; }

    /// <summary>
    /// A source over the same movies that takes what is read as a library (the movies the opened ones import, their ABC and
    /// layouts) from this one and keeps the rest (the movies it opens, their ABC and layouts) to itself, so that part goes
    /// with it. For a user that opens a few movies and then ends while this source lives on with the shared libraries
    /// (a test fixture: one run-long source kept every movie the suite opened, ~1.5 GB per data set).
    /// </summary>
    public MovieSource Scoped() => new(libSource ?? this);

    // a movie read as an import: from the source that keeps the libraries
    SwfMovie LibMovie(string key) => libSource != null ? libSource.Movie(key) : Pin(key).Movie(key);
    List<(string Name, AbcFile Abc)> LibAbc(string key) => libSource != null ? libSource.Abc(key) : Pin(key).Abc(key);
    SwfMovie LibFull(string key) => libSource != null ? libSource.Full(key) : Full(key);

    // ---- the budget ----

    /// <summary>
    /// The bytes the movies opened here and no longer in use may hold (their parsed movie and ABC, and their own layout), 0
    /// for no limit. Past it, after an open, the least recently used of them are let go. A movie is in use while a player
    /// opened from it lives (its dialog open, or closed and not yet collected): letting it go would free nothing, and the
    /// HUD's movies stay open all session. A movie read as a library (an import, a library of <see cref="Open"/>) is kept as
    /// long as the source: every dialog reads the shared ones. So is a movie warmed (<see cref="Warm"/>).
    /// </summary>
    public long Budget { get; set; }

    /// <summary>Called with a movie's key once it is let go, so a cache that keeps it for this source (the parsed
    /// movie, its layout) lets it go too.</summary>
    public Action<string> Forget { get; set; }

    // the movies read as libraries or warmed (never let go), and the others by last use, the most recent last; under its own lock
    readonly HashSet<string> pinned = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<string> used = new();
    readonly Dictionary<string, LinkedListNode<string>> usedAt = new(StringComparer.OrdinalIgnoreCase);
    // the players opened from each movie under the budget, held weakly (see Budget)
    readonly Dictionary<string, List<WeakReference<Player>>> players = new(StringComparer.OrdinalIgnoreCase);

    void Opened(string key, Player p)
    {
        if (Budget <= 0) return;
        lock (used)
        {
            if (pinned.Contains(key)) return;
            if (!players.TryGetValue(key, out var l)) players[key] = l = new List<WeakReference<Player>>(1);
            l.RemoveAll(w => !w.TryGetTarget(out _));
            l.Add(new WeakReference<Player>(p));
        }
    }

    // under the lock
    bool InUse(string key)
    {
        if (!players.TryGetValue(key, out var l)) return false;
        l.RemoveAll(w => !w.TryGetTarget(out _));
        if (l.Count > 0) return true;
        players.Remove(key);
        return false;
    }

    MovieSource Pin(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        lock (used)
            if (pinned.Add(key) && usedAt.Remove(key, out var n)) { used.Remove(n); players.Remove(key); }
        return this;
    }

    internal bool Pinned(string key)
    {
        lock (used) return pinned.Contains(Path.GetFileNameWithoutExtension(key));
    }

    void Touch(string key)
    {
        if (Budget <= 0) return;
        lock (used)
        {
            if (pinned.Contains(key)) return;
            if (usedAt.TryGetValue(key, out var n)) used.Remove(n); else usedAt[key] = n = new LinkedListNode<string>(key);
            used.AddLast(n);
        }
    }

    /// <summary>About the bytes movie <paramref name="key"/> holds here: its parsed movie and ABC (~6 bytes per byte of ABC:
    /// the 493 KMS movies light-parsed, their ABC parsed, 5.7-6.1 for 80% of them) and its own layout
    /// (<see cref="LayoutCodec.Held"/>; a built one counts as its file would). It leaves out the pack's BlockCache and the
    /// Godot side's caches of the movie: on the largest movies a let-go frees 1.06-1.4 times this (Held / freed 0.72-0.94).</summary>
    public long Held(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        SwfMovie m; JsonObject l;
        lock (movies) movies.TryGetValue(key, out m);
        lock (mains) mains.TryGetValue(key, out l);
        return (m != null ? 6L * m.AbcBytes : 0) + (l == null ? 0 : LayoutCodec.Held(l) ?? builtHeld.GetValue(l, x => new(LayoutCodec.NodeBytesPerByte * (long)LayoutCodec.Write(x).Length)).Value);
    }

    // a layout built here rather than read from its file (the MS2_UICACHE=off path only) is written once to measure it
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<JsonObject, System.Runtime.CompilerServices.StrongBox<long>> builtHeld = new();

    /// <summary>The bytes the movies under the budget hold (<see cref="Held"/>) and how many there are: those not in use
    /// (what the budget bounds), and those in use.</summary>
    public (long Bytes, int Count, long InUseBytes, int InUse) Kept()
    {
        (string Key, bool InUse)[] keys;
        lock (used) keys = used.Select(k => (k, InUse(k))).ToArray();
        long b = 0, u = 0; int nu = 0;
        foreach (var (k, inUse) in keys) { var h = Held(k); if (inUse) { u += h; nu++; } else b += h; }
        return (b, keys.Length - nu, u, nu);
    }

    // after an open of `key`: lets go the least recently used movies not in use, other than it, until the rest fit the budget.
    // A Warm on another thread (prefetch) may read a movie back between the removes below; the cost is one extra read on a
    // later open, never a wrong one (each cache refills from the same parse).
    void Trim(string key)
    {
        if (Budget <= 0) return;
        string[] keys;
        lock (used) keys = used.Where(k => !InUse(k)).ToArray();
        var held = keys.Select(Held).ToArray();
        long total = held.Sum();
        for (int i = 0; i < keys.Length && total > Budget; i++)
        {
            if (string.Equals(keys[i], key, StringComparison.OrdinalIgnoreCase)) continue;
            lock (used)
            {
                // read as a library, opened again or let go since the list was taken
                if (pinned.Contains(keys[i]) || InUse(keys[i]) || !usedAt.TryGetValue(keys[i], out var n)) continue;
                used.Remove(n); usedAt.Remove(keys[i]);
            }
            lock (movies) movies.Remove(keys[i]);
            lock (abcs) abcs.Remove(keys[i]);
            lock (mains) mains.Remove(keys[i]);
            Forget?.Invoke(keys[i]);
            total -= held[i];
        }
    }

    /// <summary>
    /// A source over movies already parsed elsewhere (a cache shared by every load: the parse is pure and nothing changes a
    /// parsed movie). <paramref name="parsed"/> gives a movie by key without extension, null when absent. It may be a light
    /// parse (<see cref="SwfMovie.ParseLight"/>) when <paramref name="full"/> gives the full movie by the same key: a layout
    /// is built from full movies only, the rest (imports, code) reads the light ones.
    /// </summary>
    public static MovieSource FromParsed(Func<string, SwfMovie> parsed, Func<string, SwfMovie> full = null) => new(parsed, full);

    // the movie a layout is built from
    SwfMovie Full(string key) => full != null ? full(Path.GetFileNameWithoutExtension(key)) : Movie(key);

    static T Cached<T>(Dictionary<string, T> cache, string key, Func<T> build)
    {
        lock (cache) if (cache.TryGetValue(key, out var v)) return v;
        var b = build();
        lock (cache) return cache.TryAdd(key, b) ? b : cache[key];
    }

    public SwfMovie Movie(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        Touch(key);
        return Cached(movies, key, () => parse(key));
    }

    public List<(string Name, AbcFile Abc)> Abc(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        return Cached(abcs, key, () => Movie(key)?.ParsedAbc() ?? new());
    }

    readonly Dictionary<string, JsonObject> layouts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where the layouts come from when set (the game's per-install files): given the movie key, whether its imports'
    /// symbols are wanted (a main movie) or not (a library), and the two builds it stands for, it returns that layout.
    /// Unset, the layouts are built here; a scoped source unset here reads its parent's.
    /// </summary>
    public Func<string, bool, Func<JsonObject>, Func<JsonObject>, JsonObject> Layouts { get => layoutSource ?? libSource?.Layouts; set => layoutSource = value; }
    Func<string, bool, Func<JsonObject>, Func<JsonObject>, JsonObject> layoutSource;

    /// <summary>The layout of a movie used as a library (built once; read-only).</summary>
    public JsonObject Layout(string key)
    {
        if (libSource != null) return libSource.Layout(key);
        key = Path.GetFileNameWithoutExtension(key);
        Pin(key);
        var k0 = key;
        return Cached(layouts, key, () => Movie(k0) == null ? null
            : Layouts != null ? Layouts(k0, false, () => LayoutJson.Build(Full(k0), k0, Full), () => LayoutJson.Build(Full(k0), k0, null))
            : LayoutJson.Build(Full(k0), k0, null));
    }

    readonly Dictionary<string, JsonObject> mains = new(StringComparer.OrdinalIgnoreCase);

    // a movie's own layout (its imports resolved), built once like the library layouts: the build is pure and the player
    // and views only read it
    JsonObject MainLayout(string key) => Cached(mains, key,
        () => Layouts != null ? Layouts(key, true, () => LayoutJson.Build(Full(key), key, LibFull), null) : LayoutJson.Build(Full(key), key, LibFull));

    /// <summary>
    /// Reads what <see cref="Open"/> reads of <paramref name="key"/> when a movie imports it: the movie and its own imports,
    /// their ABC blocks and their library layouts (<see cref="Layout"/>). Safe on another thread like <see cref="Warm"/>; a
    /// library is kept as long as the source either way, so this only reads it earlier.
    /// </summary>
    public void WarmLibrary(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Lib(string k)
        {
            if (!seen.Add(k) || LibMovie(k) is not { } m) return;
            foreach (var g in m.Imports) Lib(Path.GetFileNameWithoutExtension(g.Url));
            LibAbc(k);
            Layout(k);
        }
        Lib(key);
    }

    /// <summary>
    /// Reads and parses what <see cref="Open"/> of <paramref name="key"/> reads before it makes the runtime: the movie and its
    /// imports, their ABC blocks and their layouts. Safe on another thread (the caches above), so a dialog that opens on
    /// its own in play (a level-up notice, the revival dialog) can have these ready before it opens; its open then makes
    /// only its runtime, player and display list. A warmed movie is kept as long as the source, like a library: under a
    /// <see cref="Budget"/> it would be the least recently used one by the time it opens (a revival dialog at a death).
    /// </summary>
    public void Warm(string key)
    {
        key = Path.GetFileNameWithoutExtension(key);
        // pinned before the read, so a trim on another thread cannot let it go in between; a key with no movie is not kept
        bool was;
        lock (used) was = pinned.Contains(key);
        Pin(key);
        if (Movie(key) is not { } m)
        {
            if (!was) lock (used) pinned.Remove(key);
            return;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
        void Imports(SwfMovie mm)
        {
            foreach (var g in mm.Imports)
            {
                var ik = Path.GetFileNameWithoutExtension(g.Url);
                if (!seen.Add(ik) || LibMovie(ik) is not { } im) continue;
                Imports(im);
                LibAbc(ik);
                Layout(ik);
            }
        }
        Imports(m);
        Abc(key);
        MainLayout(key);
    }

    /// <summary>A runtime and player for one movie, its imports' code loaded first. The document class is not constructed yet (call Start).</summary>
    /// <param name="libraries">
    /// Movies the movie does not import but finds loaded beside it: the client loads each UI swf into a shared root movie
    /// (GFxManager::Initialize @0x1422ad620 roots, UISwfEntityManager::LoadSwf @0x1422d1320 by the entity's group), and
    /// getDefinitionByName looks up the root VM's one class table (VM::GetClass @0x142507be0 over vm.ClassTraitsSet), so a
    /// class of any movie in that root, or of what those movies import, resolves. These load like imports, before the
    /// movie's own imports.
    /// </param>
    public (Runtime Rt, Player Player) Open(string key, Action<Runtime> setup = null, IEnumerable<string> libraries = null)
    {
        key = Path.GetFileNameWithoutExtension(key);
        var m = Movie(key) ?? throw new FileNotFoundException("movie " + key);
        var layout = MainLayout(key);
        var rt = new Runtime();
        setup?.Invoke(rt);
        var libs = libraries?.Select(Path.GetFileNameWithoutExtension).ToList() ?? new List<string>();
        IEnumerable<string> Direct(SwfMovie mm) => mm.Imports.Select(g => Path.GetFileNameWithoutExtension(g.Url));
        var importKeys = new List<string>();
        void ImportKeys(IEnumerable<string> keys, HashSet<string> seen0)
        {
            foreach (var ik in keys)
            {
                if (!seen0.Add(ik) || LibMovie(ik) is not { } im) continue;
                importKeys.Add(ik); ImportKeys(Direct(im), seen0);
            }
        }
        ImportKeys(libs.Concat(Direct(m)), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key });
        var player = new Player(rt, layout, importKeys.Select(k => (k, Layout(k))));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { key };
        void Imports(IEnumerable<string> keys)
        {
            foreach (var ik in keys)
            {
                if (!seen.Add(ik)) continue;
                var im = LibMovie(ik);
                if (im == null) { rt.NoteMissing("movie " + ik); continue; }
                Imports(Direct(im));
                foreach (var (n, abc) in LibAbc(ik)) rt.Load(abc, ik + ":" + n);
            }
        }
        Imports(libs.Concat(Direct(m)));
        foreach (var (n, abc) in Abc(key)) rt.Load(abc, key + ":" + n);
        // Loader.load of another movie ("BG_mask_shadow.swf"): the client opens it through the GFx file opener like the
        // dialog movies themselves, which it names "<name>.swf" too (GetSwfFileName, ms2memfile.cpp:362-376;
        // OpenGfxFile, ms2memfile.cpp:519-530), so it resolves by the same key as Open. Its code and imports load first.
        player.LoadUrl = (l, url) =>
        {
            if (url == null || !(url.EndsWith(".swf", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".gfx", StringComparison.OrdinalIgnoreCase))) return;
            var ck = Path.GetFileNameWithoutExtension(url.Replace('\\', '/'));
            if (Movie(ck) is not { } cm) { rt.NoteMissing("movie " + ck); return; }
            if (seen.Add(ck)) { Imports(Direct(cm)); foreach (var (n, abc) in Abc(ck)) rt.Load(abc, ck + ":" + n); }
            Opened(ck, player);
            player.LoadMovie(l, ck, MainLayout(ck));
        };
        Opened(key, player);
        Trim(key);
        return (rt, player);
    }
}
