using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// The clubs the character belongs to or is invited to, CClubClientManager (client/ms2/clubcli.cpp) with what
/// CClubClientManager::OnClub (@0x140b158c0) and the CClubCli handlers do on each Club packet (0xF6). The clubs are kept by id and
/// the invites by invite id. The client's UI calls come out as events; UIClubDialog (ClubDialogController) hears
/// <see cref="Refresh"/> as its RefreshData.
/// </summary>
public sealed class ClubBook
{
    /// <summary>The feature OnClub (@0x140b158c0) is gated on (CFeatureManager::IsFeatureEnabled(0x56)): "Club" in the feature table.</summary>
    public const int Feature = 0x56;
    /// <summary>The chat channel most club lines use (FUN_1412751b0(text, 0xf)).</summary>
    public const int ClubChannel = 0xf;
    /// <summary>The channel of the "the club asks" line of mode 6 (0x14).</summary>
    public const int AskChannel = 0x14;
    /// <summary>IsClubLimitReached: the clubs and invites together stop at 3 (@0x140b14cd0).</summary>
    public const int Limit = 3;
    /// <summary>The wait of the two answer boxes: SetTimer(0x14, 1, GetStringCommon(0x2b8)).</summary>
    public const int BoxSeconds = 20;
    /// <summary>The answer code of a declined staged club (FUN_140b18390).</summary>
    public const int DeclineCode = 0x4c;

    readonly Dictionary<long, ClubInfo> clubs = new();
    readonly List<long> clubOrder = new();
    readonly Dictionary<long, ClubInvite> invites = new();

    /// <summary>GetStringCommon: the common string of an id.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>The text to draw for a player's name in a line, notice or box (streamer mode's label, <see cref="UiModel.ShownName"/>).
    /// The book, its answers and the dialogs' refreshes keep the name.</summary>
    public Func<string, string> ShownName = name => name;
    /// <summary>The text to draw for a club's name (<see cref="UiModel.ShownGroup"/>).</summary>
    public Func<string, string> ShownGroup = name => name;
    /// <summary>FUN_140710590: the send (SendOp::Club 0x95).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>GetLocalPlayerName (@0x140b18ef0): "" when there is no local player.</summary>
    public Func<string> LocalName = () => "";
    /// <summary>CFeatureManager::IsFeatureEnabled(0x56): OnClub returns at once with the feature off.</summary>
    public Func<bool> FeatureEnabled = () => true;
    /// <summary>CClubDataTable::FindBuffByEffect(buff id, level) != null (clubBuff.xml, <see cref="ClubBuffTable"/>); the scene
    /// passes the table's, a book without one takes every buff as known.</summary>
    public Func<int, int, bool> BuffKnown = (_, _) => true;
    /// <summary>CheckName(name, true, error) (unit_141274d10_uihelpers.cpp:859-883): 0 when the name passes, 10 for the local
    /// player's own name (notice 0x349), any other non-zero CBanTextChecker result for 0x34a (<see cref="CheckInviteName"/>).</summary>
    public Func<string, int> InviteNameCheck = _ => 0;

    /// <summary>
    /// CheckName (@0x141276c80, unit_141274d10_uihelpers.cpp:859-883) with bCheckSelf = true: returns 10 when
    /// <paramref name="name"/> matches <paramref name="localName"/> case-insensitively, else
    /// <see cref="BanTextChecker.CheckCharacterName"/> (0 when valid or no checker).
    /// </summary>
    public static int CheckInviteName(string name, string localName, BanTextChecker checker)
    {
        if (!string.IsNullOrEmpty(localName) && string.Equals(name, localName, StringComparison.OrdinalIgnoreCase))
            return 10;
        return checker != null ? checker.CheckCharacterName(name ?? "", out _) : 0;
    }

    /// <summary>ShowSystemNotice(text, 1, 1) and FUN_141275260(id, 1, 1): a system notice.</summary>
    public event Action<string> Notice;
    /// <summary>FUN_1412751b0(text, channel): a chat log line.</summary>
    public event Action<string, int> ChatLine;
    /// <summary>UIClubDialog::RefreshData of the open dialog (FindClubDialog(0x4f25)).</summary>
    public event Action Refresh;
    /// <summary>A message box with a 20 second timer (modes 2 and 7): its text and the callback the button's result goes to
    /// (0 is the first button, which the client takes as a yes).</summary>
    public event Action<string, Action<int>> Box;

