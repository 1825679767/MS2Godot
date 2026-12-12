using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// UIArcadeMainDialog::ClearScores (@0x140ef6920) runs from the game scene's leave only: UISceneGame::vfunc_49 (uiscenegame.cpp:225-226),
/// which GFxSceneService::SetScene calls at a scene change (<c>SceneChange.SceneLeft</c>). The field unload (UISceneGamePlay::vfunc_56,
/// uiscenegame.cpp:1150) runs CloseClosableDialogs (uiservice.cpp:1496) and keeps the scores. With the clear on the field unload, the
/// season bests the server sends before an arcade result (mode 9) were dropped on the move back out of the arcade map: the lobby's
/// own row read 0.
/// </summary>
public class ArcadeScoresSceneLeaveSiteTests
{
    [Test]
    public void TheFieldUnloadKeepsTheArcadeScores()
    {
        var ui = Path.Combine(GameDir(), "ui");
        var reward = File.ReadAllText(Path.Combine(ui, "HudScene.DungeonReward.cs")).Replace("\r\n", "\n");
        var minigames = File.ReadAllText(Path.Combine(ui, "HudScene.Minigames.cs")).Replace("\r\n", "\n");
        var onLeft = Regex.Match(reward, @"void OnSceneLeft\(\)\s*\{.*?\n    \}\n", RegexOptions.Singleline);
        Assert.That(onLeft.Success, "OnSceneLeft not found");
        foreach (Match call in Regex.Matches(onLeft.Value, @"\b(\w+)\(\);"))
        {
            var name = call.Groups[1].Value;
            var body = Regex.Match(minigames, @"void " + name + @"\(\)\s*(\{.*?\n    \}|=>[^\n]*)", RegexOptions.Singleline);
            if (body.Success)
                Assert.That(body.Value, Does.Not.Contain("ClearScores"), $"{name} runs at every field unload (CloseClosableDialogs -> OnSceneLeft)");
        }
        Assert.That(onLeft.Value, Does.Not.Contain("ClearScores"));
    }

    [Test]
    public void TheSceneLeaveClearsTheArcadeScores()
    {
        var ui = Path.Combine(GameDir(), "ui");
        var party = File.ReadAllText(Path.Combine(ui, "HudScene.Party.cs")).Replace("\r\n", "\n");
        var minigames = File.ReadAllText(Path.Combine(ui, "HudScene.Minigames.cs")).Replace("\r\n", "\n");
        var sub = Regex.Match(party, @"SceneChange\.SceneLeft \+= (\w*Arcade\w*);");
        Assert.That(sub.Success, "no arcade handler on the scene leave");
        var name = sub.Groups[1].Value;
        Assert.That(party, Does.Contain($"SceneChange.SceneLeft -= {name};"), "the HUD's exit takes the handler back");
        Assert.That(minigames, Does.Match(@"void " + name + @"\(\)\s*=>\s*arcadeMain\?\.ClearScores\(\);"));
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
