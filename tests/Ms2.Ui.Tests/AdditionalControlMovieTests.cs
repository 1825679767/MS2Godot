using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIAdditionalControlDialog (UI type 0x4e8f, "AdditionalEffectControlDialog", uiadditionalcontroldialog.cpp) is the developer
/// tool of the debug hotkeys (UISceneGamePlay::HandleDebugHotkeys, uiscenegame.cpp:1294) and of the debug center menu
/// (uidialogcenterdialog.cpp:252). No data set's Resource/Gfx has a movie for it or for the debug center menu, so the dialog has
/// nothing to build from and is not ported; the packet it sends (RequestAdditionalEffect 0x5C) stays in the net layer. Both
/// movies, the tool's (debug_uiadditionaleffectcontroldialog) and the debug center menu's (debug_uidialogcenterdialog), are in the
/// developer GfxDebug.m2d only, which the retail KMS2 and GMS2 data do not ship; a developer tool, not ported.
/// The center menu's skill range preview (UIRangePreviewDialog, UI type 0x4eb5, uidialogcenterdialog.cpp:228) is the only
/// writer of the region skill objects' collision flags (OnCheckSkillRange, uirangepreviewdialog.cpp:109-113); its movie is
/// not in the data either.
/// </summary>
[DataFixture]
public class AdditionalControlMovieTests
{
    [Test]
    [GameData]
    public void NoMovieOfTheDeveloperToolIsInTheData()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var names = packs.List("Resource/Gfx").Select(n => Path.GetFileNameWithoutExtension(n).ToLowerInvariant()).ToHashSet();
        var found = names.Where(n => n.Contains("additionalcontrol") || n.Contains("additionaleffectcontrol") || n.Contains("dialogcenter") || n.Contains("rangepreview")).OrderBy(n => n).ToList();
        TestContext.Out.WriteLine($"developer tool movies: [{string.Join(",", found)}]");
        Assert.That(found, Is.Empty, "a movie of the tool would need its controller");
    }
}
