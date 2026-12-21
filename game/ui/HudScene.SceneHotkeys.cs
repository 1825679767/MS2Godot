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
/// and action 0x493ef (JPEG screenshot into user://screenshot; ours: Shift with it, the scene without UI, and the map,
/// channel and time in the file or its name, <see cref="ScreenshotDetails"/>).
/// </summary>
public partial class HudScene
{
    static readonly ScreenshotTurns screenshotTurns = new();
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
            ToggleCursorVisible, TakeGameScreenshotAction, TogglePhotoModeAction, IsPhotoModeActive,
            k.ShiftPressed, Settings.ScreenshotShiftNoUi ? TakeSceneScreenshotAction : null);
    }

    void TakeGameScreenshotAction() => TakeGameScreenshot();
    void TakeSceneScreenshotAction() => TakeSceneScreenshot();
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
            var img = GetViewport()?.GetTexture()?.GetImage();
            if (img == null || img.IsEmpty()) { img?.Dispose(); return ""; }
            var shot = NewScreenshot();
            SaveScreenshotInBackground(shot, img);
            return shot.File;
        }
        catch (Exception ex)
        {
            GD.PushWarning("screenshot: " + ex.Message);
            return "";
        }
    }

    /// <summary>
    /// Ours (Shift with the screenshot key, <see cref="Settings.ScreenshotShiftNoUi"/>): the 3D scene without any UI, drawn
    /// once more through a copy of the camera (<see cref="CharacterListScene.CaptureField"/>, as the loading screen's
    /// GetScreenshotBuffer(1) shot), so no UI layer blinks; saved and announced like <see cref="TakeGameScreenshot"/>.
    /// The file's name and details are those of the key press. One runs at a time (<see cref="ScreenshotTurns"/>): a press
    /// while one is busy is dropped.
    /// </summary>
    internal async void TakeSceneScreenshot()
    {
        if (!screenshotTurns.TryBeginCapture()) return;
        PendingScreenshot shot = default;
        bool saving = false;
        try
        {
            shot = NewScreenshot();
            var img = await CharacterListScene.CaptureField(this);
            if (img == null || img.IsEmpty() || !IsInstanceValid(this) || !IsInsideTree()) { img?.Dispose(); screenshotTurns.GiveBack(shot.N); return; }
            SaveScreenshotInBackground(shot, img, screenshotTurns.EndCapture);
            saving = true;
        }
        catch (Exception ex)
        {
            GD.PushWarning("screenshot: " + ex.Message);
        }
        finally
        {
            if (!saving) screenshotTurns.EndCapture();
        }
    }

    /// <summary>One shot's file and, with <see cref="Settings.ScreenshotDetails"/>, the details written into it.</summary>
    readonly record struct PendingScreenshot(string Dir, string File, bool Png, ScreenshotPlace? Details, int N);

    PendingScreenshot NewScreenshot()
    {
        bool png = Settings.ScreenshotPng, details = Settings.ScreenshotDetails, mapName = Settings.ScreenshotMapName;
        string dir = ProjectSettings.GlobalizePath("user://screenshot");
        int n = screenshotTurns.Take();
        var now = DateTimeOffset.Now;
        ScreenshotPlace place = details || mapName ? ScreenshotPlaceNow(now) : default;
        string name = mapName
            ? ScreenshotDetails.FileName(now.DateTime, n, png, place.MapName)
            : SceneGameHotkeys.FormatScreenshotFileName(now.DateTime, n, png);
        return new PendingScreenshot(dir, Path.Combine(dir, name), png, details ? place : null, n);
    }

    /// <summary>The field's map name and id and the live channel (0 offline) at <paramref name="time"/>; no map outside a field.</summary>
    ScreenshotPlace ScreenshotPlaceNow(DateTimeOffset time)
    {
        bool inField = !string.IsNullOrEmpty(xblock);
        int channel = Ms2Godot.Net.LiveSession.Instance != null ? LiveChannel() : 0;
        return new ScreenshotPlace(inField ? MapName() : "", inField ? XblockFieldId() : 0, channel, time);
    }

    /// <summary>Saves <paramref name="img"/> on a pool thread (<see cref="SaveScreenshotOffThread"/>), which disposes it;
    /// <paramref name="done"/> runs there once the save ended, saved or not.</summary>
    void SaveScreenshotInBackground(PendingScreenshot shot, Image img, Action done = null) =>
        System.Threading.Tasks.Task.Run(() => SaveScreenshotOffThread(shot, img, done));

    /// <summary>A save that writes no file gives its number back (<see cref="ScreenshotTurns.GiveBack"/>).</summary>
    void SaveScreenshotOffThread(PendingScreenshot shot, Image img, Action done)
    {
        try { SaveScreenshotOffThread(shot, img); }
        finally { done?.Invoke(); }
    }

    void SaveScreenshotOffThread(PendingScreenshot shot, Image img)
    {
        string warn = null;
        bool saved = false;
        try
        {
            Directory.CreateDirectory(shot.Dir);
            byte[] bytes = null;
            lock (EngineCalls.Gate)
            {
                if (EngineCalls.Closed) return;
                Error err = Error.Ok;
                if (shot.Details == null) err = shot.Png ? img.SavePng(shot.File) : img.SaveJpg(shot.File);
                else bytes = shot.Png ? img.SavePngToBuffer() : img.SaveJpgToBuffer();   // SaveJpg's default quality 0.75
                img.Dispose();
                img = null;
                if (err != Error.Ok) return;
            }
            if (bytes != null)
            {
                if (bytes.Length == 0) return;
                File.WriteAllBytes(shot.File, ScreenshotDetails.WithDetails(bytes, shot.Png, shot.Details.Value));
            }
            saved = true;
            lock (EngineCalls.Gate)
            {
                if (!EngineCalls.Closed)
                    Callable.From(() => OnScreenshotSaved(shot.File)).CallDeferred();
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
        if (!saved) screenshotTurns.GiveBack(shot.N);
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
