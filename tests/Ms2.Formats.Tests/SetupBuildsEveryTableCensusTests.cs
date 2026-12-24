using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every table read through the install's cache (CacheStore.Load and Get: without a current file they parse the client's
/// files and write one, on the thread that asked) is built by the setup step (game/scripts/DataCache.cs, CacheStore.Ensure on
/// a worker), so the first open of a window in the first session of a new build costs what every open costs. A table whose
/// file depends on the language is built in BuildLanguage, which a language chosen in the session runs as well. The scan
/// reads the sources: a table added with a read and without its build fails here by its name.
/// </summary>
public class SetupBuildsEveryTableCensusTests
{
    const string Setup = "game/scripts/DataCache.cs";

    /// <summary>A static method that builds a piece (holds its Ensure): its class, its name, its parameters, the piece.</summary>
    sealed record Builder(string File, string Class, string Method, string Parameters, string Piece);

    static readonly Regex Read = new(
        @"CacheStore\.Load(?:<[^()]*?>)?\(\s*\w+,\s*(?<piece>""[^""]+""|\w+(?:\(\w*\))?)\s*,"
        + @"|\b(?:cache|store|Store)\.Get(?:<[^()]*?>)?\(\s*(?<piece>""[^""]+""|\w+(?:\(\w*\))?)\s*,"
        // the two wrappers: GameTables.Piece and ItemOptionTables.FromStore
        + @"|(?<![\w.])Piece\((?<piece>""[^""]+"")\s*,|(?<![\w.])FromStore\(store, (?<piece>\w+Piece),", RegexOptions.Compiled);
    static readonly Regex Ensure = new(@"\b(?:cache|store|Store)\.Ensure(?:<[^()]*?>)?\(\s*(?<piece>""[^""]+""|\w+(?:\(\w*\))?)\s*,", RegexOptions.Compiled);
    static readonly Regex Method = new(@"\bstatic\s+[\w<>\[\],. ?]+?\s(?<name>\w+)(?:<\w+>)?\((?<args>[^()]*(?:\([^()]*\)[^()]*)*)\)\s*(?=\{|=>)", RegexOptions.Compiled);
    // the file's own types (at the line's start), not the ones nested in them
    static readonly Regex Class = new(@"^(?:[a-z]+ )*(?:class|struct|record) (?<name>\w+)", RegexOptions.Compiled | RegexOptions.Multiline);

    static readonly Lazy<Dictionary<string, string>> Sources = new(() =>
    {
        string root = Root();
        return new[] { "src", "game" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Name: Path.GetRelativePath(root, f).Replace('\\', '/'), Path: f))
            .Where(f => !f.Name.StartsWith("game/tests/") && !f.Name.StartsWith("game/.godot/") && !f.Name.Contains("/obj/") && !f.Name.Contains("/bin/")
                        && f.Name != "src/Ms2.Formats/Cache/CacheStore.cs")
            .Select(f => (f.Name, Text: File.ReadAllText(f.Path)))
            .Where(f => f.Name == Setup || f.Text.Contains("CacheStore"))
            .ToDictionary(f => f.Name, f => Regex.Replace(f.Text, @"(?m)//.*$", ""));
    });

    static string Root()
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, Setup))) return d.FullName;
        throw new DirectoryNotFoundException(Setup);
    }

    static string PieceName(string arg) => Regex.Replace(arg, @"\(\w*\)$", "()");

    static List<Builder> Builders() => Sources.Value.Where(f => f.Key != Setup).SelectMany(f => Ensure.Matches(f.Value).Select(m =>
    {
        var method = Method.Matches(f.Value).LastOrDefault(x => x.Index < m.Index);
        string owner = Class.Matches(f.Value).LastOrDefault(x => x.Index < m.Index)?.Groups["name"].Value;
        return new Builder(f.Key, owner, method?.Groups["name"].Value, method?.Groups["args"].Value ?? "", PieceName(m.Groups["piece"].Value));
    })).ToList();

    /// <summary>The builders the setup step reaches: called as Class.Method in its file, or from a builder it reaches.</summary>
    static List<Builder> Reached(string setupText, List<Builder> all)
    {
        var reached = new List<Builder>();
        for (bool more = true; more;)
        {
            var next = all.Where(b => !reached.Contains(b) && (Calls(setupText, b, own: false)
                || reached.Any(r => Calls(Sources.Value[r.File], b, own: r.File == b.File)))).ToList();
            reached.AddRange(next);
            more = next.Count > 0;
        }
        return reached;
    }

    static bool Calls(string text, Builder b, bool own) =>
        Regex.IsMatch(text, $@"\b{b.Class}\.{b.Method}\(") || (own && Regex.IsMatch(text, $@"[=(|]\s*{b.Method}\(packs"));

    [Test]
    public void EveryCachedTable_IsBuiltBySetup()
    {
        var reached = Reached(Sources.Value[Setup], Builders());
        var reads = Sources.Value.SelectMany(f => Read.Matches(f.Value)
            .Select(m => (File: f.Key, Piece: PieceName(m.Groups["piece"].Value)))).Where(r => r.Piece is not ("name" or "piece")).Distinct().ToList();
        // ("name" and "piece" are the wrappers' own parameters) the scan sees them: the tables of today are at least these
        Assert.That(reads.Count, Is.GreaterThanOrEqualTo(24), string.Join("\n", reads));
        var missing = reads.Where(r => !reached.Any(b => b.Piece == r.Piece && b.File == r.File)).Select(r => $"{r.File}: {r.Piece}").ToList();
        Assert.That(missing, Is.Empty, "read through the cache, but the setup step does not build it: the first use in a new build's "
            + "first session parses it and writes its file on the thread that asks. Add its build to DataCache.Build (or BuildLanguage).");
    }

    [Test]
    public void ATableOfALanguage_IsBuiltWithTheLanguage()
    {
        string setup = Sources.Value[Setup];
        int at = setup.IndexOf("static void BuildLanguage(", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0), "DataCache.BuildLanguage: the tables a language chosen in the session needs");
        string body = setup[at..(setup.IndexOf("\n    }", at, StringComparison.Ordinal))];
        var all = Builders();
        var needed = Reached(setup, all).Where(b => Regex.IsMatch(b.Parameters, @"\blanguages?\b")).ToList();
        Assert.That(needed.Count, Is.GreaterThanOrEqualTo(6), string.Join("\n", needed));
        var inLanguage = Reached(body, all);
        Assert.That(needed.Except(inLanguage).Select(b => $"{b.File}: {b.Class}.{b.Method} ({b.Piece})"), Is.Empty,
            "its file depends on the language: a language chosen in the session would parse it on its first use");
    }
}
