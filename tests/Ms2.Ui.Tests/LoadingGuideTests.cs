using Ms2.Formats.World;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UILoadingProgress::StartProgress (@0x1419dfa60, uiloadingprogress.cpp:89-95):
/// showGuide is 0 when GetLocalPlayer() is null (first entry from lobby) and otherwise
/// <c>playerLevel &lt; ClientConstants.KeyboardGuideShowLevel</c> (clientconstants.h:455 +0x6e28).
/// </summary>
[DataFixture]
public class LoadingGuideTests
{
    [Test]
    [GameData]
    public void KeyboardGuideShowLevelGatesGuideInGameAndSuppressesOnFirstEntry()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var constants = FeatureElements.Constants(packs);
        uint limit = constants.UInt(LoadingProgressController.KeyboardGuideShowLevelKey, LoadingProgressController.DefaultKeyboardGuideShowLevel);
        TestContext.Out.WriteLine($"KeyboardGuideShowLevel ({DataSets.Var}) = {limit}");

        Assert.That(limit, Is.GreaterThan(1u).And.LessThan(1000u),
            "table/constants.xml overrides KeyboardGuideShowLevel to a realistic level threshold");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: false, playerLevel: 1, constants), Is.False,
            "first entry from lobby (no local player) must never show the keyboard guide");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: 1, constants), Is.True,
            "level 1 character in game is below KeyboardGuideShowLevel");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: 1, constants, touchPlays: true), Is.False,
            "the touch controls have no picture in the guide");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: (int)limit - 1, constants), Is.True,
            "character one level below KeyboardGuideShowLevel shows the guide");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: (int)limit, constants), Is.False,
            "character at KeyboardGuideShowLevel does not show the guide");
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: (int)limit + 20, constants), Is.False,
            "high-level character does not show the guide");
    }

    [Test]
    public void MissingConstantFallsBackToClientCompiledDefault()
    {
        var empty = new ClientConstants(System.Array.Empty<System.Collections.Generic.KeyValuePair<string, string>>());
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: false, playerLevel: 1, empty), Is.False);
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: 50, empty), Is.True);
        Assert.That(LoadingProgressController.ShouldShowGuide(hasLocalPlayer: true, playerLevel: -1, empty), Is.False);
    }
}
