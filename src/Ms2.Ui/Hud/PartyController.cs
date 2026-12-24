using System.Globalization;
using Maple2.PacketLib.Tools;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// The C++ side of the party window, UIPartyDialog (client/ms2/uipartydialog.cpp; UI id 0x4e45), for its movie uipartydialog.
/// The member frames (name, level, job icon, HP bar, leader mark, channel) are the movie's PartyMember clips; this fills their
/// objects from the party (<see cref="PartyBook"/>, CPartyManager) and takes the movie's calls.
/// </summary>
public sealed class PartyController : UiController
{
    public override string Movie => "uipartydialog";
    /// <summary>The CommonDepth layer of the movie: UIPartyDialog's ctor sets m_2c to 0x11 (uipartydialog.cpp:400).</summary>
    public override int LoadLayer => CommonDepth.Party;

    /// <summary>UIPartyDialog's ctor sets the flag 0 (uipartydialog.cpp:401): vfunc_56, an always-on one.</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4e45, in a party).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => ctx.InParty;
    protected override string EntityMethod => "initMembers";
    public override string TypeName => "PartyDialog";      // GetTypeName @0x141a74d50 (:410)
    /// <summary>UIPartyDialog's ctor (@0x141a74b40, uipartydialog.cpp:397) has no SetTweenEnabled: m_c4 stays 0, so CloseDialog
    /// unloads at once (FUN_141924330, uidialog.cpp:393) and a following OpenDialog loads it again.</summary>
    protected override bool TweenEnabled => false;

    /// <summary>CPartyManager's party.</summary>
    public PartyBook Party = new();
    /// <summary>DAT_143ab2828: the own character id.</summary>
    public long SelfCharacterId;
    /// <summary>WorldService GetFieldData: the current field's data, read at each use as FillMemberObject reads it
    /// (uipartydialog.cpp:1053), so a window opened in another field sees the field of the moment; null when there is none.</summary>
    public Func<FieldData> CurrentField = () => null;
    /// <summary>The field <see cref="CurrentField"/> gives; set, a fixed field.</summary>
    public FieldData Field { get => CurrentField(); set => CurrentField = () => value; }
    /// <summary>The local player is dead (PCBase::IsDead, the live MyCharacter.Dead); unset: false.</summary>
    public Func<bool> LocalPlayerDead = () => false;
    /// <summary>GetMyCharacter()->GetStage() (CMyCharacter::GetStage): the dungeon stage the server's RoomStageDungeon packet made; null without one.</summary>
    public Func<RoomStageDungeonCli> GetStage = () => null;
    /// <summary>The popup menu (FindPopupMenu(0x4e39)) is open for a party slot (not IsClosed, GetInfoString "partySlot").</summary>
    public Func<bool> SlotMenuOpen = () => false;
    /// <summary>CStringTable::FUN_141811980(3, id): the map name.</summary>
    public Func<int, string> MapName = _ => "";
    /// <summary>CStringTable::FUN_141811980(0x14, id): the dungeon name.</summary>
    public Func<int, string> DungeonName = _ => "";

    /// <summary>onPopupMenu (vfunc_28, :640): the member menu at (x, y) for a character (FUN_141a77760, :794): the own one
    /// opens the PC menu, another member PopUpMenuFromPartyMember; the host opens <see cref="PopupMenuController"/>.</summary>
    public event Action<float, float, long> MemberMenu;
    /// <summary>onCameraClick (:655): MyPC::StartObserving the member's PC. Raised only.</summary>
    public event Action<long> ObserveMember;
    /// <summary>onPartyRecall (:668): FUN_141a77eb0's checks, then the recall scroll or the merat box. Raised only.</summary>
    public event Action Recall;
    /// <summary>FUN_140710590: a packet to the game server.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>The message box queue's show (FUN_14151f150).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>ShowSystemNotice(text, 1, 1): a center notice (the host shows or logs it).</summary>
    public event Action<string> SystemNotice;
    /// <summary>CBanTextChecker::CheckClubName (commonstringtable.cpp:988): null when the name passes, else the message.</summary>
    public Func<string, string> ClubNameError = _ => null;
    /// <summary>CClubClientManager::IsClubLimitReached (clubcli.cpp:577): the clubs and club invites number 3 or more. The live
    /// session sets it from its club book (ClubBook.IsLimitReached); unset: never.</summary>
    public Func<bool> ClubLimitReached = () => false;

