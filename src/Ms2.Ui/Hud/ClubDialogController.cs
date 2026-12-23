using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the club window, UIClubDialog (client/ms2/uiclubdialog.cpp, UI id 0x4f25, type name "ClubDialog"; ctor
/// @0x140e0aa10), for its movie uiclubdialog: the character's established clubs on the left (<c>m_category</c>), the picked club's
/// members on the right (<c>m_clubData.m_items</c>). The load hides <c>m_webGuideButton</c> and, with an established club, fills
/// the category list (OnLoadComplete @0x140e0abe0, RefreshCategoryList @0x140e0bfd0); the book's club packets call
/// <see cref="RefreshData"/> (@0x140e0bc30), which hides the data page without one (<c>showData(false)</c>).
/// <para>The movie's callbacks (vfunc_28 @0x140e0ac50): onSelectCategory(index, club id) remembers the pick and fills the members
/// (RefreshMemberList @0x140e0c570); onAddMember asks a name (box 0x361, text type 2, 24 characters) and invites it
/// (<see cref="ClubBook.Invite"/>); onWithdrawal asks (0x363 with the club's name) and leaves; onSettingBuff opens the club buff
/// box (type 0x25, extra "clubbuff"); onNameChange asks the new name in a box of the constant's length and renames; the
/// OnClubMemberPopupMenu(x, y, name) right click is <see cref="MemberPopupRequested"/> (UIPopUpMenu::PopUpMenuFromClubMember
/// @0x141a80210 on the 0x4e39 menu).</para>
/// <para>The buff box opens on the club's buff, else the table's first (<see cref="BuffTable"/>, CClubDataTable); its OK answers
/// with the clicked tag (FUN_141a02d50, MessageBoxClubBuff's m_extra: the picked row's index + 1, the table id).
/// <see cref="CanOpen"/> enforces vfunc_73's content-shutdown flag 0x31 (notice 0x2f7, uiclubdialog.cpp:151-158).</para>
/// </summary>
public sealed class ClubDialogController : UiController
{
    public const int UiId = 0x4f25;
    /// <summary>UIClubDialog::vfunc_73 (@0x140e0ab80, uiclubdialog.cpp:151-158): content-shutdown flag 0x31 and notice 0x2f7.</summary>
    public const int ShutdownContent = 0x31, ShutdownNoticeId = 0x2f7;

    public override string Movie => "uiclubdialog";
    protected override string EntityMethod => "showData";
    /// <summary>GetTypeName (@0x140e0aac0).</summary>
    public override string TypeName => "ClubDialog";

    /// <summary>The add-member box's name length (0x18, @0x140e0ac50).</summary>
    public const int InviteNameMax = 0x18;
    /// <summary>The box type of the club buff box (CreateMessageBox(0x25, ...)).</summary>
    public const int BuffBoxType = 0x25;

    /// <summary>The club book (CClubClientManager).</summary>
    public ClubBook Book;
    /// <summary>CContentShutdown::Get(content) for vfunc_73 (flag 0x31).</summary>
    public Func<int, bool> IsShutdown = _ => false;
    /// <summary>FUN_141275260(0x2f7, 1, 1): system notice shown when club content is shut down.</summary>
    public Action<string> Notice = _ => { };

    /// <summary>UIClubDialog::vfunc_73 (@0x140e0ab80, uiclubdialog.cpp:151-158): returns false with notice 0x2f7 when content 0x31 is shut down.</summary>
    public bool CanOpen()
    {
        if (IsShutdown(ShutdownContent))
        {
            Notice(Common(ShutdownNoticeId));
            return false;
        }
        return true;
    }
    /// <summary>GetStringCommon.</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>The string table's job name (FUN_141811980(6, job)) and map name (FUN_141811980(3, map)).</summary>
    public Func<int, string> JobName = id => id.ToString(), MapName = id => id.ToString();
    /// <summary>FUN_141028be0(character id, picture, 1, ""): the profile image of a member.</summary>
    public Func<long, string, string> ProfileImagePath = (_, _) => "";
    /// <summary>GetServerTime (seconds).</summary>
    public Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>The icon of a buff (SkillDataTableCli level data GetIcon); null when the skill table lacks it (the row has none).</summary>
    public Func<int, int, string> BuffIcon = (_, _) => null;
    /// <summary>The club buff table (GetClubDataTable, CClubDataTable): GetFirstBuff is the box's default, FindBuffById its
    /// answer. The scene passes <see cref="GameTables.ClubBuffs"/>.</summary>
    public ClubBuffTable BuffTable = ClubBuffTable.Empty;
    /// <summary>The buff's name (CStringTable::FUN_141812290(id, level, "name")).</summary>
    public Func<int, int, string> BuffName = (_, _) => "";
    /// <summary>Client::Constants ClubNameLengthMax (+0x9e68, the "m_nameChange" onNameChange reads; Define default 12,
    /// unit_1402ab440_constantsblocks.cpp:1196): the rename box's text length, half of it the first number of its text.
    /// The scene passes <see cref="GameTables.ClubNameLengthMax"/>.</summary>
    public Func<int> NameLimit = () => 12;
    /// <summary>The box's typed text (CMsgBoxData::GetInputText).</summary>
    public Func<MessageBoxData, string> InputText = box => MessageBoxQueue.Layer?.InputText(box) ?? "";
    /// <summary>ShowMessageBox (FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>The local player's name (WorldService::GetMyPCName).</summary>
    public Func<string> MyName = () => "";

    /// <summary>OnClubMemberPopupMenu: the right click's movie position and the member the popup opens for.</summary>
    public event Action<float, float, ClubMember> MemberPopupRequested;

    long clubId;        // m_nClubId
    int category;       // m_nCategory

    /// <summary>m_nClubId, the club the member list shows.</summary>
    public long ClubId => clubId;
    /// <summary>m_nCategory, the picked row of the category list.</summary>
    public int Category => category;

    bool NoMovie => Host?.Entity == null;

    /// <summary>OnLoadComplete (@0x140e0abe0): <c>m_webGuideButton</c> is hidden (FUN_1419260d0), then the category list is filled
    /// when an established club exists.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (NoMovie) return;
        BindWebGuideButton("m_webGuideButton");   // FUN_1419260d0(name, 0)
        if (Book != null && Book.HasEstablishedClub) RefreshCategoryList();
    }

    /// <summary>RefreshData (@0x140e0bc30): nothing while closed; the list again with an established club, else the data page hides.</summary>
    public void RefreshData()
    {
        if (IsClosed || NoMovie) return;
        if (Book != null && Book.HasEstablishedClub) RefreshCategoryList();
        else Host.Invoke(Host.Entity, "showData", false);
    }

    /// <summary>vfunc_28 (@0x140e0ac50).</summary>
    public override bool OnCallback(string callback, object[] args)
    {
        base.OnCallback(callback, args);
        if (Is(callback, "onSelectCategory"))
        {
            if (args != null && args.Length > 0)
            {
                category = Rt.ToInt32(args[0]);
                clubId = args.Length > 1 && long.TryParse(Rt.ToString(args[1]), out long id) ? id : 0;
                RefreshMemberList(clubId);
            }
            return true;
        }
        if (Is(callback, "onAddMember"))
        {
            long club = clubId;
            var box = MessageBoxQueue.CreateWithCallback(Common(0x361), 10, (b, x) => InviteAnswer(club, b, x));
            box.SetInput(2, "", InviteNameMax, 0, 0);
            ShowBox(box);
            return true;
        }
        if (Is(callback, "onWithdrawal"))
        {
            if (Book?.GetClub(clubId) is { } club)
            {
                var box = MessageBoxQueue.CreateWithCallback(
                    ClientFormat.Format(Common(0x363), Ms2.Formats.Options.StreamerMode.ClubName(club.Name, IsStreamerMode)), 1, (b, x) => WithdrawAnswer(club.Id, b, x));
                box.SetButtonPreset(2);
                ShowBox(box);
            }
            return false;
        }
        if (Is(callback, "onSettingBuff"))
        {
            // uiclubdialog.cpp:205-209: GetFirstBuff's effect is the default (the exe reads it without a null test; an empty
            // table opens no box here)
            if (Book?.GetClub(clubId) is not { } club || BuffTable.First is not { } first) return true;
            var (id, level) = (first.EffectId, first.EffectLevel);
            var box = MessageBoxQueue.CreateWithCallback(CommonKey("s_club_ui_msg_buff_setting"), BuffBoxType, (b, x) => BuffAnswer(club.Id, b, x));
            box.Extra = "clubbuff";
            box.SetButtonPreset(2);
            (id, level) = club.BuffId != 0 ? (club.BuffId, club.BuffLevel) : (id, level);
            box.BuffId = id; box.BuffLevel = level; box.BuffDesc = BuffName(id, level);
            ShowBox(box);
            return false;
        }
        if (Is(callback, "onNameChange"))
        {
            string text = ClientFormat.Format(CommonKey("s_party_change_name"), NameLimit() / 2, NameLimit());
            long club = clubId;
            var box = MessageBoxQueue.CreateWithCallback(text, 10, (b, x) => RenameAnswer(club, b, x));
            box.SetInput(2, "", NameLimit(), 0, 0);
            ShowBox(box);
            return false;
        }
        if (Is(callback, "OnClubMemberPopupMenu"))
        {
            if (args != null && args.Length > 2)
            {
                float x = (float)Rt.ToNumber(args[0]), y = (float)Rt.ToNumber(args[1]);
                if (Book?.GetClub(clubId)?.FindMember(RealName(Rt.ToString(args[2]))) is { } member) MemberPopupRequested?.Invoke(x, y, member);
                return true;
            }
        }
        return false;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // DELIBERATE DEPARTURE: the client's answers read m_nClubId when the box is answered, so a club picked (or a list refilled)
    // behind the open box takes the answer meant for another one. Each box here keeps the club it was opened for.

    /// <summary>The add-member box's answer (@0x140e0bcd0): a yes sends nothing; the text trimmed of commas, empty keeps the box
    /// open (false), else the invite (FUN_140b160c0).</summary>
    bool InviteAnswer(long club, int button, MessageBoxData box)
    {
        if (button != 0) return true;
        string name = (InputText(box) ?? "").Trim(',');
        if (name.Length == 0) return false;
        Book?.Invite(club, name);
        return true;
    }

    /// <summary>@0x140e0bdb0: the first button leaves the club (WithdrawFromClub).</summary>
    bool WithdrawAnswer(long club, int button, MessageBoxData box)
    {
        if (button != 0) return true;
        Book?.Withdraw(club);
        return true;
    }

    /// <summary>OnMsgBoxBuffConfirm (@0x140e0be00, uiclubdialog.cpp:298): <c>_wtoi</c> of the clicked tag (FUN_141a02d50, the
    /// movie's m_extra: the table id of the picked row) finds the table's row (FindBuffById); its effect id and level are the
    /// club's buff (FUN_140b163c0).</summary>
    bool BuffAnswer(long club, int button, MessageBoxData box)
    {
        if (button != 0) return true;
        if (BuffTable.FindById(Wtoi(box?.ClickedTag)) is { } row) Book?.SetBuff(club, row.EffectId, row.EffectLevel);
        return true;
    }

    /// <summary>_wtoi: leading blanks, a sign, then the digits up to the first other character; 0 without digits.</summary>
    static int Wtoi(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int i = 0, sign = 1;
        long v = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) { if (s[i] == '-') sign = -1; i++; }
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++)
            v = Math.Min(v * 10 + (s[i] - '0'), (long)int.MaxValue + 1);
        return (int)Math.Clamp(sign * v, int.MinValue, int.MaxValue);
    }

    /// <summary>@0x140e0bef0: the new name, trimmed of commas, empty keeps the box open; else RenameClub.</summary>
    bool RenameAnswer(long club, int button, MessageBoxData box)
    {
        if (button != 0) return true;
        string name = (InputText(box) ?? "").Trim(',');
        if (name.Length == 0) return false;
        Book?.Rename(club, name);
        return true;
    }

    /// <summary>RefreshCategoryList (@0x140e0bfd0): the established clubs as rows {clubSN, master, label, memberCount, buffIcon,
    /// nameChange} in club id order (FUN_140b14e40, clubcli.cpp:609, copies them into a CRBMap keyed by the unsigned id,
    /// clubcli.h:23); the pick is cleared and then set again to m_nCategory (0 when the list got shorter), then showData(true).
    /// DELIBERATE DEPARTURE: the client keeps the row number, which is another club's once a club before it joined or left the
    /// list; here the picked club's own row is picked again while it is listed.</summary>
    public void RefreshCategoryList()
    {
        if (NoMovie || Book == null) return;
        var clubs = Book.EstablishedClubs.OrderBy(c => (ulong)c.Id).ToList();
        if (Host.Child("m_category") is { } list)
        {
            long picked = clubId;
            Host.Set(list, "selectedIndex", -1);
            var dp = NewProvider();
            string me = MyName();
            bool sm = IsStreamerMode;
            foreach (var c in clubs)
            {
                var row = new List<(string, object)>
                {
                    ("clubSN", c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("master", c.IsLeaderName(me) ? 1 : 0),
                    ("label", Ms2.Formats.Options.StreamerMode.ClubName(c.Name, sm)),
                    ("memberCount", ClientFormat.Format(Common(0x367), c.MemberCount, ClubInfo.MaxMembers)),
                };
                if (BuffIcon(c.BuffId, c.BuffLevel) is { } icon) row.Add(("buffIcon", icon));
                row.Add(("nameChange", Now() > c.NameChangeAvailableTime ? 1 : 0));    // SetRowNameChange (@0x140e0d230)
                Host.Invoke(dp, "push", Host.Obj(row.ToArray()));
            }
            Host.Set(list, "dataProvider", dp);
            Host.Invoke(list, "invalidate");
            Host.Invoke(list, "validateNow");
            int at = clubs.FindIndex(c => c.Id == picked);
            if (at >= 0) category = at;
            else if (category >= clubs.Count) category = 0;
            Host.Set(list, "selectedIndex", category);
        }
        Host.Invoke(Host.Entity, "showData", true);
    }

    /// <summary>RefreshMemberList (@0x140e0c570): the leader first (master true), then the other members in the club's order.</summary>
    public void RefreshMemberList(long id)
    {
        if (NoMovie || Book?.GetClub(id) is not { } club) return;
        if (Host.Child("m_clubData") is not { } data || Host.Child("m_items", data) is not { } list) return;
        var dp = NewProvider();
        if (club.Leader is { } leader) Host.Invoke(dp, "push", Host.Obj(MemberRow(leader, true)));
        foreach (var m in club.Members)
        {
            if (club.IsLeaderName(m.Info.Name)) continue;
            Host.Invoke(dp, "push", Host.Obj(MemberRow(m, false)));
        }
        Host.Set(list, "dataProvider", dp);
        Host.Invoke(list, "invalidate");
        Host.Invoke(list, "validateNow");
    }

    object NewProvider() => Host.RT.Construct(Host.RT.GetClass("scaleform.clik.data.DataProvider"), Array.Empty<object>());

    /// <summary>FUN_140e0ca20 (@0x140e0ca20): name, "level job", the location (the time since the last visit when offline, else the
    /// channel and map), the profile image and the offline flag.</summary>
    (string, object)[] MemberRow(ClubMember m, bool master)
    {
        var info = m.Info;
        bool sm = IsStreamerMode;
        bool isMe = string.Equals(info.Name, MyName(), StringComparison.Ordinal);
        string location;
        if (m.Offline != 0)
        {
            long span = Math.Max(0, Now() - m.LastOnlineTime);
            long days = span / 86400, hours = span / 3600 % 24, minutes = span / 60 % 60;
            string t = days > 0 ? ClientFormat.Format(Common(0x359), days)
                : hours > 0 ? ClientFormat.Format(Common(0x35a), hours)
                : minutes > 0 ? ClientFormat.Format(Common(0x35b), minutes) : Common(0x35c);
            location = ClientFormat.Format(Common(0x35e), t);
        }
        else if (info.Channel == 0 || sm) location = MapName(info.MapId);
        else location = ClientFormat.Format(Common(0x3d8), info.Channel, MapName(info.MapId));
        return new (string, object)[]
        {
            ("master", master),
            ("name", ShownName(info.Name, isMe)),
            ("info", ClientFormat.Format(Common(0x360), (ushort)info.Level, JobName(info.Job))),
            ("location", location),
            ("profileImage", ProfileImagePath(info.CharacterId, info.Picture)),
            ("offline", (int)m.Offline),
        };
    }

    public override void OnStreamerModeChanged()
    {
        if (!NoMovie && Book != null) RefreshData();
    }

    /// <summary>The string of a key (GetStringByKey).</summary>
    public Func<string, string> CommonKey = key => key;
}
