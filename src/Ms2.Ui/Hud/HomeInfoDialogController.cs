using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>What the home info dialog reaches outside itself (UIHomeInfoDialog, uihomeinfodialog.cpp; OnRecommend / OnReport of
/// uicommon.cpp).</summary>
public interface IHomeInfoHost
{
    /// <summary>WorldService::GetLocalPlayer is there.</summary>
    bool HasLocalPlayer { get; }
    /// <summary>FUN_1418fd2f0 / CFieldData::FUN_140374410(field id): the current field is a home.</summary>
    bool InHomeField { get; }
    /// <summary>DAT_143ab2820: the own account id.</summary>
    long OwnAccount { get; }
    /// <summary>The CubeMapInformationService (null when there is none).</summary>
    CubeMapInfo CubeMap { get; }
    /// <summary>MyPC::IsInCubeMode.</summary>
    bool InCubeMode { get; }
    /// <summary>FUN_140930c50: in a house with a known owner.</summary>
    bool InOwnersHouse { get; }
    /// <summary>FUN_140930190 (accountsessionstate.cpp:537): the own last vote (DAT_143ab2920) is not before the server's last day
    /// change (IsNotRecentDayChange is 0).</summary>
    bool VoteDoneToday { get; }
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    bool Feature(int id);
    /// <summary>CFeatureManager::FUN_14036d710 (the red merat icon, feature 0x61).</summary>
    bool FeatureFlag(int id);
    /// <summary>FUN_141902580(false) (uicommon.cpp:1956): content shutdown 0x65 is off and feature 0xe9 is on.</summary>
    bool BlueprintAvailable { get; }
    /// <summary>WorldService::FUN_141bd1640(character id)'s vfunc_77: the name of that character when it is in the field, else null.</summary>
    string FieldCharacterName(long characterId);
    /// <summary>GetAddressText (@0x1412c7140): the home's name, or with a local player that has a plot (MyPC::FUN_141527ed0)
    /// CAddressTable::FormatChecked (<see cref="AddressTable.HomeInfoAddress"/>).</summary>
    string AddressText { get; }
    /// <summary>GetCurrentChannel (@0x14092f640).</summary>
    int CurrentChannel { get; }
    /// <summary>The own bank / doctor calls (PC m_n1184 / m_n1188) and the constants' cooltimes.</summary>
    HomeCooldowns Cooldowns { get; }
    /// <summary>GetServerTime.</summary>
    long ServerTime { get; }
    /// <summary>DAT_143ab2898: the wallet's meso.</summary>
    long WalletMeso { get; }
    /// <summary>GetMeratBalance() + GetRedMeratBalance().</summary>
    long WalletMerat { get; }
    /// <summary>Client::Constants StoreDepositMax (+0x4558).</summary>
    long StoreDepositMax { get; }
    /// <summary>FUN_140710590: the packet goes to the server.</summary>
    void Send(IOutPacket packet);
    /// <summary>CUIService::OpenDialog(id).</summary>
    void OpenDialog(int uiId);
    /// <summary>CUIService::ToggleDialog(id).</summary>
    void ToggleDialog(int uiId);
    /// <summary>FUN_1412c8470's UISystemMenuDialog::LeaveHome.</summary>
    void LeaveHome();
    /// <summary>MyPC::FUN_14152feb0(1, 0): the craft mode on.</summary>
    void EnterCraftMode();
    /// <summary>MyPC::SendCraftModeOff.</summary>
    void SendCraftModeOff();
    /// <summary>MyPC::FUN_1415283c0(1): the home bank call (StateHomeConvenient, kind 1).</summary>
    void CallBank();
    /// <summary>MyPC::FUN_1415286a0: the home doctor call.</summary>
    void CallDoctor();
    /// <summary>FUN_141275260(id, 1, 1): a common system notice.</summary>
    void Notice(int commonId);
}

/// <summary>
/// UIHomeInfoDialog (dialog 0x4ed8, GetTypeName "HomeInfoDialog" @0x1412c4d70; uihomeinfodialog.cpp): the home's info panel (notice,
/// address, architect score, vote, report, visitors book, leave) and the convenient panel (bank, doctor, the house balance and
/// its budget, the build helper list). Every amount it shows comes from the server (the cube map service's balance from
/// ResponseCube 0x35, the cooldowns from the times the server sent); the budget box only checks the typed amounts against the own
/// wallet before it sends, and a refusal sends nothing and changes nothing.
/// </summary>
public class HomeInfoDialogController : UiController
{
    public const int UiId = 0x4ed8;
    public const int EditUiId = 0x4f79;
    public const int VisitorsBookUiId = 0x4ed9;

    public override string Movie => "uihomeinfodialog";
    protected override string EntityMethod => "setMyHome";
    public override string TypeName => "HomeInfoDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uihomeinfodialog.cpp:204)
    /// <summary>The ctor's SetFlag(0, 1) (uihomeinfodialog.cpp:205): always on (UIDialog::vfunc_56), so the Esc key, the field Esc's
    /// open-dialog test and CloseAllDialogs pass it by (UIDialog::vfunc_13, uidialog.cpp:846; CUIService::IsDialogClosable,
    /// uiservice.cpp:1005).</summary>
    public override bool AlwaysOn => true;

    /// <summary>CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:724-730): the game scene's entry opens 0x4ed8 only
    /// once WorldService::GetLocalPlayer is present (worldservice_1.cpp:3140-3144), in a home field (outside one
    /// FUN_1412c72d0 closes it immediately), and when plot mode is not 3.</summary>
    public static bool ShouldOpenOnEntry(bool hasLocalPlayer, bool inHomeField, bool alreadyOpen, int plotMode) =>
        hasLocalPlayer && inHomeField && !alreadyOpen && plotMode != 3;

    readonly IHomeInfoHost host;
    /// <summary>m_178: the panel is minimized (OnTogglePanel flips it; the constructor clears it).</summary>
    public bool PanelMinimized { get; private set; }

    public HomeInfoDialogController(IHomeInfoHost host) { this.host = host; }

    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> Str = key => MessageBoxData.CommonByKey(key) ?? "";
    /// <summary>GetStringCommon(id) (and BlockFormat(id) with no argument).</summary>
    public Func<int, string> Common = MessageBoxData.Common;
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>OnReport (@0x1418fcee0, uicommon.cpp:310-328): reports the home's owner account and home name (CUserReportData type 4).</summary>
    public Action<long, string> Report;
    /// <summary>The movie's <c>setMyHome</c> / <c>setMinimize</c> (ASDialog::Invoke); null for the entity.</summary>
    public Action<string, object[]> CallMovie;

    void Call(string name, params object[] args)
    {
        if (CallMovie != null) CallMovie(name, args);
        else Host.Invoke(Host.Entity, name, args);
    }

    /// <summary>vfunc_55: the dialog is closed.</summary>
    bool ClosedNow => Host == null || Host.Entity == null || IsClosed;
    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the own account owns the home.</summary>
    bool Owns => host.OwnAccount != 0 && host.CubeMap != null && host.CubeMap.Owner == host.OwnAccount;
    object Panel => Host?.Child("m_homeInfoPanel");
    object PanelChild(string name) => Panel is { } p ? Host.Child(name, p) : null;
    object Convenient => PanelChild("m_homeConvenientPanel");

    /// <summary>OnLoadComplete (@0x1412c4dc0, :215): UIDialog's, then the fill; when it keeps the dialog, m_channel gets one row
    /// "%s %d" of common 0x579 and the channel, selected and disabled.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!Fill()) return;
        if (Host.Child("m_channel") is not { } channel) return;
        var dp = Host.Get(channel, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "push", Host.Obj(("label", Common(0x579) + " " + host.CurrentChannel)));   // AddItemRow
        Host.Invoke(channel, "invalidate");                                                                                 // vfunc_24(true)
        Host.Invoke(channel, "validateNow");
        Host.Set(channel, "selectedIndex", 0);
        Host.Set(channel, "enabled", false);
    }

    /// <summary>vfunc_43 (@0x1412c4fc0): the dialog is placed top right (vfunc_2(6, 0, 0)).</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 6, 0, 0);
    }

    /// <summary>vfunc_28 (@0x1412c5030, :243-301): UIDialog's first, then the movie's calls compared without case. OnRecommend and
    /// OnReport answer with their own result; an unknown name is not handled.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, "OnTogglePanel")) OnTogglePanel();
        else if (Is(name, "OnNoticeModify")) host.OpenDialog(EditUiId);
        else if (Is(name, "OnVisitorsBook")) host.ToggleDialog(VisitorsBookUiId);
        else if (Is(name, "OnHomeLeave")) host.LeaveHome();
        else if (Is(name, "OnRecommend")) return OnRecommend();
        else if (Is(name, "OnReport")) return OnReport();
        else if (Is(name, "OnConstruct")) OnConstruct();
        else if (Is(name, "OnBank")) OnBank();
        else if (Is(name, "OnDoctor")) OnDoctor();
        else if (Is(name, "OnBalance")) OnBalance();
        else if (Is(name, "OnRemoveUser"))
        {
            // ASData::SetArgsIfAny: only with an argument; its string is the name
            if (args != null && args.Length > 0) host.Send(new HomeHelperRemoveRequest(RealName(Rt.ToString(args[0]))));
        }
        else return false;
        return true;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// FUN_1412c72d0 (@0x1412c72d0): no local pc keeps the dialog as it is (0). In a home field the movie's setMyHome(owner, craft,
    /// plot mode); outside the craft mode the notice, vote button, address and score, and the visitors book button by feature
    /// 0x3e; then the balance, the helper list, the item info and (for the owner) the cooldowns. Outside a home field the dialog
    /// closes.
    /// </summary>
    public bool Fill()
    {
        if (!host.HasLocalPlayer) return false;
        if (!host.InHomeField)
        {
            Close();                                 // vfunc_8(0)
            return false;
        }
        bool craft = host.InCubeMode;
        Call("setMyHome", Owns, craft, host.CubeMap?.PlotMode ?? 0);
        if (!craft)
        {
            UpdateNoticeText();
            UpdateRecommendButton();
            UpdateAddressText();
            UpdateScore();
            bool book = host.Feature(0x3e);
            if (PanelChild("m_visitorsBook") is { } b)
            {
                Host.Set(b, "enabled", book);
                Host.SetVisible(b, book);            // vfunc_3
            }
        }
        UpdateBalance();
        UpdateHelpers();
        SetItemInfo("", "");
        if (Owns) UpdateCooldowns();
        return true;
    }

    /// <summary>OnTogglePanel (@0x1412c7630): m_178 flips and the movie's setMinimize gets it.</summary>
    void OnTogglePanel()
    {
        PanelMinimized = !PanelMinimized;
        Call("setMinimize", PanelMinimized);
    }

    /// <summary>OnConstruct (@0x1412c7710): with a pc, the craft mode on outside it, else the craft mode off.</summary>
    void OnConstruct()
    {
        if (!host.HasLocalPlayer) return;
        if (!host.InCubeMode) host.EnterCraftMode();
        else host.SendCraftModeOff();
    }

    /// <summary>OnBank (@0x1412c7770): with a pc and no cooldown left, the bank call; else nothing.</summary>
    void OnBank()
    {
        if (!host.HasLocalPlayer) return;
        if (host.Cooldowns.BankRemainingMs(host.ServerTime) > 0) return;
        host.CallBank();
    }

    /// <summary>OnDoctor (@0x1412c77c0): with a pc and no cooldown left, the doctor call; else nothing.</summary>
    void OnDoctor()
    {
        if (!host.HasLocalPlayer) return;
        if (host.Cooldowns.DoctorRemainingMs(host.ServerTime) > 0) return;
        host.CallDoctor();
    }

    /// <summary>OnRecommend (@0x1418fd130, uicommon.cpp:332): a vote already given since the server's day change shows common 0x6df
    /// (0); in a home field owned by another account the yes / no box of 0xb14 tagged "confirmCommend" (1), whose yes the message
    /// box sends (UIMessageBox::SendRequestCube, RequestCube 0x19); else 0.</summary>
    bool OnRecommend()
    {
        if (host.VoteDoneToday)
        {
            ShowBox(MessageBoxQueue.Create(0, Common(0x6df), null, ""));
            return false;
        }
        if (host.InHomeField && host.CubeMap is { } m && m.Owner != 0 && m.Owner != host.OwnAccount)
        {
            ShowBox(MessageBoxQueue.Create(1, Common(0xb14), null, MessageBoxController.ConfirmCommendTag));
            return true;
        }
        return false;
    }

    /// <summary>OnReport (@0x1418fcee0, uicommon.cpp:310-328): a home owned by another account is reported (1), else 0.</summary>
    bool OnReport()
    {
        if (host.CubeMap is not { } m || m.Owner == 0 || m.Owner == host.OwnAccount) return false;
        Report?.Invoke(m.Owner, m.Name ?? "");
        return true;
    }

    /// <summary>
    /// OnBalance (@0x1412c7810): the meso / merat box (type 8, common 0xbb9) with one input whose limit is the grouped length of
    /// StoreDepositMax (GetNumberTextLength(v, 1)); the answer goes to <see cref="OnBudgetAnswer"/>.
    /// </summary>
    void OnBalance()
    {
        var box = MessageBoxQueue.CreateWithCallback(Common(0xbb9), 8, OnBudgetAnswer);
        box.SetInput(1, "", NumberTextLength(host.StoreDepositMax, true), 0, 0);
        ShowBox(box);
    }

    /// <summary>GetNumberTextLength (@0x1412772f0, uihelpers.cpp:955): the digit count, with grouping plus a third of it (truncated).</summary>
    public static int NumberTextLength(long value, bool grouped)
    {
        int n = value.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        return grouped ? (int)(n + n * 0.33) : n;
    }

    /// <summary>
    /// FUN_1412c7ff0 (@0x1412c7ff0): only the first button. The answer ("meso:merat" from the box's two inputs) loses its commas and
    /// must split into exactly two parts; each part is read as _wtoi64. Both within the own wallet (meso, merat plus red merat)
    /// sends RequestCube 0x38; otherwise nothing is sent and each amount over shows its notice (0xcb0 meso, 0xcb1 merat). The
    /// house balance shown changes only when the server answers.
    /// </summary>
    public bool OnBudgetAnswer(int button, MessageBoxData data)
    {
        if (button != 0) return true;
        var input = (data?.ClickedTag ?? "").Replace(",", "");
        var parts = input.Split(':');
        if (parts.Length != 2) return true;          // FUN_14028cb70(str, parts, ":", 2)
        long meso = NumberText.ParseInt64W(parts[0]);
        long merat = NumberText.ParseInt64W(parts[1]);
        long walletMeso = host.WalletMeso, walletMerat = host.WalletMerat;
        if (meso <= walletMeso && merat <= walletMerat)
        {
            host.Send(new HomeBudgetRequest(meso, merat));
            return true;
        }
        if (meso > walletMeso) host.Notice(0xcb0);
        if (merat > walletMerat) host.Notice(0xcb1);
        return true;
    }

    /// <summary>UpdateCooldowns (@0x1412c5690, :330): for the owner with a pc, each cooltime button gets setTimeString of common
    /// 0x5ce / 0x5cc / 0x5ca / 0x5cb and, with time left, onCooldownStart(left s, cooltime s).</summary>
    public void UpdateCooldowns()
    {
        if (!Owns || !host.HasLocalPlayer || ClosedNow) return;
        long now = host.ServerTime;
        var c = host.Cooldowns;
        Cooldown("m_bank", c.BankRemainingMs(now), c.BankCooltimeMs);
        Cooldown("m_doctor", c.DoctorRemainingMs(now), c.DoctorCooltimeMs);
    }

    void Cooldown(string name, uint remainMs, int cooltimeMs)
    {
        if (PanelChild(name) is not { } button) return;
        Host.Invoke(button, "setTimeString", Common(0x5ce), Common(0x5cc), Common(0x5ca), Common(0x5cb));
        if (remainMs > 0) StartCooldown(name, remainMs, cooltimeMs);
    }

    /// <summary>StartBankCooldown (@0x1412c5330, :304): m_bank's onCooldownStart(left s, cooltime s). OnHomeBank
    /// (scenestategame.cpp:6547-6564) calls it with the whole HomeBankCallCooltime, for any viewer of the dialog.</summary>
    public void StartBankCooldown(uint remainMs) => StartCooldown("m_bank", remainMs, host.Cooldowns.BankCooltimeMs);

    /// <summary>StartDoctorCooldown (@0x1412c54e0, :317): the same on m_doctor; OnHomeDoctor (:6566-6576) passes the whole
    /// HomeDoctorCallCooltime.</summary>
    public void StartDoctorCooldown(uint remainMs) => StartCooldown("m_doctor", remainMs, host.Cooldowns.DoctorCooltimeMs);

    void StartCooldown(string name, uint remainMs, int cooltimeMs)
    {
        if (ClosedNow || PanelChild(name) is not { } button) return;
        // float seconds, as the client's FUN_140e5bf20 call
        Host.Invoke(button, "onCooldownStart", (double)(remainMs * 0.001f), (double)((uint)cooltimeMs * 0.001f));
    }

    /// <summary>UpdateNoticeText (@0x1412c5c30): m_notice gets the home's message, or common 0x574 when it has none
    /// (FUN_1412c7090).</summary>
    public void UpdateNoticeText()
    {
        if (ClosedNow) return;
        if (PanelChild("m_notice") is { } t) Host.Set(t, "text", NoticeText());
    }

    /// <summary>FUN_1412c7090 (@0x1412c7090): the home's message, or common 0x574 when it has none (also the edit dialog's notice).</summary>
    public string NoticeText()
    {
        var msg = host.CubeMap?.Message ?? "";
        return msg.Length != 0 ? msg : Common(0x574);
    }

    /// <summary>UpdateRecommendButton (@0x1412c5da0): m_recommend is enabled until the own vote of the day.</summary>
    public void UpdateRecommendButton()
    {
        if (ClosedNow) return;
        if (PanelChild("m_recommend") is { } b) Host.Set(b, "enabled", !host.VoteDoneToday);
    }

    /// <summary>UpdateAddressText (@0x1412c5f00): m_address gets GetAddressText (@0x1412c7140), nothing in streamer mode: it has the home's
    /// name, which is often the owner's.</summary>
    public void UpdateAddressText()
    {
        if (ClosedNow) return;
        if (PanelChild("m_address") is { } t) Host.Set(t, "text", ShownAddress(host.AddressText));
    }

    /// <summary>FUN_1412c6070 (@0x1412c6070): the vote button, then m_constructScore of common 0x25 with the current and the full
    /// architect score.</summary>
    public void UpdateScore()
    {
        if (ClosedNow) return;
        UpdateRecommendButton();
        if (PanelChild("m_constructScore") is not { } t) return;
        var m = host.CubeMap;
        Host.Set(t, "text", ClientFormat.Format(Common(0x25), m?.CurrentArchitectScore ?? 0, m?.ArchitectScore ?? 0));
    }

    /// <summary>UpdateBalance (@0x1412c6220): with the service, the convenient panel's merat icon by feature 0x61, m_balance enabled
    /// and shown for the owner, and the house's meso and merat balance grouped (FUN_1409404f0) as the server sent them.</summary>
    public void UpdateBalance()
    {
        if (ClosedNow) return;
        var m = host.CubeMap;
        if (m == null) return;
        if (Convenient is not { } conv) return;
        Host.Invoke(conv, "setMeratIcon", host.FeatureFlag(0x61));
        if (Host.Child("m_balance", conv) is { } b)
        {
            bool owner = Owns;
            Host.Set(b, "enabled", owner);
            Host.SetVisible(b, owner);                 // vfunc_4
        }
        if (Host.Child("m_balanceMeso", conv) is { } meso) Host.Set(meso, "htmlText", AchieveTexts.Group(m.BalanceMeso));
        if (Host.Child("m_balanceMerat", conv) is { } merat) Host.Set(merat, "htmlText", AchieveTexts.Group(m.BalanceMerat));
    }

    /// <summary>
    /// FUN_1412c66c0 (@0x1412c66c0): the helper list is cleared; with no helper the convenient panel is shown only in an owner's
    /// house; else it is shown and each helper present in the field adds a row {charName, myHome (owner)} in id order.
    /// </summary>
    public void UpdateHelpers()
    {
        if (ClosedNow) return;
        var m = host.CubeMap;
        if (m == null) return;
        if (Convenient is not { } conv) return;
        if (Host.Child("m_scrollingList", conv) is not { } list) return;
        var dp = Host.Get(list, "dataProvider");
        if (!Rt.IsNullish(dp)) Host.Invoke(dp, "cleanUp");
        if (m.Helpers.Count == 0) Host.SetVisible(conv, host.InOwnersHouse);
        else
        {
            Host.SetVisible(conv, true);
            bool owner = Owns;
            foreach (long id in m.Helpers)
                if (host.FieldCharacterName(id) is { } name && !Rt.IsNullish(dp))
                    Host.Invoke(dp, "push", Host.Obj(("charName", ShownName(name)), ("myHome", owner)));
        }
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    /// <summary>The rows <see cref="UpdateHelpers"/> adds: the helpers present in the field, in id order.</summary>
    public List<string> HelperRows()
    {
        var rows = new List<string>();
        if (host.CubeMap is { } m)
            foreach (long id in m.Helpers)
                if (host.FieldCharacterName(id) is { } name) rows.Add(name);
        return rows;
    }

    /// <summary>Streamer mode switched: the address, the helpers and the design's creator again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        UpdateAddressText();
        UpdateHelpers();
        SetItemInfo(shownItem.Name, shownItem.Creator);
    }

    /// <summary>What <see cref="SetItemInfo"/> was given last.</summary>
    (string Name, string Creator) shownItem;

    /// <summary>SetItemInfo (@0x1412c6e70): with blueprints available and the plot in mode 2, m_itemName and m_creator, then the
    /// extension texts (FUN_1412c6b50: s_home_info_title_area / s_home_info_title_height with the area and height).</summary>
    public void SetItemInfo(string itemName, string creator)
    {
        if (ClosedNow) return;
        if (!host.BlueprintAvailable) return;
        if (host.CubeMap is not { PlotMode: 2 } m) return;
        shownItem = (itemName, creator);
        if (PanelChild("m_itemName") is { } n) Host.Set(n, "text", itemName ?? "");
        if (PanelChild("m_creator") is { } c) Host.Set(c, "text", ShownName(creator));
        if (PanelChild("m_extensionArea") is { } a) Host.Set(a, "text", ClientFormat.Format(Str("s_home_info_title_area"), m.Area));
        if (PanelChild("m_extensionHeight") is { } h) Host.Set(h, "text", ClientFormat.Format(Str("s_home_info_title_height"), m.Height));
    }
}
