using Godot;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The party window: UIPartyDialog (0x4e45, movie uipartydialog) over CPartyManager's party. Live, the party is the session's
/// (the 0x53 packets); offline, --party-fixture loads <see cref="PartyFixture"/>. CPartyManager opens the window when its party
/// has more than one member (OnPartyInfo) or a member joins while it is closed, and closes it on a disband or the own leave
/// or kick; the dialog's calls (AddMember, UpdateMember, RemoveMemberEntry, ChangeChief) go to it while it is loaded.
/// </summary>
public partial class HudScene
{
    bool partyFixture;                  // --party-fixture: the offline fixture party
    PartyBook partyBook;
    PartyController party;              // its C++ side while the movie is loaded
    MovieDialog partyMovie;             // the movie, from open until OnEndClose
    Action unwatchParty;
    PopupMenuController popupMenu;      // UIPopUpMenu (0x4e39), loaded on the first slot menu and kept, as the client keeps it
    MovieDialog popupMovie;
    CanvasLayer popupLayer;

    Ms2.Formats.Text.BanTextChecker partyNameChecker;

    bool PartyWindowOpen => party != null && !party.IsClosed;

    // ---- scripted live runs (MS2_LIVE_PARTY) ---------------------------------------------------------------------------

    /// <summary>Scripted runs: the party window is up.</summary>
    public bool PartyWindowShown => PartyWindowOpen;

    /// <summary>Scripted runs: the party window's give-up dungeon button is visible.</summary>
    public bool PartyGiveUpShown => PartyWindowOpen && party.GiveUpDungeonShown;

    /// <summary>Scripted runs: a click on a chat party link, as the messenger's hyperLinkLeft runs it (for example "inviteParty,Name").</summary>
    public void PartyLinkClick(string text) => ChatLog.PartyLinks?.Handle(text);

    /// <summary>Scripted runs: the leader and every member of the party book with the offline and dead marks.</summary>
    public string PartyText()
    {
        if (partyBook == null || !partyBook.IsInParty) return "not in a party";
        return $"party {partyBook.PartyId} leader {partyBook.LeaderId}: " + string.Join(", ",
            partyBook.Members.Select(m => $"{m.User.Name}({m.User.CharacterId}) hp {m.User.Hp}/{m.User.MaxHp}{(m.Offline ? " offline" : "")}{(m.User.IsSleeping ? " sleeping" : "")}{(m.User.TombType != 0 ? $" tomb{m.User.TombType}" : "")}"));
    }

    /// <summary>Scripted runs: the vote page's yes / no button.</summary>
    public bool PartyVoteAnswer(bool yes)
    {
        if (!PartyWindowOpen) return false;
        party.AnswerVote(yes);
        return true;
    }

    /// <summary>Scripted runs: the party slot menu of a member, opened as a right click on its slot opens it.</summary>
    public bool PartySlotMenuOpen(long characterId)
    {
        if (!PartyWindowOpen || partyBook?.Find(characterId) == null) return false;
        OpenPartySlotMenu(0, 0, characterId);
        return popupMenu != null && !popupMenu.IsClosed;
    }

    /// <summary>Scripted runs: an item of the open menu picked, as the movie's MenuItemClick does.</summary>
    public bool PartySlotMenuPick(int itemId)
    {
        if (popupMenu == null || popupMenu.IsClosed) return false;
        popupMenu.ItemClick(itemId);
        return true;
    }

    /// <summary>FUN_140710590 for the party window and the popup menu: the session's send; offline the packet is logged.</summary>
    void PartySend(Ms2.Net.Wire.IOutPacket packet)
    {
        if (Ms2Godot.Net.LiveSession.Instance is { } live) live.SendParty(packet);
        else GD.Print($"party: offline, not sent: {packet}");
    }

    /// <summary>PlaySystemSound of the party sends (partymanager.cpp:770, :787).</summary>
    static void PartySound(string key) => FieldAudio.Instance?.PlayUi(key);

