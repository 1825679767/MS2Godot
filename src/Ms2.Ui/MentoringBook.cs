using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>What CMentoringManager asks of the mentoring dialogs: the calls its handlers make on UIMentoringDialog (class id 0x4f4b)
/// and UIInviteMentoringDialog (0x4f4c). Nothing here is a dialog; a subscriber that has them does the call.</summary>
public enum MentoringDialogAction
{
    /// <summary>CloseDialog(0x4f4b): modes 4, 8 (when open) and 6.</summary>
    CloseMentoring = 1,
    /// <summary>UIMentoringDialog::RefreshPage (@0x140e5ea50): modes 3 and 15, when the dialog is found.</summary>
    RefreshMenteePage = 2,
    /// <summary>UIInviteMentoringDialog::FUN_140c2f070(mentors): modes 2, 7 and 14, when the dialog is found.</summary>
    RefreshInviteList = 3,
    /// <summary>UIMentoringDialog::Refresh (@0x140e5e8e0): mode 9, the dialog being shown.</summary>
    RefreshMentoring = 4,
    /// <summary>UIMentoringDialog::FUN_141924680, the dialog's show: mode 9, the dialog not being shown.</summary>
    ShowMentoring = 5,
}

/// <summary>
/// The mentoring book, CMentoringManager (client/ms2/mentoringmanager.cpp) and what its OnPacket (@0x140b719e0) does on each Mentoring
/// packet (0x10A, GMS2 0x10C): the mentor requests (m_mentors), the mentees (m_mentees), the five counters the mentoring dialog reads
/// and the two character ids. The client names none of the counters; they are named here by what the accessors do with them. The
/// dialogs' calls come out as <see cref="Dialog"/>, the chat lines and notices as events. Pure state: no Godot.
/// </summary>
public sealed class MentoringBook
{
    /// <summary>The window class ids the handlers look up (CUIService::FindObject): UIMentoringDialog and UIInviteMentoringDialog.</summary>
    public const int MentoringDialogId = 0x4f4b, InviteDialogId = 0x4f4c;
    /// <summary>The chat line type of the mentoring lines (FUN_1412751b0(text, 0x10)).</summary>
    public const int ChatType = 0x10;

    List<MentorEntry> mentors = new();                // m_mentors
    List<MentorEntry> mentees = new();                // m_mentees
    readonly Dictionary<int, byte> roles = new();     // the mentoring role of a player (PC +, set by mode 1)

    /// <summary>GetStringCommonByKey: the common string of a key.</summary>
    public Func<string, string> Common = _ => "";
    /// <summary>The text to draw for a player's name in a line, notice or box (streamer mode's label, <see cref="UiModel.ShownName"/>).
    /// The book, its answers and the dialogs' refreshes keep the name.</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>GetServerTime, in seconds.</summary>
    public Func<long> ServerTime = () => 0;
    /// <summary>WorldService::FindPCById: whether the field holds a player of that object id (the own one included).</summary>
    public Func<int, bool> FindPlayer = _ => false;
    /// <summary>The own player's object id (WorldService::GetLocalPlayer), -1 without one.</summary>
    public Func<int> SelfObject = () => -1;
    /// <summary>CUIService::FindObject(class id) != 0: whether that dialog exists.</summary>
    public Func<int, bool> DialogOpen = _ => false;
    /// <summary>UIMentoringDialog::FUN_141924630: whether the mentoring dialog is shown.</summary>
    public Func<bool> DialogShown = () => false;
    /// <summary>The name of the character of that id in the character list dialog (UICharacterListDialog, class 0x4ef1), "" when it
    /// has none or the dialog is closed.</summary>
    public Func<long, string> CharacterName = _ => "";
    /// <summary>The send (SendOp::Mentor 0xA1).</summary>
    public Action<IOutPacket> Send = _ => { };

    /// <summary>FUN_1412751b0(text, 0x10): a chat log line of a text and its type.</summary>
    public event Action<string, int> ChatLine;
    /// <summary>ShowSystemNotice(text, 1, 1): the error notice of mode 16.</summary>
    public event Action<string> Notice;
    /// <summary>The calls on the two dialogs (<see cref="MentoringDialogAction"/>).</summary>
    public event Action<MentoringDialogAction> Dialog;

    /// <summary>m_mentors: the mentor requests (mode 2 list, mode 14 adds one), in order.</summary>
    public IReadOnlyList<MentorEntry> Mentors => mentors;
    /// <summary>m_mentees (mode 3 list, mode 6 adds the approved one), in order.</summary>
    public IReadOnlyList<MentorEntry> Mentees => mentees;
    /// <summary>GetMentorCount.</summary>
    public int MentorCount => mentors.Count;
    /// <summary>GetMenteeCount.</summary>
    public int MenteeCount => mentees.Count;

