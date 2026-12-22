using System;
using System.Linq;
using Godot;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Quest;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The wedding hall list window: UIWeddingHallListDialog (0x4f96, movie uiweddinghalllistdialog) with its C++ side
/// <see cref="WeddingHallListDialogController"/> over WeddingManager's invitation tickets. Its openers: the side popup's
/// onEnterWeddingHall call with no wedding number (UISidePopupTalk::vfunc_28 @0x140e87420, CUIService::ToggleDialog(0x4f96)). The
/// same popup with a number, and the billboard's attend button, send WeddingManager::SendInvitation. A new ticket raises the popup
/// (WeddingManager::RefreshTickets), a removed one refills the open list, and the manager's error results show WeddingManager::ShowError.
/// </summary>
public partial class HudScene
{
    WeddingHallListDialogController weddingHallList;
    MovieDialog weddingHallListMovie;
    WeddingFlowController weddingFlow;
    Action unwatchWedding2;

    bool WeddingHallListOpen => weddingHallList != null && !weddingHallList.IsClosed && weddingHallListMovie != null;

    /// <summary>CUIService::ToggleDialog(0x4f96): an open window closes, else it opens.</summary>
    void ToggleWeddingHallList()
    {
        if (WeddingHallListOpen) weddingHallList.Close();
        else OpenWeddingHallList();
    }