    /// <summary>Takes the session's party (or the fixture) and follows its window calls; opens the window for a party already
    /// formed, as OnPartyInfo did before this scene was built.</summary>
    bool clubsWatched;
    Action unwatchClubs;

    /// <summary>CClubClientManager's UI calls (clubcli.cpp): the system notices, the chat lines (FUN_1412751b0) and the two answer
    /// boxes (a 20 s yes / no box that sends Club mode 3 or 8). UIClubDialog's RefreshData is the book's Refresh event. Subscribed once per scene.</summary>
    void WatchClubs(Ms2Godot.Net.LiveSession live)
    {
        if (clubsWatched) return;
        clubsWatched = true;
        var book = live.Clubs;
        book.Common = id => hudModel.Tables.Common(id) ?? "";
        book.ShownName = name => hudModel.ShownName(name);
        book.ShownGroup = name => hudModel.ShownGroup(name);
        book.LocalName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "";
        book.BuffKnown = (id, level) => hudModel.Tables.ClubBuffs.FindByEffect(id, level) != null;   // clubcli.cpp:511 FindBuffByEffect
        book.InviteNameCheck = name => ClubBook.CheckInviteName(name, book.LocalName(), CommunityChecker());   // CheckName @0x141276c80
        void Notice(string text) => SystemNoticeText(text);
        void Chat(string text, int channel) => ChatLog.AddSystemLine(text, channel);       // the channel is the log kind: 0xf is the notice "club" switch, 0x14 SystemNotice
        void Box(string text, Action<int> answer) => MessageBoxQueue.Show(ClubAnswerBox.Create(text, answer));
        Action refresh = () => { if (ClubOpen) club.RefreshData(); };
        book.Refresh += refresh;
        book.Notice += Notice;
        book.ChatLine += Chat;
        book.Box += Box;
        unwatchClubs = () => { book.Refresh -= refresh; book.Notice -= Notice; book.ChatLine -= Chat; book.Box -= Box; clubsWatched = false; };
    }

