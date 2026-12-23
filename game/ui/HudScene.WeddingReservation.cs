using System;
using System.Linq;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The wedding planner's booking wizard (UIWeddingHallReservationDialog, 0x4f8d). An NPC talk action "WeddingHallReservationDialog" opens it
/// (uitalkcinematic.cpp:1229): the planner of the talk names the package (WeddingTable::FindPackageByPlanner, none ends the action) and the
/// action's argument the mode. The partner's reservation, cancel and change requests (WeddingManager modes 0xD, 0x10, 0x11, 0x14) ask a
/// Yes/No box answered with the answer modes; the outcome packets (0xF, 0x13, 0x16) show notices.
/// </summary>
public partial class HudScene
{
    WeddingHallReservationDialogController weddingResv;
    MovieDialog weddingResvMovie;
    /// <summary>m_nPackage / m_nMode of the dialog, which the talk action sets before OpenOrQueueDialog.</summary>
    int weddingResvPackage, weddingResvMode;

    bool WeddingResvOpen => weddingResv != null && !weddingResv.IsClosed && weddingResvMovie != null;

    /// <summary>The action's pre-open step (:1229-1244): the planner's package (no package ends the action) and the mode argument.</summary>
    bool PrepareWeddingReservation(string argument)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return false;
        if (!WeddingHallReservationDialogController.TryPrepare(hudModel.Tables.WeddingHalls, live.TalkNpcDataId, argument, out int package, out int mode)) return false;
        weddingResvPackage = package;
        weddingResvMode = mode;
        if (WeddingResvOpen) { weddingResv.Package = package; weddingResv.Mode = mode; }
        return true;
    }

    void OpenWeddingReservation()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("wedding reservation: needs the live session"); return; }
        if (WeddingResvOpen) return;
        if (GuideRefusesOpen("WeddingHallReservationDialog")) return;
        if (weddingResvMovie != null) { weddingResvMovie.Host.Unload(); weddingResvMovie.QueueFree(); weddingResvMovie = null; }
        var halls = hudModel.Tables.WeddingHalls;
        var table = WeddingTable.Load(assets.Packs);
        var c = new WeddingHallReservationDialogController
        {
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
            Manager = live.Wedding,
            Halls = halls,
            Table = table,
            Now = () => live.ServerTime,
            CharacterId = () => live.CharacterId,
            World = () => Ms2Godot.Flow.Session.ServerId,        // DAT_143ab2830, the picked server's id (scenestatemulti.cpp:552)
            InField = id => live.FieldUsers().Any(u => u.CharacterId == id),
            Portrait = p => live.FieldUsers().FirstOrDefault(u => u.CharacterId == p.CharacterId) is { } u
                ? Net.ProfileImageService.Images.Path(u.CharacterId, u.Picture ?? "", true) : WeddingHallReservationDialogController.DefaultPortrait,
            HallName = id => hudModel.Tables.MapName(id) ?? "",
            Send = live.SendBirthdayWedding,
            Notice = SystemNoticeText,
            ShowError = WeddingShowError,
            EndTalk = live.EndTalkMode0,
            HasCoupon = BagHasUsableTag,
            ShowBill = data => ShowBill(live, data),
            Package = weddingResvPackage,
            Mode = weddingResvMode,
        };
        c.Unloaded += () => { weddingResvMovie?.Host.Unload(); weddingResvMovie?.QueueFree(); weddingResvMovie = null; };
        weddingResv = c;
        weddingResvMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(weddingResvMovie);
    }

    /// <summary>The manager's reservation requests and notices of one wedding packet (called by the wedding watcher).</summary>
    void WeddingReservationPacket(WeddingPacket m)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var r = new WeddingReservationRequests
        {
            Manager = live.Wedding,
            Halls = hudModel.Tables.WeddingHalls,
            CharacterId = () => live.CharacterId,
            ShownName = name => hudModel.ShownName(name),
            Str = key => hudModel.Tables.Common(key) ?? "",
            StrById = id => hudModel.Tables.Common(id) ?? "",
            HallName = id => hudModel.Tables.MapName(id) ?? "",
        };
        if (r.Notice(m) is { } notice) { ChatLog.AddSystemLine(notice, TalkKind.SystemNotice); return; }   // FUN_1412751b0(.., 0x14): the chat line alone
        if (r.Request(m) is not { } ask) return;
        var box = MessageBoxQueue.CreateWithCallback(ask.Text, 1, (button, _) =>
        {
            live.SendBirthdayWedding(WeddingAction.Answer7Or8(ask.AnswerMode, button == 0));
            return true;
        });
        if (m.Mode == WeddingAction.NoRefundAnswer) MessageBoxQueue.Next();   // FUN_14151f200 (weddingmanager.cpp:631): the waiting box goes
        MessageBoxQueue.Show(box);
    }

    // the live run's steps
    internal bool WeddingReservationOpenScripted(string mode)
    {
        if (WeddingResvOpen) return true;
        if (!PrepareWeddingReservation(mode)) return false;
        OpenWeddingReservation();
        return WeddingResvOpen;
    }
    internal string WeddingReservationState => weddingResv == null ? "none"
        : $"mode={weddingResv.Mode} pkg={weddingResv.Package} tab={weddingResv.Tab} page={weddingResv.CurrentPage} hall={weddingResv.Hall} time={weddingResv.Time}";
}
