using System.Globalization;
using Ms2.Avm2.Flash;
using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Formats.Text;
using Ms2.Formats.World;
using ClientFormat = Ms2.Quest.ClientFormat;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIInviteMentoringDialog (UI id 0x4f4c, ms2/client/ms2/uiinvitementoringdialog.cpp): the mentoring dialog's invite window. On
/// its "mentee" frame (opened by the mentee page's invite button) it lists the mentor requests (MentorList, buildCandidate) to accept
/// or reject; on its "mentor" frame (the mentor page's) it asks the mentee search web service (CMenteeSearchManager) for candidates
/// and invites a mentee by name. STILL-OPEN: the mentee search is a web service (CMenteeSearchManager::RequestWeb,
/// menteesearch.cpp @0x140b6e730) that this client has no counterpart of, so the mentor frame always shows the search's failed state
/// (OnWebResult's error line, @0x140b6e800) and never gets candidate rows.
/// </summary>
public sealed class InviteMentoringDialogController : UiController
{
    public override string TypeName => "InviteMentoringDialog";      // GetTypeName (@0x140c2df90)
    public override string Movie => "uiinvitementoringdialog";
    protected override string EntityMethod => "alignment";        // Dialog's

    /// <summary>vfunc_48 (@0x140c30610): the dialog's UI id.</summary>
    public const int UiId = MentoringBook.InviteDialogId;
    /// <summary>The content shutdowns: 0x42 the accept / reject answer's, 0x41 the mentee invite's and the mentee search's.</summary>
    public const int ShutdownAnswer = 0x42, ShutdownInvite = 0x41;
    /// <summary>The feature the mentee search needs (CFeatureManager::IsFeatureEnabled(0x3f), RequestSearch @0x140b6e730).</summary>
    public const int MenteeSearchFeature = 0x3f;
    /// <summary>FUN_1412751b0's chat type of the mentee search's error line (OnWebResult @0x140b6e800).</summary>
    public const int SearchErrorChatType = 20;
    /// <summary>The common string of the mentee search's error line.</summary>
    public const string SearchErrorKey = "s_mentoring_error_request_mentee_list_search_error";

    /// <summary>CGameEventValueManager::GetMentoring: the end time the accept box names.</summary>
    public MentoringEventValue Event;
    /// <summary>CMentoringManager: the mentor requests (m_mentors' source, MentorList's answer).</summary>
    public MentoringBook Book;
    /// <summary>CBuddyManager (onBuddy's FindByName).</summary>
    public BuddyBook Buddies = new();
    /// <summary>CBanTextChecker (InviteMentor's character name check, FUN_140225210); null = no check.</summary>
    public BanTextChecker Checker;
    /// <summary>CContentShutdown::Get(content), wired to LiveSession.ContentShutdown (false offline).</summary>
    public Func<int, bool> IsShutdown = _ => false;
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>FUN_140710590: the packet sent.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_140d73c60: the message box shown.</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_141275260(id, 1, 1) / ShowSystemNotice(text, 1, 1): the notice line.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>FUN_1412751b0(text, type): a chat log line.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    /// <summary>The 0x4e4e dialog's OnMessage (UICommunityQueryDialog, FUN_140ae5a30(0x4e4e)): the query, the kind, the name and
    /// the buddy id as text. Null = no dialog, nothing happens.</summary>
    public Action<int, int, string, string> BuddyQuery;
    /// <summary>The messenger state's browser (m_48) FUN_141a252a0(name): the whisper started to a name.</summary>
    public Action<string> Whisper = _ => { };
    /// <summary>FUN_141a7f090 of the popup 0x4e39 with the info (x, y, 3, 10, 0, ""): the character popup of a name and serial.</summary>
    public Action<float, float, string, long> PopupMenu = (_, _, _, _) => { };

    /// <summary>The mentoring dialog (0x4f4b) the show (vfunc_66) places this one beside, once loaded.</summary>
    public UiController Beside;

    /// <summary>m_bMentorPage: true on the mentor frame (the constructor's and the close's default), false on the mentee frame.</summary>
    public bool MentorPage { get; private set; } = true;
    /// <summary>m_mentors: the copy SetMentorList keeps.</summary>
    public IReadOnlyList<MentorEntry> Mentors => mentors;
    List<MentorEntry> mentors = new();
    object page;      // m_spPage: the frame's page clip

    string Str(string key) => Model?.Tables.Common(key) ?? "";
    string Str(int id) => Model?.Tables.Common(id) ?? "";
    static string Dec(long v) => v.ToString(CultureInfo.InvariantCulture);      // FUN_140719530

    /// <summary>BindDragBar: the frame's drag bar (m_mentorDragBar or m_menteeDragBar) instead of m_dragBar.</summary>
    protected override bool HasDragBar => Host.FindNamed(MentorPage ? "m_mentorDragBar" : "m_menteeDragBar", Host.Entity as AsDisplayObject) != null;   // the bar sits in the page clip

