using NUnit.Framework;

namespace Ms2.Navigation.Tests;

/// <summary>
/// A field's first visit builds its navmesh: seconds of CPU and hundreds of MB of allocations, whose GC pauses showed in
/// the first seconds of play when the load started at the end of the field build. The field load starts it before the
/// build and its loading screen waits for it before the field is shown. A check of the game's source (Godot-free).
/// </summary>
public class NavLoadUnderCoverTests
{
    [Test]
    public void TheLoadingScreenWaitsForTheNavmesh()
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "scripts", "Field.cs"));
        int start = text.IndexOf("NavDebug.Start(", StringComparison.Ordinal);
        int build = text.IndexOf("fb.BuildSteps(", StringComparison.Ordinal);
        int wait = text.IndexOf("while (!nav.Loaded) await NextFrame();", StringComparison.Ordinal);
        int shown = text.IndexOf("contents.FinishStart(map", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThanOrEqualTo(0), "Field.cs: no NavDebug.Start");
        Assert.That(build, Is.GreaterThanOrEqualTo(0), "Field.cs: no fb.BuildSteps");
        Assert.That(shown, Is.GreaterThanOrEqualTo(0), "Field.cs: no contents.FinishStart");
        Assert.That(start, Is.LessThan(build), "the navmesh load starts before the field build, beside it");
        Assert.That(wait, Is.GreaterThan(build).And.LessThan(shown), "the loading screen waits for the navmesh before the field is shown");
    }

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Navigation")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null;
    }
}
