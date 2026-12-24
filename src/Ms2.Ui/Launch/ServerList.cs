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
    /// <summary>What the file says of it that this version does not know: written back as it was. Null = nothing.</summary>
    internal Dictionary<string, JsonElement> Unknown { get; init; }

    /// <summary>The address as the list shows it and the store saves it.</summary>
    public string Address => Host + ":" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Which game a login server runs: the Korean one or the global one.</summary>
public enum ServerKind { Unknown, Korean, Global }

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

    /// <summary>A name for the list: not empty, trimmed.</summary>
    public static bool TryName(string text, out string name, out string problem)
    {
        name = (text ?? "").Trim();
        problem = name.Length == 0 ? LaunchText.NoName : null;
        return problem == null;
    }
}

/// <summary>
/// The launcher's saved server list: user://servers.json (the caller gives the path, so tests use their own). A missing
/// file is an empty list; a file that does not parse is an empty list too, never an exception. Entries whose address no
/// longer parses are dropped on load. The file holds no account and no password.
/// </summary>
public sealed class ServerList
{
    public const string DefaultFileName = "servers.json";

    /// <summary>What the file holds, in the order the list shows.</summary>
    public sealed class FileFormat
    {
        [JsonPropertyName("servers")] public List<FileEntry> Servers { get; set; } = new();
        [JsonExtensionData] public Dictionary<string, JsonElement> Unknown { get; set; }
    }

    public sealed class FileEntry
    {
        [JsonPropertyName("name")] public string Name { get; set; }
        [JsonPropertyName("address")] public string Address { get; set; }
        [JsonPropertyName("game"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Game { get; set; }
        [JsonPropertyName("last_used"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string LastUsed { get; set; }
        [JsonExtensionData] public Dictionary<string, JsonElement> Unknown { get; set; }
    }

    static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    readonly List<ServerEntry> entries = new();
    public IReadOnlyList<ServerEntry> Entries => entries;
    public int Count => entries.Count;

    /// <summary>What the file holds beside the servers that this version does not know: a newer one's, written back.</summary>
    Dictionary<string, JsonElement> unknown;

    /// <summary>The file the list came from did not read whole: <see cref="Save"/> keeps a copy of it.</summary>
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
            var file = JsonSerializer.Deserialize<FileFormat>(File.ReadAllText(path));
            if (file?.Servers == null) { list.damagedPath = path; return list; }
            list.unknown = file.Unknown;
            foreach (var row in file.Servers)
            {
                string name = (row?.Name ?? "").Trim();
                if (row == null || name.Length == 0 || !ServerAddress.TryParse(row.Address, out var host, out int port, out _))
                {
                    list.damagedPath = path;   // the row is not shown, and the next save writes only the rows that are
                    continue;
                }
                list.entries.Add(new ServerEntry(name, host, port) { Kind = KindOf(row.Game), LastUsed = TimeOf(row.LastUsed), Unknown = row.Unknown });
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { list.unreadPath = path; }
        catch (Exception)
        {
            // a truncated or hand-edited file starts the list empty, as a missing one does
            list.entries.Clear();
            list.damagedPath = path;
        }
        return list;
    }

    /// <summary>Writes the list, whole or not at all; a file that did not read whole is copied beside it first. False with the
    /// key of a text when the file cannot be written, or was there and could not be read (the caller shows it).</summary>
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
            var file = new FileFormat
            {
                Unknown = unknown,
                Servers = entries.Select(e => new FileEntry
                {
                    Name = e.Name, Address = e.Address, Game = GameOf(e.Kind), Unknown = e.Unknown,
                    LastUsed = e.LastUsed?.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                }).ToList(),
            };
            if (path == damagedPath && File.Exists(path)) Ms2.Formats.Options.AtomicFile.KeepDamaged(path);
            Ms2.Formats.Options.AtomicFile.Write(path, JsonSerializer.Serialize(file, WriteOptions));
            damagedPath = null;
            return true;
        }
        catch (Exception e)
        {
            problem = LaunchText.NotSaved;
            SaveError = e.Message;
            return false;
        }
    }

    static string GameOf(ServerKind kind) => kind switch { ServerKind.Korean => "korean", ServerKind.Global => "global", _ => null };
    static ServerKind KindOf(string game) => game switch { "korean" => ServerKind.Korean, "global" => ServerKind.Global, _ => ServerKind.Unknown };
    static DateTime? TimeOf(string text) => DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : null;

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
        entries[index] = entries[index] with { Kind = kind };
        return true;
    }

    /// <summary>Appends a checked entry. False with the key of a text (<see cref="LaunchText"/>) when the name or the address is not usable.</summary>
    public bool Add(string name, string address, out string problem)
    {
        if (!TryEntry(name, address, out var entry, out problem)) return false;
        entries.Add(entry);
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
        entries[index] = old.Host == entry.Host && old.Port == entry.Port ? old with { Name = entry.Name } : entry with { Unknown = old.Unknown };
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
