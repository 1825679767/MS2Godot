using System.Runtime.CompilerServices;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Verifies world-projected overlays, full-screen dimmers/cutscenes, and loading screens bypass ultrawide HUD safe-zone clipping.</summary>
public class FullViewportOverlayTests
{
    static readonly Type[] FullViewportTypes =
    {
        // Full-screen loading / mask / cutscene overlays
        typeof(LoadingProgressController),
        typeof(ScreenMaskController),
        typeof(CutSceneCinematicController),
        typeof(CutSceneMovieController),
        typeof(TalkCinematicController),
        typeof(MessageBoxController),
        // World-projected 3D HUD entity overlays
        typeof(EmoticonController),
        typeof(ChatBalloonController),
        typeof(PopupProfileImageController),
        typeof(BannerController),
        typeof(LapenshardShieldBarController),
        typeof(TamingBarController),
        typeof(BuffBalloonController),
        typeof(MasteryObjectMarkController),
        typeof(SlimeEventBarController),
        typeof(BootyPopupController),
        typeof(UgcCubeNoticePopupController),
        typeof(CubeUgcHeadController),
        typeof(BlueMarbleGameDialogController),
    };

    [Test]
    public void WorldProjectedAndFullScreenOverlaysBypassUltrawideSafeZone()
    {
        foreach (var t in FullViewportTypes)
        {
            var c = (UiController)RuntimeHelpers.GetUninitializedObject(t);
            Assert.That(c.FullViewportOverlay, Is.True, $"{t.Name} must return FullViewportOverlay = true");
        }
    }

    [Test]
    public void RegularHudDialogsStayInsideUltrawideSafeZone()
    {
        var option = (UiController)RuntimeHelpers.GetUninitializedObject(typeof(GameOptionController));
        var menu = (UiController)RuntimeHelpers.GetUninitializedObject(typeof(GameMenuController));
        Assert.That(option.FullViewportOverlay, Is.False);
        Assert.That(menu.FullViewportOverlay, Is.False);
    }
}