    /// <summary>The clubs in add order.</summary>
    public IEnumerable<ClubInfo> Clubs { get { foreach (var id in clubOrder) yield return clubs[id]; } }
    public int ClubCount => clubs.Count;
    public int InviteCount => invites.Count;
    public IEnumerable<ClubInvite> Invites => invites.Values;

    /// <summary>IsClubLimitReached (@0x140b14cd0).</summary>
    public bool IsLimitReached => clubs.Count + invites.Count >= Limit;

    /// <summary>GetClub (@0x140b14d80).</summary>
    public ClubInfo GetClub(long id) => clubs.TryGetValue(id, out var c) ? c : null;
    /// <summary>HasClub (@0x140b15210).</summary>
    public bool HasClub(long id) => clubs.ContainsKey(id);
    /// <summary>GetClubName (@0x140b15150).</summary>
    public string GetClubName(long id) => GetClub(id)?.Name ?? "";
    /// <summary>GetClubIdByName (@0x140b14fc0): the first established club of that name, else 0.</summary>
    public long GetClubIdByName(string name) => Clubs.FirstOrDefault(c => c.State == 2 && c.Name == name)?.Id ?? 0;
    /// <summary>FUN_140b15310: any club is established.</summary>
    public bool HasEstablishedClub => Clubs.Any(c => c.State == 2);
    /// <summary>FUN_140b14e40: the established clubs.</summary>
    public IEnumerable<ClubInfo> EstablishedClubs => Clubs.Where(c => c.State == 2);
    /// <summary>FindInvite (@0x140b156b0).</summary>
    public ClubInvite FindInvite(long inviteId) => invites.TryGetValue(inviteId, out var i) ? i : null;
    /// <summary>FindMember (@0x140b15770): a club's member by character id.</summary>
    public ClubMember FindMember(long clubId, long characterId) => GetClub(clubId)?.FindMemberById(characterId);
    /// <summary>FUN_140b15830: the members of a club who are online.</summary>
    public int CountOnlineMembers(long clubId) => GetClub(clubId)?.CountOnlineMembers() ?? 0;

    /// <summary>AddClub (@0x140b15440): nothing at the limit (the client asserts); a known id is replaced.</summary>
    public void AddClub(ClubInfo c)
    {
        if (c == null || IsLimitReached) return;
        if (!clubs.ContainsKey(c.Id)) clubOrder.Add(c.Id);
        clubs[c.Id] = c;
    }

    /// <summary>RemoveClub (@0x140b15530).</summary>
    public void RemoveClub(long id) { if (clubs.Remove(id)) clubOrder.Remove(id); }

    /// <summary>AddInvite (@0x140b155a0).</summary>
    public void AddInvite(ClubInvite i) { if (i != null) invites[i.InviteId] = i; }

    /// <summary>RemoveInvite (@0x140b15640).</summary>
    public void RemoveInvite(long inviteId) => invites.Remove(inviteId);

    /// <summary>ClearClubsAndInvites (@0x140b14c50).</summary>
    public void Clear() { clubs.Clear(); clubOrder.Clear(); invites.Clear(); }

    string F(int id, params object[] args) => ClientFormat.Format(Common(id), args);
    void Chat(string text, int channel = ClubChannel) => ChatLine?.Invoke(text, channel);
    void Dirty() => Refresh?.Invoke();

    /// <summary>FUN_140b18700 (@0x140b18700): the common string id of a club error code (the kind it is passed is not used).</summary>
    public static int ErrorStringId(int code) => code switch
    {
        1 => 0x368, 11 or 12 => 0x372, 13 => 0x375, 14 => 0x36b, 15 => 0x37d, 51 => 0x37b, 52 => 0x378, 53 => 0x379, 54 => 0x36f,
        55 => 0x37c, 57 => 0x377, 58 => 0x382, 60 => 0x373, 61 => 0x374, 62 => 0x376, 63 => 0x36d, 72 => 900, 67 => 899,
        73 => 0x385, 74 => 0x386, 59 => 0x387, _ => 0x37e,
    };

