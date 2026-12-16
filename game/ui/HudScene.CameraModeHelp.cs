using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UICameraModeHelpDialog (0x4f3e, <see cref="CameraModeHelpDialogController"/>): the home menu's free camera opens it
/// (CUIService::OpenDialog) and closes it (CloseDialog) when the camera is left (uihomemenudialog.cpp:668-684).
/// </summary>
public partial class HudScene
{
    CameraModeHelpDialogController cameraModeHelp;
    MovieDialog cameraModeHelpMovie;

    /// <summary>OpenDialog(0x4f3e) or CloseDialog(0x4f3e).</summary>
    internal void SetCameraModeHelp(bool open)
    {
        if (!open)
        {
            if (cameraModeHelpMovie != null && cameraModeHelp?.IsClosed == false) cameraModeHelp.Close();
            return;
        }
        if (cameraModeHelpMovie != null && cameraModeHelp?.IsClosed == false) return;
        if (cameraModeHelpMovie != null)
        {
            cameraModeHelpMovie.Host.Unload();
            cameraModeHelpMovie.QueueFree();
            cameraModeHelpMovie = null;
        }
        var c = cameraModeHelp = new CameraModeHelpDialogController();
        var m = cameraModeHelpMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        m.View.AllowInPhotoMode = true;
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (cameraModeHelpMovie == m) cameraModeHelpMovie = null;
        };
        uiRoot.AddChild(m);
    }
}
