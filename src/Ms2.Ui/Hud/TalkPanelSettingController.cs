using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>
/// UITalkPanelSettingDialog (client/ms2/uitalkpanelsettingdialog.cpp, UI id 0x4e62, type name "TalkPanelSettingDialog", movie
/// uitalkpanelsettingdialog): the chat tab's name and switches. The chat window opens it for a new tab (its tab menu, mode 1)
/// or for the additive tab it has just made (mode 2) (UIMessenger vfunc_96 :2223 / vfunc_92 :2156, :2165); the window and the
/// mode are the messenger state's <see cref="MessengerBrowser.NewTabWindow"/> / <see cref="MessengerBrowser.NewTabMode"/>.
/// OK and Apply rename the window's current tab and read the switches into it (FUN_141b236c0); the window saves itself where
/// the client saves it (<see cref="MessengerController.SaveTransform"/>). Closing a mode 2 dialog that never applied removes
/// the new tab again (vfunc_69 / OnCloseDialog).
/// </summary>
public sealed class TalkPanelSettingController : UiController
{
    public const int UiId = 0x4e62;
    /// <summary>The DIK code of Return (vfunc_13).</summary>
    public const int DikReturn = 0x1c;

    public override string Movie => "uitalkpanelsettingdialog";
    protected override bool TweenEnabled => true;   // UITalkPanelSettingDialog ctor: SetTweenEnabled(1) (uitalkpanelsettingdialog.cpp:75)
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass("scaleform.ms2.controls.dialog.TalkPanelSettingDialog");
    public override string TypeName => "TalkPanelSettingDialog";
    /// <summary>FUN_1422dc3b0(1) in the ctor: the dialog takes keys while its tab name field has the focus.</summary>
    public override bool KeysWhileTextFocused => true;

    /// <summary>The messenger state's m_p48.</summary>
    public MessengerBrowser Browser;
    /// <summary>CBanTextChecker::FUN_140225f70 (the tab name check): the message when the name is refused, null when it
    /// passes. Null = no checker (the check is skipped, as with no CommonString checker).</summary>
    public Func<string, string> CheckName;
    /// <summary>The message box queue (FUN_140d73bc0 / ShowMessageBox).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;

    bool applied;       // m_2c0
    AsObject root;      // m_settingMenu

    MessengerController Window => Browser?.NewTabWindow;

    /// <summary>vfunc_69 (@0x141b22620, :91), the Esc close: a mode 2 tab that was never applied leaves the window again.</summary>
    public override void EscapeClose()
    {
        RemoveUnappliedTab();
        Close();
    }

    /// <summary>vfunc_67 (@0x141b226d0, :112): the dialog closes, the new tab state clears and the chat windows take the
    /// mouse again.</summary>
    public override void Close()
    {
        base.Close();
        if (Browser != null)
        {
            Browser.ResetNewTab();
            Browser.SetWindowsActive(true);
        }
        root = null;
    }

    /// <summary>vfunc_69 / OnCloseDialog (:91, :236): mode 2 without an apply removes the window's current tab and saves it.</summary>
    void RemoveUnappliedTab()
    {
        if (applied || Browser == null || Browser.NewTabMode != 2) return;
        var w = Window;
        var tab = w?.CurrentTab;
        if (tab == null) return;
        w.RemoveTabByName(tab.Name);
        w.SaveTransform();
    }

