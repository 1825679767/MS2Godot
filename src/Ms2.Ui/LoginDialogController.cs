namespace Ms2.Ui;

/// <summary>
/// UILoginDialog (ms2/client/ms2/uilogindialog.cpp): the login dialog's C++ side over the uilogindialog movie
/// (scaleform.ms2.controls.dialog.LoginDialog). What the client does with the answers (the login request, the connect)
/// is the host's: <see cref="Connect"/>, <see cref="EndPopdown"/>.
/// </summary>
public sealed class LoginDialogController : UiController
{
    public override string Movie => "uilogindialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uilogindialog.cpp:170)

    /// <summary>UILoginDialog's ctor sets the flag 0 (uilogindialog.cpp:171): vfunc_56, an always-on one.</summary>
    public override bool AlwaysOn => true;
    protected override string EntityMethod => "initData";

    /// <summary>
    /// No startOpen on load: UIDialog::OnLoadComplete invokes it only when m_c4 is set (uidialog.cpp:704-719), m_c4 starts
    /// at 0 (uidialog.cpp:199) and only SetTweenEnabled sets it, which UILoginDialog's constructor does not call
    /// (uilogindialog.cpp:166-174). The movie's own timeline plays its "popup" label.
    /// </summary>
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.Dialog;    // a UIDialog whose ctor keeps m_2c 25 (uidialog.cpp:202)

    /// <summary>The id initData gets: DAT_143af37a0 (an id given at start-up), else GameOption's saved id.</summary>
    public string SavedId = "";
    /// <summary>GetRegionCode(GetRegion()), initData's fourth argument.</summary>
    public string RegionCode = "KR";
    public string LocaleNameLabel { get; set; }

    /// <summary>GameOption m_bSaveId, as OnLoadComplete and OnSaveID set it.</summary>
    public bool SaveId { get; private set; }

    /// <summary>The save id box's state was stored into GameOption (OnLoadComplete :272, OnSaveID :346). The host keeps it where
    /// the login's write of the id reads it.</summary>
    public event Action<bool> SaveIdChanged;

    /// <summary>OnConnect (uilogindialog.cpp:523-538): on the login scene, UISceneLogin::FUN_141acfad0 with this dialog's id.</summary>
    public event Action Connect;
    /// <summary>
    /// OnEndPopdown(1) (uilogindialog.cpp:190-201), the popdown's last frame: the connect to the login server (ConnectTo
    /// g_strServerAddr), except on the login scene with the region list used (<see cref="SceneLoginController.BindLoginDialog"/>).
    /// </summary>
    public event Action EndPopdown;

    /// <summary>
    /// OnLoadComplete (uilogindialog.cpp:263-279): initData(id, saveId = id given, localedName = true, region).
    /// <para>Then the password field is masked, which the original never does: UILoginDialog sets nothing on m_inputPW and
    /// the movie's TextInput keeps displayAsPassword false, so the password showed in clear text (on streams and
    /// screenshots too). A deliberate improvement; the id field stays clear. A masked field also keeps the window's IME off,
    /// as the client's IMEManager does for password fields (<see cref="WindowIme.WantsIme"/>).</para>
    /// </summary>
    public override void OnLoadComplete()
    {
        if (Host.Get(Host.Entity, "m_inputPW") is { } pw) Host.Set(pw, "displayAsPassword", true);
        var kept = Kept;
        Kept = null;
        SaveId = kept?.SaveId ?? SavedId.Length > 0;
        SaveIdChanged?.Invoke(SaveId);
        Host.Invoke(Host.Entity, "initData", kept?.Id ?? SavedId, SaveId, true, RegionCode);
        if (LocaleNameLabel != null && Host.Get(Host.Entity, "m_chkLocaledName") is { } locale)
            Host.Set(locale, "label", LocaleNameLabel);
        if (kept is not { } input) return;
        SetInputText("m_inputID", input.Id);
        SetInputText("m_inputPW", input.Password);
    }

    /// <summary>Ours: what the player has entered, kept over the scene's rebuild for a language switch.</summary>
    public readonly record struct Input(string Id, string Password, bool SaveId)
    {
        /// <summary>Never the password: this text can reach a log.</summary>
        public override string ToString() => "login input";
    }

