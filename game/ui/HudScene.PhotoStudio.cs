using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIPhotoStudioMenuDialog (0x4f8f, movie uihomemenudialog, uiphotostudiomenudialog.cpp):
/// opened and closed by FieldProperty 11 (FieldPropertyPhotoStudioCli::vfunc_4/vfunc_5, fieldpropertycli.cpp:248-250)
/// on the retail server path (zero extra client anti-cheat limits), and also reused by our client-side Photo Mode
/// hotkey (<see cref="PhotoStudioOrigin.ClientHotkey"/>) with anti-cheat wall collision, zoom range, and map/combat/ground
/// gates. Removing FieldProperty 11 always closes the menu cleanly.
/// </summary>
public partial class HudScene
{
    PhotoStudioMenuDialogController photoStudioMenu;
    MovieDialog photoStudioMovie;
    PhotoStudioOrigin photoStudioOrigin;
    Action unwatchPhotoStudio;

    bool PhotoStudioOpen => photoStudioMenu is { IsClosed: false };

    /// <summary>Who currently owns the open Photo Studio menu (ServerProperty, ClientHotkey, or None).</summary>
    public PhotoStudioOrigin PhotoStudioSource => PhotoStudioOpen ? photoStudioOrigin : PhotoStudioOrigin.None;

    void WatchPhotoStudio()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        void OnChanged(bool open)
        {
            if (open) OpenServerPhotoStudioMenu();
            else ClosePhotoStudioMenu();
        }
        live.FieldProperties.PhotoStudioApplied += OnChanged;
        unwatchPhotoStudio = () => live.FieldProperties.PhotoStudioApplied -= OnChanged;
        if (live.FieldProperties.IsPhotoStudio) OpenServerPhotoStudioMenu();
    }

    void OpenServerPhotoStudioMenu()
    {
        if (photoMode.Active) ExitPhotoMode(PhotoModeExitReason.ServerTookOver);
        OpenPhotoStudioMenu(PhotoStudioOrigin.ServerProperty);
    }

    void OpenPhotoStudioMenu(PhotoStudioOrigin origin)
    {
        if (uiRoot == null || assets == null || hudModel == null) return;
        if (PhotoStudioOpen)
        {
            if (photoStudioOrigin == origin) { photoStudioMenu.RefreshFreeCameraButton(); return; }
            ClosePhotoStudioMenu();
        }
        if (photoStudioMovie != null)
        {
            photoStudioMovie.Host.Unload();
            photoStudioMovie.QueueFree();
            photoStudioMovie = null;
        }
        photoStudioOrigin = origin;
        var live = Ms2Godot.Net.LiveSession.Instance;
        bool clientMode = origin == PhotoStudioOrigin.ClientHotkey;
        var c = photoStudioMenu = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = clientMode
                ? () => photoMode.Active
                : () => live?.CameraModeId == 1 || (ActivePhotoField()?.FreeCameraOn == true),
            FreeCameraChanged = clientMode
                ? on => { if (!on) ExitPhotoMode(PhotoModeExitReason.Hotkey); }
                : on =>
                {
                    live?.SetPhotoStudioFreeCamera(on);
                    SetCameraModeHelp(on);
                },
            ScreenshotRequested = TakePhotoStudioScreenshot,
        };
        var m = photoStudioMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        m.View.AllowInPhotoMode = true;
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (photoStudioMovie == m) photoStudioMovie = null;
        };
        uiRoot.AddChild(m);
    }

    void CloseClientPhotoStudioMenu()
    {
        if (photoStudioOrigin != PhotoStudioOrigin.ClientHotkey) return;
        ClosePhotoStudioMenu();
    }

    void ClosePhotoStudioMenu()
    {
        var prevOrigin = photoStudioOrigin;
        photoStudioOrigin = PhotoStudioOrigin.None;
        if (photoStudioMenu == null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (prevOrigin == PhotoStudioOrigin.ServerProperty && photoStudioMenu.FreeCamera)
        {
            live?.SetPhotoStudioFreeCamera(false);
            SetCameraModeHelp(false);
        }
        else if (prevOrigin == PhotoStudioOrigin.ClientHotkey && photoMode.Active)
        {
            ExitPhotoMode(PhotoModeExitReason.SceneLeft);
        }
        photoStudioMenu.Close();
        photoStudioMenu = null;
    }

    /// <summary>UIPhotoStudioMenuDialog::OnScreenshot (uiphotostudiomenudialog.cpp:95-97 -> TakeScreenshotJpg(0, 1)):
    /// routes through the off-thread screenshot writer with client timestamp naming (YYYYMMDD_HHMMSS_NN.{jpg|png}).</summary>
    void TakePhotoStudioScreenshot()
    {
        string path = TakeGameScreenshot();
        if (!string.IsNullOrEmpty(path)) GD.Print($"photo studio: screenshot queued to {path}");
    }
}