    /// <summary>GetMentee(index) (@0x140b71680): null outside the list.</summary>
    public MentorEntry GetMentee(int index) => index >= 0 && index < mentees.Count ? mentees[index] : null;

    /// <summary>m_n8 and m_nC, mode 11's two values (the second is what <see cref="ValidCount"/> returns), and m_n10, its i64 (a server time).</summary>
    public int CountA { get; private set; }
    public int CountB { get; private set; }
    public long CountUntil { get; private set; }
    /// <summary>m_n18 and m_n20, mode 10's value and i64 (a server time): <see cref="AttendLevel"/> and <see cref="AttendAvailable"/> read them.</summary>
    public int AttendValue { get; private set; }
    public long AttendTime { get; private set; }
    /// <summary>m_n28 and m_n30, mode 12's two character ids (<see cref="NameA"/>, <see cref="NameB"/>); Reset leaves them.</summary>
    public long IdA { get; private set; }
    public long IdB { get; private set; }

    /// <summary>CMentoringManager::Reset (@0x140b71500): the counters and both lists; m_n28 and m_n30 stay.</summary>
    public void Reset()
    {
        CountA = CountB = 0;
        CountUntil = 0;
        AttendValue = 0;
        AttendTime = 0;
        mentors = new();
        mentees = new();
    }

    /// <summary>FUN_140b715c0 (@0x140b715c0): the attend value while the attend time is under a whole day from now (GetDaysBetween,
    /// the days between the two times in either order), else 0.</summary>
    public int AttendLevel() => DaysBetween(AttendTime, ServerTime()) > 0 ? 0 : AttendValue;

    /// <summary>FUN_140b71610 (@0x140b71610): whether the attend time has come.</summary>
    public bool AttendAvailable() => AttendTime <= ServerTime();

    /// <summary>FUN_140b71650 (@0x140b71650): the second counter until its time (inclusive), else 0.</summary>
    public int ValidCount() => ServerTime() > CountUntil ? 0 : CountB;

    /// <summary>FUN_140b71780 (@0x140b71780): the character list's name of <see cref="IdA"/>, "" without one.</summary>
    public string NameA() => CharacterName(IdA) ?? "";
    /// <summary>FUN_140b718b0 (@0x140b718b0): the same for <see cref="IdB"/>.</summary>
    public string NameB() => CharacterName(IdB) ?? "";

    /// <summary>The mentoring role mode 1 set on a player (PC::FUN_14165ffc0, read by FUN_14165ffe0); 0 until set.</summary>
    public byte RoleOf(int objectId) => roles.TryGetValue(objectId, out var r) ? r : (byte) 0;
    /// <summary>FUN_140b71580 (@0x140b71580): the own player's role, 0 without a player.</summary>
    public byte LocalRole() => SelfObject() is var id && id >= 0 ? RoleOf(id) : (byte) 0;
    /// <summary>A player was added to the field (FieldAddUser, the own one too): the new PC takes the role its character block
    /// carries (scenestategame.cpp:11155, PC::FUN_14165ffc0(proxy.m_180)), which a later mode 1 replaces.</summary>
    public void AddUser(int objectId, byte role) => roles[objectId] = role;
    /// <summary>A player left the field: its role goes with its object.</summary>
    public void Forget(int objectId) => roles.Remove(objectId);
    /// <summary>CSceneStateGame::OnFieldRemoveUser (scenestategame.cpp:2387-2398): the PC with that object id is destroyed, its role with it.</summary>
    public void OnFieldRemoveUser(FieldRemoveUser p) => Forget(p.ObjectId);
    /// <summary>The field or the session ended (WorldService::FUN_141bbc580, worldservice_1.cpp:10072 and :10104; CSceneStateGame::OnLeave,
    /// scenestategame.cpp:1319): every PC goes with its role.</summary>
    public void ClearRoles() => roles.Clear();

    /// <summary>GetDaysBetween (timeutil.cpp @0x14086b7d0): the whole days between two times in seconds, whichever comes first.</summary>
    static long DaysBetween(long a, long b) => Math.Abs(b - a) / 86400;

