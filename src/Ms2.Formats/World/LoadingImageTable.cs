using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The field loading pictures (Xml.m2d : table/loadingimage.xml, CLoadingImageTable). A row names a map code (0 = shown for
/// every map), an optional period and, for the common rows, the map codes it skips. The picture for a map is a random one of
/// its own rows plus the common rows in their period; the file is Resource/Image.m2d : loadingimage/&lt;bgLoading&gt;.dds.
/// </summary>
public sealed class LoadingImageTable
{
    public const string ImageArchive = "Resource/Image";

    sealed record Row(int Code, DateTime? Start, DateTime? End, string File, List<(int from, int to)> Except);

    readonly List<Row> rows = new();

    // movieFileName: per map code, the transition movie by index ("index:file", or a bare file for index 0) and playOneTime
    readonly Dictionary<int, (Dictionary<int, string> Files, bool OneTime)> movies = new();

    public LoadingImageTable(PackSet packs, string locale = "KR")
    {
        this.locale = locale;
        const string entry = "table/loadingimage.xml";
        if (!packs.Exists("Xml", entry)) return;
        Load(PackXml.Parse(packs.Read("Xml", entry)));
    }

    /// <summary>The table from the xml itself (tests).</summary>
    public LoadingImageTable(XDocument x, string locale = "KR") { this.locale = locale; Load(x); }
    readonly string locale;

    void Load(XDocument x)
    {
        foreach (var e in x.Descendants("image"))
        {
            var loc = (string)e.Attribute("locale");
            if (!string.IsNullOrEmpty(loc) && !string.Equals(loc, locale, StringComparison.OrdinalIgnoreCase)) continue;
            int.TryParse((string)e.Attribute("code"), out int code);
            var movie = (string)e.Attribute("movieFileName");
            if (!string.IsNullOrEmpty(movie))
            {
                // CLoadingImageTable::Load: the last row of a code with a movie wins (CAtlMap::SetAt)
                var files = new Dictionary<int, string>();
                foreach (var t in movie.Split(',', StringSplitOptions.TrimEntries))
                {
                    var parts = t.Split(':');
                    if (parts.Length == 2) { uint.TryParse(parts[0], out uint i); files.TryAdd((int)i, parts[1].Trim()); }
                    else if (parts.Length == 1) files.TryAdd(0, parts[0].Trim());
                }
                int.TryParse((string)e.Attribute("playOneTime"), out int once);
                movies[code] = (files, once != 0);
            }
            var bg = (string)e.Attribute("bgLoading");
            if (string.IsNullOrEmpty(bg)) continue;
            if (!bg.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) bg += ".dds";
            var except = new List<(int, int)>();
            foreach (var part in ((string)e.Attribute("exceptMap") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var ab = part.Split('-');
                if (int.TryParse(ab[0], out int a)) except.Add((a, ab.Length > 1 && int.TryParse(ab[1], out int b) ? b : a));
            }
            rows.Add(new Row(code, Time((string)e.Attribute("startTime")), Time((string)e.Attribute("endTime")), "loadingimage/" + bg.ToLowerInvariant(), except));
        }
    }

    /// <summary>"yyyy-M-d-H-m-s"; all zero = no limit.</summary>
    static DateTime? Time(string s)
    {
        var p = (s ?? "").Split('-');
        if (p.Length != 6 || p.All(v => v == "0")) return null;
        var n = p.Select(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) ? i : 0).ToArray();
        try { return new DateTime(n[0], Math.Max(n[1], 1), Math.Max(n[2], 1), n[3], n[4], n[5]); } catch { return null; }
    }

    /// <summary>LoadingImage::IsInPeriod (@0x140d442c0, loadingimagetable.cpp:115-131): whole seconds, and only now &gt; end ends it, so the
    /// row holds through its end second.</summary>
    static bool InPeriod(Row r, DateTime now) => (r.Start == null || now >= r.Start) && (r.End == null || now < r.End.Value.AddSeconds(1));

    /// <summary>CLoadingImageTable::CollectImages: the map's own rows in their period and, with <paramref name="common"/>, the
    /// common rows (code 0) in their period that do not skip the map.</summary>
    List<Row> Collect(int mapCode, bool common, DateTime now)
    {
        var o = new List<Row>();
        if (common)
            foreach (var r in rows)
                if (r.Code == 0 && !r.Except.Any(x => mapCode >= x.from && mapCode <= x.to) && InPeriod(r, now)) o.Add(r);
        foreach (var r in rows)
            if (r.Code != 0 && r.Code == mapCode && InPeriod(r, now)) o.Add(r);
        return o;
    }

    /// <summary>The candidate pictures for a map (entries in <see cref="ImageArchive"/>), at the given time.</summary>
    public List<string> Candidates(int mapCode, DateTime now) => Collect(mapCode, true, now).Select(r => r.File).ToList();

    /// <summary>A random picture for the map, or null when the data has none (GetImageFile(map, 1)). <paramref name="now"/> is
    /// CMsTime now(GetServerTime()) (loadingimagetable.cpp:115-131): the server's time in the server's zone, which the caller
    /// gives (this assembly has no server clock); null = the PC's clock, for tools.</summary>
    public string Pick(int mapCode, Random rng, DateTime? now = null)
    {
        var c = Candidates(mapCode, now ?? DateTime.Now);
        return c.Count == 0 ? null : c[rng.Next(c.Count)];
    }

    /// <summary>CLoadingImageTable::IsSameImages: the two maps' own rows (no common ones) pair up with the same period and file.</summary>
    public bool SameImages(int mapCode, int otherCode, DateTime now)
    {
        var a = Collect(mapCode, false, now);
        var b = Collect(otherCode, false, now);
        if (a.Count != b.Count) return false;
        return a.All(x => b.Any(y => x.Start == y.Start && x.End == y.End && x.File == y.File));
    }

    /// <summary>
    /// CLoadingImageTable::GetMovieFile (@0x140d44f90, loadingimagetable.cpp:265-281): the transition movie of the map's row for
    /// <paramref name="index"/>, else the row's index 0 file, else "". A playOneTime row gives "" once the map is in the visited
    /// fields (DAT_143ab3058: the login packet's list plus each field entered whose world map tile is public), which
    /// <paramref name="visited"/> answers; it is asked only for such a row. Null visited: no field counts as visited.
    /// </summary>
    public string MovieFile(int mapCode, int index, Func<int, bool> visited = null)
    {
        if (!movies.TryGetValue(mapCode, out var m)) return "";
        if (m.OneTime && visited != null && visited(mapCode)) return "";
        if (m.Files.Count == 0) return "";
        if (m.Files.TryGetValue(index, out var f)) return f ?? "";
        return m.Files.TryGetValue(0, out f) ? f ?? "" : "";
    }

    /// <summary>CLoadingImageTable::GetMovieFile != "": the map has a transition movie for the index (or for index 0).
    /// <paramref name="played"/> holds the maps whose playOneTime movie has played.</summary>
    public bool HasMovie(int mapCode, int index, ICollection<int> played = null) =>
        MovieFile(mapCode, index, played == null ? null : played.Contains).Length != 0;

    /// <summary>Every movie row: the map code it is entered into, the index (the map the loading screen was last stopped for, 0
    /// for any) and the file, and whether it plays only once (the whole list, for the data sweeps).</summary>
    public IEnumerable<(int Map, int Index, string File, bool OneTime)> Movies()
    {
        foreach (var (code, m) in movies)
            foreach (var (index, file) in m.Files)
                yield return (code, index, file, m.OneTime);
    }

    /// <summary>
    /// The loading picture for a field move from <paramref name="fromMap"/> to <paramref name="toMap"/>, or null for a screenshot
    /// of the field being left. UILoadingProgress::GetLoadingImagePath (0x1419e0710) asks FUN_1419dfe70 (uiloadingprogress.cpp:124-136):
    /// no picture for the target, or a scene video (UICutSceneMovie::HasSceneVideo @0x14190f1d0, uicutscenemovie.cpp:186-193), gives
    /// the screenshot; so does a target whose own pictures are those of the map being left (IsSameImages), e.g. one town to another.
    /// Otherwise a random picture of the target. HasSceneVideo is a scene the talk queued (<paramref name="pendingScene"/>, its
    /// m_strScenePath) or GetMovieFile(the world's field id, GetMapId). GetMapId is the map of the last StopProgress, the field being
    /// left. The world's field id is already the target at a field move (WorldService::LoadMap sets it at worldservice_1.cpp:3316,
    /// before FUN_141bbc1d0 -&gt; FUN_141bbc580 -&gt; StartProgress(0), :3320, :3353, :10019), so the movie asked for is the one the target's
    /// entry plays. It is still the field being left at a move to another server or the leave for the login
    /// (<paramref name="serverMove"/>: networkservice.cpp:935, :953 call FUN_141bbc580 themselves, before any LoadMap).
    /// </summary>
    /// <remarks><paramref name="at"/>: as for <see cref="Pick"/>, the server's time in the server's zone.</remarks>
    public string PickForMove(int toMap, int fromMap, Random rng, bool pendingScene = false, Func<int, bool> visited = null,
        DateTime? at = null, bool serverMove = false)
    {
        var now = at ?? DateTime.Now;
        if (Collect(toMap, true, now).Count == 0) return null;
        if (pendingScene || MovieFile(serverMove ? fromMap : toMap, fromMap, visited).Length != 0) return null;
        if (SameImages(toMap, fromMap, now)) return null;
        return Pick(toMap, rng, now);
    }
}