    void Error(int code) => Notice?.Invoke(Common(ErrorStringId(code)));

    /// <summary>
    /// CClubClientManager::OnClub (@0x140b158c0, clubcli.cpp:792). Returns false when the feature is off (the client reads nothing).
    /// </summary>
    public bool Apply(ClubPacket m)
    {
        if (m == null || !FeatureEnabled()) return false;
        var club = m.Mode is 0 or 1 or 2 or 4 or 5 or 6 or 7 or 8 or 12 or 13 or 16 or 29 or 30 ? null : GetClub(m.ClubId);
        switch (m.Mode)
        {
            case 0:     // OnClubAdded (@0x140b16520): nothing at the limit
                if (IsLimitReached) return true;
                AddClub(m.Club);
                Dirty();
                break;
            case 2:     // FUN_140b166d0: a staged club; the leader (the local player) answers at once, anyone else is asked
            {
                AddClub(m.Club);
                var c = m.Club;
                if (c.LeaderName == LocalName()) SendStagedAnswer(c.Id, 0);
                else Box?.Invoke(F(0x345, ShownName(c.LeaderName), ShownGroup(c.Name)), result => SendStagedAnswer(c.Id, result != 0 ? DeclineCode : 0));
                break;
            }
            case 4:     // FUN_140b16a70: a non-zero result is an error, zero drops the staged club
                if (m.Result != 0) { Error(m.Result); break; }
                RemoveClub(m.ClubId);
                Dirty();
                break;
            case 5:     // FUN_140b16b20: the reason is read and not used
                RemoveClub(m.ClubId);
                Dirty();
                break;
            case 6:     // FUN_140b16bc0
                if (GetClub(m.ClubId) is { } asked) Chat(F(0x347, ShownName(m.Name), ShownGroup(asked.Name)), AskChannel);
                break;
            case 7:     // FUN_140b16d20: nothing at the limit or for an invite already held
            {
                if (IsLimitReached || FindInvite(m.Invite.InviteId) != null) return true;
                var inv = m.Invite;
                AddInvite(inv);
                Box?.Invoke(F(0x348, ShownName(inv.LeaderName), ShownGroup(inv.ClubName)), result => SendInviteAnswer(inv.InviteId, result == 0));
                break;
            }
            case 8:     // FUN_140b17150: 0x46 is the quiet refusal
                RemoveInvite(m.Invite.InviteId);
                if (m.Result != 0 && m.Result != 0x46) Error(m.Result);
                break;
            case 9:     // FUN_140b17210 (the name is read after the club is found; both are in the packet either way)
            {
                var c = GetClub(m.ClubId);
                if (c == null) break;
                if (m.Type == 1) Dirty();
                else Chat(F(m.Code switch { 2 => 0x34f, 3 => 0x34e, _ => 0x34d }, ShownName(m.Name), ShownGroup(c.Name)));
                break;
            }
            case 10:    // FUN_140b173f0
                if (GetClub(m.ClubId) is { } gone)
                {
                    RemoveClub(m.ClubId);
                    Dirty();
                    Chat(F(0x350, ShownGroup(gone.Name)));
                }
                break;
            case 1: case 12: case 13: case 30:
                break;  // read and dropped: modes 1, 12 and 13 reach no further than the club lookup, mode 30 a world lookup by name
            case 15:    // CClubCli::FUN_140b12ad0: the staged club is established
                if (GetClub(m.ClubId) is not { } staged) break;
                if (m.Result != 0) { Chat(m.Result == DeclineCode ? F(0x36a, ShownName(m.Name), ShownGroup(staged.Name)) : F(0x369, ShownGroup(staged.Name))); break; }
                staged.State = 2;
                foreach (var member in staged.Members) member.StagedMark = 0;
                Dirty();
                Chat(F(0x344, ShownGroup(staged.Name)));
                break;
            case 16:    // FUN_140b17780: the club is dropped; code 0xcf (207) is a disband and says so
                if (GetClub(m.ClubId) is not { } ended) break;
                if (m.Result == 0xcf) Chat(F(0x346, ShownGroup(ended.Name)));
                RemoveClub(m.ClubId);
                Dirty();
                break;
            case 17:    // CClubCli::FUN_140b12d70: a member joined, or a staged member's record is read again
            {
                if (club == null) break;
                var read = m.Member;
                var known = club.FindMember(read.Info.Name);
                if (known != null) known.CopyFrom(read);
                else { known = new ClubMember(); known.CopyFrom(read); club.AddMember(known); }
                if (known.Type == 2)
                {
                    Dirty();
                    Chat(F(0x352, ShownName(m.Name), ShownName(read.Info.Name), ShownGroup(club.Name)));
                }
                break;
            }
            case 18:    // CClubCli::FUN_140b13060
                if (club?.FindMember(m.Name) == null) break;
                club.RemoveMember(m.Name);
                Dirty();
                Chat(F(0x351, ShownName(m.Name), ShownGroup(club.Name)));
                break;
            case 25:    // CClubCli::FUN_140b13dc0: the same without the club name
                if (club?.FindMember(m.Name) == null) break;
                club.RemoveMember(m.Name);
                Dirty();
                Chat(F(0x351, ShownName(m.Name)));
                break;
            case 19:    // CClubCli::OnMemberLogin
                if (club?.FindMember(m.Name) is not { } on) break;
                on.Offline = 0;
                Dirty();
                Chat(F(0x353, ShownGroup(club.Name), ShownName(m.Name)));
                break;
            case 20:    // CClubCli::OnMemberLogout
                if (club?.FindMember(m.Name) is not { } off) break;
                off.Offline = 1;
                off.LastOnlineTime = m.Time;
                Dirty();
                Chat(F(0x354, ShownGroup(club.Name), ShownName(m.Name)));
                break;
            case 21:    // CClubCli::FUN_140b135d0: the second member becomes the leader
            {
                if (club == null || club.FindMember(m.Name) == null || club.FindMember(m.OtherName) is not { } next) break;
                club.SetLeaderInfo(next.Info.AccountId, next.Info.CharacterId, next.Info.Name);
                club.Leader = next;
                if (string.Equals(m.Name, LocalName(), StringComparison.OrdinalIgnoreCase))
                {
                    Dirty();
                    if (m.Flag == 0) Chat(F(0x356, ShownGroup(club.Name)));
                }
                else Chat(F(0x355, ShownGroup(club.Name), ShownName(m.OtherName)));
                break;
            }
            case 22:    // CClubCli::OnPacketClubBuff
                if (club == null) break;
                club.BuffId = m.BuffId;
                club.BuffLevel = m.BuffLevel;
                Dirty();
                Chat(F(0x357, ShownGroup(club.Name)));
                break;
            case 23:    // CClubCli::FUN_140b13b50
                if (club?.FindMember(m.Name) is not { } moved) break;
                moved.Info.MapId = m.MapId;
                Dirty();
                break;
            case 24:    // CClubCli::FUN_140b13c60
                if (club?.FindMember(m.Name) is not { } updated) break;
                updated.Info.CopyFrom(m.Info);
                Dirty();
                break;
            case 26:    // CClubCli::OnPacketClubRename
            {
                if (club == null) break;
                string old = club.Name;
                club.Name = m.Name;
                club.NameChangeAvailableTime = m.Time;
                Dirty();
                Chat(F(0x358, ShownGroup(old), ShownGroup(m.Name)));
                break;
            }
            case 27:    // CClubCli::OnPacketMemberRename
                if (club == null) break;
                club.RenameMember(m.Name, m.OtherName);
                Dirty();
                break;
            case 28:    // CClubCli::FUN_140b14110: a silent removal
                if (club?.FindMember(m.Name) == null) break;
                club.RemoveMember(m.Name);
                Dirty();
                break;
            case 29:    // OnClubError (@0x140b181e0)
                Error(m.Result);
                break;
        }
        return true;
    }