    /// <summary>CMentoringManager::OnPacket: one handler per mode (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 14, 15, 16); any other does nothing.</summary>
    public void OnPacket(MentoringPacket m)
    {
        switch (m.Mode)
        {
            case 1:     // OnResult: the role of the player of that id
                if (FindPlayer(m.Value)) roles[m.Value] = m.Result;
                break;
            case 2:     // OnMentorList
                mentors = new(m.Entries);
                if (DialogOpen(InviteDialogId)) Dialog?.Invoke(MentoringDialogAction.RefreshInviteList);
                break;
            case 3:     // OnMenteeList
                mentees = new(m.Entries);
                if (DialogOpen(MentoringDialogId)) Dialog?.Invoke(MentoringDialogAction.RefreshMenteePage);
                break;
            case 15:    // OnPairMode: every mentee of that c gets the flag
                foreach (var pair in m.PairModes)
                    for (int i = 0; i < mentees.Count; i++)
                        if (mentees[i].C == pair.Id) mentees[i] = mentees[i] with { Online = pair.Enabled };
                if (DialogOpen(MentoringDialogId)) Dialog?.Invoke(MentoringDialogAction.RefreshMenteePage);
                break;
            case 4:     // OnMenteeRegistered
                CloseWhenOpen();
                ChatLine?.Invoke(Common("s_mentoring_register_mentee"), ChatType);
                break;
            case 8:     // OnMentorRegistered
                CloseWhenOpen();
                ChatLine?.Invoke(Common("s_mentoring_register_mentor"), ChatType);
                break;
            case 5:     // OnInviteMentee
                ChatLine?.Invoke(ClientFormat.Format(Common("s_mentoring_invite_invite_mentee"), ShownName(m.Name)), ChatType);
                break;
            case 6:     // OnMentorApproved: the request of that id becomes a mentee and the other requests are dropped
            {
                string name = "";
                foreach (var mentor in mentors)
                {
                    if (mentor.A != m.Id) continue;
                    name = mentor.Name;
                    mentees.Add(mentor);
                    break;
                }
                mentors = new();
                if (name.Length != 0) ChatLine?.Invoke(ClientFormat.Format(Common("s_mentoring_invite_approve_mentor"), ShownName(name)), ChatType);
                Dialog?.Invoke(MentoringDialogAction.CloseMentoring);
                break;
            }
            case 7:     // OnMentorDeclined: the request of that id is removed
            {
                int at = mentors.FindIndex(x => x.A == m.Id);
                if (at >= 0)
                {
                    var mentor = mentors[at];
                    mentors.RemoveAt(at);
                    if (mentor.Name.Length > 0) ChatLine?.Invoke(ClientFormat.Format(Common("s_mentoring_invite_decline_mentor"), ShownName(mentor.Name)), ChatType);
                }
                if (DialogOpen(InviteDialogId)) Dialog?.Invoke(MentoringDialogAction.RefreshInviteList);
                break;
            }
            case 9:     // OnShowDialog
                if (DialogOpen(MentoringDialogId)) Dialog?.Invoke(DialogShown() ? MentoringDialogAction.RefreshMentoring : MentoringDialogAction.ShowMentoring);
                break;
            case 10:    // OnSetDate
                AttendValue = m.Value;
                AttendTime = m.Id;
                break;
            case 11:    // OnSetCounts
                CountA = m.Value;
                CountB = m.ValueB;
                CountUntil = m.Id;
                break;
            case 12:    // OnSetIds
                IdA = m.Id;
                IdB = m.IdB;
                break;
            case 14:    // OnMentorRequest: the entry joins the requests; its name is the packet's own (a string before the entry)
                mentors.Add(m.Entries[0]);
                if (DialogOpen(InviteDialogId)) Dialog?.Invoke(MentoringDialogAction.RefreshInviteList);
                ChatLine?.Invoke(ClientFormat.Format(Common("s_mentoring_notify_mentor_request"), ShownName(m.Name)), ChatType);
                break;
            case 16:    // OnError
                if (ErrorKey(m.Result) is { } key) Notice?.Invoke(Common(key));
                break;
        }
    }

    void CloseWhenOpen()
    {
        if (DialogOpen(MentoringDialogId)) Dialog?.Invoke(MentoringDialogAction.CloseMentoring);
    }

    /// <summary>The common string key of a mode 16 result (OnError's switch); null for the results it does not name.</summary>
    public static string ErrorKey(int result) => result switch
    {
        1 => "s_mentoring_error_is_not_return_user",
        2 => "s_mentoring_error_target_not_exists",
        3 => "s_mentoring_error_invalid_target",
        4 => "s_mentoring_error_mentor_has_max_count_waiting",
        5 => "s_mentoring_error_mentee_has_max_count_received",
        6 => "s_mentoring_error_mentee_is_not_mentee",
        7 => "s_mentoring_error_mentee_has_already_mento",
        8 => "s_mentoring_error_already_requested_to_mentee",
        9 => "s_mentoring_error_full_earn_coin",
        _ => null,
    };
}
