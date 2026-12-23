using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Ms2.Ui.DebugInfo;

namespace Ms2.Ui;

/// <summary>
/// Port extension, for the crash report: takes what is private out of a text that players attach to a public issue
/// (<see cref="CrashMarker.LastCrashLogName"/>). Paths are cut to their last name and public addresses masked
/// (<see cref="DebugInfoText.MaskPrivate"/>), a line that names a credential is left out, and the user's name, the computer's
/// name, the own character names and the servers become a mark. The names and servers are those the log itself tells
/// (<see cref="Learn"/>): the run that knew them is over.
/// </summary>
public sealed class CrashLogText
{
    public const string UserMark = "<user>", ComputerMark = "<computer>", CharacterMark = "<character>", TextMark = "<text>";
    const string LeftOut = " (message left out)";

    /// <summary>A longer line is cut before it is looked at.</summary>
    const int MaxLine = 2000;

    readonly string home;
    readonly List<(Regex Name, string Mark)> own = new();
    readonly HashSet<string> names = new(StringComparer.Ordinal), servers = new(StringComparer.OrdinalIgnoreCase);
    Regex serverPattern;
    bool learned;

    public CrashLogText() : this(System.Environment.UserName, System.Environment.MachineName, System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile)) { }

    internal CrashLogText(string user, string computer, string homeFolder)
    {
        home = homeFolder is { Length: > 3 } ? homeFolder.TrimEnd('/', '\\') : null;
        Own(user, UserMark, RegexOptions.IgnoreCase);
        Own(computer, ComputerMark, RegexOptions.IgnoreCase);
    }

    void Own(string name, string mark, RegexOptions options)
    {
        if (name is { Length: > 1 }) own.Add((new Regex(@"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", options | RegexOptions.CultureInvariant), mark));
    }

    // the engine's log puts "[2026-12-22 18:00:00.123] " before a line
    const string Stamp = @"(?:\[[\d\-]+ [\d:.]+\] )?";

    // the game's log lines that name an own character (LiveSession: the login, the character list, the own body in a field)
    static readonly Regex NameList = new(@"\d+ character\(s\): (.+)$", RegexOptions.CultureInvariant);
    static readonly Regex OneName = new(
        @"live: (?:character (?:created|deleted): (?<n>.+) id -?\d+$|rename of -?\d+ to '(?<n>.*?)': |delete pending for (?<n>.+), until |delete of (?<n>.+) cancelled$|\w+ of (?<n>.+) refused: |FieldAddUser object -?\d+ SELF char -?\d+ '(?<n>.*)' pos )",
        RegexOptions.CultureInvariant);

    // the lines that name a server, and the way .NET names one it cannot reach
    static readonly Regex Server = new(
        @"live: (?:GameToGame (?:to|connects to|restores saved server address)|GameToLogin to|return connects to|game entry connects to|web host) (?<s>[^\s,]+)|\bUnspecified/(?<s>[^\s:/]+:\d+)",
        RegexOptions.CultureInvariant);

    /// <summary>Takes the names and servers a line tells; every line of the log goes through here before the first <see cref="Line"/>.</summary>
    public void Learn(string line)
    {
        if (line.Length > MaxLine) line = line[..MaxLine];
        if (NameList.Match(line) is { Success: true } l) foreach (var n in l.Groups[1].Value.Split(", ")) AddName(n);
        if (OneName.Match(line) is { Success: true } o) AddName(o.Groups["n"].Value);
        if (Server.Match(line) is { Success: true } s) learned |= servers.Add(s.Groups["s"].Value.TrimEnd('.', ':'));
    }

    void AddName(string name)
    {
        name = name.Trim();
        if (names.Add(name)) Own(name, CharacterMark, RegexOptions.None);
    }

    // a line of a stack: "   at Type.Method(...)", the engine's "at: file" and "[3] Type.Method(...)". Names of code, which the
    // credential filter would take for secrets ("CancellationToken")
    static readonly Regex Code = new("^" + Stamp + @"\s*(?:at:? |\[\d+\] )[^=]*\(", RegexOptions.CultureInvariant);

    // what stands before a message: who reports it and the type of the exception, never a value
    static readonly Regex Head = new(
        "^" + Stamp + @"\s*(?<h>(?:(?:ERROR:|WARNING:|Unhandled exception\.|Fatal error\.|Process terminated\.|Exception Info:|--->) ?)*(?:[A-Za-z_][\w.+`]*(?:Exception|Error)\b)?)",
        RegexOptions.CultureInvariant);

    /// <summary>Whether the line is a stack's.</summary>
    internal static bool IsCode(string line) => Code.IsMatch(line);

    /// <summary>The line without what is private; null when it is left out.</summary>
    public string Line(string line)
    {
        line = line.TrimEnd();
        if (line.Length > MaxLine) line = line[..MaxLine] + "...";
        if (line.Length == 0) return line;
        if (!IsCode(line) && DebugInfoText.CarriesCredential(line))
        {
            var head = Head.Match(line);
            return head.Groups["h"].Length == 0 ? null : head.Value.TrimEnd() + LeftOut;
        }
        return Names(line);
    }

    /// <summary>A line of a system tool or of the engine's crash record, whose form is known: only its names and paths can be
    /// private. <see cref="Line"/> would leave out a library such as "libsecret" for its name.</summary>
    public string Names(string line)
    {
        // the home folder first, whole: the last name of "C:\Users\John Smith" would keep the part after the space
        if (home != null) line = line.Replace(home, "/home/user", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        if (learned) (serverPattern, learned) = (DebugInfoText.ServerPattern(servers), false);
        if (serverPattern != null) line = serverPattern.Replace(line, DebugInfoText.ServerMark);
        line = DebugInfoText.MaskPrivate(line);
        foreach (var (name, mark) in own) line = name.Replace(line, mark);
        return line;
    }

    // 'text' or "text" in an exception's message: a value of the run ("The given key 'name' was not present"). A number, a file or
    // type name and the name of a parameter or an object stay: they are the program's own.
    static readonly Regex Quoted = new(@"(?<!\bParameter )(?<!\bObject name: )(?<!\w)(['""])(?!\d+\1|<|[\w+`]+(?:\.[\w+`]+)+\1)(?:[^'""]+)\1(?!\w)", RegexOptions.CultureInvariant);

    /// <summary>A line of the runtime's last words: as <see cref="Line"/>, and without the values an exception's message quotes.</summary>
    public string Words(string line)
    {
        string safe = Line(line);
        return safe == null || IsCode(safe) ? safe : Quoted.Replace(safe, "$1" + TextMark + "$1");
    }

    // ---- the log ----

    internal const int HeadBytes = 1024 * 1024, TailBytes = 4 * HeadBytes;

    /// <summary>The log of a run without what is private. Of a log of over five megabytes the first and the last part.</summary>
    public string Log(string raw)
    {
        var lines = raw.Split('\n');
        foreach (var l in lines) Learn(l);
        var sb = new StringBuilder(raw.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            string safe = Line(lines[i]);
            if (safe != null) sb.Append(safe).Append(i == lines.Length - 1 ? "" : "\n");
        }
        return sb.ToString();
    }

    /// <summary>A file's text; of one longer than both parts, its first and its last bytes with a line between that tells it.</summary>
    internal static string Read(string path, int head = HeadBytes, int tail = TailBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = fs.Length;
        if (length <= (long)head + tail) return new StreamReader(fs, Encoding.UTF8).ReadToEnd();
        string first = Part(fs, 0, head), last = Part(fs, length - tail, tail);
        int end = first.LastIndexOf('\n'), start = last.IndexOf('\n');
        return first[..(end + 1)] + $"... ({length - head - tail} bytes of the log left out here)\n" + last[(start + 1)..];
    }

    static string Part(FileStream fs, long from, int count)
    {
        fs.Seek(from, SeekOrigin.Begin);
        var bytes = new byte[count];
        return Encoding.UTF8.GetString(bytes, 0, fs.ReadAtLeast(bytes, count, throwOnEndOfStream: false));
    }
}
