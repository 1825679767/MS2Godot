using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The scripted live run's hooks into the club, mail send and mentoring windows (LiveSession.SocialRuns.cs): each opens the
/// window the way its menu does and hands back its C++ side while it is up, so a step can answer the movie's callbacks.
/// </summary>
public partial class HudScene
{
    /// <summary>The club window's C++ side while it is up; <paramref name="open"/> opens it first (CUIService::ToggleDialog(0x4f25)).</summary>
    public ClubDialogController ClubScripted(bool open)
    {
        if (open && !ClubOpen) OpenClub();
        return ClubOpen ? club : null;
    }

    /// <summary>The party window opened as its key does (OpenParty); whether it is up.</summary>
    public bool OpenPartyScripted()
    {
        if (!PartyWindowOpen) OpenParty();
        return PartyWindowOpen;
    }

    /// <summary>The party window's create club button (OnCreateClubClick: the leader's name box); false without the window.</summary>
    public bool PartyCreateClubScripted()
    {
        if (!OpenPartyScripted()) return false;
        party.OnCreateClubClick();
        return true;
    }

    /// <summary>The mail send window opened as the mail list's send button does (OpenDialog(0x4e4a)); whether it is up.</summary>
    public bool OpenMailSendScripted()
    {
        OpenMailSend(null);
        return MailSendOpen;
    }

    /// <summary>The mail send window's receiver, title and content filled through the movie's setData (as SetReplyData fills
    /// them); false when the window is not up. The title and content inputs take the text on their next frame, so the send
    /// (SendMailScripted) waits a few frames.</summary>
    public bool FillMailScripted(string receiver, string title, string content)
    {
        if (!MailSendOpen || mailSend.Host?.Entity == null) return false;
        mailSend.Host.Invoke("setData", mailSend.Host.Obj(("receiver", receiver), ("title", title), ("content", content)));
        return true;
    }

    /// <summary>The mail send window's send button (OnSend); the packet sent, null when the window is not up or OnSend refused.</summary>
    public MailSendRequest SendMailScripted() => MailSendOpen && mailSend.Host?.Entity != null ? mailSend.OnSend() : null;

    /// <summary>Whether the mail send window is up.</summary>
    public bool MailSendOpenScripted => MailSendOpen;

    /// <summary>The live run's talk ui step (LiveSession.TalkUiRuns.cs): whether the npc talk ui <paramref name="ui"/> is up.</summary>
    internal bool TalkUiIsOpen(int ui) => ui switch
    {
        MailSendDialogController.UiId => MailSendOpen,
        BlackMarketDialogController.UiId => BlackMarketOpen,
        _ => false,
    };

    /// <summary>The live run's talk ui step: the dialog's own close (its vfunc_67).</summary>
    internal void TalkUiCloseScripted(int ui)
    {
        if (ui == MailSendDialogController.UiId && MailSendOpen) mailSend.Close();
        else if (ui == BlackMarketDialogController.UiId && BlackMarketOpen) blackMarket.Close();
    }

    /// <summary>The mentoring invite window's C++ side while it is up.</summary>
    public InviteMentoringDialogController InviteMentoringScripted => InviteMentoringOpen ? inviteMentoring : null;

    /// <summary>The invite window from the open mentoring window: the mentor page's button (the mentee search) or the mentee
    /// page's (the mentor requests); whether it is up.</summary>
    public bool OpenInviteMentoringScripted(bool mentorPage)
    {
        if (!MentoringOpen) return false;
        OpenInviteMentoring(mentorPage);
        return InviteMentoringOpen;
    }
}