    /// <summary>What the fields hold now; before the movie is loaded what they are about to be given (<see cref="Kept"/>, null
    /// when that is the stored id).</summary>
    public Input? Typed() => Kept ?? (Host?.Entity == null ? null : new Input(Id, Password, SaveId));

    /// <summary>Put into the fields in place of <see cref="SavedId"/> when the movie loads, then dropped.</summary>
    public Input? Kept { get; set; }

    /// <summary>Ours: from the Login button (OnConnect) to the failure that shows the dialog again.</summary>
    public bool Connecting { get; private set; }

    /// <summary>vfunc_28 (uilogindialog.cpp:330-393).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, "OnConnect")) { Connecting = true; Connect?.Invoke(); return true; }
        if (Is(name, "OnSaveID"))
        {
            if (args.Length == 0) return false;
            SaveId = args[0] is bool b && b;
            SaveIdChanged?.Invoke(SaveId);
            return true;
        }
        if (Is(name, "OnEndPopdown")) { EndPopdown?.Invoke(); return true; }
        if (Is(name, "OnChkLocaleName"))
        {
            // unchecked after 2019-02-06 15:00: a message box "you must use a locale account" (the client's Korean text) whose answer
            // (FUN_1419e2690, uilogindialog.cpp:476-482) selects the box again
            if (args.Length > 0 && !(args[0] is bool c && c)) LocaleNameRequired?.Invoke();
            return true;
        }
        return false;
    }

    /// <summary>The locale-name box was unchecked: the host shows the message box, then calls <see cref="SelectLocaleName"/>.</summary>
    public event Action LocaleNameRequired;

    /// <summary>FUN_1419e2690 (uilogindialog.cpp:476-482): m_chkLocaledName selected again.</summary>
    public void SelectLocaleName()
    {
        if (Host.Get(Host.Entity, "m_chkLocaledName") is { } box) Host.Set(box, "selected", true);
    }

    /// <summary>vfunc_13 (uilogindialog.cpp:310-327): Enter -> onEnterKey.</summary>
    public void EnterKey() => Host.Invoke(Host.Entity, "onEnterKey");

    /// <summary>vfunc_13 (uilogindialog.cpp:310-327): Tab -> onTabKey.</summary>
    public void TabKey() => Host.Invoke(Host.Entity, "onTabKey");

    /// <summary>ShowConnectFailure (uilogindialog.cpp:500-507): failConnect, popup, only with the dialog's movie loaded (m_30).</summary>
    public void ShowConnectFailure()
    {
        Connecting = false;
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "failConnect");
        Host.Invoke(Host.Entity, "popup");
    }

    /// <summary>
    /// FUN_1419e28a0 (uilogindialog.cpp:510-514): popdown, only with the dialog's movie loaded (m_30). The movie's
    /// LobbyDialog.popdown plays the login_dialog symbol's "popdown" label (frame 10 to its frame 35, 25 frames at the
    /// movie's 60 fps, about 417 ms), whose last frame sends OnEndPopdown (<see cref="EndPopdown"/>).
    /// </summary>
    public void Popdown()
    {
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "popdown");
    }

    /// <summary>FUN_1419e2370 (uilogindialog.cpp:438-446): m_inputID's text.</summary>
    public string Id => InputText("m_inputID");

    /// <summary>FUN_1419e2450 (uilogindialog.cpp:449-457): m_inputPW's text.</summary>
    public string Password => InputText("m_inputPW");

    /// <summary>The locale name box's state (SendLoginRequest, uilogindialog.cpp:208-216: m_chkLocaledName->IsSelected()).</summary>
    public bool LocaleName => Host?.Entity != null && Host.Get(Host.Entity, "m_chkLocaledName") is { } box && Host.Get(box, "selected") is true;

    string InputText(string member) =>
        Host?.Entity != null && Host.Get(Host.Entity, member) is { } input && Host.Get(input, "text") is string s ? s : "";

    public void UseRegisteredId(string id)
    {
        SetInputText("m_inputID", id);
        SetInputText("m_inputPW", "");
    }

    void SetInputText(string member, string text)
    {
        if (Host.Get(Host.Entity, member) is { } input) Host.Set(input, "text", text);
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