    /// <summary>GetServerTime: the server's unix seconds (the kick vote's time left); unset: the local clock.</summary>
    public Func<long> ServerNow = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    /// <summary>GetTickCountMs2: the client tick in milliseconds (the deadline and the refresh interval).</summary>
    public Func<long> NowMs = () => Environment.TickCount64;

    /// <summary>m_deadline (SetDeadline @0x141a75a00): the tick after which the ready marks are cleared (0 none).</summary>
    public long Deadline { get; private set; }
    public void SetDeadline(long tick) => Deadline = tick;
    long stepped;                                       // the last frame the drawn rows moved in
    long lastTick;                                      // m_timer: Unk_IntervalTimer's last firing (0 never)

    bool open;
    bool membersInitialized;
    public bool IsOpen => open;

    /// <summary>The account session state test FUN_140930b40 (unit_14092f420_accountsessionstate.cpp:785: DAT_143ab2878 == 2 or
    /// DAT_143ab287c == 8, uipartydialog.cpp:1118,1130): hides the enter-dungeon button and dungeon name while in a dungeon field.</summary>
    public Func<bool> SessionHidesDungeon = () => false;

    /// <summary>OnLoadComplete @0x141a75a80 (:560): the bottom buttons and the dungeon name, the vote page, the click handlers,
    /// RefreshAll. Its 0x53 handler is <see cref="OnPartyMessage"/> and its 0x100 one
    /// <see cref="OnDungeonMissionPacket"/>; the host registers both (the client does at the end of OnLoadComplete, so the
    /// order against the stage's own 0x100 handler is the order of registration, <see cref="Ms2.Net.PacketHandlerList"/>).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        open = true;
        membersInitialized = false;
        (Part, Frames) = (null, null);
        if (Drawn)
        {
            Frames = new PartyFrames();
            RefreshAll();
            Part = new NativeParty(Host, this, Frames);
            PartMade?.Invoke(Part);
            return;
        }
        VotePageInit();
        Click("m_createClub", OnCreateClubClick);
        Click("m_enterDungeon", OnEnterDungeonClick);
        Click("m_giveUpDungeon", OnGiveUpDungeonClick);
        RefreshAll();
    }

    /// <summary>The engine draws the frames: there is no movie (ours).</summary>
    bool Drawn => PartHost != null;

    /// <summary>The movie has a m_dragBar; the drawn frames are dragged by their rows and keep their place in the same file.</summary>
    protected override bool HasDragBar => Drawn || base.HasDragBar;

    /// <summary>What the frames show, and the frames themselves, when the engine draws them; null with the movie.</summary>
    public PartyFrames Frames { get; private set; }
    public NativeParty Part { get; private set; }
    /// <summary>The frames were made; the view adds their canvas.</summary>
    public Action<NativeParty> PartMade;

    /// <summary>A click on a button below the frames.</summary>
    public void PressButton(PartyButtons which)
    {
        switch (which)
        {
            case PartyButtons.Recall: Recall?.Invoke(); break;
            case PartyButtons.EnterDungeon: OnEnterDungeonClick(); break;
            case PartyButtons.CreateClub: OnCreateClubClick(); break;
            case PartyButtons.GiveUpDungeon: OnGiveUpDungeonClick(); break;
        }
    }

    /// <summary>A member's row or panel was pressed for its menu, at the stage's (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public void OpenMemberMenu(float x, float y, string id)
    {
        if (long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out long member)) MemberMenu?.Invoke(x, y, member);
    }

    void Click(string name, Action a)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("party window: " + name); return; }
        Func<object[], object> f = _ => { a(); return null; };
        Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);    // ASButton::AddClickHandler
    }

    public override void Close()
    {
        open = false;
        membersInitialized = false;
        Part?.Remove();
        (Part, Frames) = (null, null);
        base.Close();
    }

    /// <summary>OnEnterDungeonClick (:859): CPartyManager::SendRoomDungeon(0).</summary>
    public void OnEnterDungeonClick() => Send(new RoomDungeonEnterRequest(0));

    /// <summary>OnGiveUpDungeonClick (:888): FUN_140d74090, a yes / no box of s_party_dungeon_giveup answered by
    /// SendDungeonReward (:783): yes sends DungeonReward 5; the box closes either way.</summary>
    public void OnGiveUpDungeonClick() =>
        ShowBox(MessageBoxQueue.CreateWithCallback(Common("s_party_dungeon_giveup"), 1, (button, _) =>
        {
            if (button == 0) Send(new DungeonGiveUpRequest());
            return true;
        }));

    /// <summary>
    /// OnCreateClubClick (:865): the leader only. With the club limit reached the notice BlockFormat(0x381, 3)
    /// (s_club_err_full_club, commonstringtable.cpp:2498); else a type 10 box of s_party_create_club formatted with
    /// ClubNameLengthMax / 2 and ClubNameLengthMax, its input (SetInput(2, "", max, 0, 0)) answered by OnCreateClubMsgBox.
    /// </summary>
    public void OnCreateClubClick()
    {
        if (!Party.IsLeader(SelfCharacterId)) return;
        if (ClubLimitReached())
        {
            SystemNotice?.Invoke(ClientFormat.Format(Common("s_club_err_full_club"), 3));
            return;
        }
        int max = Model?.Tables.ClubNameLengthMax ?? 12;
        var box = MessageBoxQueue.Create(10, ClientFormat.Format(Common("s_party_create_club"), max / 2, max), null, "");
        box.SetInput(2, "", max, 0, 0);
        box.Callback = OnCreateClubAnswer;
        ShowBox(box);                                                   // FUN_140d73c60
    }

    /// <summary>OnCreateClubMsgBox (:770): not OK closes; the input (FUN_141a02d50, the clicked tag) trimmed of ","; empty
    /// keeps the box open; else FUN_140b15c10 and close.</summary>
    bool OnCreateClubAnswer(int button, MessageBoxData box)
    {
        if (button != 0) return true;
        string name = (box.ClickedTag ?? "").Trim(',');
        if (name.Length == 0) return false;
        CreateClub(name);
        return true;
    }

    /// <summary>
    /// CClubClientManager::FUN_140b15c10 (clubcli.cpp:890): the club limit (notice 0x381), the name length within
    /// ClubNameLengthMin..Max (silent), no space (FUN_141275260(0x386) s_club_err_clubname_has_blank), in a party and its
    /// leader (0x36c s_club_err_create_no_party: commonstringtable.cpp:2477, :2503), the ban-text check (its message);
    /// then Club 1 with the name.
    /// </summary>
    public bool CreateClub(string name)
    {
        name ??= "";
        if (ClubLimitReached())
        {
            SystemNotice?.Invoke(ClientFormat.Format(Common("s_club_err_full_club"), 3));
            return false;
        }
        int min = Model?.Tables.ClubNameLengthMin ?? 2, max = Model?.Tables.ClubNameLengthMax ?? 12;
        if (name.Length < min || name.Length > max) return false;
        if (name.Contains(' ')) { SystemNotice?.Invoke(Common("s_club_err_clubname_has_blank")); return false; }
        if (!Party.IsInParty || !Party.IsLeader(SelfCharacterId)) { SystemNotice?.Invoke(Common("s_club_err_create_no_party")); return false; }
        if (ClubNameError(name) is { } error) { SystemNotice?.Invoke(error); return false; }
        Send(new ClubCreateRequest(name));
        return true;
    }

    /// <summary>
    /// RefreshAll @0x141a792b0 (:1087): the buttons, then each member (flags 0x1ff). The client closes and reloads 0x4e45 across
    /// field moves (CUIService::CloseClosableDialogs uiservice.cpp:1496, reopen list :747), so OnLoadComplete (:598) invokes
    /// initMembers once on an empty m_container (PartyDialog.initMembers appends without clearing). Because our kept movie stays
    /// open across field entries (<see cref="ReopenedAtFieldEnter"/>), only the first call invokes initMembers; later calls update
    /// members in place via <see cref="UpdateMember"/>.
    /// </summary>
    public void RefreshAll()
    {
        if (Host?.Entity == null) return;
        UpdateEnterDungeonButton();
        UpdateDungeonName();
        UpdateRecallButton();
        UpdateCreateClubButton();
        UpdateGiveUpDungeonButton();
        UpdateVotePage();
        ArrangeBottomButton();
        if (Drawn)
        {
            foreach (var m in Party.Members) Frames?.Update(MemberObject(m, 0x1ff), add: true);
        }
        else if (!membersInitialized)
        {
            membersInitialized = true;
            var list = new List<object>();
            foreach (var m in Party.Members) list.Add(MemberObject(m, 0x1ff));
            Host.Invoke(Host.Entity, "initMembers", list);
        }
        else
        {
            foreach (var m in Party.Members) UpdateMember(m, 0x1ff);
        }
    }

    /// <summary>UpdateMember @0x141a74d50 (:416): updateMember(charSN, the flagged members).</summary>
    public void UpdateMember(PartyMember m, int flags)
    {
        if (Host?.Entity == null || m == null) return;
        if (Drawn) { Frames?.Update(MemberObject(m, flags)); return; }
        Host.Invoke(Host.Entity, "updateMember", Id(m.CharacterId), MemberObject(m, flags));
    }

    /// <summary>RefreshAllMembers @0x141a74ea0 (:426): each member with flags 0x180 (channel and observe), in a party only.</summary>
    public void RefreshAllMembers()
    {
        if (!Party.IsInParty) return;
        foreach (var m in Party.Members) UpdateMember(m, 0x180);
    }

    public override void OnStreamerModeChanged()
    {
        if (!Party.IsInParty || Host?.Entity == null) return;
        foreach (var m in Party.Members) UpdateMember(m, 0xa0);
        RefreshVote();
    }

    /// <summary>AddMember @0x141a752a0 (:456).</summary>
    public void AddMember(PartyMember m)
    {
        if (Host?.Entity == null) return;
        if (Drawn) { Frames?.Update(MemberObject(m, 0x1ff), add: true); return; }
        Host.Invoke(Host.Entity, "addMember", MemberObject(m, 0x1ff));
    }

    /// <summary>RemoveMemberEntry @0x141a753d0 (:470).</summary>
    public void RemoveMember(PartyMember m)
    {
        if (Host?.Entity == null || m == null) return;
        if (Drawn) { Frames?.Remove(Id(m.CharacterId)); return; }
        Host.Invoke(Host.Entity, "removeMember", Id(m.CharacterId));
    }

    /// <summary>ChangeChief @0x141a74f50 (:441): changeChief(old, new) ("" for none); with feature 0x56 the club button and
    /// the bottom row again.</summary>
    public void ChangeChief(PartyMember old, PartyMember now)
    {
        if (Host?.Entity == null) return;
        if (Drawn) Frames?.ChangeChief(old != null ? Id(old.CharacterId) : "", now != null ? Id(now.CharacterId) : "");
        else Host.Invoke(Host.Entity, "changeChief", old != null ? Id(old.CharacterId) : "", now != null ? Id(now.CharacterId) : "");
        if (Model.IsFeatureEnabled(0x56))
        {
            UpdateCreateClubButton();
            ArrangeBottomButton();
        }
    }

    static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);    // FUN_140719530 / FUN_140719630: decimal text

    /// <summary>
    /// FillMemberObject @0x141a784b0 (:975): the members <paramref name="flags"/> asks for. 8 level, 4 job, 0x20 name, 2 HP
    /// (hp, maxhp, oriMaxhp = max HP, tombType), 0x10 chief, 1 state and readyState (tombType 0 when offline), 0x80 the channel
    /// (ch "diff" when the member is elsewhere, chName), 0x100 observeMode; with any of 0x1ff the returnUser badge when
    /// MentoringDataTable's isShowIcon (FUN_1406c7610()->m_30, uipartydialog.cpp:1079-1080) is on and charSN.
    /// </summary>
    public Dictionary<string, object> MemberObject(PartyMember m, int flags)
    {
        var u = m.User;
        bool sm = IsStreamerMode;
        var o = new Dictionary<string, object>();
        if ((flags & 8) != 0) o["level"] = (int)u.Level;
        if ((flags & 4) != 0) o["job"] = u.Job;
        if ((flags & 0x20) != 0) o["name"] = ShownName(u.Name, u.CharacterId == SelfCharacterId);
        if ((flags & 2) != 0)
        {
            o["hp"] = u.Hp;
            o["maxhp"] = u.MaxHp;
            o["oriMaxhp"] = u.MaxHp;
            o["tombType"] = u.TombType;
        }
        if ((flags & 0x10) != 0) o["chief"] = m.Leader ? 1 : 0;
        if ((flags & 1) != 0)
        {
            if (m.Offline) o["tombType"] = 0;      // Unk_PdTombNone
            o["state"] = m.State;
            o["readyState"] = m.ShownReadyState;
        }
        if ((flags & 0x80) != 0)
        {
            string chName = u.Channel == 0
                ? Common("s_party_ch_dungeon")
                : Ms2.Formats.Options.StreamerMode.ChannelLabel(Format(Common("s_party_ch"), u.Channel), sm);
            string diff = "";
            if (Party.Find(SelfCharacterId) is { } mine)
            {
                var me = mine.User;
                if (me.Channel != u.Channel) diff = "diff";
                else if (me.Channel == 0 ? me.MapInstanceId != u.MapInstanceId : me.MapId != u.MapId) diff = "diff";
            }
            o["ch"] = diff;
            o["chName"] = chName;
        }
        if ((flags & 0x100) != 0) o["observeMode"] = ObserveMode(m);
        if ((flags & 0x1ff) != 0)
        {
            if (Host?.Model?.Tables?.MentoringShowIcon == true) o["returnUser"] = u.ReturnUserKind == 2;
            o["charSN"] = Id(u.CharacterId);
        }
        return o;
    }

    /// <summary>FillMemberObject's flag 0x100 (uipartydialog.cpp:1048-1075): the member's role (1 the camera icon, 2 the watched
    /// member) when the own PC is dead in a split field that checks party observe and the member is in the same channel, map
    /// and instance; else 0.</summary>
    int ObserveMode(PartyMember m)
    {
        if (Party.Find(SelfCharacterId) is not { } mine || m.CharacterId == SelfCharacterId || !LocalPlayerDead()) return 0;
        if (Field == null || !Field.GlobalSplit || !Field.CheckPartyObserve) return 0;
        var me = mine.User; var u = m.User;
        if (u.Channel != me.Channel || u.MapId != me.MapId || u.MapInstanceId != me.MapInstanceId) return 0;
        return m.ObserveRole;   // pMember->role (:1072)
    }

    /// <summary>
    /// UIGuideEventArrowDialog::GetPartyDialogPosition (@0x14195f3a0, uiguideeventarrow.cpp:837-848), UIPartyDialog::FUN_141a75680
    /// (@0x141a75680, uipartydialog.cpp:496-517) and GetCameraButtonPos (@0x141a75520, :479-493): while the local player is dead
    /// in a globalSplit field, finds the first other party member whose movie getCameraButtonPos(charSN) returns a non-zero
    /// offset and returns (root.x + x, root.y + y); the root's place includes the shift the touch controls gave the movie.
    /// </summary>
    public (double X, double Y)? GuideCameraButtonPosition()
    {
        if (IsClosed || Host?.Entity == null || Party == null) return null;
        if (!LocalPlayerDead()) return null;
        if (Field == null || !Field.GlobalSplit) return null;
        double rx = Ms2.Avm2.Rt.ToNumber(Host.Get(Host.Entity, "x"));
        double ry = Ms2.Avm2.Rt.ToNumber(Host.Get(Host.Entity, "y"));
        if (Host.Player?.HostLoader is { } loader) (rx, ry) = (rx + loader.Matrix.Tx, ry + loader.Matrix.Ty);
        var members = Party.Members;
        for (int i = 0; i < members.Count; i++)
        {
            var m = members[i];
            if (m.CharacterId == SelfCharacterId) continue;
            if (Drawn)
            {
                if (Part?.CameraPlace(Id(m.CharacterId)) is { } at) return (rx + at.X, ry + at.Y);
                continue;
            }
            var ret = Host.Invoke(Host.Entity, "getCameraButtonPos", Id(m.CharacterId));
            if (Ms2.Avm2.Rt.IsNullish(ret)) continue;
            double x = Ms2.Avm2.Rt.ToNumber(Host.Get(ret, "x"));
            double y = Ms2.Avm2.Rt.ToNumber(Host.Get(ret, "y"));
            if ((x == 0 && y == 0) || double.IsNaN(x) || double.IsNaN(y)) continue;
            return (rx + x, ry + y);
        }
        return null;
    }

    /// <summary>UIPartyDialog::IsObserveModeAvailable (@0x141a75820, uipartydialog.cpp:520-535): true when the party dialog
    /// movie is loaded, the local player is dead in a globalSplit field, and the movie's isCanObserveMode() returns true.</summary>
    public bool IsObserveModeAvailable()
    {
        if (Host?.Entity == null) return false;
        if (!LocalPlayerDead()) return false;
        if (Field == null || !Field.GlobalSplit) return false;
        if (Drawn) return Part?.CanObserve == true;
        var ret = Host.Invoke(Host.Entity, "isCanObserveMode");
        return ret is bool b && b;
    }

    /// <summary>ASPartyVotePage::OnInit @0x141a73a70 (:310) on m_partyVote: the page hidden, its yes / no buttons' clicks.</summary>
    void VotePageInit()
    {
        if (Host.Child("m_partyVote") is not { } page) { Host.RT.NoteMissing("party window: m_partyVote"); return; }
        Host.SetVisible(page, false);
        foreach (var (name, yes) in new[] { ("m_yesButton", true), ("m_noButton", false) })
            if (Host.FindNamed(name, page as Avm2.Flash.AsDisplayObject) is { } b)
            {
                Func<object[], object> f = _ => { AnswerVote(yes); return null; };
                Host.Invoke(b, "addEventListener", "buttonClick", f, false, 0, false);
            }
    }

    /// <summary>The vote page's yes / no (OnYesButtonClick / OnNoButtonClick @0x141a74a60 / @0x141a74a90): SendVote
    /// @0x141a74ac0, PartyVoteCli::SendParty of the running vote; nothing without one.</summary>
    public event Action<bool> Vote;

    /// <summary>The yes / no buttons' click (OnYesButtonClick / OnNoButtonClick); scripted runs call it for the button.</summary>
    public void AnswerVote(bool yes) { Vote?.Invoke(yes); SendVote(yes); }

    void SendVote(bool yes)
    {
        if (Party.Vote is not { } v) return;
        Send(new PartyVoteAnswer(v.Id, yes));
    }

    /// <summary>
    /// ASPartyVotePage::FUN_141a74760 (:352): without a vote, or one the page does not show (vfunc_5: only the kick vote),
    /// the page is hidden; else shown with the vote's title (vfunc_4, as HTML), the yes and no counts, the yes / no buttons
    /// until the own character voted and the voted text after.
    /// </summary>
    void UpdateVotePage()
    {
        var v = Party.Vote;
        if (Drawn)
        {
            if (v == null || !v.ShowsPage) Frames?.HideVote();
            else Frames?.ShowVote(VoteTitle(Model.Tables, v, ServerNow(), ShownName(v.Name, v.Target == SelfCharacterId)), v.Yes.Count, v.No.Count,
                v.HasVoted(SelfCharacterId));
            return;
        }
        if (Host.Child("m_partyVote") is not { } page) return;
        if (v == null || !v.ShowsPage)
        {
            Host.SetVisible(page, false);
            return;
        }
        Host.SetVisible(page, true);
        var at = page as Avm2.Flash.AsDisplayObject;
        if (Host.FindNamed("m_title", at) is { } title) Host.Set(title, "htmlText", VoteTitle(Model.Tables, v, ServerNow(), ShownName(v.Name, v.Target == SelfCharacterId)));
        if (Host.FindNamed("m_yesCount", at) is { } yes) Host.Set(yes, "text", Id(v.Yes.Count));
        if (Host.FindNamed("m_noCount", at) is { } no) Host.Set(no, "text", Id(v.No.Count));
        bool voted = v.HasVoted(SelfCharacterId);
        foreach (var (name, shown) in new[] { ("m_yesButton", !voted), ("m_noButton", !voted), ("m_votedText", voted) })
            if (Host.FindNamed(name, at) is { } o) Host.SetVisible(o, shown);
    }

    /// <summary>PartyVoteKickUserCli::vfunc_4 @0x140a89a00: s_party_vote_title_kick_user of the target's name, the reason
    /// (the votes the kick needs) and the time left (GetRemainingTimeText @0x140a89720); "" for the other votes (the base).
    /// <paramref name="shownName"/> is the target's streamer mode label, null for the name.</summary>
    public static string VoteTitle(GameTables tables, PartyVote v, long serverNow, string shownName = null)
    {
        if (v.Kind != PartyVote.KickUser) return "";
        return Format(tables.Common("s_party_vote_title_kick_user") ?? "", shownName ?? v.Name, (int)v.Reason, RemainingTimeText(tables, v.Expires, serverNow));
    }

    /// <summary>GetRemainingTimeText @0x140a89720: the end (no earlier than now) less now, as FormatMinutesSeconds
    /// @0x140b8fbc0, s_common_min_sec_2 of the span's minutes and seconds parts.</summary>
    public static string RemainingTimeText(GameTables tables, long expires, long serverNow)
    {
        long span = Math.Max(expires, serverNow) - serverNow;
        return Format(tables.Common("s_common_min_sec_2") ?? "", (int)(span / 60 % 60), (int)(span % 60));
    }

    /// <summary>FUN_141a759b0: the vote page again.</summary>
    public void RefreshVote() { if (Host?.Entity != null) UpdateVotePage(); }

    /// <summary>
    /// OnPartyPacket (:822), the window's own 0x53 handler: 0x19 the enter button and the dungeon name, 0x11 the give up
    /// button, 0x30 and 0x31 (a vote answer, the vote's end) the vote page; each then the bottom row.
    /// </summary>
    public void OnPartyMessage(PartyMessage message)
    {
        if (Host?.Entity == null) return;
        switch (message.Mode)
        {
            case 0x19: UpdateEnterDungeonButton(); UpdateDungeonName(); ArrangeBottomButton(); break;
            case 0x11: UpdateGiveUpDungeonButton(); ArrangeBottomButton(); break;
            case 0x30: case 0x31: RefreshVote(); ArrangeBottomButton(); break;
        }
    }

    /// <summary>vfunc_15 @0x141a769d0: once a second (Unk_IntervalTimer, 1000 ms) the vote page again (its time left), and
    /// past the deadline every member's ready mark cleared (CPartyManager::SetAllMembersState(0), which also clears the
    /// deadline).</summary>
    public void Process()
    {
        if (Host?.Entity == null) return;
        long now = NowMs();
        if (Part != null)
        {
            if (stepped != 0 && now > stepped) Part.Step(now - stepped);
            stepped = now;
        }
        if (lastTick != 0 && now - lastTick < 1000) return;
        lastTick = now;
        if (Party.Vote != null) UpdateVotePage();
        if (Deadline != 0 && now > Deadline)
        {
            Deadline = 0;
            Party.SetAllMembersState(0);
        }
    }

    /// <summary>UpdateEnterDungeonButton @0x141a794e0 (:1115): shown while matchmaking and not in a dungeon field.</summary>
    void UpdateEnterDungeonButton() => Show("m_enterDungeon", !SessionHidesDungeon() && Party.Matchmaking);

    /// <summary>UpdateDungeonName @0x141a79570 (:1125): setDungeonName(the dungeon's name) while the party has a dungeon and not in a dungeon field.</summary>
    void UpdateDungeonName()
    {
        bool shown = !SessionHidesDungeon() && Party.DungeonId != 0;
        if (Drawn) { Frames?.SetDungeonName(shown ? DungeonName(Party.DungeonId) ?? "" : null); return; }
        Show("m_dungeonName", shown);
        if (shown) Host.Invoke(Host.Entity, "setDungeonName", DungeonName(Party.DungeonId) ?? "");
    }

    /// <summary>UpdateRecallButton @0x141a796b0 (:1142): shown when the field allows recalling other users.</summary>
    void UpdateRecallButton() => Show("m_recall", Field != null && !Field.RecallOtherUserProhibit);

    /// <summary>UpdateCreateClubButton @0x141a79770 (:1152): with feature 0x56, shown to the leader.</summary>
    void UpdateCreateClubButton() => Show("m_createClub", Model.IsFeatureEnabled(0x56) && Party.IsLeader(SelfCharacterId));

    /// <summary>
    /// FUN_141a77a40 (uipartydialog.cpp:845), the party window's handler of the DungeonMission packet (0x100, registered at :600,
    /// dropped at :617): reads the mode byte only; modes 3 (stage) and 4 (flag) run UpdateGiveUpDungeonButton and
    /// ArrangeBottomButton. It reads the stage as it stands when it runs: a stage whose own handler is registered earlier has
    /// applied the packet already; one registered later has not.
    /// </summary>
    public void OnDungeonMissionPacket(ByteReader r)
    {
        if (!open || Host == null) return;
        byte mode = r.ReadByte();
        if (mode != 3 && mode != 4) return;
        UpdateGiveUpDungeonButton();
        ArrangeBottomButton();
    }

    /// <summary>UpdateGiveUpDungeonButton @0x141a79840 (:1168): shown to the leader while the character's stage has its flag set
    /// (RoomStageDungeonCli::IsStageFlagSet: stage 0 and the flag), else hidden.</summary>
    void UpdateGiveUpDungeonButton() => Show("m_giveUpDungeon", GetStage() is { IsStageFlagSet: true } && Party.IsLeader(SelfCharacterId));

    /// <summary>Scripted live runs: the give-up dungeon button is visible in the movie.</summary>
    public bool GiveUpDungeonShown => Drawn ? Frames != null && (Frames.Buttons & PartyButtons.GiveUpDungeon) != 0 : Host?.Child("m_giveUpDungeon") is { } c && Avm2.Rt.ToBoolean(Host.Get(c, "visible"));

    /// <summary>ArrangeBottomButton @0x141a75a20 (:552).</summary>
    public void ArrangeBottomButton() { if (Host?.Entity != null && !Drawn) Host.Invoke(Host.Entity, "arrangeBottomButton"); }

    /// <summary>ASDisplayObject vfunc_3 / vfunc_4: SetVisible.</summary>
    void Show(string name, bool visible)
    {
        if (Drawn)
        {
            Frames?.Show(name switch
            {
                "m_recall" => PartyButtons.Recall, "m_enterDungeon" => PartyButtons.EnterDungeon, "m_createClub" => PartyButtons.CreateClub,
                "m_giveUpDungeon" => PartyButtons.GiveUpDungeon, _ => PartyButtons.None,
            }, visible);
            return;
        }
        if (Host.Child(name) is { } c) Host.SetVisible(c, visible);
    }

    /// <summary>vfunc_28 @0x141a76a80 (:635).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (Is(name, "onPopupMenu"))
        {
            if (args.Length >= 3 && long.TryParse(Avm2.Rt.ToString(args[2]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
                MemberMenu?.Invoke((float)Avm2.Rt.ToNumber(args[0]), (float)Avm2.Rt.ToNumber(args[1]), id);
            return true;
        }
        if (Is(name, "onCameraClick"))
        {
            if (args.Length >= 1 && long.TryParse(Avm2.Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
                ObserveMember?.Invoke(id);
            return true;
        }
        if (Is(name, "onPartyRecall")) { Recall?.Invoke(); return false; }   // the client's branch falls out with 0
        return false;
    }

    /// <summary>
    /// vfunc_45 @0x141a76ff0 (:692) "getTooltip"(charSN): none while the popup menu is open for a party slot; offline
    /// s_word_offline, else s_tooltip_party of s_word_online and the place (s_tooltip_party_ch of the channel and a space,
    /// none in a dungeon, then the map name); align 4, offset (-30, -1).
    /// </summary>
    public override IDictionary<string, object> GetUserData(string name, object[] args)
    {
        if (name != "getTooltip") return base.GetUserData(name, args);
        if (SlotMenuOpen()) return null;
        if (args.Length < 1 || !long.TryParse(Avm2.Rt.ToString(args[0]), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) || id <= 0)
            return null;
        if (Party.Find(id) is not { } m) return null;
        string text;
        if (m.Offline) text = Common("s_word_offline");
        else
        {
            string place = m.User.Channel == 0 ? "" : Format(Common("s_tooltip_party_ch"), m.User.Channel) + " ";
            place += MapName(m.User.MapId) ?? "";
            text = Format(Common("s_tooltip_party"), Common("s_word_online"), place);
        }
        var tip = new AsTooltip();
        if (!tip.ApplyTextTooltip(text)) return null;
        tip.SetTooltipAlign(4);
        tip["offsetX"] = -30;
        tip["offsetY"] = -1;
        return tip;
    }

    string Common(string key) => Model.Tables.Common(key) ?? "";

    /// <summary>StringFormat: "{n}" and "{n:spec}" (e.g. "{0:02d}") replaced by the n-th argument.</summary>
    static string Format(string f, params object[] args) => ClientFormat.Format(f, args);

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
