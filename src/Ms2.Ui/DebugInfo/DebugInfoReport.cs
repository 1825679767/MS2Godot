using System.Globalization;
using System.Text;

namespace Ms2.Ui.DebugInfo;

/// <summary>
/// What the debug-info command copies for a bug report: the values the host reads from the running game, as plain data.
/// A null or empty text shows as "unknown"; a null <see cref="Profile"/> is an offline game. The report holds no server address: the
/// text is pasted into public issues.
/// </summary>
public sealed class DebugInfoReport
{
    // build
    /// <summary>The commit the game was built from, as the build embedded it (see <see cref="SplitBuildVersion"/>).</summary>
    public string Commit;
    /// <summary>The tree the game was built from had changes that were not committed.</summary>
    public bool Dirty;
    public string Engine, Os, Renderer;
    public int WindowWidth, WindowHeight;

    // system report (<see cref="DebugInfoText.BuildSystem"/>)
    /// <summary>The GPU driver's name and version as the OS reports them.</summary>
    public string GpuDriver;
    /// <summary>The render path: the rendering method and driver, and the path tracer when it runs.</summary>
    public string RenderPath;
    /// <summary>The window mode (windowed, borderless, fullscreen, exclusive fullscreen).</summary>
    public string ScreenMode;
    /// <summary>The size of the screen the window is on.</summary>
    public int ScreenWidth, ScreenHeight;
    /// <summary>The UI scale in percent (100 = the original size).</summary>
    public int UiScalePercent;

    // data
    /// <summary>The client data set: "KMS restore", "KMS" or "GMS2" (<see cref="DataSetName"/>).</summary>
    public string DataSet;
    /// <summary>The patch package's version, null when the data holds none.</summary>
    public string PatchVersion;

    // server
    /// <summary>The protocol profile of the game connection: "KMS" or "GMS2"; null offline.</summary>
    public string Profile;

    // field
    public int MapId;
    public string MapName;
    public int Channel;
    /// <summary>The own character's position in the game's axes, and its facing (the Z rotation) in degrees.</summary>
    public float X, Y, Z, FacingDeg;
    /// <summary>The field camera: yaw and pitch in degrees, and its distance to the character.</summary>
    public float CameraYawDeg, CameraPitchDeg, CameraDistance;
    public float Fps;
    /// <summary>False outside a field (a menu or the login): the field lines then say so.</summary>
    public bool InField;

    /// <summary>The game log's last lines, oldest first, as the log file has them (<see cref="DebugInfoText"/> filters them).</summary>
    public IReadOnlyList<string> Log = Array.Empty<string>();
    /// <summary>
    /// A verbose log switch is on (the packet log or the scripted-run log): the game log then holds other players' chat, whispers
    /// and names, so the report copies none of its lines and says why.
    /// </summary>
    public bool VerboseLog;
}

/// <summary>Builds the plain-text block of <see cref="DebugInfoReport"/> and filters the log lines that go with it.</summary>
public static class DebugInfoText
{
    /// <summary>The log lines kept, the newest ones that pass the filter.</summary>
    public const int MaxLogLines = 30;
    /// <summary>A log line longer than this is cut (a stack trace or a packet dump on one line).</summary>
    public const int MaxLineLength = 300;

    /// <summary>The data folder's marker the patch package's tool leaves: its first line is the package version.</summary>
    public const string PatchMarkerFile = "ms2patch.version";

    /// <summary>The data set of a data folder: the locale the data is written for (KR: the KMS client, NA: GMS2, CN: CMS2), and for KR whether a patch package was applied.</summary>
    public static string DataSetName(string locale, bool patched) =>
        string.Equals(locale, "NA", StringComparison.OrdinalIgnoreCase) ? "GMS2"
        : string.Equals(locale, "KR", StringComparison.OrdinalIgnoreCase) ? (patched ? "KMS restore" : "KMS")
        : string.Equals(locale, "CN", StringComparison.OrdinalIgnoreCase) ? "CMS2"
        : string.IsNullOrEmpty(locale) ? "" : locale;