    /// <summary>OnLoadComplete (@0x141b22730, :122): the current tab's name in the field with its text selected, its
    /// switches on the panel, and the chat windows stop taking the mouse.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        root = Host.Child("m_settingMenu") as AsObject;
        if (root == null) { Host.RT.NoteMissing("talk panel setting dialog: m_settingMenu"); return; }
        applied = false;
        var tab = Window?.CurrentTab;
        if (tab != null)
        {
            if (Host.Child("m_tab", root) is AsObject input)
            {
                Host.Set(input, "text", tab.Name);
                FocusAndSetSelection(input, 0, tab.Name.Length);
                Validate(input);
            }
            ShowPanel(tab.Panel);
        }
        Browser?.SetWindowsActive(false);
    }

    /// <summary>ASTextInput::FocusAndSetSelection (astextinput.cpp:264).</summary>
    void FocusAndSetSelection(AsObject input, int begin, int end)
    {
        if (Rt.ToNumber(Host.Get(input, "focused")) == 0) Host.Set(input, "focused", 1);
        Validate(input);
        if (Host.Get(input, "textField") is AsObject tf) Host.Invoke(tf, "setSelection", begin, end);
    }

    /// <summary>ASUIComponent::vfunc_24(true): invalidate, then validateNow.</summary>
    void Validate(AsObject c)
    {
        Host.Invoke(c, "invalidate");
        Host.Invoke(c, "validateNow");
    }

    /// <summary>vfunc_13 (@0x141b22970, :148), Return: with the name field focused a name that applies moves the focus to
    /// Apply (on PC the platform request vfunc_37 answers 1 at once). Return is always taken.</summary>
    public bool EnterKey()
    {
        if (IsClosed || root == null) return false;
        if (Host.Child("m_tab", root) is AsObject input && Rt.ToNumber(Host.Get(input, "focused")) != 0 && Apply(TabName()) == 1)
        {
            if (Host.Child("m_apply") is AsObject apply) Host.Set(apply, "displayFocus", true);   // ASUIComponent::SetDisplayFocus(1) (asuicomponent.cpp:139)
        }
        return true;
    }

    /// <summary>The dialog's close button (OnCloseDialog, :236) runs vfunc_69's removal before the close. The client matches
    /// the movie's names with _stricmp (vfunc_28, :177-236); the movie sends "OnOk", "eventApply", "eventInitialize" and
    /// "OnCloseDialog".</summary>
    public override bool OnCallbackBeforeDialog(string name, object[] args)
    {
        if (!string.Equals(name, "onclosedialog", StringComparison.OrdinalIgnoreCase)) return false;
        RemoveUnappliedTab();
        Close();
        return true;
    }

    /// <summary>vfunc_28 (@0x141b22c60, :177).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onok": if (Apply(TabName()) == 1) Close(); return true;
            case "eventinitialize": EventInitialize(); return true;
            case "eventapply": Apply(TabName()); applied = true; return true;
        }
        return false;
    }

    /// <summary>GetTabName (@0x141b23550, :259): the name field's text, "" without it.</summary>
    public string TabName() =>
        root != null && Host.Child("m_tab", root) is AsObject input ? Rt.ToString(Host.Get(input, "text")) ?? "" : "";

    /// <summary>EventInitialize (@0x141b23650, :267): the defaults on the panel, and the screen settings shared again at their
    /// defaults (17 / 50 / shown).</summary>
    public void EventInitialize()
    {
        var panel = new PanelSetting();
        if (Browser != null)
        {
            Browser.Global = true;
            Browser.GlobalScreen.FontSize = panel.Screen.FontSize;
            Browser.GlobalScreen.BackgroundAlpha = panel.Screen.BackgroundAlpha;
            Browser.GlobalScreen.ShowDamage = panel.Screen.ShowDamage;
        }
        ShowPanel(panel);
    }

    /// <summary>
    /// FUN_141b236c0 (@0x141b236c0, :277): an empty name is box 0x85, a refused one the checker's message, a name another tab
    /// of any window holds box 0x86; else the switches go into the current tab, the tab takes the name and redraws, and with the
    /// screen settings shared every log line and window take their size and alpha. 1 = applied.
    /// </summary>
    public int Apply(string name)
    {
        var w = Window;
        var tab = w?.CurrentTab;
        if (tab == null) return 0;
        if (string.IsNullOrEmpty(name))
        {
            ShowBox(MessageBoxQueue.Create(0, MessageBoxData.Common(0x85), null, ""));
            return 0;
        }
        if (CheckName?.Invoke(name) is { } refused)
        {
            ShowBox(MessageBoxQueue.Create(0, refused, null, ""));
            return 0;
        }
        if (Browser == null || Browser.TabNameFree(tab, name))   // FUN_141b23a40: 1 without the window or the state
        {
            string oldName = tab.Name;
            ReadPanel(tab.Panel);
            w.RenameTab(oldName, name);
            w.ReselectCurrentTab();
            if (Browser != null && Browser.Global)
            {
                Browser.SetFontSize((uint)Browser.GlobalScreen.FontSize);
                Browser.SetBackgroundAlpha((uint)Browser.GlobalScreen.BackgroundAlpha);
            }
            w.SaveTransform();
            return 1;
        }
        ShowBox(MessageBoxQueue.Create(0, MessageBoxData.Common(0x86), null, ""));
        return 0;
    }

    /// <summary>The switch check boxes of the panel, in the client's read order (FUN_141b23ab0 :333 / FUN_141b24ee0 :388):
    /// the movie child, the setting's element and key, and the feature it needs (0 = none).</summary>
    static readonly (string Child, string Element, string Key, int Feature)[] Switches =
    {
        ("m_subjectAll", "Subject", "all", 0), ("m_super", "Subject", "super", 0), ("m_world", "Subject", "world", 0),
        ("m_channel", "Subject", "channel", 0), ("m_social", "Subject", "social", 0), ("m_party", "Subject", "party", 0),
        ("m_guild", "Subject", "guild", 0), ("m_whisper", "Subject", "whisper", 0),
        ("m_club", "Subject", "club", PanelSetting.ClubFeature), ("m_partyInvite", "Subject", "partyInvite", 0),
        ("m_dungeonHelp", "Subject", "dungeonHelp", PanelSetting.DungeonHelpFeature),
        ("m_requireAll", "Require", "all", 0), ("m_meso", "Require", "meso", 0), ("m_merat", "Require", "merat", 0),
        ("m_token", "Require", "token", 0), ("m_exp", "Require", "experience", 0), ("m_item", "Require", "item", 0),
        ("m_auth", "Require", "auth", 0),
        ("m_noticeAll", "Notice", "all", 0), ("m_user", "Notice", "user", 0), ("m_trade", "Notice", "trade", 0),
        ("m_community", "Notice", "community", 0), ("m_noticeFriend", "Notice", "friend", 0),
        ("m_noticeGuild", "Notice", "guild", 0), ("m_noticeParty", "Notice", "party", 0), ("m_noticeClub", "Notice", "club", 0),
        ("m_noticeMentoring", "Notice", "mentoring", 0), ("m_noticeEtc", "Notice", "etc", 0),
        ("m_systemAll", "System", "all", 0), ("m_event", "System", "event", 0), ("m_notice", "System", "notice", 0),
    };

    bool FeatureOn(int feature) => feature == 0 || Model.IsFeatureEnabled(feature);

    /// <summary>FUN_141b23ab0 (@0x141b23ab0, :333): the panel's choices into the tab: the shared flag; alpha, font size and the
    /// damage switch into the tab's own and the shared screen settings; each switch from its check box (unchanged without
    /// it, and the club / dungeon help switches only with their features).</summary>
    public void ReadPanel(PanelSetting panel)
    {
        if (root == null) return;
        if (Browser != null && Host.Child("m_entire", root) is AsObject entire) Browser.Global = Selected(entire);
        if (Host.Child("m_sliderTransparent", root) is AsObject alpha)
        {
            int v = (int)Rt.ToNumber(Host.Get(alpha, "value"));
            panel.Screen.BackgroundAlpha = v;
            if (Browser != null) Browser.GlobalScreen.BackgroundAlpha = v;
        }
        if (Host.Child("m_sliderFontsize", root) is AsObject font)
        {
            int v = (int)Rt.ToNumber(Host.Get(font, "value"));
            panel.Screen.FontSize = v;
            if (Browser != null) Browser.GlobalScreen.FontSize = v;
        }
        if (Host.Child("m_damageShow", root) is AsObject show)
        {
            int v = Selected(show) ? 1 : 0;
            panel.Screen.ShowDamage = v;
            if (Browser != null) Browser.GlobalScreen.ShowDamage = v;
        }
        foreach (var (child, element, key, feature) in Switches)
        {
            if (!FeatureOn(feature)) continue;
            if (Host.Child(child, root) is AsObject box) panel.Set(element, key, Selected(box) ? 1 : 0);
        }
    }

    bool Selected(AsObject box) => Rt.ToBoolean(Host.Get(box, "selected"));

    /// <summary>FUN_141b24ee0 (@0x141b24ee0, :388): the tab's choices on the panel; the club and dungeon help boxes are hidden
    /// without their features. Apply starts disabled and the movie aligns its boxes (alignCheckBox).</summary>
    public void ShowPanel(PanelSetting panel)
    {
        if (root == null) return;
        var screen = Browser != null ? Browser.ScreenOf(panel) : panel.Screen;
        Host.Set(Host.Child("m_entire", root), "selected", Browser?.Global ?? false);
        Host.Set(Host.Child("m_sliderTransparent", root), "value", screen.BackgroundAlpha);
        if (Host.Child("m_sliderFontsize", root) is AsObject fontSlider)
        {
            // uitalkpanelsettingdialog hardcodes maximum = 18; extend to MessengerBrowser.MaxFontSize (24) before setting value
            Host.Set(fontSlider, "maximum", (double)MessengerBrowser.MaxFontSize);
            Host.Set(fontSlider, "value", screen.FontSize);
        }
        Host.Set(Host.Child("m_damageShow", root), "selected", screen.ShowDamage != 0);
        Host.Set(Host.Child("m_damageHide", root), "selected", screen.ShowDamage == 0);
        foreach (var (child, element, key, feature) in Switches)
        {
            var box = Host.Child(child, root);
            if (!FeatureOn(feature)) { Host.SetVisible(box, false); continue; }
            Host.Set(box, "selected", panel[element, key] != 0);
        }
        Host.Set(Host.Child("m_apply"), "enabled", false);
        Host.Invoke(root, "alignCheckBox");
    }
}
