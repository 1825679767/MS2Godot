using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Every 3D world of the game has the draw that keeps the engine's transparent sort inside its list (game/scripts/
/// AlphaSortGuard.cs): the main window's, and each sub viewport made with a world of its own. The scene check
/// res://tests/alpha_sort_guard.tscn shows what it does.
/// </summary>
public class AlphaSortGuardCensusTests
{
    static string Game()
    {
        for (var d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "game", "project.godot"))) return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }

    static readonly Regex OwnWorld = new(@"OwnWorld3D\s*=\s*true|World3D\s*=\s*new\b|\bnew World3D\b|ScenarioCreate\(");

    [Test]
    public void EveryOwnWorldIsGuarded()
    {
        int worlds = 0;
        foreach (var file in Directory.GetFiles(Game(), "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(Game(), file).Replace('\\', '/');
            if (rel.StartsWith("tests/") || rel.StartsWith(".godot/") || rel.Contains("/obj/")) continue;
            string code = File.ReadAllText(file);
            int made = OwnWorld.Matches(code).Count, guarded = Regex.Matches(code, @"AlphaSortGuard\.Attach\(").Count;
            Assert.That(guarded, Is.EqualTo(made), $"{rel}: {made} own 3D worlds, {guarded} with AlphaSortGuard.Attach");
            worlds += made;
        }
        Assert.That(worlds, Is.GreaterThanOrEqualTo(7), "the model views and the start logo");
        foreach (var file in Directory.GetFiles(Game(), "*.tscn", SearchOption.AllDirectories).Where(f => !f.Contains("tests")))
            Assert.That(File.ReadAllText(file), Does.Not.Contain("own_world_3d = true"), Path.GetFileName(file) + ": a scene file's own world has no guard");
        Assert.That(File.ReadAllText(Path.Combine(Game(), "scripts", "QuitFinalizers.cs")), Does.Contain("AddChild(new AlphaSortGuard"), "the main window's world");
    }

    [Test]
    public void TheLowestPriorityIsTheGuardsAlone()
    {
        foreach (var file in Directory.GetFiles(Game(), "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "AlphaSortGuard.cs") continue;
            Assert.That(Regex.IsMatch(File.ReadAllText(file), @"Priority\s*=\s*(?:-128|\(int\)Material\.RenderPriorityMin)"), Is.False, file);
        }
    }
}
