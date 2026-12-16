using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIPhotoStudioMenuDialog (0x4f8f, movie uihomemenudialog, uiphotostudiomenudialog.cpp):
/// opened and closed by FieldProperty 11 (FieldPropertyPhotoStudioCli::vfunc_4/vfunc_5, fieldpropertycli.cpp:248-250).
/// </summary>
public partial class HudScene
{
    PhotoStudioMenuDialogController photoStudioMenu;
    MovieDialog photoStudioMovie;
    Action unwatchPhotoStudio;

    bool PhotoStudioOpen => photoStudioMenu is { IsClosed: false };

    void WatchPhotoStudio()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live == null) return;
        void OnChanged(bool open)
        {
            if (open) OpenPhotoStudioMenu();
            else ClosePhotoStudioMenu();
        }
        live.FieldProperties.PhotoStudioApplied += OnChanged;
        unwatchPhotoStudio = () => live.FieldProperties.PhotoStudioApplied -= OnChanged;
        if (live.FieldProperties.IsPhotoStudio) OpenPhotoStudioMenu();
    }

    void OpenPhotoStudioMenu()
    {
        if (PhotoStudioOpen || uiRoot == null || assets == null || hudModel == null) return;
        if (photoStudioMovie != null)
        {
            photoStudioMovie.Host.Unload();
            photoStudioMovie.QueueFree();
            photoStudioMovie = null;
        }
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = photoStudioMenu = new PhotoStudioMenuDialogController
        {
            IsFreeCameraMode = () => live?.CameraModeId == 1,
            FreeCameraChanged = on =>
            {
                live?.SetPhotoStudioFreeCamera(on);
                SetCameraModeHelp(on);
            },
            ScreenshotRequested = TakePhotoStudioScreenshot,
        };
        var m = photoStudioMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (photoStudioMovie == m) photoStudioMovie = null;
        };
        uiRoot.AddChild(m);
    }

    void ClosePhotoStudioMenu()
    {
        if (photoStudioMenu == null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (photoStudioMenu.FreeCamera)
        {
            live?.SetPhotoStudioFreeCamera(false);
            SetCameraModeHelp(false);
        }
        photoStudioMenu.Close();
        photoStudioMenu = null;
    }

    void TakePhotoStudioScreenshot()
    {
        var vp = GetViewport();
        if (vp == null) return;
        using var img = vp.GetTexture()?.GetImage();
        if (img == null) return;
        bool png = Settings.ScreenshotPng;
        string dir = ProjectSettings.GlobalizePath("user://screenshots");
        DirAccess.MakeDirRecursiveAbsolute(dir);
        string path = System.IO.Path.Combine(dir, $"ms2_{DateTime.UtcNow:yyyyMMdd_HHmmss}.{(png ? "png" : "jpg")}");
        if (png) img.SavePng(path);
        else img.SaveJpg(path);
        GD.Print($"photo studio: screenshot saved to {path}");
    }
}
