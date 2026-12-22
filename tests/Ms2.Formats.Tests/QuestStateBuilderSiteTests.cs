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
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    [Test]
    public void OnlyTheSessionsBuilderMakesAQuestState()
    {
        var made = new List<string>();
        foreach (var (name, text) in Sources())
        {
            int n = Regex.Matches(text, @"\bnew\s+(?:[\w.]+\.)?LiveQuestState\s*[({]").Count
                    // target typed: a member, local or field of the type given a bare new(...)
                    + Regex.Matches(text, @"\bLiveQuestState\s+\w+\s*(?:\([^;{]*?\)\s*)?=>?\s*new\s*\(").Count;
            for (int i = 0; i < n; i++) made.Add(name);
        }
        Assert.That(made, Is.EqualTo(new[] { Builder }), "a quest state made outside LiveSession.QuestStartState");
    }

    [Test]
    public void TheBuilderGivesEveryInputTheStateHas()
    {
        string state = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveQuestState.cs"));
        string builder = File.ReadAllText(Path.Combine(GameDir(), "net", Builder));
        var sources = Regex.Matches(state, @"public Func<[^=;]*?> (\w+Source) \{ get; init; \}").Select(m => m.Groups[1].Value).ToList();
        Assert.That(sources, Has.Count.GreaterThan(15), "the state's sources");
        Assert.That(sources.Where(s => !Regex.IsMatch(builder, $@"\b{s}\s*=")), Is.Empty, "inputs the builder leaves unknown");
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
