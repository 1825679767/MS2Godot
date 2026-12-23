using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIWeddingInvitationDialog (client/ms2/uiweddinginvitationdialog.cpp, 0x140fe5780-0x140fe6700; "WeddingInvitationDialog", UI id 0x4f8e,
/// movie uiweddinginvitationdialog): the invitation card the groom and bride fill for their guests. The ctor (@0x140fe5780) turns the tween on.
/// OnLoadComplete (@0x140fe5a70) shows the own ticket: setData with the card text (s_wedding_invitation_message), the couple, the hall's map
/// name and the date. onClickPopup toggles the guest dialog (0x4f94); onClickSend asks for the fee (s_wedding_invitation_send: the count, the
/// count times the invitation price) once guests are picked, and SendInvitation (@0x140fe60d0) sends Wedding mode 0x1C with the guests
/// unless the server time is within ten minutes of the wedding (s_wedding_result_invitation_send_late). SetGuests (@0x140fe5f20) keeps the
/// picks the guest dialog hands over and names them in the receiver field, joined with "; ". Closing (vfunc_67 @0x140fe58e0) drops the picks,
/// clears the open guest dialog and ends the NPC talk (SendNpcTalkMode0). WeddingManager::OnInvitationOk (mode 0x1D) closes it.
/// </summary>
public sealed class WeddingInvitationDialogController : UiController
{
    /// <summary>The talk window's GetLowerCutGlobalY and GetIllustGlobalX (FindTalkCinematic(0x4e40)); -1 without it.</summary>
    public Func<int> LowerCutGlobalY = () => -1, IllustGlobalX = () => -1;

    /// <summary>vfunc_43 (uiweddinginvitationdialog.cpp:138): beside the talk window when it is open, else top centre.</summary>
    public override void Layout(double stageW, double stageH) => TalkCinematicController.PlaceBesideTalk(Host, LowerCutGlobalY(), IllustGlobalX());

    public const int UiId = 0x4f8e;
    const string EntityClass = "scaleform.ms2.controls.dialog.Wedding.WeddingInvitationDialog";

    public override string Movie => "uiweddinginvitationdialog";
    public override int LoadLayer => CommonDepth.CinematicDialog;   // m_2c = 0x1b (uiweddinginvitationdialog.cpp:102): shown during the npc talk that opens it
    protected override bool TweenEnabled => true;   // UIWeddingInvitationDialog ctor: SetTweenEnabled(1) (uiweddinginvitationdialog.cpp:104)
    protected override string EntityMethod => "";
    public override AsObject FindEntity() => FindByClass(EntityClass);
    /// <summary>GetTypeName (@0x140fe5860).</summary>
    public override string TypeName => "WeddingInvitationDialog";
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiweddinginvitationdialog.cpp:103)

    public WeddingManagerState Manager = new();
    public WeddingHallTable Halls = new();
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The hall's map name (CStringTable::FUN_141811980(3, field id)).</summary>
    public Func<int, string> HallName = _ => "";
    /// <summary>WeddingGuest::Write goes through <see cref="WeddingAction.Invite"/>.</summary>
    public Action<Ms2.Net.Wire.IOutPacket> Send = _ => { };
    /// <summary>ShowSystemNotice of a common string text.</summary>
    public Action<string> Notice = _ => { };
    /// <summary>ShowYesNoMessageBox(text, delegate): the delegate gets 0 for the Yes button.</summary>
    public Action<string, Action<int>> AskYesNo = (_, _) => { };
    /// <summary>CUIService::ToggleDialog(0x4f94).</summary>
    public Action ToggleGuestDialog = () => { };
    /// <summary>The open guest dialog's ClearGuests (FUN_140fe6700(0x4f94)), if one is open.</summary>
    public Action ClearGuestDialog = () => { };
    /// <summary>UITalkManager::SendNpcTalkMode0.</summary>
    public Action EndTalk = () => { };

    readonly List<WeddingGuest> guests = new();
    public IReadOnlyList<WeddingGuest> Guests => guests;
    /// <summary>The receiver text setReceiver got the last time.</summary>
    public string Receiver { get; private set; } = "";
    /// <summary>The data setData got (groom, bride, hall, date), for the tests.</summary>
    public (string Groom, string Bride, string Hall, string Date) Shown { get; private set; }

    /// <summary>Streamer mode switched: the couple and the receivers again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        ShowCard();
        if (guests.Count != 0) ShowReceivers();
    }

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        ShowCard();
    }

    void ShowCard()
    {
        var t = Manager.GetTicket(Now());
        string hall = HallName(Halls.FieldId(t.PackageId, t.HallId, WeddingHallTable.IsNight(t.Time)));
        string date = YearMonthDayHour(t.Time);
        Shown = (ShownName(t.Groom), ShownName(t.Bride), hall, date);
        Host.Invoke("setData", Host.Obj(
            ("invitation", Str("s_wedding_invitation_message")),
            ("groom", Shown.Groom), ("bride", Shown.Bride), ("hall", hall), ("date", date)));
    }

    public override bool OnCallback(string name, object[] args)
    {
        if (name.Equals("onClickPopup", StringComparison.OrdinalIgnoreCase)) { ToggleGuestDialog(); return true; }
        if (name.Equals("onClickSend", StringComparison.OrdinalIgnoreCase))
        {
            if (guests.Count != 0)
                AskYesNo(Fmt("s_wedding_invitation_send", guests.Count, guests.Count * Model.Tables.WeddingInvitationMeso), b => SendInvitation(b));
            return true;
        }
        return false;
    }

    /// <summary>SetGuests (@0x140fe5f20): keeps the picks and names them in the receiver field.</summary>
    public void SetGuests(IReadOnlyList<WeddingGuest> picked)
    {
        if (Host?.Entity == null) return;
        guests.Clear();
        guests.AddRange(picked);
        ShowReceivers();
    }

    void ShowReceivers()
    {
        Receiver = string.Join("; ", guests.Select(g => ShownName(g.Name)));
        Host.Invoke("setReceiver", new object[] { Receiver });
    }

    /// <summary>SendInvitation (@0x140fe60d0): the Yes button (0) sends Wedding mode 0x1C with the guests, unless the server time is not before
    /// ten minutes ahead of the ticket's time.</summary>
    public bool SendInvitation(int button)
    {
        if (button != 0) return true;
        var t = Manager.GetTicket(Now());
        if (Now() >= t.Time - 10 * 60)
        {
            Notice(Str("s_wedding_result_invitation_send_late"));
            return true;
        }
        Send(WeddingAction.Invite(guests));
        return true;
    }

    /// <summary>vfunc_67 (@0x140fe58e0): the picks go, the open guest dialog clears, the NPC talk ends.</summary>
    public override void Close()
    {
        base.Close();
        guests.Clear();
        ClearGuestDialog();
        EndTalk();
    }

    string YearMonthDayHour(long time)
    {
        var t = MsTime.LocalTm(time);
        return Fmt("s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
    }

    string Str(string key) => Model.Tables?.Common(key) ?? "";
    string Fmt(string key, params object[] a) => ClientFormat.Format(Str(key), a);
}
