using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIKeySettingSelectDialog (ms2/client/ms2/uikeysettingselectdialog.cpp; UI id 0x4f65): keyboard vs mouse control
/// preset picker opened from the upper HUD input-mode button (OnInputModeClick, uiupperhuddialog.cpp:519-522).
/// </summary>
public sealed class KeySettingSelectController : UiController
{
    public const int UiId = 0x4f65;

    public override string Movie => "uikeysettingselectdialog";
    protected override string EntityMethod => "alignment";
    public override string TypeName => "KeySettingSelectDialog";   // GetTypeName (uikeysettingselectdialog.cpp:71)
    protected override bool TweenEnabled => true;                  // SetTweenEnabled(1) (:58)

    object keyboardButton, mouseButton;

    /// <summary>Raised after the player picks keyboard (false) or mouse (true) mode and the preset XML has been applied
    /// to <see cref="UiModel.Keys"/> (FUN_140c58690, uikeysettingselectdialog.cpp:101-123).</summary>
    public event Action<bool> ModeSelected;

    /// <summary>Whether the window opens by itself, for key table mode 9 and for a key reset: with feature 0xaf (MouseContoller) as in the
    /// global client, and never on a device played by touch (ours), where neither layout has a key to press. There the server keeps no
    /// choice, so the question comes at the next login on a computer.</summary>
    public static bool AsksByItself(bool mouseFeature, bool touchDevice) => mouseFeature && !touchDevice;

    /// <summary>The global client's SetAskGamepad (set by key table mode 9 with the game pad feature on, never by the HUD button or a key
    /// reset): the next choice is followed by the question for a game pad (global 0x140682cc0).</summary>
    public bool AskGamepad;
    /// <summary>The input service with its pad polling on, then DetectGamePad: the kind of the pad found, 0 for none.</summary>
    public Func<int> SearchPad;
    /// <summary>SetGamepadEnabled (@0x14125f670) with notify off.</summary>
    public Action<bool> SetGamepadEnabled;
    /// <summary>ShowMessageBoxWithCallback(text, type, callback).</summary>
    public Action<string, int, Func<int, MessageBoxData, bool>> ShowBox = (text, type, callback) => MessageBoxQueue.ShowWithCallback(text, type, callback);
    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> CommonByKey = key => MessageBoxData.CommonByKey(key);

    /// <summary>OnLoadComplete (uikeysettingselectdialog.cpp:84-98): binds m_button1 (keyboard) and m_button2 (mouse)
    /// and enables both iff CKeyTable::GetLocked() == 0.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        bool unlocked = !(Model.Keys?.Locked == true || Model.ServerKeys?.Locked == true);
        keyboardButton = Host.Child("m_button1");
        if (keyboardButton != null)
        {
            Listen(keyboardButton, "buttonClick", () => SelectMode(false));
            Host.Set(keyboardButton, "enabled", unlocked);
        }
        mouseButton = Host.Child("m_button2");
        if (mouseButton != null)
        {
            Listen(mouseButton, "buttonClick", () => SelectMode(true));
            Host.Set(mouseButton, "enabled", unlocked);
        }
    }

    /// <summary>FUN_140c58690 (uikeysettingselectdialog.cpp:101-123): loads DefaultKey.xml (keyboard) or
    /// DefaultMouseControlKey.xml (mouse) with send-to-server, notifies the host for mouse-control state / option
    /// refresh / quick-slot refresh, and closes. With <see cref="AskGamepad"/> the window stays until the pad box is answered.</summary>
    void SelectMode(bool mouseControl)
    {
        Model.Keys?.LoadDefaultKeys(
            mouseControl ? KeyTable.DefaultMouseControlKeyPath : KeyTable.DefaultKeyPath,
            sendToServer: true);
        ModeSelected?.Invoke(mouseControl);
        if (AskGamepad && Model.IsFeatureEnabled(Feature.GamePad)) AskForGamepad();
        else Close();
    }

    /// <summary>The end of the global client's choice (global 0x140682cc0): with a pad a yes/no box names it, without one a box says that
    /// none is connected. Both boxes close the window from their answer (global 0x140683140, 0x140683200).</summary>
    void AskForGamepad()
    {
        AskGamepad = false;
        int found = SearchPad?.Invoke() ?? PadKinds.None;
        if (found == PadKinds.None)
        {
            ShowBox(CommonByKey("s_gameoption_input_gamepad_disconnect"), 0, (_, _) => { Close(); return true; });
            return;
        }
        string name = CommonByKey(PadKinds.DisplayNameKey(found)) ?? "";
        ShowBox(Ms2.Quest.ClientFormat.Format(CommonByKey("s_gameoption_input_gamepad_use_select") ?? "", name), 1, (button, _) =>
        {
            SetGamepadEnabled?.Invoke(button == 0);
            // the kind is read again at the answer: DefaultPSKey.xml for the DualShock kind, DefaultXboxKey.xml for all else
            if (button == 0) Model.Keys?.LoadDefaultPadKeys(SearchPad?.Invoke() == PadKinds.Dual ? PadKinds.Dual : PadKinds.XInput);
            Close();
            return true;
        });
    }

    void Listen(object target, string type, Action action)
    {
        Func<object[], object> f = _ => { action(); return null; };
        Host.Invoke(target, "addEventListener", type, f, false, 0, false);
    }
}