    /// <summary>SendClubMode3 (@0x140b15f40): only for a staged club (state 1).</summary>
    public bool SendStagedAnswer(long clubId, int code)
    {
        if (GetClub(clubId) is not { State: 1 }) return false;
        Send(new ClubStagedAnswerRequest(clubId, code));
        return true;
    }

    /// <summary>SendClubMode8 (@0x140b161a0): for an invite the book holds.</summary>
    public bool SendInviteAnswer(long inviteId, bool accept)
    {
        if (FindInvite(inviteId) is not { } inv) return false;
        Send(new ClubInviteAnswerRequest(inv, accept));
        return true;
    }

    /// <summary>CClubCli::FUN_140b14230 (clubcli.cpp:438): the local player must lead the club, the name passes CheckName and the
    /// club has room (ClubInfo.MaxMembers; the client reads GetMaxMemberCount).</summary>
    public bool Invite(long clubId, string name)
    {
        if (GetClub(clubId) is not { } c) return false;
        string me = LocalName();
        if (string.IsNullOrEmpty(me) || !c.IsLeaderName(me)) return false;
        int check = InviteNameCheck(name);
        if (check != 0) { Notice?.Invoke(Common(check == 10 ? 0x349 : 0x34a)); return false; }
        if (c.MemberCount >= ClubInfo.MaxMembers) return false;
        Send(new ClubInviteRequest(clubId, name));
        return true;
    }