    /// <summary>
    /// The build's informational version "1.0.0+abc123-dirty" (the SDK appends "+" and the source revision; the build writes
    /// "-dirty" after the sha when the tree had changes): the sha and the dirty flag. Both empty/false when none was embedded.
    /// </summary>
    public static (string Commit, bool Dirty) SplitBuildVersion(string informational)
    {
        if (string.IsNullOrEmpty(informational)) return ("", false);
        int plus = informational.IndexOf('+');
        string rev = plus >= 0 ? informational[(plus + 1)..] : "";
        const string dirty = "-dirty";
        bool isDirty = rev.EndsWith(dirty, StringComparison.Ordinal);
        if (isDirty) rev = rev[..^dirty.Length];
        return (rev, isDirty);
    }

    /// <summary>The text block, one "key: value" per line, then the log's last lines.</summary>
    /// <param name="secrets">Values (the account name) that must not appear in the log lines: a line holding one is dropped.</param>
    /// <param name="servers">The addresses of the servers the game talked to (host names or addresses, with or without a port): each becomes <see cref="ServerMark"/> in the log lines.</param>
    public static string Build(DebugInfoReport r, IEnumerable<string> secrets = null, IEnumerable<string> servers = null)
    {
        var sb = new StringBuilder(2048);
        string commit = string.IsNullOrEmpty(r.Commit) ? "unknown" : r.Commit + (r.Dirty ? " (modified)" : "");
        Line(sb, "build", commit);
        Line(sb, "godot", r.Engine);
        Line(sb, "os", r.Os);
        Line(sb, "renderer", r.Renderer);
        Line(sb, "window", r.WindowWidth > 0 ? $"{r.WindowWidth}x{r.WindowHeight}" : "");
        Line(sb, "data", r.DataSet);
        Line(sb, "patch", string.IsNullOrEmpty(r.PatchVersion) ? "none" : r.PatchVersion);
        Line(sb, "protocol", string.IsNullOrEmpty(r.Profile) ? "offline" : r.Profile);
        if (r.InField)
        {
            Line(sb, "map", string.IsNullOrEmpty(r.MapName) ? Num(r.MapId) : $"{r.MapId} {r.MapName}");
            Line(sb, "channel", Num(r.Channel));
            Line(sb, "position", $"{F(r.X)}, {F(r.Y)}, {F(r.Z)}");
            Line(sb, "facing", F(r.FacingDeg));
            Line(sb, "camera", $"yaw {F(r.CameraYawDeg)} pitch {F(r.CameraPitchDeg)} distance {F(r.CameraDistance)}");
        }
        else
        {
            Line(sb, "map", "not in a field");
        }
        Line(sb, "fps", F(r.Fps));
        if (r.VerboseLog)
        {
            sb.Append("log: left out (a verbose log switch is on; those lines can hold other players' chat and names)\n");
            return sb.ToString();
        }
        sb.Append("log:\n");
        foreach (var l in FilterLog(r.Log, secrets, servers: servers)) sb.Append(l).Append('\n');
        return sb.ToString();
    }

