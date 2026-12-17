using System;
using System.IO;
using Godot;
using Ms2.Formats.Text;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UISceneGame::vfunc_13 (@0x141ac7650, uiscenegame.cpp:249-275), UISceneGame::vfunc_14 (@0x141ac7830,
/// uiscenegame.cpp:279-287), and UISceneGameScreenShot (@0x141acd290, uiscenegame.cpp:1689-1765):
/// Left Ctrl+T (UI hide 0x6200020), Left Ctrl+U (step UI visibility 0..3), Left Ctrl+Alt+U (cursor toggle),
/// and action 0x493ef (JPEG screenshot into user://screenshot).
/// </summary>
public partial class HudScene
{
    static int screenshotCounter;
    bool cursorHiddenByHotkey;

    /// <summary>UISceneGame::vfunc_13 player hotkeys; returns true when consumed.</summary>
    bool SceneGameHotkey(InputEventKey k)
    {
        int dik = IdOfKey(k);
        if (dik == 0) return false;
        // KeySides.IsDown rejects Right Ctrl/Alt when side events arrive and falls back to k.CtrlPressed/k.AltPressed
        // when the modifier was held before focus or came from an event with no KeyLocation.
        bool leftCtrl = k.CtrlPressed && keySides.IsDown(SceneGameHotkeys.LeftCtrlKey, true);
        bool leftAlt = k.AltPressed && keySides.IsDown(SceneGameHotkeys.LeftAltKey, true);
        int region = GameOptions.RegionIndex;
        int gmLevel = ChatLog?.GmLevel() ?? 0;
        return SceneGameHotkeys.TryHandle(
            dik, leftCtrl, leftAlt, Ms2.Ui.InputBlock.Active,
            region, gmLevel, hudModel?.Keys != null ? hudModel.Keys.IsKeyBoundToAction : null, MovieLayerHost.Layers,
            ToggleCursorVisible, TakeGameScreenshotAction, TogglePhotoModeAction, IsPhotoModeActive);
    }

    void TakeGameScreenshotAction() => TakeGameScreenshot();
    void TogglePhotoModeAction() => TogglePhotoMode();

    /// <summary>FUN_141b91b20 (@0x141b91b20, windowservice.cpp:416-422): toggles the mouse cursor visibility.</summary>
    void ToggleCursorVisible()
    {
        cursorHiddenByHotkey = !cursorHiddenByHotkey;
        Input.MouseMode = cursorHiddenByHotkey ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible;
    }

    /// <summary>
    /// TakeScreenshotJpg(0, 0) (@0x141850100, textureutil.cpp:1025-1068): snapshots the viewport image on the main thread,
    /// encodes and writes JPEG (default) or lossless PNG (<see cref="Settings.ScreenshotPng"/>) off-thread under
    /// user://screenshot/YYYYMMDD_HHMMSS_NN.{jpg|png}, and posts the formatted 0x577 (s_word_screenshot) line back to the
    /// chat log on the main thread (MS2_SCREENSHOT_NOTIFY(0, kDone) -> FUN_1412751b0(kText, 0x14)).
    /// </summary>
    internal string TakeGameScreenshot()
    {
        try
        {
            bool png = Settings.ScreenshotPng;
            string dir = ProjectSettings.GlobalizePath("user://screenshot");
            int n = System.Threading.Interlocked.Increment(ref screenshotCounter) - 1;
            string file = Path.Combine(dir, SceneGameHotkeys.FormatScreenshotFileName(DateTime.Now, n, png));
            var img = GetViewport()?.GetTexture()?.GetImage();
            if (img == null || img.IsEmpty()) { img?.Dispose(); return ""; }
            System.Threading.Tasks.Task.Run(() => SaveScreenshotOffThread(dir, file, img, png));
            return file;
        }
        catch (Exception ex)
        {
            GD.PushWarning("screenshot: " + ex.Message);
            return "";
        }
    }

    void SaveScreenshotOffThread(string dir, string file, Image img, bool png)
    {
        string warn = null;
        try
        {
            Directory.CreateDirectory(dir);
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return;
                var err = png ? img.SavePng(file) : img.SaveJpg(file);
                img.Dispose();
                img = null;
                if (err == Error.Ok)
                    Callable.From(() => OnScreenshotSaved(file)).CallDeferred();
            }
        }
        catch (Exception ex)
        {
            warn = ex.Message;
            lock (EngineCalls.Gate)
            {
                if (!EngineCalls.Closed) { img?.Dispose(); img = null; }
            }
        }
        if (warn != null) EngineCalls.Warn("screenshot: " + warn);
    }

    void OnScreenshotSaved(string file)
    {
        if (!IsInstanceValid(this) || !IsInsideTree()) return;
        string shown = Ms2.Formats.Options.StreamerMode.ScreenshotNoticePath(file, Settings.StreamerMode);
        string fmt = hudModel?.Tables?.Common("s_word_screenshot");
        string msg = string.IsNullOrEmpty(fmt) ? shown : ClientFormat.Format(fmt, shown);
        ChatLog?.AddSystemLine(msg, 0x14);
    }

    /// <summary>Restores global movie visibility, visibility step, Photo Mode and cursor visibility when leaving the HUD scene.</summary>
    void ResetSceneHotkeys()
    {
        ExitPhotoMode(PhotoModeExitReason.SceneLeft);
        MovieLayerHost.Layers.LeaveUiHidden();
        MovieLayerHost.Layers.SetHudHidden(false);   // the character list's FUN_141adbcd0(0) (uiscenelobbyselect.cpp:210)
        MovieLayerHost.Layers.SetMoviesVisible(true);
        if (MovieLayerHost.Layers.VisibleStep != 0) MovieLayerHost.Layers.SetVisibleStep(0);
        if (cursorHiddenByHotkey)
        {
            cursorHiddenByHotkey = false;
            Input.MouseMode = Input.MouseModeEnum.Visible;
        }
    }
}