    /// <summary>WithdrawFromClub (@0x140b16270) into SendClubMode10 (@0x140b14480): needs a local player name.</summary>
    public bool Withdraw(long clubId)
    {
        if (GetClub(clubId) == null || string.IsNullOrEmpty(LocalName())) return false;
        Send(new ClubLeaveRequest(clubId));
        return true;
    }

    /// <summary>ChangeClubLeader (@0x140b162f0) into SendClubMode12 (@0x140b14530): not to oneself; a non-leader is told (0x37b).</summary>
    public bool ChangeLeader(long clubId, string name)
    {
        if (GetClub(clubId) is not { } c) return false;
        string me = LocalName();
        if (string.IsNullOrEmpty(me) || string.Equals(me, name, StringComparison.OrdinalIgnoreCase)) return false;
        if (!c.IsLeaderName(me)) { Notice?.Invoke(Common(0x37b)); return false; }
        Send(new ClubChangeLeaderRequest(clubId, name));
        return true;
    }

    /// <summary>FUN_140b163c0 (@0x140b163c0) into FUN_140b146e0 (clubcli.cpp:496): leader only (0x37b); nothing when the buff is
    /// the one set; a buff the table does not hold is not sent, but (0, 0) clears it.</summary>
    public bool SetBuff(long clubId, int buffId, int buffLevel)
    {
        if (GetClub(clubId) is not { } c) return false;
        string me = LocalName();
        if (string.IsNullOrEmpty(me)) return false;
        if (!c.IsLeaderName(me)) { Notice?.Invoke(Common(0x37b)); return false; }
        if (c.BuffId == buffId && c.BuffLevel == buffLevel) return false;
        if (!(buffId == 0 && buffLevel == 0) && !BuffKnown(buffId, buffLevel)) return false;
        Send(new ClubBuffRequest(clubId, buffId, buffLevel));
        return true;
    }

    /// <summary>RenameClub (@0x140b16450) into SendClubMode14 (clubcli.cpp:523): not empty, no space (0x386), leader only (0x37b),
    /// not the same name (0x385).</summary>
    public bool Rename(long clubId, string newName)
    {
        if (GetClub(clubId) is not { } c || string.IsNullOrEmpty(newName)) return false;
        string me = LocalName();
        if (string.IsNullOrEmpty(me)) return false;
        if (newName.Contains(' ')) { Notice?.Invoke(Common(0x386)); return false; }
        if (!c.IsLeaderName(me)) { Notice?.Invoke(Common(0x37b)); return false; }
        if (string.Equals(c.Name, newName, StringComparison.OrdinalIgnoreCase)) { Notice?.Invoke(Common(0x385)); return false; }
        Send(new ClubRenameRequest(clubId, newName));
        return true;
    }
}
