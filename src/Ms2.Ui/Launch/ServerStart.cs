using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ms2.Ui.Launch;

/// <summary>
/// What a client leaves for the one it starts in its place: the folder of game files for that run and the server to go on to. It is one
/// small file, named by a random word that alone stands in the new client's arguments, so no folder, name or address is in a list of
/// processes or in a log. The file is deleted when it is read: a start happens once, and a client that fails on it starts as always
/// the next time. It holds no account, password or ticket.
/// </summary>
public sealed class ServerStart
{
    /// <summary>The argument with the word.</summary>
    public const string Argument = "--server-start=";
    /// <summary>The file of a client that cannot start another one: the next start by hand takes it, for this long.</summary>
    const string ByHand = "next";
    public static readonly TimeSpan HandTime = TimeSpan.FromMinutes(10);
    /// <summary>Files nobody came for go after this long.</summary>
    static readonly TimeSpan Forgotten = TimeSpan.FromHours(1);

    [JsonPropertyName("folder")] public string Folder { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; }
    [JsonPropertyName("address")] public string Address { get; init; }
    /// <summary>The client that wrote it, 0 = not told.</summary>
    [JsonPropertyName("from")] public int From { get; init; }

    /// <summary>The server, null when the address is not one.</summary>
    [JsonIgnore] public ServerEntry Server => ServerAddress.TryName(Name, out string name, out _) && ServerAddress.TryParse(Address, out string host, out int port, out _) ? new(name, host, port) : null;

    static string PathOf(string dir, string word) => Path.Combine(dir, word + ".json");

    /// <summary>Writes the file into <paramref name="dir"/>; the word for <see cref="Argument"/>. Throws when it cannot be written.</summary>
    public string Leave(string dir)
    {
        string word = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Write(dir, word);
        return word;
    }

    /// <summary>Writes the file for a start by the player's own hand.</summary>
    public void LeaveForHand(string dir) => Write(dir, ByHand);

    void Write(string dir, string word)
    {
        Directory.CreateDirectory(dir);
        Ms2.Formats.Options.AtomicFile.Write(PathOf(dir, word), JsonSerializer.Serialize(this));
    }

    /// <summary>What was left for a client with these arguments, once; null = a start as always. A start that names a word or a server
    /// itself is not the one by hand that a client left something for.</summary>
    public static ServerStart Take(string dir, IEnumerable<string> args, DateTime utc)
    {
        if (!Directory.Exists(dir)) return null;
        var all = args.ToList();
        string given = all.LastOrDefault(a => a.StartsWith(Argument, StringComparison.Ordinal))?[Argument.Length..];
        // only a word as it was made: never a path
        bool none = given != null ? !(given.Length == 32 && given.All(char.IsAsciiHexDigitLower)) : all.Any(a => Starts(a, "--ticket=", "--ip="));
        ServerStart start = null;
        try
        {
            string path = PathOf(dir, given ?? ByHand);
            if (!none && File.Exists(path) && (given != null || utc - File.GetLastWriteTimeUtc(path) is var age && age < HandTime && age > -HandTime))
            {
                string text = File.ReadAllText(path);
                File.Delete(path);      // before it is used: one that stays would be taken again
                start = JsonSerializer.Deserialize<ServerStart>(text);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { start = null; }
        Sweep(dir, utc);
        return start?.Server == null ? null : start;
    }

    /// <summary>What nobody came for goes; a file that cannot is no matter of this start.</summary>
    static void Sweep(string dir, DateTime utc)
    {
        try
        {
            foreach (string old in Directory.GetFiles(dir, "*.json"))
                try { if (utc - File.GetLastWriteTimeUtc(old) > Forgotten) File.Delete(old); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The arguments of the new client: those of this one (without the program), and the word. A ticket and its server stay behind (the
    /// new client has its server, and a ticket is used once), and so does the word of the start before.
    /// </summary>
    public static string[] Arguments(IEnumerable<string> own, string word)
    {
        var all = own.ToList();
        bool addressed = all.Any(a => a.StartsWith("--ip=", StringComparison.Ordinal));
        var kept = all.Where(a => !Starts(a, "--ticket=", "--ip=", "--port=", Argument) && !(addressed && Starts(a, "--server-dialect="))).ToList();
        if (!kept.Contains("--") && !kept.Contains("++")) kept.Add("--");
        kept.Add(Argument + word);
        return kept.ToArray();
    }

    /// <summary>
    /// An argument as the engine has to get it on Windows. There a program gets one line and cuts it itself; the engine puts quotes around
    /// an argument with a blank or one of some signs, and leaves quotes and backslashes in it as they are. A folder that ends in a
    /// backslash would take the closing quote, and with it the word behind it.
    /// </summary>
    public static string ForWindows(string argument)
    {
        var s = new System.Text.StringBuilder();
        int slashes = 0;
        foreach (char c in argument)
        {
            if (c == '"') s.Append('\\', slashes + 1);        // those before a quote count twice, and one is the quote's own
            slashes = c == '\\' ? slashes + 1 : 0;
            s.Append(c);
        }
        bool quoted = argument.IndexOfAny(EngineQuotes) >= 0, own = !quoted && (argument.Length == 0 || argument.Contains('\t'));
        if (quoted || own) s.Append('\\', slashes);
        return own ? "\"" + s + "\"" : s.ToString();
    }

    /// <summary>The signs the engine quotes an argument for (OS_Windows::_quote_command_line_argument).</summary>
    static readonly char[] EngineQuotes = " &()[]{}^=;!'+,`~".ToCharArray();

    static bool Starts(string a, params string[] with) => with.Any(w => a.StartsWith(w, StringComparison.Ordinal));
}
