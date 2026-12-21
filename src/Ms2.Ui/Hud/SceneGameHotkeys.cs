using System;
using System.Globalization;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISceneGame::vfunc_13 (@0x141ac7650, uiscenegame.cpp:249-275), UISceneGame::vfunc_14 (@0x141ac7830,
/// uiscenegame.cpp:279-287), and UISceneGameScreenShot::vfunc_13 (@0x141acd750, uiscenegame.cpp:1755-1765):
/// the game scene's own player hotkeys.
/// <list type="bullet">
/// <item>Left Ctrl+Alt+U: toggle mouse cursor visibility (FUN_141b91b20, windowservice.cpp:416-422).</item>
/// <item>Left Ctrl+U: cycle UI visibility step 0..3 (CUIService::CycleCursor @0x141adbb40, uiservice.cpp:1798-1804;
/// the original client gated region 2 / NA on GM level &gt;= 0x34 at uiscenegame.cpp:259, which we intentionally drop
/// so every player on every region can cycle).</item>
/// <item>Left Ctrl+T: toggle between field sub scene 0x620001d and UI-hidden sub scene 0x6200020
/// (UISceneGameScreenShot, uiscenegame.cpp:1689-1765).</item>
/// <item>Action 0x493ef (screenShot) without Left Ctrl: take a JPEG screenshot (TakeScreenshotJpg @0x141850100,
/// textureutil.cpp:1025-1068).</item>
/// <item>Ours, not the client's: Shift with the screenshot key saves the scene without the UI (the option's handler,
/// <c>takeScreenshotWithoutUi</c>; without one Shift changes nothing, as before).</item>
/// </list>
/// </summary>
public static class SceneGameHotkeys
{
    /// <summary>DIK_LCONTROL (uiscenegame.cpp:252).</summary>
    public const int LeftCtrlKey = 0x1d;
    /// <summary>DIK_LMENU (uiscenegame.cpp:254).</summary>
    public const int LeftAltKey = 0x38;
    /// <summary>DIK_T (uiscenegame.cpp:262, :1759).</summary>
    public const int ToggleUiKey = 0x14;
    /// <summary>DIK_U (uiscenegame.cpp:253).</summary>
    public const int CycleVisibleStepKey = 0x16;
    /// <summary>screenShot action id (uiscenegame.cpp:270, :282; GuideNames.cs "screenShot").</summary>
    public const long ScreenshotAction = 0x493ef;
    /// <summary>Common string id 0x577 (s_word_screenshot, textureutil.cpp:1051).</summary>
    public const int ScreenshotNoticeStringId = 0x577;
    /// <summary>DAT_143ab0248 == 2 (NA region) gates Ctrl+U on GM level &gt;= 0x34 (uiscenegame.cpp:259).</summary>
    public const int NaRegion = 2;
    public const int NaCycleMinGmLevel = 0x34;

    /// <summary>
    /// Evaluates one non-echo key press against UISceneGame::vfunc_13 / UISceneGameScreenShot::vfunc_13.
    /// Returns true when the scene consumed the press.
    /// </summary>
    public static bool TryHandle(
        int key,
        bool leftCtrlDown,
        bool leftAltDown,
        bool inputBlocked,
        int region,
        int gmLevel,
        Func<int, long, bool> isKeyBoundToAction,
        MovieLayers layers,
        Action toggleCursor,
        Action takeScreenshot,
        Action togglePhotoMode = null,
        Func<bool> isPhotoModeActive = null,
        bool shiftDown = false,
        Action takeScreenshotWithoutUi = null)
    {
        if (inputBlocked) return false;
        if (leftCtrlDown)
        {
            if (key == CycleVisibleStepKey)
            {
                if (leftAltDown)
                {
                    toggleCursor?.Invoke();
                    return true;
                }
                // Intentional divergence from UISceneGame::vfunc_13 (uiscenegame.cpp:258-260): drop the region 2 (NA)
                // GM-level >= 0x34 gate so every player on every region can cycle UI visibility steps 0..3.
                layers?.CycleVisibleStep();
                return true;
            }
            if (key == ToggleUiKey)
            {
                if (layers != null)
                {
                    int sub = layers.CurrentSubScene;
                    if (sub == SubSceneId.Field) layers.EnterUiHidden();
                    else if (sub == SubSceneId.UiHidden) layers.LeaveUiHidden();
                }
                return true;
            }
            return false;
        }
        if (isKeyBoundToAction != null && isKeyBoundToAction(key, ScreenshotAction))
        {
            // ours: Shift with the screenshot key saves the scene without the UI when the option gives a handler
            if (shiftDown && takeScreenshotWithoutUi != null) takeScreenshotWithoutUi();
            else takeScreenshot?.Invoke();
            return true;
        }
        if (togglePhotoMode != null && isKeyBoundToAction != null && isKeyBoundToAction(key, KeyTable.PhotoModeAction))
        {
            togglePhotoMode();
            return true;
        }
        return false;
    }

    /// <summary>
    /// GetTimestampFileName (@0x14184fb20, textureutil.cpp:920-943): YYYYMMDD_HHMMSS_NN.jpg by default (D3DXIFF_JPG,
    /// matching TakeScreenshotJpg @0x141850100), or .png when the optional lossless PNG screenshot setting is enabled
    /// (D3DXIFF_PNG, textureutil.cpp:920-921).
    /// </summary>
    public static string FormatScreenshotFileName(DateTime localTime, int counter, bool png = false) =>
        string.Format(CultureInfo.InvariantCulture, "{0:yyyyMMdd_HHmmss}_{1:D2}.{2}", localTime, counter, png ? "png" : "jpg");
}
