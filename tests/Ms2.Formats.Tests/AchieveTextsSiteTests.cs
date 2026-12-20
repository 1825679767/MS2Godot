using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The HUD's trophy texts (CAchieveUIData, HudScene.Achieve.cs) are read once, on the first AchieveTextsFor call; until then
/// the static field is null. A shop, merat market or ad push hook that reads the field itself gets "" for the require-achieve
/// line (s_shop_tooltip_require_achieve, astooltip.cpp:506) and the tagged trophy title whenever the trophy window has not been
/// opened yet, so the star item tooltip lost its line. Every reader outside HudScene.Achieve.cs goes through AchieveTextsFor,
/// except the reviewed ones below that run only while the trophy window is open (it made the texts).
/// </summary>
public class AchieveTextsSiteTests
{
    /// <summary>Reviewed raw reads: the file under game/ and the count.</summary>
    static readonly (string File, int Count)[] Reviewed =
    {
        ("ui/HudScene.Achieve.cs", -1),     // the field's own file (AchieveTextsFor and the trophy window)
        ("ui/HudScene.LiveCombat.cs", 1),   // AchieveTabScripted: returns at once unless the trophy window is open
    };

    static readonly Regex Field = new(@"(?<![\w.])achieveTexts\b", RegexOptions.Compiled);

    [Test]
    public void HooksReadTheTrophyTextsThroughAchieveTextsFor()
    {
        var game = GameDir();
        var failures = new List<string>();
        foreach (var path in Directory.EnumerateFiles(game, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(game, path).Replace('\\', '/');
            if (rel.StartsWith("tests/") || rel.Contains("/obj/") || rel.StartsWith(".godot/")) continue;
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            int count = Field.Matches(text).Count;
            if (count == 0) continue;
            var reviewed = Reviewed.FirstOrDefault(r => r.File == rel);
            if (reviewed.File == null || (reviewed.Count >= 0 && reviewed.Count != count))
                failures.Add($"{rel}: {count} raw read(s) of the trophy texts field; use AchieveTextsFor(book)");
        }
        Assert.That(failures, Is.Empty, string.Join("\n", failures));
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
