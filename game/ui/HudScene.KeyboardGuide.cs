using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIKeyboardGuideDialog (0x4f0f, movie uikeyboardguidedialog, uikeyboardguidedialog.cpp): the key layout sheet toggled from the upper
/// HUD's keyboard guide button (OnKeyboardGuideClick, uiupperhuddialog.cpp:513-516).
/// </summary>
public partial class HudScene
{
    KeyboardGuideDialogController keyboardGuide;
    MovieDialog keyboardGuideMovie;

    bool KeyboardGuideOpen => keyboardGuideMovie != null && keyboardGuide?.IsClosed == false;

    /// <summary>CUIService::ToggleDialog(0x4f0f): open when closed, else close.</summary>
    void ToggleKeyboardGuide()
    {
        if (KeyboardGuideOpen) keyboardGuide.Close();
        else OpenKeyboardGuide();
    }

    void OpenKeyboardGuide()
    {
        if (GuideRefusesOpen("KeyboardGuideDialog")) return;
        if (keyboardGuideMovie != null)
        {
            keyboardGuideMovie.Host.Unload();
            keyboardGuideMovie.QueueFree();
            keyboardGuideMovie = null;
        }
        var c = keyboardGuide = new KeyboardGuideDialogController();
        c.DeviceName = () => GameOptionHost.InputDeviceName(assets.Packs);
        var m = keyboardGuideMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (keyboardGuideMovie == m) keyboardGuideMovie = null;
        };
        uiRoot.AddChild(m);
    }
}