    void WatchParty()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live != null) partyBook = live.Party;
        else if (partyFixture) partyBook = PartyFixture.Book(SlotFieldData()?.Id ?? 0, hudModel.Player);
        if (partyBook == null) return;
        if (live != null) live.PartyWindowOpen = () => PartyWindowOpen;
        if (live != null) WatchClubs(live);
        Action opened = () => { OpenParty(); PartyDpsOnEntry(); UpdateDiscordPresence(); };
        Action closed = () => { if (PartyWindowOpen) party.Close(); UpdateDiscordPresence(); };
        Action<PartyMember> added = m => { if (PartyWindowOpen) party.AddMember(m); UpdateDiscordPresence(); };
        Action<PartyMember> removed = m => { if (PartyWindowOpen) party.RemoveMember(m); UpdateDiscordPresence(); };
        Action<PartyMember, int> updated = (m, f) => { if (PartyWindowOpen) party.UpdateMember(m, f); };
        Action refreshed = () => { if (PartyWindowOpen) party.RefreshAllMembers(); UpdateDiscordPresence(); };
        Action<PartyMember, PartyMember> chief = (o, n) => { if (PartyWindowOpen) party.ChangeChief(o, n); };
        Action ownLead = () => instrumentManager?.CheckPlayState();    // OnPartyLeaderChange (partymanager.cpp:1092); no manager yet = nothing was played
        // CPartyManager's chat lines, notices, boxes and sounds (partymanager.cpp): the handlers' lines after the book's state
        var tables = (menuModel ??= NewModel()).Tables;
        if (live != null) live.DungeonRecords.Rooms = tables.DungeonRooms;     // DungeonRoomTable::GetInstance, which the record manager resolves its rooms from
        var notices = new PartyNotices
        {
            Tables = tables,
            SelfCharacterId = live?.CharacterId ?? PartyFixture.SelfCharacterId,
            Buddies = CommunityBook(),
            ShownName = name => hudModel.ShownName(name),
            IsBlindBlocked = name => GameOptions.Blind.IsBlocked(0, name),  // partymanager.cpp:1362
            StringIdText = t => Notices?.Text(t) ?? t.Text ?? "",
            ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),
            Notice = SystemNoticeText,
            PlaySound = key => { if (!string.IsNullOrEmpty(key)) FieldAudio.Instance?.PlayUi(key); },
            InviteLine = name => { ChatLog.AddInvitePartyLine(name); return true; },    // FindMessengerBrowser(0x4e61) is always up here
            DungeonName = id => tables.FieldEnteranceName(id),
            OpenMeratMarket = () => OpenMeratMarket(),                                          // CUIService::FUN_141add880 (uiservice.cpp:1437)
            SearchMeratMarket = search => OpenMeratMarketSearch(search),                        // UIMeratMarketDialog::SearchByText (uimeratmarketdialog.cpp:6551)
            DungeonReadyCheckShown = dungeon => TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.ReadyCheck, dungeon),
        };
        if (live != null) live.DungeonRoomName = id => tables.FieldEnteranceName(id);          // CStringTable::FUN_141811980(0x14, id): reward notice kind 4
        Action<Ms2.Net.Packets.DungeonMatchError> matchError = notices.OnDungeonMatchError;
        if (live != null) live.DungeonMatchErrorReceived += matchError;    // OnDungeonMatchError (uidungeonhelper.cpp:333)
        var helpLines = new DungeonHelpLines
        {
            Browser = ChatLog,
            RoomOf = tables.DungeonRooms.GetRoom,
            IsBlocked = id => CommunityBook()?.IsBlocked(id) == true,
            SetPartyDeadline = id => partyBook?.SetPartyDeadline(id, live?.ServerTick ?? 0),
        };
        if (live != null) live.DungeonHelpReceived += helpLines.Apply;     // UIMessengerBrowser's 0x109 handler (uimessenger.cpp:3003)
        if (live != null)
        {
            // DungeonRecordManagerCli::OnError code 4: the record of the room the table names (GetRecord makes a zeroed one).
            notices.RoomExpire = id => tables.DungeonRooms.GetRoom(id) is { } r ? live.DungeonRecords.GetRecord(r.Id).UnionCooldown : null;
            live.RoomDungeonErrorReceived += notices.OnRoomDungeonError;
        }
        if (live != null) HookFishing(live);                                                  // CFishingManager's notices, result and float game (fishingmanager.cpp)
        if (live != null) live.DarkStreamReceived += OnDarkStream;                            // CSceneStateGame::OnDarkStream (@0x141734ca0)
        if (live != null) live.ShadowExpeditionReceived += OnShadowExpedition;                // FieldGameScoreBoardCli::FUN_140f9c300 (uishadowexpeditionbossbar.cpp)
        if (live != null) live.DungeonWaitingReceived += OnDungeonWaiting;                  // UIDungeonLobby::OnRoomPacket (uidungeonlobby.cpp:68)
        if (live != null) live.DungeonRewardReceived += OnDungeonReward;                    // UIDungeonRewardDialog::OnPacket (uidungeonrewarddialog.cpp:386)
        if (live != null) live.DungeonRewardOpenRequested += OnDungeonRewardOpenRequested;    // DungeonRecordManagerCli::OnOpenDialog (dungeonrecordcli.cpp:306)
        if (live != null) live.DungeonClosingPhotoReceived += OnDungeonClosingPhoto;          // UIDungeonClosingPhotoDialog::OnClosingPhotoPacket (uidungeonclosingphotodialog.cpp:377)
        Ms2.Ui.Hud.SceneChange.SceneLeft += CloseHomeMenuOnLeave;
        Ms2.Ui.Hud.SceneChange.SceneLeft += OnSceneLeft;                                    // UISceneGame::vfunc_49 -> CloseClosableDialogs (uiservice.cpp:1496)
        Ms2.Ui.Hud.SceneChange.SceneLeft += ClearArcadeScoresOnSceneLeft;                    // UISceneGame::vfunc_49 -> UIArcadeMainDialog::ClearScores (uiscenegame.cpp:226)
        Ms2.Ui.Hud.SceneChange.SceneLeft += UnloadFieldHudOverlays;                         // UISceneGame::vfunc_49 -> FUN_141adad20(0x620001d) (uiscenegame.cpp:218-219)
        // UIMessenger::HandlePartyLink (:2302): the chat lines' party links
        ChatLog.PartyLinks = new PartyLinks
        {
            ShownName = name => hudModel.ShownName(name),
            SelfName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : null,
            IsInParty = () => partyBook.IsInParty,
            EnterState = id => live?.DungeonEnterStateOf(id) ?? 0,
            RoomOf = id => live?.DungeonRoomOf?.Invoke(id),
            AchieveName = id => live != null ? AchieveTextsFor(live.Achieves).Name(id) : "",
            EffectName = id => tables.AdditionalDescription(id, 1, "name") ?? "",
            RecordOf = id => live?.DungeonRecordOf((uint)id),
            SelfLevel = () => hudModel.Player.Level,
            DungeonName = id => tables.FieldEnteranceName(id),
            Key = k => tables.Common(k) ?? "",
            Common = id => tables.Common(id) ?? "",
            Notice = SystemNoticeText,                           // ShowSystemNotice(text, 1, 1)
            Send = PartySend,
            PlaySound = PartySound,
            OpenRoom = OpenDungeonRoomOf,                        // UIDungeonRoomDialog::OpenRoom (FUN_141a16c50)
        };
        Action<PartyMessage> applied = msg =>
        {
            popupMenu?.OnPartyMessage(msg);                     // UIPopUpMenu's 0x53 handler
            gameMenu?.OnPartyPacket(msg.Mode);                  // UIGameMenuDialog's 0x53 handler (FUN_1419381f0)
            if (PartyWindowOpen) party.OnPartyMessage(msg);     // UIPartyDialog::OnPartyPacket
            notices.OnApplied(partyBook, msg);                  // the manager handler's own lines, after the state
        };
        var book = partyBook;
        // PartyVoteCli vfunc_2 / vfunc_3: the votes' chat lines, sound, notice and the ready check's answer box
        var votes = new PartyVoteUi
        {
            Tables = (menuModel ??= NewModel()).Tables,
            SelfCharacterId = live?.CharacterId ?? PartyFixture.SelfCharacterId,
            Dialog = () => PartyWindowOpen ? party : null,
            ShownName = name => hudModel.ShownName(name),
            ChatLine = (text, kind) => ChatLog.AddSystemLine(text, kind),
            Notice = SystemNoticeText,                          // ShowSystemNotice(text, 1, 1)
            PlaySound = key => FieldAudio.Instance?.PlayUi(key),
            Send = PartySend,
            ReadyCheckShown = () => TabOutAlertHost.Notify(Ms2.Formats.Options.TabOutAlertEvent.ReadyCheck),
        };
        Action<PartyNote> noted = notices.OnNoted;
        Action<PartyVote> voteStarted = v => votes.OnStarted(book, v);
        Action<PartyVote> voteEnded = v => votes.OnEnded(book, v);
        book.Opened += opened; book.Closed += closed; book.MemberAdded += added; book.MemberRemoved += removed;
        book.MemberUpdated += updated; book.MembersRefreshed += refreshed; book.ChiefChanged += chief; book.OwnLeadChanged += ownLead; book.Applied += applied;
        book.VoteStarted += voteStarted; book.VoteEnded += voteEnded; book.Noted += noted; book.ChaosMeterAsked += ChaosDpsOnPartyOpen;
        unwatchParty = () =>
        {
            Ms2.Ui.Hud.SceneChange.SceneLeft -= ClearArcadeScoresOnSceneLeft;
            Ms2.Ui.Hud.SceneChange.SceneLeft -= UnloadFieldHudOverlays;
            Ms2.Ui.Hud.SceneChange.SceneLeft -= OnSceneLeft;
            Ms2.Ui.Hud.SceneChange.SceneLeft -= CloseHomeMenuOnLeave;
            book.Opened -= opened; book.Closed -= closed; book.MemberAdded -= added; book.MemberRemoved -= removed;
            book.MemberUpdated -= updated; book.MembersRefreshed -= refreshed; book.ChiefChanged -= chief; book.OwnLeadChanged -= ownLead; book.Applied -= applied;
            book.VoteStarted -= voteStarted; book.VoteEnded -= voteEnded; book.Noted -= noted; book.ChaosMeterAsked -= ChaosDpsOnPartyOpen;
            if (live != null) { live.PartyWindowOpen = () => false; live.DungeonMatchErrorReceived -= matchError; live.DungeonHelpReceived -= helpLines.Apply; live.RoomDungeonErrorReceived -= notices.OnRoomDungeonError; live.DungeonWaitingReceived -= OnDungeonWaiting; live.ShadowExpeditionReceived -= OnShadowExpedition; live.DarkStreamReceived -= OnDarkStream; UnhookFishing(live); live.DungeonRewardReceived -= OnDungeonReward; live.DungeonRewardOpenRequested -= OnDungeonRewardOpenRequested; live.DungeonClosingPhotoReceived -= OnDungeonClosingPhoto; }
            ChatLog.PartyLinks = null;
            if (partyMissionHandler != null) { live?.DungeonMissionHandlers.Unregister(partyMissionHandler); partyMissionHandler = null; }   // the window's handler leaves with the HUD
        };
        if (book.IsInParty) OpenParty();
    }

    FieldData SlotFieldData()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        try { return live?.FieldId is { } id ? FieldData.FindById(assets.Packs, id) : FieldData.FindByXBlock(assets.Packs, xblock); }
        catch (Exception e) { GD.PushWarning("party field data: " + e.Message); return null; }
    }

    /// <summary>The open party window's 0x100 handler (OnLoadComplete's RegisterHandler, uipartydialog.cpp:600), while it is registered.</summary>
    Action<Maple2.PacketLib.Tools.ByteReader> partyMissionHandler;

    /// <summary>
    /// The field entry for a party window kept open: the client's CloseClosableDialogs closes it at the field leave and the open list
    /// reopens it (uiservice.cpp:1496, :747), so its OnLoadComplete runs RefreshAll and registers its 0x100 handler again, after any
    /// handler registered meanwhile (uipartydialog.cpp:598-600). Ours keeps the window (ReopenedAtFieldEnter), so it does those two here.
    /// </summary>
    void PartyOnFieldEntry()
    {
        if (!PartyWindowOpen) return;
        if (partyMissionHandler != null && Ms2Godot.Net.LiveSession.Instance is { } live)
        {
            live.DungeonMissionHandlers.Unregister(partyMissionHandler);
            live.DungeonMissionHandlers.Register(partyMissionHandler);
        }
        party.RefreshAll();
    }

    /// <summary>OpenDialog(0x4e45) = FUN_141924680: opens only a closed dialog; the movie loads and OnLoadComplete fills it.</summary>
    void OpenParty()
    {
        if (GuideRefusesOpen("PartyDialog")) return;
        if (PartyWindowOpen || partyBook == null) return;
        if (!UiCode.Load(Settings.DataDir)) GD.PushWarning("UI code is not built for this data: the party window runs interpreted");
        menuModel ??= NewModel();
        var live = Ms2Godot.Net.LiveSession.Instance;
        var c = new PartyController
        {
            Party = partyBook,
            SelfCharacterId = live?.CharacterId ?? PartyFixture.SelfCharacterId,
            CurrentField = () => Ms2Godot.Field.Active?.Data,   // the field of the moment, not the one the window opened in
            MapName = id => menuModel.Tables.MapName(id),
            LocalPlayerDead = () => live?.Me.Dead ?? false,   // PCBase::IsDead; offline: never dead
            GetStage = () => live?.Stage,
            SessionHidesDungeon = () => live?.InDungeonField ?? false,   // FUN_140930b40 (uipartydialog.cpp:1118,1130)
        };
        if (live?.GameSession is { } gs) c.ServerNow = () => gs.ServerTime;     // GetServerTime
        c.SlotMenuOpen = () => popupMenu != null && !popupMenu.IsClosed && popupMenu.InfoString == PopupMenuController.PartySlotInfo;
        c.MemberMenu += (x, y, id) => OpenPartySlotMenu(x, y, id);
        c.ObserveMember += ObserveMember;
        c.Recall += () => live?.RecallFromPartyWindow();
        c.Send = PartySend;
        c.ClubLimitReached = () => live?.Clubs.IsLimitReached ?? false;      // CClubClientManager::IsClubLimitReached (clubcli.cpp:577)
        c.SystemNotice += SystemNoticeText;                                      // ShowSystemNotice(text, 1, 1)
        c.DungeonName = id => menuModel.Tables.FieldEnteranceName(id);          // CStringTable::FUN_141811980(0x14, id)
        c.ClubNameError = name =>
        {
            partyNameChecker ??= Ms2.Formats.Text.BanTextChecker.FromPacks(assets.Packs, assets.Language);
            return partyNameChecker.CheckClubName(name, out var message) == 0 ? null : message;
        };
        partyMovie = NewPartyWindow(c);
        // OnLoadComplete's RegisterHandler(0x100) (uipartydialog.cpp:600), dropped by vfunc_26 at the unload (:617).
        Action<Maple2.PacketLib.Tools.ByteReader> missionHandler = c.OnDungeonMissionPacket;
        live?.DungeonMissionHandlers.Register(missionHandler);
        partyMissionHandler = missionHandler;
        c.Unloaded += () =>
        {
            if (partySwitching) return;
            live?.DungeonMissionHandlers.Unregister(missionHandler);
            if (partyMissionHandler == missionHandler) partyMissionHandler = null;
            if (party != c) return;
            partyMovie.Host.Unload();
            partyMovie.QueueFree();
            (partyMovie, party) = (null, null);
        };
        party = c;
        uiRoot.AddChild(partyMovie);     // its layer (Party, 17) is under the windows' (Dialog, 25)
    }

    Vector2 partyMenuPoint;             // the shot's window point on the slot

    /// <summary>The shot's slot menu (--uigen-party-menu ID), one step a frame through the window's own input: the pointer onto
    /// the member's slot, the right button down, then up. The player's right button dispatch (Main's stage listeners) turns the
    /// click into rightClick, and PartyDialog.OnRightClickParty sends onPopupMenu(x, y, charSN) to the controller.</summary>
    void ShotPartyMenu(long characterId, int step)
    {
        if (step == 0)
        {
            partyMenuPoint = default;
            if (!PartyWindowOpen || PartySlotPoint(characterId) is not { } at)
            {
                GD.PushWarning("party menu shot: no slot " + characterId);
                partyMenuShot = 0;
                return;
            }
            partyMenuPoint = at;
            SendMouse(at, null);
        }
        else if (step == 2) SendMouse(partyMenuPoint, true, MouseButton.Right);
        else if (step == 4) SendMouse(partyMenuPoint, false, MouseButton.Right);
    }

    /// <summary>A window point on the member's row, null without one.</summary>
    Vector2? PartySlotPoint(long characterId)
    {
        string id = characterId.ToString();
        if (party.Part is { } part)
        {
            if (part.RowOf(id) is not { } row) return null;
            var box = part.PlaceOf(row);
            var (x, y) = part.Root.LocalToGlobal(box.X + box.W / 2, box.Y + box.H / 2);
            return partyMovie.View.GetGlobalTransformWithCanvas() * new Vector2((float)x, (float)y);
        }
        return party.Host.Invoke(party.Host.Entity, "getMemberAni", id) is Ms2.Avm2.Flash.AsDisplayObject slot ? WindowPoint(partyMovie, slot) : null;
    }

    /// <summary>FIXTURE: the offline party's field users are its online members on the own map and channel.</summary>
    bool FixtureUserInField(long id)
    {
        var self = partyBook?.Find(PartyFixture.SelfCharacterId)?.User;
        return self != null && partyBook.Find(id) is { Offline: false } m && m.User.MapId == self.MapId && m.User.Channel == self.Channel;
    }

    /// <summary>FIXTURE: the field user block of an online party member in the field (FixtureUserInField), from its party record.</summary>
    Ms2.Net.Packets.UserBlock FixtureFieldUser(long id)
    {
        if (!FixtureUserInField(id)) return null;
        var u = partyBook.Find(id).User;
        return new Ms2.Net.Packets.UserBlock
        {
            CharacterId = u.CharacterId, Name = u.Name, Level = (short)u.Level, Picture = u.Picture, JobCode = u.JobGroup, Job = u.Job,
            AchievementCombat = u.Trophy.Item1, AchievementAdventure = u.Trophy.Item2, AchievementLifestyle = u.Trophy.Item3,
        };
    }

    /// <summary>A party slot's right click (UIPartyDialog::FUN_141a77760): the popup menu, its movie loaded on first use.</summary>
    void OpenPartySlotMenu(float x, float y, long characterId)
    {
        EnsurePopupMenu();
        popupMenu.OpenForPartySlot(x, y, characterId, hudModel.Player);
    }

    /// <summary>The popup menu movie's model, made over the HUD's local player (<see cref="NewModel"/>).</summary>
    UiModel popupMenuModel;

    /// <summary>The popup menu (UIPopUpMenu, 0x4e39), its movie loaded on first use and kept, with the books it reads set
    /// for this open (the field, the trade and buddy managers, the own guild).</summary>
    PopupMenuController EnsurePopupMenu()
    {
        if (popupMenu == null)
        {
            var live = Ms2Godot.Net.LiveSession.Instance;
            var c = new PopupMenuController
            {
                Party = partyBook ?? new(),                 // offline there is none
                SelfCharacterId = live?.CharacterId ?? PartyFixture.SelfCharacterId,
                // FUN_141028be0(id, picture, 1): a picture not downloaded yet, or none, gives the default image
                ProfileImagePath = (id, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(id, picture, true),
                // FUN_141bd1530: the field's users. FIXTURE (offline): an online fixture member on the own map and channel
                PlayerInField = live != null ? live.UserInField : FixtureUserInField,
                FieldUser = live != null ? live.ProxyUser : FixtureFieldUser,
                FieldUserByName = live != null ? live.ProxyUserByName : _ => null,
                // PCBase::IsDead; read per open, the menu outlives a session. Offline (null): the fixture's health stands in
                LocalPlayerDead = () => Ms2Godot.Net.LiveSession.Instance?.Me.Dead,
                // FUN_1418fd280: the house owner of the last LoadUgcMap is the own account; read per open
                InOwnHome = () => Ms2Godot.Net.LiveSession.Instance?.OwnsHome ?? false,
                OwnTrophy = () => (int)(Ms2Godot.Net.LiveSession.Instance?.AchieveSum ?? 0),   // CAchieveManager::GetTally, summed
                IsGms2 = Gms2Community,
                GroupMessenger = () => groupBrowser,                              // Unk_PmMdState::m_50 (0x1f6)
            };
            c.Send = PartySend;
            // ours: the compact party panel has no room for its two buttons, a member's menu holds them under the same rules
            c.PartyButtonsInMenu = () => party?.Part?.Compact != null ? party.Frames.Buttons & NativeParty.InMenu : PartyButtons.None;
            c.PartyButtonChosen += which => party?.PressButton(which);
            // FUN_141a83ed0: the buddy and block items' UIMsg to UICommunityQueryDialog (0x4e4e)'s OnMessage
            c.Whispered = () => { ClosePhoneCommunity(); ClosePhoneGuild(); };
            c.BuddyQuery = (query, kind, name, buddyId, charId) => CommunityQuery().OnQuery(query, kind, name, buddyId, charId);
            c.Messenger = ChatLog;                                  // Unk_MdState m_48: the chat windows' browser
            c.VisitState = BuildHomeVisitState;                     // FUN_1418fd330's state (Visit House)
            c.VisitNotice = msg => SystemText?.ShowMessage(msg, SystemTextController.Warning, 0);
            // UICommunityDialog (0x4e4d) shown: its tab and its OnMessage (EditBuddyMemo, EditHomeBlockMemo)
            c.CommunityTab = () => CommunityOpen ? community.Tab : -1;
            c.CommunityMessage = (command, id) => { if (CommunityOpen) community.PopupCommand(command, id); };
            c.PlaySound = key => FieldAudio.Instance?.PlayUi(key);
            c.OpenMyInfo += () => { if (myInfo == null || myInfo.IsClosed) OpenMyInfo(); };     // OpenDialog(0x2711)
            c.OpenCoupleAction += OpenCoupleActionDialog;           // 0x1fc: UICoupleActionDialog (0x4f4e)
            c.WeddingEnabled = () => Ms2Godot.Net.LiveSession.Instance?.Wedding.IsEnabled() ?? true;
            c.ProposeTarget += WeddingSendPropose;                  // 0x321: UIPopUpMenu::OnProposeMsgBox -> WeddingManager::SendPropose
            c.OpenOwnPet += OpenPetSystem;                          // 0x1f9 on the own pet: OpenDialog(0x4f38)
            // 0x1fa: MyPC::SendRequestPet of the summoned pet uid, which returns when the bag no longer holds the item
            c.UnsummonOwnPet += () =>
            {
                if (Ms2Godot.Net.LiveSession.Instance is { } l && l.SummonedPetUid is var uid and not 0 && l.Items.Get(uid) != null) l.UnsummonPet(uid);
            };
            c.CharacterInfo = pcInfoRequests;                       // UIPCInfoDialog (0x4ec8)'s request state
            c.CharacterInfoOpen = () => PcInfoOpen;                 // FUN_141924630: vfunc_55 == 0
            c.CloseCharacterInfo += () => { if (PcInfoOpen) pcInfo.Close(); };   // RequestCloseDialog(0x4ec8)
            c.ItemClicked += (id, t) =>
            {
                // UIPopUpMenu::ReportUser (@0x141a85760, uipartydialog.cpp:3285-3368): cases 0 char, 1 chat, 2 poster, 7 pet
                if (id == PopupMenuController.Report && popupMenu?.BuildReport() is { } rep) OpenReport(rep);
                else GD.Print($"popup menu: item {id} ({popupMenuModel.Tables.PopupMenuName(id)}) for {t?.Name}: its handler is not ported");
            };
            if (popupLayer == null) AddChild(popupLayer = new CanvasLayer { Layer = UiCanvasOrder.Dialogs });
            // over the HUD's local player: SendRequestHome (Invite to My Home, FUN_1418fd580) sends only with GetLocalPlayer set
            popupMenuModel = NewModel(hudModel);
            var m = NewPopupMenuView(c);
            popupMenu = c; popupMovie = m;
            if (live != null) WatchFieldPopup(live);
            WatchPhoneMenuBoxes(true);
            popupLayer.AddChild(m);
        }
        else FollowPopupMenuForm();
        popupMenu.Field = SlotFieldData();
        popupMenu.TradeBook = Trades;                               // Trade (500): UIPopUpMenu::SendTradeRequest; live only
        popupMenu.Buddies = CommunityBook();                        // CBuddyManager: live, or the offline book
        popupMenu.Guild = GuildState();                             // CGuildManager: the guild invite item and its send
        popupMenu.HomeBlocks = HomeBlocks();                        // HomeBlockManager: the home block items and queries
        popupMenu.Visit = NewHomeVisitMove();                       // Visit House's yes (FUN_1418fd740)
        return popupMenu;
    }
}