    void OpenWeddingHallList()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("wedding hall list: needs the live session"); return; }
        if (GuideRefusesOpen("WeddingHallListDialog")) return;
        if (weddingHallListMovie != null) { weddingHallListMovie.Host.Unload(); weddingHallListMovie.QueueFree(); weddingHallListMovie = null; }
        var c = new WeddingHallListDialogController
        {
            Manager = live.Wedding,
            Halls = hudModel.Tables.WeddingHalls,
            Now = () => live.ServerTime,
            HallName = id => hudModel.Tables.MapName(id) ?? "",
            Send = live.SendBirthdayWedding,
            ShowError = WeddingShowError,
        };
        c.Unloaded += () => { weddingHallListMovie?.Host.Unload(); weddingHallListMovie?.QueueFree(); weddingHallListMovie = null; };
        weddingHallList = c;
        weddingHallListMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(weddingHallListMovie);
    }

    /// <summary>WeddingManager::SendInvitation (@0x141b86750): the disabled wedding is error 0x12, else Wedding mode 0x1A with the number.</summary>
    void WeddingEnterHall(ulong weddingSn)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (!live.Wedding.IsEnabled()) { WeddingShowError(0x12); return; }
        live.SendBirthdayWedding(WeddingAction.Enter(weddingSn));
    }

    /// <summary>WeddingManager::ShowError (@0x141b87760): the chat notice of the result code; an unlisted code is s_wedding_result_err_system with the code.</summary>
    void WeddingShowError(int code)
    {
        if (WeddingManagerState.ErrorKey(code) is { } key)
        {
            string text = hudModel.Tables.Common(key) ?? "";
            if (code is 0x16 or 0x17 or 0x18) text = ClientFormat.Format(text, hudModel.ShownName(Ms2Godot.Net.LiveSession.Instance?.Wedding.Target));   // WM_CHAT_NAME
            else if (code == 0x1f) text = ClientFormat.Format(text, hudModel.Tables.ItemName(hudModel.Tables.WeddingProposeItemId));   // the propose item's name
            SystemNoticeText(text);
        }
        else SystemNoticeText(ClientFormat.Format(hudModel.Tables.Common("s_wedding_result_err_system") ?? "", code));
    }

    /// <summary>WeddingManager::RefreshTickets (@0x141b89... weddingmanager.cpp:927): the side popup of the collected invitations.</summary>
    void WeddingRefreshTickets()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || sidePopup == null) return;
        var tickets = live.Wedding.CollectTickets(live.ServerTime);
        var halls = hudModel.Tables.WeddingHalls;
        var p = SidePopupTalkController.WeddingParam(tickets.ToList(), halls,   // perf-ok: once per ticket packet, not per frame
            id => hudModel.Tables.MapName(id) ?? "",
            time =>
            {
                var t = MsTime.LocalTm(time);
                return ClientFormat.Format(hudModel.Tables.Common("s_common_year_month_day_hour") ?? "", t.Year, t.Month, t.Day, t.Hour);
            });
        if (p != null) sidePopup.ShowPopup(p);
    }

    /// <summary>WeddingManager::SendPropose (@0x141b862d0, weddingmanager.cpp:970) wired for PopupMenu &amp; scripts.</summary>
    void WeddingSendPropose(string name) => EnsureWeddingFlow()?.SendPropose(name);

    WeddingFlowController EnsureWeddingFlow()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return null;
        if (weddingFlow != null && ReferenceEquals(weddingFlow.Manager, live.Wedding)) return weddingFlow;
        return weddingFlow = new WeddingFlowController
        {
            Manager = live.Wedding,
            HasLocalPlayer = () => GetTree().GetFirstNodeInGroup(Player.Group) is Player,
            CharacterId = () => live.CharacterId,
            ShownName = name => hudModel.ShownName(name),
            LocalGender = () => live.Me.User?.Gender ?? (byte)hudModel.Player.Gender,
            BlockSameGender = () => hudModel.IsFeatureEnabled(0x105),
            FindFieldUserByName = name => live.OtherUserInFieldByName(name) is { } u ? (u.CharacterId, u.Gender) : null,
            FindFieldUserGender = charId => live.OtherUserInField(charId)?.Gender,
            UsableItemCount = itemId => live.ItemCount(itemId, 0),
            ProposeItemId = () => hudModel.Tables.WeddingProposeItemId,
            ProposeCooltimeDays = () => hudModel.Tables.WeddingProposeCooltime,
            Now = () => live.ServerTime,
            IsBuddyFriend = charId => live.Buddies.FindByAccount(charId)?.IsFriend == true,
            CurrentStateId = () => GetTree().GetFirstNodeInGroup(Player.Group) is Player me ? me.MoveStateId : 0,
            Str = key => hudModel.Tables.Common(key) ?? "",
            StrById = id => hudModel.Tables.Common(id) ?? "",
            ShowError = WeddingShowError,
            SystemNotice = SystemNoticeText,
            ScreenNotice = SystemNoticeText,
            // WeddingManager::OnProposeAccepted (@0x141b842b0, weddingmanager.cpp:254): FUN_1412751b0(..., 0x14) chat line only
            ChatNotice = (text, kind) => ChatLog.AddSystemLine(text, kind),
            ShowBox = box => { BindBoxAnswers(); MessageBoxQueue.Show(box); },
            NextBox = MessageBoxQueue.Next,
            ReadBoxInput = box => MessageBoxQueue.Layer?.InputText(box) ?? "",
            Send = live.SendBirthdayWedding,
            FacePartner = name =>
            {
                if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me) return;
                if (live.OtherUserInFieldByName(name) is { } u && live.PcOfCharacter(u.CharacterId) is { } partner
                    && live.PcCameraPosition(partner.ObjectId) is { } pos)
                    me.FaceWorldPoint(pos);
            },
            EnterEmotionState = payload =>
            {
                if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me)
                    me.EnterWeddingEmotion(payload, hudModel.Tables.WeddingEmotions);
            },
            ExitEmotionState = () =>
            {
                if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me)
                    me.ExitWeddingEmotionToIdle();
            },
        };
    }

    /// <summary>The manager's packet results the scene shows (WeddingManager::OnResult, OnPropose, OnDivorceRequest, OnMode1e/1f/27, OnInvitationRemove).</summary>
    void WatchWeddingManager()
    {
        unwatchWedding2?.Invoke();
        unwatchWedding2 = null;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var flow = EnsureWeddingFlow();
        Action<WeddingPacket> applied = m =>
        {
            if (flow != null && flow.HandlePacket(m)) return;
            switch (m.Mode)
            {
                case 0x19: weddingHallList?.MarkRefresh(); break;   // OnInvitationRemove: FUN_140fd90f0
                case 0x1B: WeddingStrangerFound(m); break;          // OnHallList: the guest picker's OnStrangerFound
                case 0x1D: WeddingInvitationOk(); break;            // OnInvitationOk
                case 0xD or 0xF or 0x10 or 0x11 or 0x13 or 0x14 or 0x16: WeddingReservationPacket(m); break;   // the reservation requests and notices
            }
        };
        live.Wedding.Applied += applied;
        unwatchWedding2 = () => live.Wedding.Applied -= applied;
    }

    /// <summary>MyPC::Update's RefreshTicketsIfDirty and the open list's vfunc_72.</summary>
    void WeddingTick()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (live.Wedding.TakeTicketsDirty()) WeddingRefreshTickets();
        if (WeddingHallListOpen) weddingHallList.Tick();
    }

    // the live run's steps
    internal bool WeddingHallListOpenScripted() { if (!WeddingHallListOpen) OpenWeddingHallList(); return WeddingHallListOpen; }
    internal string WeddingHallListState => weddingHallList == null ? "none" : $"loaded={weddingHallListMovie?.Loaded} open=[{string.Join(",", weddingHallList.Open)}] progress=[{string.Join(",", weddingHallList.Progress)}]";
    internal void WeddingHallListCloseScripted() { if (WeddingHallListOpen) weddingHallList.Close(); }
}
