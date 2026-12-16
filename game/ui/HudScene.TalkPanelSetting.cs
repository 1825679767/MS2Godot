using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UITalkPanelSettingDialog (0x4e62, <see cref="TalkPanelSettingController"/>): the chat tab settings the chat window opens
/// (CUIService::OpenDialog(0x4e62) from UIMessenger vfunc_92 / vfunc_96, uimessenger.cpp:2156 / :2223), and
/// CUIService::IsDialogClosed(0x4e62) the window asks before it opens it.
/// </summary>
public partial class HudScene
{
    TalkPanelSettingController talkPanelSetting;
    MovieDialog talkPanelSettingMovie;

    bool TalkPanelSettingOpen => talkPanelSetting != null && !talkPanelSetting.IsClosed;

    /// <summary>The chat log's hooks for the dialog.</summary>
    void WireTalkPanelSetting()
    {
        ChatLog.OpenNewTabDialog = OpenTalkPanelSetting;
        ChatLog.IsNewTabDialogClosed = () => !TalkPanelSettingOpen;
    }

    /// <summary>CUIService::OpenDialog(0x4e62): an open dialog stays as it is.</summary>
    void OpenTalkPanelSetting()
    {
        if (TalkPanelSettingOpen) return;
        if (talkPanelSettingMovie != null) { talkPanelSettingMovie.Host.Unload(); talkPanelSettingMovie.QueueFree(); talkPanelSettingMovie = null; }
        var c = new TalkPanelSettingController
        {
            Browser = ChatLog,
            CheckName = name => CommunityChecker().CheckTabName(name, out var msg) != 0 ? msg : null,
        };
        c.Unloaded += () => { talkPanelSettingMovie?.Host.Unload(); talkPanelSettingMovie?.QueueFree(); talkPanelSettingMovie = null; };
        talkPanelSetting = c;
        talkPanelSettingMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"talk panel setting: load={talkPanelSettingMovie.Loaded} mode={ChatLog.NewTabMode} tab={ChatLog.NewTabWindow?.CurrentTab?.Name?.Length ?? -1}");
        uiRoot.AddChild(talkPanelSettingMovie);
    }

    /// <summary>UITalkPanelSettingDialog::vfunc_13 (:148): its Return, ahead of the chat windows (the dialog sits above them in
    /// the key walk and takes every Return); its Esc is the walk's (EscapeKey -> vfunc_69).</summary>
    bool TalkPanelSettingKeys(InputEvent e)
    {
        if (!TalkPanelSettingOpen || e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter }) return false;
        if (talkPanelSettingMovie == null || !talkPanelSettingMovie.Loaded || !talkPanelSettingMovie.View.IsVisibleInTree()) return false;
        return talkPanelSetting.EnterKey();
    }
}