    /// <summary>
    /// The options page's "Copy info for a bug report" text: build, OS, GPU and driver, render path, data set and patch, screen
    /// mode and sizes, UI scale. No field, account, log or server line; every value has its paths cut to their last name (a
    /// user's own folder to nothing) and its public addresses masked, so the text can go into a public issue as it is.
    /// </summary>
    public static string BuildSystem(DebugInfoReport r)
    {
        var sb = new StringBuilder(512);
        string commit = string.IsNullOrEmpty(r.Commit) ? "unknown" : r.Commit + (r.Dirty ? " (modified)" : "");
        SafeLine(sb, "build", commit);
        SafeLine(sb, "godot", r.Engine);
        SafeLine(sb, "os", r.Os);
        SafeLine(sb, "gpu", r.Renderer);
        SafeLine(sb, "driver", r.GpuDriver);
        SafeLine(sb, "render", r.RenderPath);
        SafeLine(sb, "data", r.DataSet);
        SafeLine(sb, "patch", string.IsNullOrEmpty(r.PatchVersion) ? "none" : r.PatchVersion);
        SafeLine(sb, "screen mode", r.ScreenMode);
        SafeLine(sb, "window", r.WindowWidth > 0 ? $"{r.WindowWidth}x{r.WindowHeight}" : "");
        SafeLine(sb, "screen", r.ScreenWidth > 0 ? $"{r.ScreenWidth}x{r.ScreenHeight}" : "");
        SafeLine(sb, "ui scale", r.UiScalePercent > 0 ? Num(r.UiScalePercent) + " %" : "");
        return sb.ToString();
    }

    static void SafeLine(StringBuilder sb, string key, string value) =>
        Line(sb, key, string.IsNullOrEmpty(value) ? value : MaskPrivate(value));

    static void Line(StringBuilder sb, string key, string value) =>
        sb.Append(key).Append(": ").Append(string.IsNullOrWhiteSpace(value) ? "unknown" : OneLine(value)).Append('\n');

    static string OneLine(string s) => s.Replace('\r', ' ').Replace('\n', ' ');
    static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
    static string F(float v) => v.ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The newest <see cref="MaxLogLines"/> lines that are safe to paste, oldest first: a line that carries a credential
    /// (password, token, ticket, session key, an account name or one of <paramref name="secrets"/>, or a long hex key) is
    /// dropped, an absolute path is cut to its last name, each of <paramref name="servers"/> (with the port after it) becomes
    /// <see cref="ServerMark"/>, any other public IP address becomes "<public address>", a line over <see cref="MaxLineLength"/> is cut.
    /// </summary>
    public static List<string> FilterLog(IEnumerable<string> lines, IEnumerable<string> secrets = null, int max = MaxLogLines, IEnumerable<string> servers = null)
    {
        var serverMask = ServerPattern(servers);
        var known = secrets?.Where(s => !string.IsNullOrWhiteSpace(s)).ToArray() ?? Array.Empty<string>();
        var kept = new List<string>();
        if (lines == null) return kept;
        // an engine message can hold several lines: each is one line of the log file
        var all = new List<string>();
        foreach (var l in lines) if (l != null) all.AddRange(l.Split('\n'));
        for (int i = all.Count - 1; i >= 0 && kept.Count < max; i--)
        {
            string line = all[i].TrimEnd('\r', '\n', ' ');
            if (string.IsNullOrWhiteSpace(line) || CarriesCredential(line, known)) continue;
            if (serverMask != null) line = serverMask.Replace(line, ServerMark);
            line = MaskPrivate(line);
            line = line.Replace('\r', ' ').Replace('\n', ' ');
            if (line.Length > MaxLineLength) line = line[..MaxLineLength] + "...";
            kept.Add(line);
        }
        kept.Reverse();
        return kept;
    }

    /// <summary>The line with each absolute path cut to its last name and public addresses masked.</summary>
    internal static string MaskPrivate(string line) => MaskAddresses(Paths.Replace(line, m => "<path>/" + LastName(m.Value)));

