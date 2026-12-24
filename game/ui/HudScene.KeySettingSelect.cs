using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIKeySettingSelectDialog (0x4f65, movie uikeysettingselectdialog, uikeysettingselectdialog.cpp): keyboard vs mouse
/// preset selector toggled from the upper HUD input-mode button (OnInputModeClick, uiupperhuddialog.cpp:519-522).
/// </summary>
public partial class HudScene
{
    KeySettingSelectController keySettingSelect;
    MovieDialog keySettingSelectMovie;

    bool KeySettingSelectOpen => keySettingSelectMovie != null && keySettingSelect?.IsClosed == false;

    /// <summary>CUIService::ToggleDialog(0x4f65): open when closed, else close.</summary>
    void ToggleKeySettingSelect()
    {
        if (KeySettingSelectOpen) keySettingSelect.Close();
        else OpenKeySettingSelect();
    }

    /// <summary>The global client's key table mode 9: with feature 0xaf "MouseContoller" (its number there is 0xc2) the window opens. A packet
    /// that came before the HUD is taken when the HUD is up. With feature 0xb5 "GamePad" (0xc9 there) the choice is followed by the
    /// question for a pad, also in a window that was open already (keytable.cpp:424-435).</summary>
    void OpenAskedKeySettingSelect()
    {
        if (Ms2Godot.Net.LiveSession.Instance?.KeyTable.TakeSelectAsked() != true) return;
        if (!KeySettingSelectController.AsksByItself(hudModel.IsFeatureEnabled(0xaf), TouchDisplay.Device)) return;
        if (!KeySettingSelectOpen) OpenKeySettingSelect();
        if (KeySettingSelectOpen && PadFeature()) keySettingSelect.AskGamepad = true;
    }

    void OpenKeySettingSelect()
    {
        if (GuideRefusesOpen("KeySettingSelectDialog")) return;
        if (keySettingSelectMovie != null)
        {
            keySettingSelectMovie.Host.Unload();
            keySettingSelectMovie.QueueFree();
            keySettingSelectMovie = null;
        }
        var c = keySettingSelect = new KeySettingSelectController
        {
            SearchPad = () => GameOptionHost.SearchPadKind(PadFeature()),
            SetGamepadEnabled = use => GameOptions.SetGamepadEnabled(GameOptions.GamePad, use, notify: false),
        };
        // FUN_140c58690 (uikeysettingselectdialog.cpp:101-123): store EnableMouseControl, save character settings,
        // apply CMouseController::SetEnabled (gameoptionstruct.cpp:1321-1328), update upper HUD indicator, reopen
        // active game-option tab, refresh quick slots, then NotifyChangeGameOptionInput 9..13 (uikeysettingselectdialog.cpp:121,
        // FUN_1412533f0, gameoptioninputdefault.cpp:851-855).
        c.ModeSelected += mouseControl =>
        {
            Ms2Godot.Movement.MoveInput.ClearKeyOrder();
            GameOptions.MouseControl.Value = mouseControl;
            GameOptions.SaveCharacterSettings();
            (field ?? FindField(this))?.SetMouseControl(mouseControl);
            upperHudSide?.SetMouseMode(mouseControl);
            if (optionHost?.IsClosed == false) optionDialog?.ReopenCurrentTab();
            playerInfo?.RebindSlots();
            for (int option = 9; option <= 13; option++) NotifyGameOptionInput(option);
        };
        var m = keySettingSelectMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (keySettingSelectMovie == m) keySettingSelectMovie = null;
        };
        uiRoot.AddChild(m);
    }
}
