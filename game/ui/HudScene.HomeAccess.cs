using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The home access windows of the function cubes: UIHomePasswordDialog (0x4ed6) for a password cube (sub kind 6) and
/// UIHomeSummonDialog (0x4ede) for a summon cube (sub kind 7). CFunctionCubeObject::OpenSubKindDialog opens them with the cube's
/// id (functioncubeobject.cpp:896-917, OpenHomePassword @0x1412282a0 / OpenHomeSummon @0x141228340); the live session raises
/// <see cref="Net.LiveSession.HomePasswordRequested"/> / <see cref="Net.LiveSession.HomeSummonRequested"/> for them.
/// </summary>
public partial class HudScene
{
    HomePasswordDialogController homePassword;
    MovieDialog homePasswordMovie;
    HomeSummonDialogController homeSummon;
    MovieDialog homeSummonMovie;
    Action unbindHomeAccess;

    bool HomePasswordOpen => homePasswordMovie != null && homePassword?.IsClosed == false;
    bool HomeSummonOpen => homeSummonMovie != null && homeSummon?.IsClosed == false;

    void BindHomeAccess(Net.LiveSession live)
    {
        UnbindHomeAccess();
        Action<string> onPassword = OpenHomePassword;
        Action<string> onSummon = OpenHomeSummon;
        Action<Ms2.Ui.FunctionCubes.Cube> onWeb = cube =>
        {
            // functioncubeobject.cpp:2459-2487: 0 external browser (FUN_1418fe220), 1/2 in-game browser gated by features 0x3b / 0x5c
            if (Ms2.Ui.FunctionCubes.ResolveWebUrl(cube, hudModel.IsFeatureEnabled, out int openType) is not { } url) return;
            if (openType == 0) WebBrowser.OpenExternal(url);
            else WebBrowser.Navigate(url);
        };
        live.HomePasswordRequested += onPassword;
        live.HomeSummonRequested += onSummon;
        live.FunctionCubeWebRequested += onWeb;
        var tables = hudModel.Tables;
        var book = CommunityBook();
        var notices = new HomeNotices
        {
            Common = id => tables.Common(id) ?? "",
            CommonByKey = key => tables.Common(key) ?? "",
            ItemName = id => tables.ItemName(id) ?? "",
            MapName = id => tables.MapName(id) ?? "",
            StringIdText = t => Notices?.Text(t) ?? t.Text ?? "",
            Notice = SystemNoticeTyped,
            ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),
            RefuseInvite = () => GameOptions.AccountCommunity.DisableHomeRequest,     // the community block's disableHomeRequest
            IsBlindBlocked = name => GameOptions.Blind.IsBlocked(0, name),  // scenestategame.cpp:8385
            IsBlockedBuddy = (name, id) => book != null && (book.IsBlockedName(name) || (id != 0 && book.IsBlocked(id))),
            VisitHome = uid => live.PortalAction.SendMode2(0, 0, 0, uid, ""),        // FUN_1418fd6c0
            Send = live.SendTalk,
        };
        Action<Ms2.Net.Packets.HomeInvitePacket> onInvite = p => notices.Apply(p);
        Action<Ms2.Net.Packets.PlayerHostPacket> onHost = notices.Apply;
        Action<Ms2.Net.Packets.HomeActionPacket> onAction = notices.Apply;
        live.HomeInviteReceived += onInvite;
        live.PlayerHostReceived += onHost;
        live.HomeActionReceived += onAction;
        unbindHomeAccess = () =>
        {
            live.HomePasswordRequested -= onPassword;
            live.HomeSummonRequested -= onSummon;
            live.FunctionCubeWebRequested -= onWeb;
            live.HomeInviteReceived -= onInvite;
            live.PlayerHostReceived -= onHost;
            live.HomeActionReceived -= onAction;
        };
        BindUgcCube(live);
    }

    void UnbindHomeAccess()
    {
        unbindHomeAccess?.Invoke();
        unbindHomeAccess = null;
        UnbindUgcCube();
    }

    /// <summary>OpenHomePassword (functioncubeobject.cpp:1073-1081): GetDialog(0x4ed6), SetPassword(cube id), then the open.</summary>
    void OpenHomePassword(string cubeId)
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        if (HomePasswordOpen) { homePassword.SetPassword(cubeId); return; }
        if (GuideRefusesOpen("HomePasswordDialog")) return;
        FreeMovie(ref homePasswordMovie);
        var c = homePassword = new HomePasswordDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            OwnInfo = () => live.Home.Info,
            ServerTime = MasteryNow,
            Send = live.SendTalk,
        };
        c.SetPassword(cubeId);
        var m = homePasswordMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homePasswordMovie == m) homePasswordMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>OpenHomeSummon (functioncubeobject.cpp:1083-1092): GetDialog(0x4ede), SetName(cube id), then the open.</summary>
    void OpenHomeSummon(string cubeId)
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        if (HomeSummonOpen) { homeSummon.SetName(cubeId); return; }
        if (GuideRefusesOpen("HomeSummonDialog")) return;
        FreeMovie(ref homeSummonMovie);
        var c = homeSummon = new HomeSummonDialogController { Send = live.SendTalk };
        c.SetName(cubeId);
        var m = homeSummonMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homeSummonMovie == m) homeSummonMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>ShowSystemNotice(text, type, 1): type 1 the warning line, 3 the info line, each with its chat copy.</summary>
    void SystemNoticeTyped(string text, int type)
    {
        if (type != 3) { SystemNoticeText(text); return; }
        if (string.IsNullOrEmpty(text) || SystemText == null) return;
        SystemText.ShowMessage(text, SystemTextController.Info, 0);
        ChatLog.AddSystemLine(text, TalkKind.SystemNotice);
    }

    /// <summary>UIHomeSummonDialog::vfunc_13's Return (the main Return key, DIK 0x1c); its Esc is the walk's (EscapeKey).</summary>
    bool HomeSummonKeys(InputEventKey k)
    {
        if (!HomeSummonOpen || !ViewShown(homeSummonMovie) || k.Keycode != Key.Enter) return false;
        return homeSummon.EnterKey();
    }
}
