using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ms2.Ui.Launch;

/// <summary>
/// One server the launcher's list keeps: a name to show and the login server's address as host:port. The address is
/// validated when the entry is made, so every entry the store holds is connectable.
/// </summary>
public sealed record ServerEntry(string Name, string Host, int Port)
{
    /// <summary>Which game the server runs, as its last answer said; the list learns it from the server, the player never sets it.</summary>
    public ServerKind Kind { get; init; }
    /// <summary>When the player last connected to it (UTC), null = never.</summary>
    public DateTime? LastUsed { get; init; }
    /// <summary>The folder of game files it is played with, null = the one every server uses.</summary>
    public string Files { get; init; }
    /// <summary>The player connects although the game files are of the other version.</summary>
    public bool AnyFiles { get; init; }
    /// <summary>What the file says of it that this version does not know: written back as it was. Null = nothing.</summary>
    internal Dictionary<string, JsonElement> Unknown { get; init; }
    /// <summary>What the file says of the game and the last connection when this version cannot read that; written back as well.</summary>
    internal string GameText { get; init; }
    internal string LastUsedText { get; init; }
    /// <summary>The entry's number in this run: it stays the same when the entry is changed or stands elsewhere in the list.</summary>
    internal int Id { get; init; }

    /// <summary>The address as the list shows it and the store saves it.</summary>
    public string Address => Host + ":" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Which game a login server runs: the Korean one or the global one. <see cref="Chinese"/> is said of game files only: no server
/// is known to speak that version's protocol, so none is ever told apart as one.</summary>
public enum ServerKind { Unknown, Korean, Global, Chinese }

/// <summary>
/// A login server address, "host:port", for the launcher's text fields. The host is a host name or an IPv4 literal;
/// the port is a whole number from 1 to 65535. Kept here, free of Godot, so the tests can cover every rejected case.
/// </summary>
public static class ServerAddress
{
    public const int MinPort = 1, MaxPort = 65535;

    /// <summary>
    /// Parses <paramref name="text"/>. False with the key of a text (<see cref="LaunchText"/>) for the field on the caller's screen when the text is not a
    /// usable address; nothing is guessed.
    /// </summary>
    public static bool TryParse(string text, out string host, out int port, out string problem)
    {
        host = "";
        port = 0;
        problem = null;
        string t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            problem = LaunchText.NoAddress;
            return false;
        }
        int colon = t.LastIndexOf(':');
        if (colon < 0 || t.IndexOf(':') != colon)
        {
            problem = LaunchText.OneColon;
            return false;
        }
        string h = t[..colon].Trim();
        string p = t[(colon + 1)..].Trim();
        if (h.Length == 0)
        {
            problem = LaunchText.NoHost;
            return false;
        }
        if (h.Any(char.IsWhiteSpace))
        {
            problem = LaunchText.HostSpaces;
            return false;
        }
        if (!int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value)
            || value < MinPort || value > MaxPort)
        {
            problem = LaunchText.BadPort;
            return false;
        }
        host = h;
        port = value;
        return true;
    }

    /// <summary>A name for the list: one line, not empty, trimmed.</summary>
    public static bool TryName(string text, out string name, out string problem)
    {
        name = string.Concat((text ?? "").Select(c => Breaks(c) ? ' ' : c)).Trim();
        problem = name.Length == 0 ? LaunchText.NoName : null;
        return problem == null;
    }

    /// <summary>Line ends and other control characters, and the marks that turn the writing direction of what follows.</summary>
    static bool Breaks(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069');
}

/// <summary>
/// The launcher's saved server list: user://servers.json (the caller gives the path, so tests use their own). A missing
/// file is an empty list; a file that does not parse is an empty list too, never an exception. A row this version cannot use (an
/// address of another form, a newer client's) is not shown and stays in the file as it is. Another client may write the file while
/// this one runs: <see cref="Save"/> takes over what that one changed. The file holds no account and no password.
/// </summary>
public sealed class ServerList
{
    public const string DefaultFileName = "servers.json";

