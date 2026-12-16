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
/// The wedding invitation card (UIWeddingInvitationDialog, 0x4f8e) and its guest picker (UIWeddingGuestDialog, 0x4f94). The card opens as
/// a talk action by the name "WeddingInvitationDialog" (UITalkManager's OpenOrQueueDialog, the last branch of uitalkcinematic.cpp:1250);
/// its guest button toggles the picker, which opens only in wedding proxy state 1. WeddingManager::OnHallList (Wedding mode 0x1B) hands the
/// finder's answer to the open picker, OnInvitationOk (mode 0x1D) gives the notice s_wedding_invitation_ok and closes the card.
/// </summary>
public partial class HudScene
{
    WeddingInvitationDialogController weddingInvitation;
    MovieDialog weddingInvitationMovie;
    WeddingGuestDialogController weddingGuest;
    MovieDialog weddingGuestMovie;

    bool WeddingInvitationOpen => weddingInvitation != null && !weddingInvitation.IsClosed && weddingInvitationMovie != null;
    bool WeddingGuestOpen => weddingGuest != null && !weddingGuest.IsClosed && weddingGuestMovie != null;

    /// <summary>CUIService::OpenDialog of the card: a closed dialog opens, one that is open is left.</summary>
    void OpenWeddingInvitation()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("wedding invitation: needs the live session"); return; }
        if (WeddingInvitationOpen) return;
        if (GuideRefusesOpen("WeddingInvitationDialog")) return;
        if (weddingInvitationMovie != null) { weddingInvitationMovie.Host.Unload(); weddingInvitationMovie.QueueFree(); weddingInvitationMovie = null; }
        var c = new WeddingInvitationDialogController
        {
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
            Manager = live.Wedding,
            Halls = hudModel.Tables.WeddingHalls,
            Now = () => live.ServerTime,
            HallName = id => hudModel.Tables.MapName(id) ?? "",
            Send = live.SendBirthdayWedding,
            Notice = SystemNoticeText,
            AskYesNo = (text, answer) =>
            {
                var box = MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => { answer(button); return true; });
                MessageBoxQueue.Show(box);
            },
            ToggleGuestDialog = ToggleWeddingGuest,
            ClearGuestDialog = () => weddingGuest?.ClearGuests(),
            EndTalk = live.EndTalkMode0,
        };
        c.Unloaded += () => { weddingInvitationMovie?.Host.Unload(); weddingInvitationMovie?.QueueFree(); weddingInvitationMovie = null; };
        weddingInvitation = c;
        weddingInvitationMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(weddingInvitationMovie);
    }

    /// <summary>CUIService::ToggleDialog(0x4f94): an open picker closes, else it opens (vfunc_65: only in wedding proxy state 1).</summary>
    void ToggleWeddingGuest()
    {
        if (WeddingGuestOpen) { weddingGuest.Close(); return; }
        if (Ms2Godot.Net.LiveSession.Instance is not { } live || !WeddingGuestDialogController.CanOpen(live.Wedding)) return;
        if (GuideRefusesOpen("WeddingGuestDialog")) return;
        if (weddingGuestMovie != null) { weddingGuestMovie.Host.Unload(); weddingGuestMovie.QueueFree(); weddingGuestMovie = null; }
        var c = new WeddingGuestDialogController
        {
            LowerCutGlobalY = () => World.NpcTalk.Current?.LowerCutGlobalY ?? -1,
            IllustGlobalX = () => World.NpcTalk.Current?.IllustGlobalX ?? -1,
            Manager = live.Wedding,
            Buddies = live.Buddies,
            Guilds = live.Guilds,
            Send = live.SendBirthdayWedding,
            ShowError = WeddingShowError,
            Notice = SystemNoticeText,
            ProfileImagePath = (id, code) => Ms2Godot.Net.ProfileImageService.Images.Path(id, code, true),
            SetInvitationGuests = guests => weddingInvitation?.SetGuests(guests),
        };
        c.Unloaded += () => { weddingGuestMovie?.Host.Unload(); weddingGuestMovie?.QueueFree(); weddingGuestMovie = null; };
        weddingGuest = c;
        weddingGuestMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(weddingGuestMovie);
    }

    /// <summary>WeddingManager::OnHallList (mode 0x1B): the open picker's OnStrangerFound.</summary>
    void WeddingStrangerFound(WeddingPacket m)
    {
        if (WeddingGuestOpen) weddingGuest.OnStrangerFound(m.FoundAccountId, m.FoundCharacterId, m.Name);
    }

    /// <summary>WeddingManager::OnInvitationOk (@0x141b84bc0, weddingmanager.cpp:298): ShowSystemNotice(s_wedding_invitation_ok, 8, 1), and the card closes.</summary>
    void WeddingInvitationOk()
    {
        SystemNoticeText(hudModel.Tables.Common("s_wedding_invitation_ok") ?? "", SystemTextController.Letter);
        if (WeddingInvitationOpen) weddingInvitation.Close();
    }

    // the live run's steps
    internal bool WeddingInvitationOpenScripted() { if (!WeddingInvitationOpen) OpenWeddingInvitation(); return WeddingInvitationOpen; }
    internal bool WeddingGuestOpenScripted() { if (!WeddingGuestOpen) ToggleWeddingGuest(); return WeddingGuestOpen; }
    internal string WeddingInvitationState => weddingInvitation == null ? "none" : $"open={WeddingInvitationOpen} loaded={weddingInvitationMovie?.Loaded} data={weddingInvitation.Shown} receiver=[{weddingInvitation.Receiver}] guests={weddingInvitation.Guests.Count} guestDialog={WeddingGuestOpen}";
    internal void WeddingInvitationCloseScripted() { if (WeddingGuestOpen) weddingGuest.Close(); if (WeddingInvitationOpen) weddingInvitation.Close(); }
}