    /// <summary>ShowMentorPage (@0x140c2f010): m_bMentorPage = true, then the dialog shown (FUN_1419246f0).</summary>
    public void ShowMentorPage() => MentorPage = true;
    /// <summary>ShowMenteePage (@0x140c2f040): m_bMentorPage = false, then the dialog shown (FUN_1419246f0).</summary>
    public void ShowMenteePage() => MentorPage = false;

    /// <summary>
    /// OnLoadComplete (@0x140c2e020): UIDialog's, then by the page flag. The mentor frame: gotoAndStop("mentor"), the page is the
    /// "mentorPage" child, the drag bar m_mentorDragBar, and the mentee search asked with the mentoring event's id
    /// (<see cref="RequestMenteeSearch"/>). The mentee frame: gotoAndStop("mentee"), "menteePage", m_menteeDragBar, and the mentor
    /// list asked of the server (SendOp::Mentor mode 2).
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (MentorPage)
        {
            Host.Invoke(Host.Entity, "gotoAndStop", "mentor");
            page = Host.Child("mentorPage");
            BindDragBar("m_mentorDragBar");   // uiinvitementoringdialog.cpp:137
            RequestMenteeSearch();
        }
        else
        {
            Host.Invoke(Host.Entity, "gotoAndStop", "mentee");
            page = Host.Child("menteePage");
            BindDragBar("m_menteeDragBar");   // uiinvitementoringdialog.cpp:149
            Send(MentoringRequest.MentorList());
        }
        PlaceBeside(Beside);      // the show (vfunc_66) that follows the load
    }

    /// <summary>
    /// CMenteeSearchManager::RequestSearch (@0x140b6e730): nothing while content 0x41 is shut down or feature 0x3f is off; else the
    /// web request's thread. STILL-OPEN: there is no mentee search service, so the request is taken as failed, which is
    /// OnWebResult's (@0x140b6e800) error branch: the chat line s_mentoring_error_request_mentee_list_search_error of type 20, and no
    /// response kept (so no buildCandidate rows).
    /// </summary>
    void RequestMenteeSearch()
    {
        if (IsShutdown(ShutdownInvite)) return;
        if (!FeatureEnabled(MenteeSearchFeature)) return;
        ChatLine(Str(SearchErrorKey), SearchErrorChatType);
    }

    /// <summary>vfunc_67 (@0x140c2dfe0): UIDialog's close, then m_bMentorPage = true and m_spPage released.</summary>
    public override void Close()
    {
        base.Close();
        MentorPage = true;
        page = null;
        requests = null;
    }

    /// <summary>
    /// vfunc_66 (@0x140c2e2c0) after UIDialog's: with the mentoring dialog (0x4f4b) open (vfunc_55 0) and loaded (FUN_1422dc430),
    /// this dialog placed beside it (FUN_141275c30 with no offsets).
    /// </summary>
    public void PlaceBeside(UiController mentoring)
    {
        if (mentoring == null || mentoring.IsClosed || mentoring.Host?.Entity == null) return;
        PlaceSideBySide(mentoring, mentoring.OpenPosition(), this);
    }

    /// <summary>
    /// vfunc_28 (@0x140c2e340): UIDialog's callbacks first; then onCloseDialog, onInviteMenteeBySN, onInviteMentee,
    /// OnAcceptMentoring, OnRejectMentoring, onBuddy, onWhisper and OnPopupMenu. onInviteMenteeBySN falls out of the chain and
    /// answers 0, as the client does.
    /// </summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name)
        {
            case "onCloseDialog":
                Close();                                                                    // vfunc_67
                return true;
            case "onInviteMenteeBySN":
                if (args.Length >= 2)
                    InviteMentor((long)ReservedWords.ParseUInt64(Rt.ToString(args[0])), RealName(Rt.ToString(args[1])));      // FUN_140718350
                return false;
            case "onInviteMentee":
                if (args.Length >= 1) InviteMentor(0, Rt.ToString(args[0]));
                return true;
            case "OnAcceptMentoring":
                OnAccept(args);
                return true;
            case "OnRejectMentoring":
                if (IsShutdown(ShutdownAnswer)) { Notice(Str(0x2f7)); return true; }
                if (args.Length >= 1) Send(MentoringRequest.Decline((long)ReservedWords.ParseUInt64(Rt.ToString(args[0]))));
                return true;
            case "onBuddy":
                if (args.Length >= 1) OnBuddy(RealName(Rt.ToString(args[0])));
                return true;
            case "onWhisper":
                if (args.Length >= 1) Whisper(RealName(Rt.ToString(args[0])));
                return true;
            case "OnPopupMenu":
                if (args.Length >= 4)
                    PopupMenu((float)Rt.ToNumber(args[0]), (float)Rt.ToNumber(args[1]), RealName(Rt.ToString(args[2])),
                        (long)ReservedWords.ParseUInt64(Rt.ToString(args[3])));
                return true;
        }
        return false;
    }

    /// <summary>
    /// OnAcceptMentoring (uiinvitementoringdialog.cpp:226): content 0x42 shut down shows the 0x2f7 notice; else the serial and the
    /// name, and a type 1 box of s_mentoring_mentor_accept_warn (the event's end year, month and day in local time, and the name),
    /// Enter not allowed (FUN_141a024a0(0)), the serial appended. Its callback (FUN_140c2fae0 @0x140c2fae0): button 0 sends
    /// SendOp::Mentor mode 6 with the serial; any other button nothing.
    /// </summary>
    void OnAccept(object[] args)
    {
        if (IsShutdown(ShutdownAnswer)) { Notice(Str(0x2f7)); return; }
        if (args.Length < 2) return;
        long serial = (long)ReservedWords.ParseUInt64(Rt.ToString(args[0]));
        string who = ShownName(RealName(Rt.ToString(args[1])), false);
        var end = MsTime.LocalTm(Event?.EndTime ?? 0);                                    // CMsTime(GetEndTime())
        string msg = ClientFormat.Format(Str("s_mentoring_mentor_accept_warn"), end.Year, end.Month, end.Day, who);
        var box = MessageBoxQueue.CreateWithCallback(msg, 1, (button, _) =>
        {
            if (button == 0) Send(MentoringRequest.Accept(serial));
            return true;
        });
        box.EnterAllowed = false;
        ShowBox(box);
    }

    /// <summary>
    /// onBuddy (uiinvitementoringdialog.cpp:274): the buddy of that name (FindByName) gives its id, and one whose request was received
    /// (FUN_1401cc5d0) shows the 0x623 box (FUN_140d73bc0) instead. Then the 0x4e4e dialog's OnMessage with (0, 1, the name, the id
    /// as text, 0 without a buddy).
    /// </summary>
    void OnBuddy(string who)
    {
        long id = 0;
        if (Buddies.FindByName(who) is { } buddy)
        {
            id = buddy.Id;
            if (buddy.Received)
            {
                ShowBox(MessageBoxQueue.Create(0, Str(0x623), null, ""));
                return;
            }
        }
        BuddyQuery?.Invoke(0, 1, who, Dec(id));
    }

    /// <summary>
    /// InviteMentor (@0x140c2f860): content 0x41 shut down shows the 0x2f7 notice; a name the character name check
    /// (CBanTextChecker::FUN_140225210) rejects shows its message (ShowSystemNotice(text, 1, 1)); else SendOp::Mentor mode 5 with
    /// the serial and the name, and with a serial the request of that serial leaves m_mentors and the rows are built again.
    /// </summary>
    public void InviteMentor(long serial, string who)
    {
        if (IsShutdown(ShutdownInvite)) { Notice(Str(0x2f7)); return; }
        if (Checker != null && Checker.CheckCharacterName(who ?? "", out var bad) != 0) { Notice(bad ?? ""); return; }
        Send(MentoringRequest.Invite(serial, who ?? ""));
        if (serial == 0) return;
        int at = mentors.FindIndex(m => m.A == serial);
        if (at >= 0) mentors.RemoveAt(at);
        BuildMentorRows();
    }

    /// <summary>
    /// FUN_140c2f070 (@0x140c2f070), the HUD's RefreshInviteList with CMentoringManager's requests: on the mentee frame with a page,
    /// one row per request (isOnline, charName, mentorSN, charSN, charInfo = s_mentoring_invite_info of the job name and the
    /// level) given to the page's buildCandidate.
    /// </summary>
    public void RefreshInviteList(IReadOnlyList<MentorEntry> list)
    {
        if (MentorPage) return;
        if (page == null) return;
        requests = list;
        Build(list);
    }

    /// <summary>The list the mentee frame shows.</summary>
    IReadOnlyList<MentorEntry> requests;

    /// <summary>The frame's rows again with the names for the mode as it now is; buildCandidate replaces the rows.</summary>
    public override void OnStreamerModeChanged()
    {
        if (page != null && (MentorPage ? mentors : requests) is { } list) Build(list);
    }

    /// <summary>SetMentorList (@0x140c2f440): m_mentors becomes a copy of the list, then <see cref="BuildMentorRows"/>.</summary>
    public void SetMentorList(IReadOnlyList<MentorEntry> list)
    {
        mentors = list == null ? new() : new(list);
        BuildMentorRows();
    }

    /// <summary>FUN_140c2f490 (@0x140c2f490): the same rows from m_mentors, on the mentor frame with a page.</summary>
    void BuildMentorRows()
    {
        if (!MentorPage) return;
        if (page == null) return;
        Build(mentors);
    }

    void Build(IReadOnlyList<MentorEntry> list)
    {
        var rows = new List<object>();
        foreach (var m in list ?? Array.Empty<MentorEntry>())
        {
            if (m == null) continue;
            string info = ClientFormat.Format(Str("s_mentoring_invite_info"), Model?.Tables.JobNameOrEmpty(m.Y) ?? "", m.Level);
            rows.Add(Host.Obj(("isOnline", m.Online), ("charName", ShownName(m.Name, false)), ("mentorSN", Dec(m.A)), ("charSN", Dec(m.C)),
                ("charInfo", info)));
        }
        Host.Invoke(page, "buildCandidate", new AsArray(Host.RT, rows));                  // InvokeWithArray
    }
}