    /// <summary>What the file holds, in the order the list shows.</summary>
    public sealed class FileFormat
    {
        [JsonPropertyName("servers")] public List<JsonElement> Servers { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> Unknown { get; set; }
    }

    public sealed class FileEntry
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("address")] public string Address { get; set; }
        [JsonPropertyName("game"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Game { get; set; }
        [JsonPropertyName("last_used"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string LastUsed { get; set; }
        // an older client keeps these two as they are, and uses the folder of all servers; a newer one's other form of them stays too
        [JsonPropertyName(FilesName), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? Files { get; set; }
        [JsonPropertyName(AnyFilesName), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? AnyFiles { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> Unknown { get; set; }
    }

    const string FilesName = "files", AnyFilesName = "any_files";

    static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    readonly List<ServerEntry> entries = new();
    public IReadOnlyList<ServerEntry> Entries => entries;
    public int Count => entries.Count;

    /// <summary>What the file holds beside the servers that this version does not know: a newer one's, written back.</summary>
    Dictionary<string, JsonElement> unknown;
    /// <summary>The rows this version cannot use, written back behind the others.</summary>
    List<JsonElement> unread = new();

    /// <summary>The file as this list last read or wrote it, null = there was none, and the entries it held.</summary>
    string knownText;
    List<ServerEntry> known = new();
    int ids;

    /// <summary>The file the list came from did not read at all: <see cref="Save"/> keeps a copy of it.</summary>
    string damagedPath;
    /// <summary>The file is there and could not be read: <see cref="Save"/> does not write over it.</summary>
    string unreadPath;

    /// <summary>What the system said about the last <see cref="Save"/> that failed.</summary>
    public string SaveError { get; private set; }

    /// <summary>Reads the list at <paramref name="path"/>; every failure gives an empty list.</summary>
    public static ServerList Load(string path)
    {
        var list = new ServerList();
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return list;
            list.knownText = File.ReadAllText(path);
            if (!list.Read(list.knownText)) list.damagedPath = path;
            list.known = new(list.entries);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { list.unreadPath = path; }
        return list;
    }

    /// <summary>Takes the entries of a file's text. False, with nothing taken, when it is not a server list (truncated, edited by hand).</summary>
    bool Read(string text)
    {
        FileFormat file = null;
        try { file = JsonSerializer.Deserialize<FileFormat>(text); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { }
        if (file?.Servers == null) return false;
        unknown = file.Unknown;
        foreach (var given in file.Servers)
        {
            FileEntry row = null;
            try { row = given.Deserialize<FileEntry>(); }
            catch (Exception e) when (e is JsonException or NotSupportedException) { }
            if (row == null || !ServerAddress.TryName(row.Name, out string name, out _) || !ServerAddress.TryParse(row.Address, out var host, out int port, out _))
            {
                unread.Add(given);
                continue;
            }
            string files = null;
            if (row.Files is { ValueKind: JsonValueKind.String } own) files = string.IsNullOrWhiteSpace(own.GetString()) ? null : own.GetString();
            else if (row.Files is { } form) (row.Unknown ??= new())[FilesName] = form;
            if (row.AnyFiles is { ValueKind: not (JsonValueKind.True or JsonValueKind.False) } any) (row.Unknown ??= new())[AnyFilesName] = any;
            entries.Add(new ServerEntry(name, host, port)
            {
                Kind = KindOf(row.Game), GameText = row.Game, LastUsed = TimeOf(row.LastUsed), LastUsedText = row.LastUsed, Unknown = row.Unknown, Id = ids++,
                Files = files, AnyFiles = row.AnyFiles is { ValueKind: JsonValueKind.True },
            });
        }
        return true;
    }

    /// <summary>Writes the list, whole or not at all, with what another client wrote since it was read; a file that did not read is copied
    /// beside it first. False with the key of a text when the file cannot be written, or was there and could not be read (the caller shows it).</summary>
    public bool Save(string path, out string problem)
    {
        problem = null;
        try
        {
            if (path == unreadPath)
            {
                problem = LaunchText.NotRead;
                return false;
            }
            string now = File.Exists(path) ? File.ReadAllText(path) : null;
            if (now != null && now != knownText)
            {
                var other = new ServerList();
                if (other.Read(now)) { Join(other); damagedPath = null; } else damagedPath = path;
            }
            var file = new FileFormat { Unknown = unknown, Servers = entries.Select(e => JsonSerializer.SerializeToElement(RowOf(e))).Concat(unread).ToList() };
            if (path == damagedPath && now != null) Ms2.Formats.Options.AtomicFile.KeepDamaged(path);
            string text = JsonSerializer.Serialize(file, WriteOptions);
            Ms2.Formats.Options.AtomicFile.Write(path, text);
            damagedPath = null;
            (knownText, known) = (text, new(entries));
            return true;
        }
        catch (Exception e)
        {
            problem = LaunchText.NotSaved;
            SaveError = e.Message;
            return false;
        }
    }

    static FileEntry RowOf(ServerEntry e) => new()
    {
        Name = e.Name, Address = e.Address, Game = GameOf(e.Kind) ?? e.GameText, Unknown = Without(Without(e.Unknown, FilesName, e.Files != null), AnyFilesName, e.AnyFiles),
        Files = e.Files == null ? null : JsonSerializer.SerializeToElement(e.Files), AnyFiles = e.AnyFiles ? JsonSerializer.SerializeToElement(true) : null,
        LastUsed = e.LastUsed?.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture) ?? e.LastUsedText,
    };

    /// <summary>The unknown values without one this version writes itself now.</summary>
    static Dictionary<string, JsonElement> Without(Dictionary<string, JsonElement> values, string name, bool written) =>
        written && values?.ContainsKey(name) == true ? values.Where(v => v.Key != name).ToDictionary(v => v.Key, v => v.Value) : values;

    /// <summary>
    /// The file holds another list than this one read or wrote: another client changed it. What was changed here stays, everything else is
    /// as the other one left it. A row it removed goes here too, unless this one changed or used that server since.
    /// </summary>
    void Join(ServerList other)
    {
        var theirs = new List<ServerEntry>(other.entries);
        var same = new Dictionary<int, ServerEntry>();
        // the file has no numbers for its rows: the same row is the one with the same name and address, else the same address, else the same name
        foreach (var alike in new Func<ServerEntry, ServerEntry, bool>[] { (a, b) => SameServer(a, b) && a.Name == b.Name, SameServer, (a, b) => a.Name == b.Name })
            foreach (var was in known)
            {
                if (same.ContainsKey(was.Id) || theirs.FindIndex(t => alike(was, t)) is not (>= 0 and var at)) continue;
                same[was.Id] = theirs[at];
                theirs.RemoveAt(at);
            }
        foreach (var was in known)
        {
            int at = entries.FindIndex(e => e.Id == was.Id);
            if (at < 0) continue;       // removed here
            var mine = entries[at];
            bool changed = mine.Name != was.Name || !SameServer(mine, was), files = mine.Files != was.Files || mine.AnyFiles != was.AnyFiles;
            if (!same.TryGetValue(was.Id, out var their))
            {
                if (!changed && !files && mine.LastUsed == was.LastUsed) entries.RemoveAt(at);
                continue;
            }
            var joined = changed ? mine with { Unknown = their.Unknown } : their with { Id = mine.Id };
            joined = files ? joined with { Files = mine.Files, AnyFiles = mine.AnyFiles } : joined with { Files = their.Files, AnyFiles = their.AnyFiles };
            // what was learned belongs to the address
            if (!changed && SameServer(mine, their) && mine.Kind != was.Kind) joined = joined with { Kind = mine.Kind };
            if (SameServer(mine, their) && Later(mine.LastUsed, their.LastUsed) is { } used) joined = joined with { LastUsed = used };
            entries[at] = joined;
        }
        foreach (var added in theirs) entries.Add(added with { Id = ids++ });
        (unknown, unread) = (other.unknown, other.unread);
    }

    static bool SameServer(ServerEntry a, ServerEntry b) => a.Port == b.Port && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase);
    static DateTime? Later(DateTime? a, DateTime? b) => a == null || b > a ? b : a;

    static string GameOf(ServerKind kind) => kind switch { ServerKind.Korean => "korean", ServerKind.Global => "global", _ => null };
    static ServerKind KindOf(string game) => game switch { "korean" => ServerKind.Korean, "global" => ServerKind.Global, _ => ServerKind.Unknown };
    static DateTime? TimeOf(string text) => DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    internal int IndexOf(int id) => entries.FindIndex(e => e.Id == id);

    /// <summary>The entry the player connected to last, -1 when there is none.</summary>
    public int LastUsed
    {
        get
        {
            int last = -1;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].LastUsed is { } t && (last < 0 || t > entries[last].LastUsed)) last = i;
            return last;
        }
    }

    public void Use(int index, DateTime utc) => entries[index] = entries[index] with { LastUsed = utc };

    /// <summary>Whether the entry's kind is new.</summary>
    public bool Learn(int index, ServerKind kind)
    {
        if (kind == ServerKind.Unknown || entries[index].Kind == kind) return false;
        entries[index] = entries[index] with { Kind = kind, AnyFiles = false };
        return true;
    }

    /// <summary>Gives the entry its own folder of game files, null = the one of all servers.</summary>
    public void UseFiles(int index, string folder)
    {
        if (entries[index].Files != folder) entries[index] = entries[index] with { Files = folder, AnyFiles = false };
    }

    /// <summary>The folder of the server at this address, null = the one of all servers; of several entries the one used last counts.</summary>
    public string FilesOf(string host, int port) =>
        entries.Where(e => e.Port == port && string.Equals(e.Host, host, StringComparison.OrdinalIgnoreCase)).MaxBy(e => e.LastUsed ?? DateTime.MinValue)?.Files;

    /// <summary>The player connects to it with files of the other version, and is not asked again.</summary>
    public void AllowFiles(int index) => entries[index] = entries[index] with { AnyFiles = true };

    /// <summary>The file could not be read, or not as a list: its servers are not known here.</summary>
    public bool Lost => damagedPath != null || unreadPath != null;

    /// <summary>Appends a checked entry. False with the key of a text (<see cref="LaunchText"/>) when the name or the address is not usable.</summary>
    public bool Add(string name, string address, out string problem)
    {
        if (!TryEntry(name, address, out var entry, out problem)) return false;
        entries.Add(entry with { Id = ids++ });
        return true;
    }

    /// <summary>Replaces the entry at <paramref name="index"/>, checked as <see cref="Add"/> checks.</summary>
    public bool Edit(int index, string name, string address, out string problem)
    {
        problem = null;
        if (index < 0 || index >= entries.Count) { problem = LaunchText.Gone; return false; }
        if (!TryEntry(name, address, out var entry, out problem)) return false;
        // another address is another server: what was learned of the old one goes
        var old = entries[index];
        entries[index] = old.Host == entry.Host && old.Port == entry.Port ? old with { Name = entry.Name } : entry with { Unknown = old.Unknown, Id = old.Id, Files = old.Files };
        return true;
    }

    /// <summary>Drops the entry at <paramref name="index"/>; false when it is not there any more.</summary>
    public bool RemoveAt(int index)
    {
        if (index < 0 || index >= entries.Count) return false;
        entries.RemoveAt(index);
        return true;
    }

    static bool TryEntry(string name, string address, out ServerEntry entry, out string problem)
    {
        entry = null;
        if (!ServerAddress.TryName(name, out string clean, out problem)) return false;
        if (!ServerAddress.TryParse(address, out string host, out int port, out problem)) return false;
        entry = new ServerEntry(clean, host, port);
        return true;
    }
}
