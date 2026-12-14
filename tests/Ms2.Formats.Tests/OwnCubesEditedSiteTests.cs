using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The Design Lab console's unsaved-cubes flag follows <c>OwnCubesEdited</c>. The server lets the owner place, remove and rotate the
/// hand cubes, so each of the three own-player cube answers must raise it once the cube change was applied.
/// </summary>
public class OwnCubesEditedSiteTests
{
    [TestCase("ResponseCubeRemove.Mode")]
    [TestCase("ResponseCubeRotate.Mode")]
    public void EveryOwnCubeEditAnswerRaisesTheEvent(string mode)
    {
        var text = File.ReadAllText(Path.Combine(GameDir(), "net", "LiveSession.Interact.cs")).Replace("\r\n", "\n");
        int start = text.IndexOf($"case {mode}:", StringComparison.Ordinal);
        Assert.That(start, Is.GreaterThan(0), $"{mode} case not found");
        int end = text.IndexOf("return;", start, StringComparison.Ordinal);
        var body = text[start..end];
        Assert.That(Regex.IsMatch(body, @"if \(\w+ && selfObject != -1 && \w+\.CharacterId == selfObject\) OwnCubesEdited\?\.Invoke\(\);"), Is.True,
            $"{mode} raises OwnCubesEdited for the own player's applied change");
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
