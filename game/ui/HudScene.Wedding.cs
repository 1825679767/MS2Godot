using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The married couple's window: UIWeddingDialog (0x4f8c, movie uiweddingdialog) run by its own ActionScript, its C++ side as
/// <see cref="WeddingDialogController"/> over WeddingManager's proxy (<see cref="Ms2Godot.Net.LiveSession.Wedding"/>). The
/// toggle opens it for a married character only (vfunc_65 @0x140fc73f0, else WeddingManager::ShowError(0x32)); the daily reset
/// packet 0x10b selects the mission tab and opens it outside a dungeon (FUN_140fc81a0 @0x140fc81a0); Wedding mode 0x23 and
/// type-10 download completion (<see cref="Ms2Godot.Net.ProfileImageService.Wedding"/>) refresh the own profile picture.
/// </summary>
public partial class HudScene
{
    WeddingDialogController weddingSide;    // its C++ side, kept between opens (m_nTab)
    MovieDialog weddingMovie;               // the movie, from open until the close's unload
    Action unwatchWedding;

    bool WeddingOpen => weddingSide != null && !weddingSide.IsClosed && weddingMovie != null;

    void ToggleWedding()
    {
        if (WeddingOpen) weddingSide.Close();
        else OpenWedding();
    }

    void OpenWedding()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("wedding: no game server, the window needs the wedding proxy"); return; }
        if (!WeddingDialogController.IsMarried(live.Wedding.Proxy))
        {
            SystemNotice("s_wedding_result_only_marriage_user");    // ShowError(0x32): ShowSystemNotice(text, 1, 1)
            return;
        }
        if (GuideRefusesOpen("WeddingDialog")) return;
        if (weddingMovie != null) { weddingMovie.Host.Unload(); weddingMovie.QueueFree(); weddingMovie = null; }
        var log = QuestLogSource();
        var side = WeddingSide();
        side.ProxyOf = () => Ms2Godot.Net.LiveSession.Instance?.Wedding.Proxy;
        side.CharacterId = live.CharacterId;
        side.Now = () => Ms2Godot.Net.LiveSession.Instance?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        side.HasItem = id => Ms2Godot.Net.LiveSession.Instance?.FirstItemUid(id) is long uid && uid != 0;
        side.ProfilePath = (id, key) => Ms2Godot.Net.ProfileImageService.Wedding.Path(id, key);
        side.Quests = questTable;
        side.State = log?.State;
        weddingMovie = new MovieDialog(assets, side, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(weddingMovie);
    }

    /// <summary>The C++ side, made once (the client's dialog lives for the session, so m_nTab is kept between opens).</summary>
    WeddingDialogController WeddingSide()
    {
        if (weddingSide != null) return weddingSide;
        weddingSide = new WeddingDialogController();
        weddingSide.SendDivorce += () => SendWedding(new WeddingRequest(WeddingRequest.Divorce));
        weddingSide.SendMessage += text => SendWedding(new WeddingRequest(WeddingRequest.CoupleMessage, Message: text));
        weddingSide.SendSkillItem += id => SendWedding(new WeddingRequest(WeddingRequest.SkillItem, SkillId: id));
        weddingSide.SendQuestReward += id =>
        {
            if (Ms2Godot.Net.LiveSession.Instance is { } s) s.SendTalk(new QuestWeddingRewardRequest(id));
        };
        weddingSide.NoticeText += SystemNoticeTyped;
        weddingSide.ToggleAffinityInfo += ToggleWeddingAffinity;
        weddingSide.ProfileUpload += () => Ugc().OpenWeddingProfileUpload();
        weddingSide.Unloaded += () =>
        {
            weddingMovie?.Host.Unload();
            weddingMovie?.QueueFree();
            weddingMovie = null;
        };
        return weddingSide;
    }

    static void SendWedding(WeddingRequest request)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendBirthdayWedding(request);
        else GD.Print($"wedding: {request} not sent (offline)");
    }

    /// <summary>The daily reset packet (0x10b) and Wedding mode 0x23 while in a field.</summary>
    void WatchWedding()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        Action onReset = () =>
        {
            // FUN_140fc81a0: not in a dungeon, a local player, married: m_nTab = 1 and the open
            if (live.InDungeonField || !hudModel.HasLocalPlayer || !WeddingDialogController.IsMarried(live.Wedding.Proxy)) return;
            WeddingSide().SelectMissionTab();
            if (!WeddingOpen) OpenWedding();
        };
        Action onProfile = () => { if (WeddingOpen) weddingSide.SetOwnProfile(); };
        Action<long, string> onWeddingDownload = (_, _) => { if (WeddingOpen) weddingSide.SetOwnProfile(); };
        live.DailyReset += onReset;
        live.Wedding.OwnProfileChanged += onProfile;
        Ms2Godot.Net.ProfileImageService.Wedding.Ready += onWeddingDownload;
        unwatchWedding = () =>
        {
            live.DailyReset -= onReset;
            live.Wedding.OwnProfileChanged -= onProfile;
            Ms2Godot.Net.ProfileImageService.Wedding.Ready -= onWeddingDownload;
        };
    }
}
