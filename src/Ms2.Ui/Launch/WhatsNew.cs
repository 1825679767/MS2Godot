using System.Text;

namespace Ms2.Ui.Launch;

/// <summary>
/// What the players read after an update (ours; the client has no such window). The notes are docs/whats-new.txt and come with the
/// build, never from the network. The newest version a player has seen is <c>[client] news_seen</c> in the user settings file.
/// </summary>
public static class WhatsNew
{
    public const string Section = QuickSetupPlan.Section, Key = Ms2.Formats.Options.ProfileParts.NewsSeenKey;
    /// <summary>The options' button that opens the window again.</summary>
    public const string ActionKey = "whats_new";
    const string File = "whats-new.txt";

    public readonly record struct Note(string English, string Korean)
    {
        public string Chinese { get; init; }
    }

    /// <summary>The notes of one version: its date, with a number behind it when the day had more than one.</summary>
    public sealed record Version(string Id, IReadOnlyList<Note> Notes)
    {
        public string Date => Id[..10];
    }

    static IReadOnlyList<Version> all;
    /// <summary>All versions of this build's notes, newest first.</summary>
    public static IReadOnlyList<Version> All => all ??= Parse(Text());
    public static string Newest => All.Count > 0 ? All[0].Id : "";

    internal static string Text()
    {
        using var s = typeof(WhatsNew).Assembly.GetManifestResourceStream(File) ?? throw new InvalidOperationException(File + " is not in the build");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>The versions to show by themselves at a start, newest first: those after the one the player saw last. Nobody has
    /// updated without a settings file; one that names no version is from before this window and gets the newest only.</summary>
    public static IReadOnlyList<Version> Due(IReadOnlyList<Version> all, bool hadSettingsFile, string seen)
    {
        var due = new List<Version>();
        if (!hadSettingsFile) return due;
        foreach (var v in all)
        {
            if (string.IsNullOrEmpty(seen)) { due.Add(v); break; }
            if (string.CompareOrdinal(v.Id, seen) > 0) due.Add(v);
        }
        return due;
    }

    /// <summary>Whether a start shows the window by itself: never without a display or over a run that a script plays.</summary>
    public static bool MayOpen(string scenePath, bool headless, bool scripted) => scenePath == LaunchRoute.FlowScene && !headless && !scripted;

    /// <summary>The state of the flow at which a start shows it.</summary>
    public enum Place { None, LauncherPage, CharacterSelect }

    /// <summary>Where a start shows it: over the launcher page, or at character select when the start has no such page. Never over the
    /// login, which a launcher's ticket does without the player.</summary>
    public static Place OpensAt(string scenePath, bool headless, bool scripted, LaunchMode mode) =>
        !MayOpen(scenePath, headless, scripted) ? Place.None : mode == LaunchMode.Launcher ? Place.LauncherPage : Place.CharacterSelect;

    /// <summary>Reads the notes' file; a line that does not belong in it throws, so a slip shows in the tests.</summary>
    public static List<Version> Parse(string text)
    {
        var versions = new List<Version>();
        List<Note> notes = null;
        string english = null;
        int n = 0;
        foreach (var raw in text.Split('\n'))
        {
            n++;
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.StartsWith("ko: ", StringComparison.Ordinal) && english != null)
            {
                notes.Add(new Note(english, Letters(line[4..])));
                english = null;
                continue;
            }
            if (english != null) throw new FormatException($"line {n}: the note before it has no Korean line");
            if (line.StartsWith("zh: ", StringComparison.Ordinal) && notes is { Count: > 0 } && notes[^1].Chinese == null)
            {
                notes[^1] = notes[^1] with { Chinese = line[4..] };
                continue;
            }
            if (line.StartsWith("en: ", StringComparison.Ordinal) && notes != null) english = line[4..];
            else if (line[0] == '[' && line[^1] == ']' && IsId(line[1..^1])) versions.Add(new Version(line[1..^1], notes = new List<Note>()));
            else throw new FormatException($"line {n}: '{line}'");
        }
        if (english != null) throw new FormatException("the last note has no Korean line");
        return versions;
    }

    /// <summary>yyyy-MM-dd, or with .2 to .9 behind it: so versions sort as texts.</summary>
    static bool IsId(string s) =>
        (s.Length == 10 || s.Length == 12 && s[10] == '.' && s[11] is >= '2' and <= '9')
        && DateOnly.TryParseExact(s[..10], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

    /// <summary>The letters of the \uXXXX in a text.</summary>
    static string Letters(string s)
    {
        var b = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\') { b.Append(s[i]); continue; }
            if (i + 6 > s.Length || s[i + 1] != 'u' || !ushort.TryParse(s.AsSpan(i + 2, 4), System.Globalization.NumberStyles.AllowHexSpecifier, null, out ushort c))
                throw new FormatException($"'{s}': no letter at {i}");
            b.Append((char)c);
            i += 5;
        }
        return b.ToString();
    }
}
