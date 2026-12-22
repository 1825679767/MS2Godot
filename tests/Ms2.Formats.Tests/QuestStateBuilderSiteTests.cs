using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The quest start rules' inputs (CQuestManager's vfunc_o10_ row, questmanager_2.cpp:398-560) come from one builder,
/// LiveSession.QuestStartState. A state made by hand misses the inputs its author did not think of, their rules answer "unknown" and the
/// quests are never offered: the alliance officer's window had no fame grade, so its fame quests were missing.
/// </summary>
public class QuestStateBuilderSiteTests
{
    const string Builder = "LiveSession.QuestAutoStart.cs";

    static IEnumerable<(string Name, string Text)> Sources() =>
        Directory.EnumerateFiles(GameDir(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}"))
            .Select(f => (Path.GetFileName(f), Code(File.ReadAllText(f))));

    /// <summary>The text without its comments, so a name in a comment is not taken for code.</summary>
    static string Code(string text) => Regex.Replace(text, @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);

    /// <summary>The ways C# makes the state: by name, or a bare new(...) given to a member, local, field, method or delegate of the type
    /// (an assignment to a name declared with the type elsewhere in the file included).</summary>
    static int Made(string text)
    {
        int n = Regex.Matches(text, @"\bnew\s+(?:[\w.]+\.)?LiveQuestState\s*[({]").Count
                + Regex.Matches(text, @"\bLiveQuestState\??\s+\w+\s*(?:\([^;{]*?\)\s*)?=>?\s*new\s*\(").Count
                + Regex.Matches(text, @"\bLiveQuestState\??>\s+\w+\s*=\s*(?:\([^)]*\)|\w+)\s*=>\s*new\s*\(").Count
                + Regex.Matches(text, @"\bLiveQuestState\??\s+\w+\s*(?:\([^;{]*?\)\s*)?\{[^}]*?\breturn\s+new\s*\(").Count;
        foreach (string name in Regex.Matches(text, @"\bLiveQuestState\??\s+(\w+)\s*[;=,)]").Select(m => m.Groups[1].Value).Distinct())
            n += Regex.Matches(text, $@"(?<!LiveQuestState\??\s+)\b{name}\s*(?:\?\?)?=\s*new\s*\(").Count;
        return n;
    }

    [TestCase("var s = new LiveQuestState(a);", 1)]
    [TestCase("LiveQuestState S(PackSet p) =>\n    new(a) { X = 1 };", 1)]
    [TestCase("LiveQuestState s = new(a);", 1)]
    [TestCase("LiveQuestState s; void F() { s ??= new(a); }", 1)]
    [TestCase("LiveQuestState S(int a) { int b = a; return new(b); }", 1)]
    [TestCase("Func<LiveQuestState> f = () => new(a);", 1)]
    [TestCase("// new LiveQuestState(a)\nLiveQuestState s = live.QuestStartState(p, t);", 0)]
    public void EveryWayToMakeTheStateIsSeen(string text, int made) => Assert.That(Made(Code(text)), Is.EqualTo(made));

    [Test]
    public void OnlyTheSessionsBuilderMakesAQuestState()
    {
        var made = new List<string>();
        foreach (var (name, text) in Sources())
        {
            for (int i = 0; i < Made(text); i++) made.Add(name);
        }
        Assert.That(made, Is.EqualTo(new[] { Builder }), "a quest state made outside LiveSession.QuestStartState");
    }

    [Test]
    public void TheBuilderGivesEveryInputTheStateHas()
    {
        string state = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveQuestState.cs"));
        string builder = Code(File.ReadAllText(Path.Combine(GameDir(), "net", Builder)));
        var sources = Regex.Matches(state, @"public Func<[^=;]*?> (\w+Source) \{ get; init; \}").Select(m => m.Groups[1].Value).ToList();
        Assert.That(sources, Has.Count.GreaterThan(15), "the state's sources");
        Assert.That(sources.Where(s => !Regex.IsMatch(builder, $@"\b{s}\s*=(?!=)\s*(?!null\b|_\s*=>\s*null\b|\(\)\s*=>\s*null\b)\S")), Is.Empty, "inputs the builder leaves unknown");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
