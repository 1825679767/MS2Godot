using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>The HUD's wiring of the menu entries that follow the running game events: the filter asks the held events
/// (CGameMenuItem::IsVisible @0x140cf0bf0, gameeventmanagercli.cpp:335-342), for the bar's menu and the gamepad menu, and an
/// event's change reaches the menu (OnNotifyGameEventChanged @0x14193a020).</summary>
public class GameMenuEventHudSiteTests
{
    [TestCase("ui/HudScene.Attend.cs", @"bool GameMenuFilterPasses\([^;]*\bitem\.EventFilterPasses\([^;]*EventStates\)")]
    [TestCase("ui/HudScene.QuestPostBox.cs", @"\(id, name, _\) => gameMenu\?\.OnGameEventChanged\(id, name\);[\s\S]*?EventStates\.Changed \+= onGameEvent;")]
    public void TheMenuFollowsTheHeldEvents(string file, string pattern) =>
        Assert.That(Regex.IsMatch(File.ReadAllText(Path.Combine(GameDir(), file)), pattern), Is.True, file + ": " + pattern);

    /// <summary>The camera edit window's flag is the whole of CUIService::FUN_141adbd10 (uiservice.cpp:1163-1166): the mouse
    /// over a window, or a window's hold of the wheel.</summary>
    [Test]
    public void TheCameraEditWindowReadsTheWheelHold() =>
        TheMenuFollowsTheHeldEvents("ui/HudScene.CameraEdit.cs", @"MouseOverUi = \(\) => InputBlock\.MouseHeld\(As3View\.AnyMouseOverUi\(GetViewport\(\)\), [^;]*CubeKeys\)");

    static string GameDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "src", "Ms2.Formats")) && File.Exists(Path.Combine(d.FullName, "game", "project.godot")))
                return Path.Combine(d.FullName, "game");
        Assert.Ignore("source tree not found");
        return null!;
    }
}
