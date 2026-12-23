using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The HUD gives the banner minigames' checks the own player's real state: both event windows ask that the action key has no current
/// action (uirpseventdialog.cpp:232, uicoupledanceeventdialog.cpp:246), the couple dance window also the state (FUN_140b7f400) and the ground
/// (FUN_140b884e0), and the minigame manager the ground at a request (statemicrogame.cpp:633-662). Hooks nobody set pass always. The reward
/// list of rock paper scissors (sub 10) shows a toast per item (microgamemanagercli.cpp:375-388).
/// </summary>
public class MicroGameChecksHudSiteTests
{
    [TestCase("ui/HudScene.Rps.cs", @"RpsBoard\.InReadyState\s*=\s*NoCurrentAction;")]
    [TestCase("ui/HudScene.Microgame.cs", @"new\s+MicrogameManager\b[\s\S]*?StateOk\s*=\s*MicroGameStateOk,\s*PositionOk\s*=\s*MicroGamePlaceOk,")]
    [TestCase("ui/HudScene.Microgame.cs", @"new\s+CoupleDanceEventDialogController\b[\s\S]*?StateOk\s*=\s*MicroGameStateOk,\s*NoAction\s*=\s*NoCurrentAction,\s*PositionOk\s*=\s*MicroGamePlaceOk,")]
    [TestCase("ui/HudScene.Microgame.cs", @"new\s+MicrogameManager\b[\s\S]*?PlayerIs\s*=\s*MicroGameEntered,")]
    [TestCase("ui/HudScene.Rps.cs", @"RpsBoard\.PlayerMayStart\s*=[^;]*MicroGameStateOk\(\);")]
    [TestCase("ui/HudScene.Microgame.cs", @"bool MicroGameStateOk\(\)[^;]*live\.OwnCurStateIdNow,")]
    [TestCase("ui/HudScene.Microgame.cs", @"void MicrogameTick\(\)\s*\{[^}]*microgame\.Tick\(\);")]
    [TestCase("ui/HudScene.Microgame.cs", @"void MicrogameTick\(\)\s*\{[^}]*else microDance\?\.Process\(\);")]
    [TestCase("ui/HudScene.Microgame.cs", @"new\s+MicroGameCoupleDanceController\b[^;]*OffsetX\s*=\s*ActionTooltip\?\.OffsetX\b[^;]*OffsetY\s*=\s*ActionTooltip\?\.OffsetY\b")]
    [TestCase("ui/HudScene.Rps.cs", @"bool NoCurrentAction\(\)[^;]*CurrentAction\s*==\s*ActionKeyTarget\.None;")]
    [TestCase("ui/HudScene.Microgame.cs", @"bool MicroGameStateOk\(\)[^;]*BannerState\.CanJoinMicroGame\(")]
    [TestCase("ui/HudScene.Microgame.cs", @"bool MicroGamePlaceOk\(\)\s*\{[^}]*CoupleEmotionCast\.Placeable\(")]
    [TestCase("ui/HudScene.Microgame.cs", @"EnsureRewardNotify\(\)\?\.ShowItemReward\(itemId, grade\);[\s\S]*?RpsRewardList \+= rewards;")]
    public void TheHudWiresTheMicroGames(string file, string pattern) =>
        Assert.That(Regex.IsMatch(File.ReadAllText(Path.Combine(GameDir(), file)), pattern), Is.True, file + ": " + pattern);

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