    static readonly System.Text.RegularExpressions.Regex Credential = new(
        @"pass\s*word|passwd|\bpwd\b|token|ticket|secret|credential|authoriz|\baccount|\blogin\s*(id|name)|\buser\s*(id|name)\b|session\s*(key|id)|sessionkey|api[-_ ]?key|\bcookie|[0-9a-f]{32,}",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    const int ShortSecret = 4;

    /// <summary>Whether the line names a password, a token, an account or the like.</summary>
    internal static bool CarriesCredential(string line) => Credential.IsMatch(line);

    static bool CarriesCredential(string line, string[] known)
    {
        if (Credential.IsMatch(line)) return true;
        foreach (var k in known)
        {
            // a short secret ("ab") would match inside ordinary words, so it must stand alone
            if (k.Length < ShortSecret
                ? System.Text.RegularExpressions.Regex.IsMatch(line, @"(?<![\w])" + System.Text.RegularExpressions.Regex.Escape(k) + @"(?![\w])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)
                : line.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // A folder name of an absolute path: it may hold spaces ("John Smith", "Program Files (x86)") but neither starts nor ends
    // with one, so "copy /a/b.txt to /c/d.txt" stays two paths. The file URI form also lets a drive's ":" through.
    const string NameEdge = @"[^\s\\/""'<>|*?:]", NameInner = @"[^\\/\r\n""'<>|*?:]";
    const string Dir = NameEdge + "(?:" + NameInner + "*" + NameEdge + ")?" + @"[\\/]";
    const string UriDir = @"[^\s\\/""'<>|*?](?:[^\\/\r\n""'<>|*?]*[^\s\\/""'<>|*?])?[\\/]";
    const string Leaf = @"[^\s\\/""'<>|*?:()\[\],;]+";

    // a file URI, a UNC share (\\host\share or //host/share), a Windows drive path, or a unix path of two or more names; a
    // resource or web address (res://, user://, http://) and a relative "ui/hud.tscn" (it follows a letter) are no paths
    static readonly System.Text.RegularExpressions.Regex Paths = new(
        @"\bfile:/+(?:" + UriDir + ")*(?:" + Leaf + ")?"
        + @"|(?<![\w:/\\])(?:\\\\|//)[\w.$\-]+[\\/](?:" + Dir + ")*(?:" + Leaf + ")?"
        + @"|(?<!\w)[A-Za-z]:[\\/](?:" + Dir + ")*(?:" + Leaf + ")?"
        + @"|(?<![\w./:\\])/(?:" + Dir + ")+" + Leaf,
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>What replaces the address of a server the game talked to.</summary>
    public const string ServerMark = "<server>";

    /// <summary>
    /// One pattern for all the server addresses: a host name or address as a whole word (case ignored), in brackets for an
    /// IPv6 one, and the ":port" after it. An entry may carry its own port ("host:9000", "[::1]:9000") or be a web address
    /// ("http://host:8080"); only its host part counts. An IPv4 address also matches in its IPv6 form ("[::ffff:a.b.c.d]:port").
    /// A one-word name ("srv", "localhost") matches only with a port after it, so it does not take ordinary words of the log.
    /// Null when there is none.
    /// </summary>
    internal static System.Text.RegularExpressions.Regex ServerPattern(IEnumerable<string> servers)
    {
        var hosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in servers ?? Array.Empty<string>())
        {
            string h = raw?.Trim();
            if (string.IsNullOrEmpty(h)) continue;
            // the web host comes as an address ("http://host:port"): its host, in brackets for IPv6
            if (h.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(h, UriKind.Absolute, out var uri) && uri.Host.Length > 0) h = uri.Host;
            if (h[0] == '[') { int close = h.IndexOf(']'); if (close > 0) h = h[1..close]; }
            else if (h.Count(c => c == ':') == 1) h = h[..h.IndexOf(':')];   // "host:port"; a bare IPv6 address has several colons
            if (h.Length > 0) hosts.Add(h);
        }
        if (hosts.Count == 0) return null;
        // longest first, so "play.example.org" wins over "play.example"
        var alt = string.Join("|", hosts.OrderByDescending(h => h.Length).Select(h =>
        {
            string e = System.Text.RegularExpressions.Regex.Escape(h);
            if (h.Contains(':')) return @"\[" + e + @"\](?::\d{1,5})?|" + e;
            if (!h.Contains('.')) return e + @":\d{1,5}";
            if (Ipv4.IsMatch(h)) return @"(?:::ffff:)?" + e + @"(?::\d{1,5})?";
            return e + @"(?::\d{1,5})?";
        }));
        return new System.Text.RegularExpressions.Regex(@"(?<![\w.\-])(?:" + alt + @")(?![\w\-]|\.\w)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    static readonly System.Text.RegularExpressions.Regex Ipv4 = new(@"^\d{1,3}(?:\.\d{1,3}){3}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>What replaces a public IP address in the report.</summary>
    public const string PublicAddress = "<public address>";

    // a dotted quad, or a run of hex groups and colons that may end in a dotted quad (IPv6, also inside [..]:port); each
    // candidate is then parsed, so a time ("12:30:45") or a version number stays as it is
    static readonly System.Text.RegularExpressions.Regex AddressCandidate = new(
        @"(?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?![\w]|\.\d)"
        + @"|(?<![\w:.])(?:[0-9A-Fa-f]{0,4}:){2,}(?:\d{1,3}(?:\.\d{1,3}){3}|[0-9A-Fa-f]{1,4})?(?!\w|\.\d)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// The text with every public IPv4 or IPv6 address replaced by <see cref="PublicAddress"/> (a port after it stays). Loopback,
    /// private (10/8, 172.16/12, 192.168/16), link-local, unique-local and unspecified addresses, and host names, stay as they are.
    /// </summary>
    public static string MaskAddresses(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOfAny(new[] { '.', ':' }) < 0) return text;
        return AddressCandidate.Replace(text, m =>
        {
            string v = m.Value;
            string tail = "";
            // "2001:db8::1: refused" - the colon after the address belongs to the sentence
            while (v.Length > 0 && v[^1] == ':' && !v.EndsWith("::", StringComparison.Ordinal)) { v = v[..^1]; tail += ":"; }
            return System.Net.IPAddress.TryParse(v, out var ip) && IsPublic(ip) ? PublicAddress + tail : m.Value;
        });
    }

    static bool IsPublic(System.Net.IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 4)
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && (b[1] & 0xF0) == 16) || (b[0] == 192 && b[1] == 168));
        if (System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.IPv6None) || ip.Equals(System.Net.IPAddress.IPv6Any)) return false;
        return !((b[0] == 0xFE && (b[1] & 0xC0) == 0x80) || (b[0] & 0xFE) == 0xFC);   // fe80::/10 link-local, fc00::/7 unique-local
    }

    /// <summary>A path's last name; none for a folder (a trailing separator) or a user's own folder (/home/name, C:\Users\name, /media/name).</summary>
    static string LastName(string path)
    {
        var parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || path.EndsWith('/') || path.EndsWith('\\')) return "";
        if (parts.Length >= 2 && (parts[^2].Equals("home", StringComparison.OrdinalIgnoreCase) || parts[^2].Equals("Users", StringComparison.OrdinalIgnoreCase) || parts[^2].Equals("media", StringComparison.OrdinalIgnoreCase))) return "";
        return parts[^1];
    }
}

/// <summary>
/// The newest log lines in a fixed ring (the engine logs from any thread, so a lock guards it). Adding stores the reference
/// of the line; nothing is formatted or copied until <see cref="Snapshot"/>.
/// </summary>
public sealed class LogTail
{
    readonly string[] ring;
    readonly object gate = new();
    int next, count;

    public LogTail(int capacity = 200) { ring = new string[capacity]; }

    public void Add(string line)
    {
        lock (gate)
        {
            ring[next] = line;
            next = (next + 1) % ring.Length;
            if (count < ring.Length) count++;
        }
    }

    /// <summary>The kept lines, oldest first.</summary>
    public List<string> Snapshot()
    {
        lock (gate)
        {
            var list = new List<string>(count);
            int start = (next - count + ring.Length) % ring.Length;
            for (int i = 0; i < count; i++) list.Add(ring[(start + i) % ring.Length]);
            return list;
        }
    }
}
