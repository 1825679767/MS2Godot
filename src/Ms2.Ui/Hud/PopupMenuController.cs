using Ms2.Formats.World;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>The menu's target (Unk_PmTarget): what Open shows in the header and what the item adders test.</summary>
public sealed class PopupMenuTarget
{
    public float X, Y;              // m_pos: the info's x, y for modes 2 and 3
    public System.Numerics.Vector3 World;   // m_pos for mode 1: the PC's position (vfunc_18, MS2 axes)
    public string Name = "";        // m_strName
    public long CharacterId;        // m_nCharId
    public long AccountId;          // the PC's GetAccountId (PopUpMenu's m_a0), for mode 1
    public int Level;               // m_nLevel
    public string Image = "";       // m_strImage
    public bool Alive;              // m_b38
    public bool Online;             // m_bOnline
    public int Trophy;              // m_nTrophy: the trophy triple's sum
    public int JobGroup;            // m_n20
    public int JobCode;             // m_nJobCode: the header's job icon frame ("_" + code)
    public bool ByName;             // OpenFromCharName: the buddy items read the list by the name
}

/// <summary>Unk_PopupMenuInfo's m_infoA (the menu's m_1a8) for a pet clicked in the field (FUN_141a8ab90,
/// uipartydialog.cpp:3786-3806): the owner's account id (m_00), character id (m_08, FUN_141656a80) and name (m_10, vfunc_77),
/// and the owner's summoned pet item uid (m_20, FUN_1416769f0).</summary>
public sealed record PopupPetInfo(long AccountId, long CharacterId, string OwnerName, long PetUid);

/// <summary>
/// The C++ side of the character popup menu, UIPopUpMenu (client/ms2/uipartydialog.cpp:1799; UI id 0x4e39, LoadSwf(0x1d) =
/// movie uipopupmenu, AS PopUpMenuFactory). Ported for the party window's member slots (UIPartyDialog::FUN_141a77760, :794):
/// the item list by the target and the own party state (FUN_141a83810, :2723) and the movie's "open" object (Open, :2454).
/// Of the items' handlers (RegisterMenuHandlers, :2417) the party ones are ported (leave, invite, kick and leader change
/// with their confirm boxes, vote kick, ready check), Whisper (the chat window's whisper start), Invite to My Home, View
/// Own Character, View Character (the other player's window, UIPCInfoDialog 0x4ec8), the furnishing rights grant
/// (listed only in the own home, see InOwnHome), the guild invite (<see cref="Guild"/>) and the buddy and block items (FUN_141a83ed0 to the community query dialog
/// 0x4e4e, <see cref="BuddyQuery"/>); the others raise <see cref="ItemClicked"/>. 0x1f5 Report (ReportUser @0x141a85760) is raised too:
/// a character menu's CUserReportData(0) reaches the report window
/// as the character id and name only (CClientPlatformBase::vfunc_48 SetCharacterTarget), which the scene opens.
/// The field pet menu (<see cref="OpenOnFieldPet"/>) answers 0x1f9 (SendRequestPet: the own pet window or RequestPet 0x10 of
/// the other owner's pet) and 0x1fa (the unsummon); its 0x1f5 is the pet report (CUserReportData 7), STILL-OPEN in the scene.
/// 500 Trade is SendTradeRequest (<see cref="TradeBook.RequestTrade"/>, with its block check FindBlockedAction(0x20)).
/// EditBuddyMemo (0x192) and EditHomeBlockMemo (0x387) message the community dialog when it is open on their tab
/// (<see cref="CommunityTab"/>, <see cref="CommunityMessage"/>), else ask the query dialog; 0x385/0x386 are the home block
/// queries (FUN_141a84130). 0x1f7 Visit House is FUN_141a86970 (:3378): <see cref="HomeVisitGate.TryRequestVisit"/> with the
/// menu's account (m_a0), character (m_a8) and menu type (m_110), whose yes is <see cref="Visit"/> (FUN_1418fd740).
/// 0x1f6 Invite to Group Chat is FUN_141a86920 (:3371): with the state's group messenger browser (m_50),
/// <see cref="GroupMessengerBrowserController.InviteOrCreate"/> (FUN_141951f70) with the name (m_90).
/// Also opened for the guild dialog's members (<see cref="OpenForGuildMember"/>).
/// </summary>
public sealed class PopupMenuController : UiController, IMessageBoxListener
{
    public override string Movie => "uipopupmenu";
    protected override string EntityMethod => "test_makeData";     // only PopUpMenuFactory has it
    public override string TypeName => "PopUpMenu";                // GetTypeName (:1809)
    protected override bool IsDialog => false;                     // a UISwfEntity, loaded once (vfunc_2, :1815)
    public override int LoadLayer => CommonDepth.PopupMenu;   // m_2c = 0x1d (uipartydialog.cpp:1804)
    /// <summary>What stands in for the movie: a menu drawn by the game, which takes the same "open" and sends the same "MenuItemClick".
    /// Null with the movie.</summary>
    public Func<UiHost, Avm2.AsObject> Opening;
    public override Avm2.AsObject FindEntity() => Opening != null ? Opening(Host) : base.FindEntity();
    /// <summary>m_58 = 0 in the UIPopUpMenu ctor (uipartydialog.cpp:1803): hidden at load (vfunc_8(m_58)).</summary>
    public override bool VisibleOnLoad => false;

    // The menu ids (Unk_PmMenuId; their labels are string table 7 "popupMenu").
    public const int ViewOwnCharacter = 100, Whisper = 0x65, ViewCharacter = 0x66;
    public const int LeaveParty = 200, InviteToParty = 0xc9, KickFromParty = 0xca, MakePartyLeader = 0xcb, VoteToKick = 0xcc, ReadyCheck = 0xcd;
    public const int Unfriend = 300, AddFriend = 0x12d, Block = 400, Unblock = 0x191, EditBlockReason = 0x192;
    /// <summary>The home block items (FUN_141a84cb0): block the home, unblock it, its memo.</summary>
    public const int HomeBlockAdd = 0x385, HomeBlockRemove = 0x386, HomeBlockMemo = 0x387;
    public const int Trade = 500, Report = 0x1f5, InviteToGroupChat = 0x1f6, VisitHouse = 0x1f7, InviteToMyHome = 0x1f8, GrantFurnishingRights = 0x1fb;
    public const int InviteToGuild = 0x2bd;
    public const int CoupleAction = 0x1fc;
    /// <summary>The own home's visitor actions (feature 0x39, flag 0x1000, uipartydialog.cpp:2773-2787): 600 RequestHomeActionMode1
    /// (@0x141a86d20), 0x259 RequestHomeActionMode3 (@0x141a86db0), 0x25a RequestHomeActionMode2 (@0x141a86e40); each sends HomeAction
    /// with its mode and the target's name.</summary>
    public const int HomeSmite = 600, HomeRevive = 0x259, HomeKick = 0x25a;
    /// <summary>UIPopUpMenu::AddProposeMenu (uipartydialog.cpp:2447,3090): 0x321 Propose.</summary>
    public const int Propose = 0x321;
    /// <summary>The items that end or take away something. A menu for fingers keeps them from under the finger that opened it.</summary>
    public static bool IsDanger(int id) => id is LeaveParty or KickFromParty or MakePartyLeader or VoteToKick or Unfriend or Block or HomeBlockAdd or HomeSmite or HomeKick;
    /// <summary>The pet items: 0x1f9 the pet window (SendRequestPet), 0x1fa the unsummon (FUN_141a86b80).</summary>
    public const int ViewPet = 0x1f9, UnsummonPet = 0x1fa;

    /// <summary>The party window's Unk_PopupMenuInfo (FUN_141a77760): mode 3 (the movie position as given), the flags, type 1
    /// (TYPE_WITHCHARINFO, the header with the character) and the info string.</summary>
    public const int PartySlotMode = 3, PartySlotFlags = 0x63fe, PartySlotType = 1;
    public const string PartySlotInfo = "partySlot";
    /// <summary>UIPartySearchDialog::FUN_140f8e790's Unk_PopupMenuInfo: flags 0x40da (view, group chat, friend, guild invite, block,
    /// report; no party, trade or house items) and the info string.</summary>
    public const int PartySearchFlags = 0x40da;
    public const string PartySearchInfo = "partySearchSlot";
    /// <summary>OnGuildMemberPopupMenu's Unk_PopupMenuInfo (uiguilddialog.cpp:823): mode 3, flags 0x63de (the party slot's
    /// without trade), type 1, an empty info string.</summary>
    public const int GuildMemberFlags = 0x63de;
    /// <summary>UIGuildDialog::OnAcceptGuildMemeberPopupMenu's Unk_PopupMenuInfo (uiguilddialog.cpp:1392): mode 3, flags 0x3f3fe,
    /// type 0, an empty info string.</summary>
    public const int GuildRequestFlags = 0x3f3fe;
    /// <summary>The mentoring pages' Unk_PopupMenuInfo (x, y, 3, 10, 0, "", NULL): mode 3, flags 0xa (view, group chat), type 0,
    /// an empty info string (UIMentoringMenteePage::vfunc_5 @0x140c6ecf0, UIMentoringMentorPage::vfunc_5 @0x140c71870,
    /// UIInviteMentoringDialog::vfunc_28 @0x140c2e340).</summary>
    public const int MentoringFlags = 0xa;
    /// <summary>UIGroupMessenger::OpenMemberPopupMenu's info (uigroupmessenger.cpp:991): mode 3, flags 0x635e, type 0.</summary>
    public const int GroupMemberFlags = 0x635e;
    /// <summary>OpenForUserEntry's menu type (m_110) from UIGroupMessenger::OpenMemberPopupMenu: 6, which ReportUser
    /// (uipartydialog.cpp:3306) reads with the chat history (CUserReportData 1).</summary>
    public const int GroupMemberMenuKind = 6;
    /// <summary>UIMessenger::vfunc_45 "menu" (@0x141a0a900, uimessenger.cpp:4692,4695): flags 0x635e, menu type 4 (m_110),
    /// which ReportUser (uipartydialog.cpp:3306) reads with the chat history (CUserReportData 1).</summary>
    public const int ChatUserFlags = 0x635e, ChatUserMenuKind = 4;
    /// <summary>The rankings window's member menu flags (uigamerankingdialog.cpp:278): 2.</summary>
    public const int RankingMemberFlags = 2;
    /// <summary>UIMailListDialog::vfunc_28 "onRClickMailSender" (@0x1419e37d0, uimaillistdialog.cpp:992): mode 3, flags 0x50
    /// (block + report), type 0, an empty info string.</summary>
    public const int MailSenderFlags = 0x50;
    /// <summary>FUN_141a8ab90's Unk_PopupMenuInfo for a PC clicked in the field (uipartydialog.cpp:3776): mode 1 (placed beside
    /// the PC on screen), flags 0x3f3fe, type 1, an empty info string; PopUpMenu's own type 10.</summary>
    public const int FieldPcMode = 1, FieldPcFlags = 0x3f3fe, FieldPcType = 1;
    /// <summary>OnBuddyPopupMenu's infos (uibuddyeventlistener.cpp:557): the nearby tab's (FUN_141a7eb60 type 8), a buddy's
    /// (PopUpMenuForBuddy) and a home block's (PopUpMenuForHomeBlock), whose m_110 is 7.</summary>
    public const int NearbyFlags = 0x3f3fe, NearbyMenuKind = 8, BuddyFlags = 0x63fe, HomeBlockFlags = 0x20046, CommunityMenuKind = 7;
    /// <summary>m_110 of PopUpMenuFromPartyMember, PopUpMenuFromGuildMember, PopUpMenuFromClubMember and a field PC's PopUpMenu.</summary>
    public const int PartyMenuKind = 2, GuildMenuKind = 3, ClubMenuKind = 0xe, FieldPcMenuKind = 10;
    /// <summary>FUN_141a8ab90's Unk_PopupMenuInfo for a pet (uipartydialog.cpp:3786, :3800): mode 1, flags 0xc00 for the own
    /// summoned pet and 0x440 for another player's, type 0; FUN_141a7e870's own type (m_110) 0xf; GetTargetKind 5 (a CPet).</summary>
    public const int OwnPetFlags = 0xc00, OtherPetFlags = 0x440, FieldPetType = 0, PetMenuKind = 0xf, PetTargetKind = 5;
    /// <summary>PopUpMenuForBanner (@0x141a8b020, uipartydialog.cpp:3814-3827) and UIPopUpMenu::FUN_141a7ff60 (@0x141a7ff60,
    /// :2255-2277): mode 2 (screen position scaled to stage), flags 0x40 (Report only), type 0, menu kind 1 (m_110), target kind 4.</summary>
    public const int BannerMenuMode = 2, BannerMenuFlags = 0x40, BannerMenuType = 0, BannerMenuKind = 1, BannerTargetKind = 4;

    /// <summary>Ours: the party window's Summon Party and Create Club as entries of a member's menu, where the compact party panel
    /// leaves their buttons out. Their words are the buttons' own.</summary>
    public const int SummonParty = 0x10002, CreateClub = 0x10003;
    /// <summary>Which of the party window's buttons stand in a member's menu now; the window's own rules say which are shown.</summary>
    public Func<PartyButtons> PartyButtonsInMenu = () => PartyButtons.None;
    /// <summary>One of them was chosen: what its button does.</summary>
    public event Action<PartyButtons> PartyButtonChosen;

    long bannerUploadUid;           // m_b8: spBanner->m_upload.m_uid (:2271)
    string bannerUploadName = "";   // m_c0: spBanner->m_upload.m_strName (:2272)
    int bannerIndex;                // m_c8: nIndex (:2273)
    string bannerUrl = "";          // m_158: spBanner->m_strUrl (:2274)

    /// <summary>m_b8 of the open wall-poster banner menu (0 for non-banner menus).</summary>
    public long BannerUploadUid => bannerUploadUid;
    /// <summary>m_c8 of the open wall-poster banner menu (banner UccID).</summary>
    public int BannerIndex => bannerIndex;
    /// <summary>m_158 of the open wall-poster banner menu (banner URL).</summary>
    public string BannerUrl => bannerUrl;

    /// <summary>m_1a8: the pet menu's owner and pet (<see cref="PopupPetInfo"/>); null for any other menu.</summary>
    public PopupPetInfo Pet { get; private set; }
    /// <summary>SendRequestPet's own branch (uipartydialog.cpp:3400): CUIService::OpenDialog(0x4f38), the own pet window.</summary>
    public event Action OpenOwnPet;
    /// <summary>FUN_141a86b80 (:3413): MyPC::SendRequestPet of the own summoned pet (FUN_1416769f0), the unsummon.</summary>
    public event Action UnsummonOwnPet;

    /// <summary>OpenCoupleActionDialog (:3435), the couple action item (0x1fc): the dialog 0x4f4e opened when closed, then
    /// SetSelectedCharacter(m_a8), the target's character id.</summary>
    public event Action<long> OpenCoupleAction;
    /// <summary>IsWeddingEnabled (weddingproxy.cpp:474): feature 0x104, gates AddProposeMenu and ShowProposeConfirm.</summary>
    public Func<bool> WeddingEnabled = () => true;
    /// <summary>UIPopUpMenu::OnProposeMsgBox (@0x141a7e100, uipartydialog.cpp:1955): confirmed Yes on s_wedding_msg_box_propose_confirm,
    /// invokes WeddingManager::SendPropose(name).</summary>
    public event Action<string> ProposeTarget;
    /// <summary>CameraMgr::FUN_140af0700 (camera.cpp:1553) times GetMovieScale: a world point (MS2 axes) to the movie's
    /// position; null when it does not project (no camera, or WorldPtToScreenPt3 fails).</summary>
    public Func<System.Numerics.Vector3, (float X, float Y)?> WorldToMovie = _ => null;
    /// <summary>GetCameraHeightOffset (@0x141a83db0, <see cref="CameraHeightOffset"/>) of the field camera, times the movie
    /// scale; 0 without a camera mode.</summary>
    public Func<float> MenuHeightOffset = () => 0;
    /// <summary>The client constant OffsetPcPopupMenu (+0x798, 0 unless table/constants.xml sets it): CalcMenuPosition's step
    /// along the world x axis.</summary>
    public float OffsetPcPopupMenu;

    /// <summary>
    /// GetCameraHeightOffset (@0x141a83db0, uipartydialog.cpp:2795): with near the camera mode's nearest zoom (vfunc_15), far
    /// its farthest (vfunc_17, m_54) and height its distance (vfunc_19, m_50): 0 when far equals near; else
    /// ceil((far / height) * ((far - height) / (far - near)) * 60 * screenHeight / 1050), in floats as the client computes it.
    /// </summary>
    public static float CameraHeightOffset(float near, float far, float height, uint screenHeight)
    {
        float depth = far - near;
        if (depth == 0.0f) return 0;
        float a = -1.0f / depth, b = far / depth;
        float t = a * height + b;
        t *= 60.0f;
        float offset = far / height * t;
        float scale = screenHeight / 1050.0f;
        return MathF.Ceiling(offset * scale);
    }

    /// <summary>CGuildManager: the own guild (IsInGuild, FindMemberByName) for the guild invite item (FUN_141a84b40) and its
    /// handler (InviteToGuild, FUN_1413b71c0). Null = no guild.</summary>
    public GuildBook Guild;

    /// <summary>CPartyManager's party.</summary>
    public PartyBook Party = new();
    /// <summary>CBuddyManager's list (the buddy and block items' FindByAccount, FUN_141a83ed0's FindBuddy).</summary>
    public BuddyBook Buddies = new();
    /// <summary>FUN_141a83ed0's UIMsg to the 0x4e4e dialog's OnMessage (FUN_140ae5a30(0x4e4e)): the query, the kind, the name,
    /// the buddy id and the character id (FUN_140719530 strings). Null = no dialog, nothing happens.</summary>
    public Action<int, int, string, string, string> BuddyQuery;
    /// <summary>m_d0: the buddy id the menu was opened with. The party window's Unk_PopupMenuInfo (FUN_141a77760) leaves it
    /// 0, so FUN_141a83ed0 sends id 0 and skips FindBuddy for a party slot.</summary>
    public long BuddyId;
    /// <summary>HomeBlockManager's list: the home block items (FUN_141a84cb0) and their queries (FUN_141a84130).</summary>
    public HomeBlockBook HomeBlocks = new();
    /// <summary>A GMS2 session: that client has no home blocks (no packet either way), so their items are left out.</summary>
    public Func<bool> IsGms2 = () => false;
    /// <summary>m_d8: the home block id the menu was opened with (PopUpMenuForHomeBlock, or FUN_141a7eb60's
    /// HomeBlockManager::FindByAccountId of the character); 0 = none.</summary>
    public long HomeBlockId { get; private set; }
    /// <summary>m_a0: the account the menu was opened with (FUN_141a7eb60's proxy, FUN_141a7f090's), which Visit House sends
    /// as the param; 0 for most.</summary>
    public long AccountId { get; private set; }
    /// <summary>The community dialog's (0x4e4d, FUN_140ae5990) tab (GetTab) when it is shown (vfunc_55 0); -1 when it is not.</summary>
    public Func<int> CommunityTab = () => -1;
    /// <summary>UIMsg(name, arg) to the community dialog (0x4e4d): "editMemo" with a buddy id, "editMemoHomeBlock" with a home
    /// block id.</summary>
    public Action<string, string> CommunityMessage = (_, _) => { };
    /// <summary>FUN_1418fd330's state (uicommon.cpp:384) for Visit House.</summary>
    public Func<HomeVisitState> VisitState = () => default;
    /// <summary>The Visit House refusal's notice (FUN_1418fd330's system text).</summary>
    public Action<string> VisitNotice = _ => { };
    /// <summary>FUN_1418fd740: the visit box's yes.</summary>
    public HomeVisitMove Visit = new();
    /// <summary>DAT_143ab2828: the own character id.</summary>
    public long SelfCharacterId;
    /// <summary>The current field's data (GetFieldData); null = none, the menu stays allowed.</summary>
    public FieldData Field;
    /// <summary>WorldService::FUN_141bd1530: the character's PC is in the field (the trade item's test).</summary>
    public Func<long, bool> PlayerInField = _ => false;
    /// <summary>WorldService::FindProxyObjectByOwner (uipartysearchdialog.cpp:808): what FUN_141a7eb60 reads of the
    /// proxy of this character id, the own one included; null = none in the field.</summary>
    public Func<long, UserBlock> FieldUser = _ => null;
    /// <summary>FindProxyObjectByName: the same by name, null when none.</summary>
    public Func<string, UserBlock> FieldUserByName = _ => null;
    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the current house is the own home (the furnishing rights item): the house
    /// owner (CubeMapInformationService FUN_1410c3180, set by CSceneStateGame::OnLoadUgcMap, scenestategame.cpp:2252) is the own
    /// account (DAT_143ab2820). The scene reads the live session's owner per open; false with none.</summary>
    public Func<bool> InOwnHome = () => false;
    /// <summary>The state's group messenger browser (Unk_PmMdState::m_50); null without one (0x1f6 does nothing).</summary>
    public Func<GroupMessengerBrowserController> GroupMessenger = () => null;
    /// <summary>FUN_141028be0 (ugcimagepath.cpp:417) with no download: the character's profile image path for its picture.</summary>
    public Func<long, string, string> ProfileImagePath = (_, _) => "";
    /// <summary>CAchieveManager::GetTally (the own PC's proxy tally, proxygameobject.cpp:354), summed: the
    /// tally is RebuildTally over the started achievements (achievemanager.cpp:756); the own party record's trophy is not what
    /// the client reads.</summary>
    public Func<int> OwnTrophy = () => 0;
    /// <summary>PCBase::IsDead of the local player (the live MyCharacter.Dead); null: no live state, the current health stands in.</summary>
    public Func<bool?> LocalPlayerDead = () => null;

    /// <summary>MenuItemClick (vfunc_28, :1830) for an item whose handler is not ported (see the class note), with the target
    /// the menu was opened for.</summary>
    public event Action<int, PopupMenuTarget> ItemClicked;
    /// <summary>FUN_141a84d40 (:3116), View Own Character on the own PC: OpenDialog(0x2711), UIMyInfoDialog.</summary>
    public event Action OpenMyInfo;
    /// <summary>Unk_PmGetDialog(0x4ec8): the other player's window's request state; null = no such dialog, View Character
    /// does nothing.</summary>
    public PcInfoRequests CharacterInfo;
    /// <summary>The 0x4ec8 window is open (FUN_141924630: vfunc_55 == 0), for TryBeginRequest.</summary>
    public Func<bool> CharacterInfoOpen = () => false;
    /// <summary>CUIService::RequestCloseDialog(0x4ec8) before View Character's request.</summary>
    public event Action CloseCharacterInfo;
    /// <summary>A whisper was begun: a window that covers the chat can go.</summary>
    public Action Whispered;
    /// <summary>The messenger state's browser (Unk_MdState m_48, UIMessengerBrowser); null = none, Whisper does nothing.</summary>
    public MessengerBrowser Messenger;
    /// <summary>FUN_140710590: a packet to the game server.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>The trade manager (CTradeManagerEx) the Trade item (500) asks through.</summary>
    public TradeBook TradeBook;
    /// <summary>PlaySystemSound by its table/systemsound.xml key (PC_InviteSuccess is a voice of the own gender and job, which the
    /// host's sound table picks).</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>The message box queue's show (FUN_14151f150).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>FUN_14151f200: the queue's next box, after OnMessage's answer.</summary>
    public Action NextBox = MessageBoxQueue.Next;

    int mode;                                   // m_80
    int menuType;                               // m_84
    string info = "";                           // m_88
    long entityKey;                             // m_98: the PC the menu was opened on (PopUpMenu), 0 for a party member
    /// <summary>The own pc's move and skill keys (UIObject::vfunc_47, FUN_141901420): the open takes them with the menu's UI id
    /// as the layer, ClosePopup gives them back. The menu is no dialog, so Unloaded never fires for it: a movie
    /// unloaded with the menu open gives them back through <see cref="UiController.GiveKeys"/>.</summary>
    readonly KeyLayerHold keys = new(KeyLayerHold.MoveAndSkill, 0x4e39);
    protected override KeyLayerHold KeyHold => keys;

    public bool KeysHeld => keys.Held;

    bool closed = true;                         // m_100
    readonly List<int> items = new();           // m_118
    (int Flags, int Kind) built;                // what the open menu's items were made with
    object list;                                // m_f0: the movie's PopupMenu, as "open" returned it
    PopupMenuTarget target;

    /// <summary>IsClosed (:2351).</summary>
    public bool IsClosed => closed;

    /// <summary>
    /// vfunc_ugc_1 (@0x141a7e1a0), UIUGCEventDispatcher's profile picture: an open menu on that character shows it,
    /// SetProfileImage (:2618) setProfileImage(path) for a non-empty path. <paramref name="path"/> is
    /// GetProfileImagePath(key, 0).
    /// </summary>
    public void OnProfileImage(long characterId, string path)
    {
        if (closed || target == null || target.CharacterId != characterId || string.IsNullOrEmpty(path)) return;
        target.Image = path;
        Host?.Invoke(Host.Entity, "setProfileImage", path);
    }

    /// <summary>GetInfoString (:2363): the opener's tag ("partySlot").</summary>
    public string InfoString => info;
    /// <summary>The open menu's item ids, in order (m_118).</summary>
    public IReadOnlyList<int> Items => items;
    public PopupMenuTarget Target => target;

    /// <summary>
    /// UIPartyDialog::FUN_141a77760 (:794), a slot's right click at the movie position (x, y): the own slot opens PopUpMenu
    /// on the own PC (target kind 1), another member PopUpMenuFromPartyMember (kind 2).
    /// </summary>
    public void OpenForPartySlot(float x, float y, long characterId, PlayerState self)
    {
        if (characterId == SelfCharacterId) OpenForSelf(x, y, self);
        else if (Party.Find(characterId) is { } m) OpenForPartyMember(x, y, m);
    }

    /// <summary>
    /// PopUpMenu (:1973) for the own PC from a party slot: nothing when it is already open on that PC in the same mode; else
    /// the target from the PC (online, the profile image of its picture, the proxy's tally) and Open with kind 1.
    /// </summary>
    void OpenForSelf(float x, float y, PlayerState self, int flags = PartySlotFlags, string infoString = PartySlotInfo)
    {
        if (mode == PartySlotMode && entityKey == SelfCharacterId && SelfCharacterId != 0 && forPad == null) return;
        ClosePopup();
        if (string.IsNullOrEmpty(self.Name)) return;                    // GetTargetName gave nothing: "Empty Menu"
        ApplyMenuInfo(PartySlotMode, PartySlotType, infoString);
        entityKey = SelfCharacterId;
        var own = Party.Find(SelfCharacterId)?.User;
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = self.Name, CharacterId = SelfCharacterId, Level = (ushort)self.Level,
            Image = ProfileImagePath(SelfCharacterId, own?.Picture ?? ""),
            Alive = !(LocalPlayerDead() ?? self.HpCur <= 0),           // IsDead == 0; no live state (offline): the HP stands in
            Online = true, JobGroup = self.JobGroup, JobCode = self.SubJob, Trophy = OwnTrophy(),
        };
        if (!Open(t, flags, 1)) ResetState();
    }

    /// <summary>
    /// UIPartySearchDialog::FUN_140f8e790 (@0x140f8e790, uipartysearchdialog.cpp:791), the right click on a listing's chief name at
    /// the movie position (x, y), the info (mode 3, <see cref="PartySearchFlags"/>, "partySearchSlot"). The chief is the local
    /// character: PopUpMenu on the own PC (kind 1, type 1). Another character: FindProxyObjectByOwner gives a proxy in the field
    /// (<see cref="OpenForFieldPlayer"/>, FUN_141a7eb60, type 1, kind 2);
    /// none: FUN_141a7f090 (:2102), OpenFromCharName (:2537) with type 0 for the chief's name, the account and the character id
    /// (kind 2). No local player (the world's), nothing. <paramref name="accountId"/> is m_a0 (<see cref="AccountId"/>), the
    /// account Visit House sends for the kinds that take the param.
    /// </summary>
    public void OpenForPartySearch(float x, float y, long accountId, long characterId, string name, PlayerState self)
    {
        if (self == null || SelfCharacterId == 0) return;
        if (characterId == SelfCharacterId) { OpenForSelf(x, y, self, PartySearchFlags, PartySearchInfo); return; }
        if (FieldUser(characterId) is { } proxy) { OpenForFieldPlayer(x, y, proxy, PartySearchFlags, PartySearchInfo); return; }
        ClosePopup();
        ApplyMenuInfo(PartySlotMode, 0, PartySearchInfo);
        if (!OpenFromCharName(x, y, accountId, characterId, name, PartySearchFlags)) ResetState();
    }

    /// <summary>
    /// UIPopUpMenu::FUN_141a7eb60 (@0x141a7eb60, uipartydialog.cpp:2065), the menu of a player in the field (a proxy that is
    /// another player or the own PC), the info of mode 3, type 1, the given flags and string: ClosePopup; a proxy with no
    /// name opens nothing; ApplyMenuInfo; the target from the proxy (its level, the profile image of its portrait, the name,
    /// online, alive, the trophy tally's sum, the job group and the job code); the buddy it finds by FindBuddy(0, id, name) gives
    /// m_d0; the home block HomeBlockManager::FindByAccountId gives for the character id (its map is keyed by the entry's
    /// character id) gives m_d8; m_110 the menu type and m_a0 the proxy's account; Open with the flags, kind 1 for the own
    /// PC and 2 for another. STILL-OPEN: GetTally is RebuildTally over the achievements (RecvOp Achieve 0x5E, not decoded),
    /// so the three achievement counts of the FieldAddUser block stand in for the trophy.
    /// </summary>
    void OpenForFieldPlayer(float x, float y, UserBlock proxy, int flags, string infoString, int menuKind = 0, int type = PartySlotType)
    {
        ClosePopup();
        if (string.IsNullOrEmpty(proxy.Name)) return;
        ApplyMenuInfo(PartySlotMode, type, infoString);
        MenuKind = menuKind;                                            // m_110 = nType
        AccountId = proxy.AccountId;                                    // m_a0
        if (HomeBlocks?.FindByCharacterId(proxy.CharacterId) is { } home) HomeBlockId = home.Id;   // m_d8 (m_18)
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = proxy.Name, CharacterId = proxy.CharacterId, Level = (ushort)proxy.Level,
            Image = ProfileImagePath(proxy.CharacterId, proxy.Picture ?? ""), Alive = true, Online = true,
            Trophy = proxy.AchievementCombat + proxy.AchievementAdventure + proxy.AchievementLifestyle,
            JobGroup = proxy.JobCode, JobCode = proxy.Job,              // the user block's two job ints: the group, then the code
        };
        if (Buddies.FindBuddy(0, proxy.CharacterId, proxy.Name) is { } buddy) BuddyId = buddy.Id;
        int kind = proxy.CharacterId == SelfCharacterId ? 1 : 2;
        if (!Open(t, flags, kind)) ResetState();
    }

    /// <summary>m_110 of the meret market's seller menu (uimeratmarketdialog.cpp:4413, :4415).</summary>
    public const int MarketSellerMenuKind = 5;
    /// <summary>m_110 of the minimap's player menu (uiminimapentity.cpp:2589) and of the guild team window's member menu.</summary>
    public const int MinimapMenuKind = 9, PvpGuildTeamMenuKind = 0xb;

    /// <summary>
    /// UIMeratMarketDialog::OnRightClickSeller (@0x141304060, uimeratmarketdialog.cpp:4399-4419): the info (mode 3,
    /// <see cref="FieldPcFlags"/>, type 0, ""); a seller in the field, the own character too, opens
    /// <see cref="OpenForFieldPlayer"/>'s menu, another one the menu of the name alone (FUN_141a7f090 with the ids 0). No character id, nothing.
    /// </summary>
    public void OpenForMarketSeller(float x, float y, long characterId, string name, PlayerState self)
    {
        if (characterId <= 0 || self == null) return;
        if (FieldUser(characterId) is { } proxy) { OpenForFieldPlayer(x, y, proxy, FieldPcFlags, "", MarketSellerMenuKind, 0); return; }
        ClosePopup();
        if (string.IsNullOrEmpty(name)) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        MenuKind = MarketSellerMenuKind;
        if (!OpenFromCharName(x, y, 0, 0, name, FieldPcFlags)) ResetState();
    }

    /// <summary>
    /// UIBuddyEventListener::OnBuddyPopupMenu (uibuddyeventlistener.cpp:557) on the community's nearby tab (0):
    /// FindProxyObjectByOwner(id), then <see cref="OpenForFieldPlayer"/> (FUN_141a7eb60) with info(x, y, 3,
    /// <see cref="NearbyFlags"/>, 1, "") and menu type 8. No proxy, nothing.
    /// </summary>
    public void OpenForNearby(float x, float y, long characterId)
    {
        if (characterId == 0) return;
        if (FieldUser(characterId) is { } proxy) OpenForFieldPlayer(x, y, proxy, NearbyFlags, "", NearbyMenuKind);
    }

    /// <summary>
    /// PopUpMenuForBuddy (@0x141a7f950, uipartydialog.cpp:2191), from OnBuddyPopupMenu's buddy tabs: ClosePopup; the buddy
    /// FindById gives; no buddy or an empty name, nothing; ApplyMenuInfo(3, type 1, ""), m_110 7, m_d0 the buddy's id; the
    /// target its level, character id, profile image, name, online (IsOnline), trophy sum, job id and job code (GetJobCode); Open
    /// with <see cref="BuddyFlags"/> and kind 2.
    /// </summary>
    public void OpenForBuddy(float x, float y, long buddyId)
    {
        ClosePopup();
        if (Buddies?.FindById(buddyId) is not { } b || string.IsNullOrEmpty(b.Name)) return;
        ApplyMenuInfo(PartySlotMode, PartySlotType, "");
        MenuKind = CommunityMenuKind;
        BuddyId = b.Id;
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = b.Name, CharacterId = b.CharacterId, Level = (ushort)b.Level,
            Image = ProfileImagePath(b.CharacterId, b.ProfilePath ?? ""), Alive = true, Online = b.Online,
            Trophy = b.TrophyTotal, JobGroup = b.JobGroup, JobCode = b.Job,
        };
        if (!Open(t, BuddyFlags, 2)) ResetState();
    }

    /// <summary>
    /// PopUpMenuForHomeBlock (@0x141a7fc50, uipartydialog.cpp:2223), from OnBuddyPopupMenu's home block tab (4): ClosePopup;
    /// the entry HomeBlockManager::FindById gives; none or an empty name, nothing; ApplyMenuInfo(3, type 1, ""), m_110 7,
    /// m_d8 the entry's id; the target its level, character id, profile image, name, offline, no trophy, job group and code;
    /// Open with <see cref="HomeBlockFlags"/> and kind 2.
    /// </summary>
    public void OpenForHomeBlock(float x, float y, long homeBlockId)
    {
        ClosePopup();
        if (HomeBlocks?.FindById(homeBlockId) is not { } h || string.IsNullOrEmpty(h.Name)) return;
        ApplyMenuInfo(PartySlotMode, PartySlotType, "");
        MenuKind = CommunityMenuKind;
        HomeBlockId = h.Id;
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = h.Name, CharacterId = h.CharacterId, Level = (ushort)h.Level,
            Image = ProfileImagePath(h.CharacterId, h.ProfilePath ?? ""), Alive = true, Online = false,
            Trophy = 0, JobGroup = h.JobGroup, JobCode = h.JobCode,
        };
        if (!Open(t, HomeBlockFlags, 2)) ResetState();
    }

    /// <summary>
    /// UIPvPGuildTeamDialog's OnGuildMemberPopupMenu (uipvpguildteamdialog.cpp): FindProxyObjectByName(name), then
    /// <see cref="OpenForFieldPlayer"/> (FUN_141a7eb60) with the info (mode 3, <see cref="FieldPcFlags"/>, type 1, "") and the menu
    /// type 0xb: the own PC opens the self menu (kind 1), another field player its menu (kind 2); no proxy of that name, nothing.
    /// </summary>
    public void OpenForFieldPlayerByName(float x, float y, string name, PlayerState self)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (FieldUserByName(name) is { } proxy) { OpenForFieldPlayer(x, y, proxy, FieldPcFlags, "", PvpGuildTeamMenuKind); return; }
        if (self != null && SelfCharacterId != 0 && self.Name == name) OpenForSelf(x, y, self, FieldPcFlags, "");   // offline: no proxies
    }

    /// <summary>
    /// UIMinimapDialog::ShowPlayerMenu (@0x141a45790, uiminimapentity.cpp:2589-2600): FindProxyObjectByOwner(id), then
    /// <see cref="OpenForFieldPlayer"/> (FUN_141a7eb60) with info(x, y, 3, <see cref="FieldPcFlags"/>, 1, "") and menu type 9:
    /// the own PC opens the self menu, another field player opens its field menu; no proxy of that id, nothing.
    /// </summary>
    public void OpenForFieldPlayerById(float x, float y, long characterId, PlayerState self)
    {
        if (characterId == 0) return;
        if (FieldUser(characterId) is { } proxy) { OpenForFieldPlayer(x, y, proxy, FieldPcFlags, "", MinimapMenuKind); return; }
        if (self != null && SelfCharacterId != 0 && characterId == SelfCharacterId) OpenForSelf(x, y, self, FieldPcFlags, "");   // offline: no proxies
    }

    /// <summary>
    /// UIGuildDialog::OnAcceptGuildMemeberPopupMenu (uiguilddialog.cpp:1379-1398), the right click on a join request at the movie
    /// position (x, y): FUN_141a7f090 (@0x141a7f090, uipartydialog.cpp:2102) with the info (mode 3, <see cref="GuildRequestFlags"/>,
    /// type 0, ""): ClosePopup; no local player, nothing; ApplyMenuInfo; OpenFromCharName with the name and the character id.
    /// The account (FindMemberByCharacterId's data.f00), the menu type 0xd (m_110) and CopyOwnGuild's guild (m_138, m_140, m_148)
    /// only feed CUserReportData, which the report window does not read (vfunc_48 takes only the character id and name).
    /// </summary>
    public void OpenForGuildRequest(float x, float y, long characterId, string name, PlayerState self)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        if (!OpenFromCharName(x, y, 0, characterId, name, GuildRequestFlags)) ResetState();
    }

    /// <summary>
    /// UIGuildDialog::OnSearchGuildMasterPopupMenu (uiguilddialog.cpp:1313-1342), the right click on a guild's master in the search
    /// results: SetGuildInfo (the result's guild, which only feeds the report data) and FUN_141a7f090 with the same info as the
    /// join request menu (mode 3, <see cref="GuildRequestFlags"/>, type 0, "") and menu type 0xd, so it opens as
    /// <see cref="OpenForGuildRequest"/> does, with the master's name and character id.
    /// </summary>
    public void OpenForGuildMaster(float x, float y, long masterId, string name, PlayerState self) =>
        OpenForGuildRequest(x, y, masterId, name, self);

    /// <summary>
    /// The mentoring pages' OnPopupMenu (uimentoringmenteepage.cpp vfunc_5 @0x140c6ecf0, uimentoringmentorpage.cpp vfunc_5
    /// @0x140c71870, uiinvitementoringdialog.cpp vfunc_28 @0x140c2e340): FUN_141a7f090 (@0x141a7f090) with the info (mode 3,
    /// <see cref="MentoringFlags"/>, type 0, ""): ClosePopup; no local player, nothing; ApplyMenuInfo; OpenFromCharName with
    /// the name and the character serial.
    /// </summary>
    public void OpenForMentoring(float x, float y, long characterId, string name, PlayerState self)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        if (!OpenFromCharName(x, y, 0, characterId, name, MentoringFlags)) ResetState();
    }

    /// <summary>
    /// UIGroupMessenger::OpenMemberPopupMenu (@0x14194b440, uigroupmessenger.cpp:981-1013) for a member of the window's chat: the
    /// menu's OpenForUserEntry (@0x141a7f890) keeps the chat history text (m_108, which only feeds the report window; this port's
    /// report takes the character id and name) and runs FUN_141a7f090 (@0x141a7f090) with the info (mode 3,
    /// <see cref="GroupMemberFlags"/>, type 0, ""), the member's name, character id and account, menu type 6: ClosePopup; no
    /// local player, nothing; ApplyMenuInfo; OpenFromCharName.
    /// </summary>
    public void OpenForGroupMember(float x, float y, long accountId, long characterId, string name, string history, PlayerState self)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        ReportHistory = history ?? "";
        MenuKind = GroupMemberMenuKind;                                 // m_110 = nType (FUN_141a7f090)
        if (!OpenFromCharName(x, y, accountId, characterId, name, GroupMemberFlags)) ResetState();
    }

    /// <summary>MS2Godot QoL popup menu id (outside retail's 100..999 ids): copies the clicked chat line to the clipboard.</summary>
    public const int CopyMessage = 0x10001;
    /// <summary>Label shown for <see cref="CopyMessage"/> in the popup menu.</summary>
    public const string CopyLabel = "Copy";
    /// <summary>Optional sink for <see cref="CopyMessage"/>; when null, writes to the active movie clipboard / SharedClipboard.</summary>
    public Action<string> CopyText;
    string copyLineText;

    /// <summary>
    /// UIMessenger::vfunc_45 "menu" (@0x141a0a900, uimessenger.cpp:4674-4698) -> UIPopUpMenu::OpenForCharacter
    /// (@0x141a805f0, uipartydialog.cpp:2317): info (x, y, mode 3, flags 0x635e, type 0, ""), chat history (m_108), menu type 4.
    /// When <paramref name="copyText"/> is non-empty (chat copy option enabled), appends a Copy entry for that chat line.
    /// </summary>
    public void OpenForChatUser(float x, float y, long accountId, long characterId, string name, string history, PlayerState self, string copyText = null)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        ReportHistory = history ?? "";
        copyLineText = string.IsNullOrEmpty(copyText) ? null : copyText;
        MenuKind = ChatUserMenuKind;                                    // m_110 = 4 (uimessenger.cpp:4695)
        if (!OpenFromCharName(x, y, accountId, characterId, name, ChatUserFlags)) ResetState();
    }

    /// <summary>Opens a minimal popup menu at (<paramref name="x"/>, <paramref name="y"/>) with a single Copy entry
    /// for <paramref name="lineText"/> (used when right-clicking a chat line body, own name, or system line).</summary>
    public bool OpenForCopyLine(float x, float y, string lineText)
    {
        ClosePopup();
        if (Host?.Entity == null || string.IsNullOrEmpty(lineText)) return false;
        copyLineText = lineText;
        items.Clear();
        items.Add(CopyMessage);
        var menu = new List<object>
        {
            new Dictionary<string, object> { ["id"] = (uint)CopyMessage, ["label"] = CopyLabel },
        };
        var obj = new Dictionary<string, object>
        {
            ["type"] = 0, ["menu"] = menu, ["posx"] = x, ["posy"] = y, ["name"] = "Chat", ["dirx"] = 1.0f, ["diry"] = 1,
        };
        var result = Host.Invoke(Host.Entity, "open", obj);
        if (result is not Avm2.AsObject) { ResetState(); return false; }
        closed = false;
        keys.Take();
        list = result;
        Host.SetVisible(Host.Entity, true);
        return true;
    }

    /// <summary>
    /// PopUpMenuForBanner (@0x141a8b020, uipartydialog.cpp:3814-3827) -> UIPopUpMenu::FUN_141a7ff60 (@0x141a7ff60, :2255-2277):
    /// opens a report-only popup (flags 0x40, mode 2, type 0, m_110 = 1, OpenFromCharName mode 4) for a registered wall-poster
    /// banner. Ignores null banners, missing local player, and the local player's own banner (pMe->vfunc_77() == strName).
    /// Returns whether the menu opened.
    /// </summary>
    public bool OpenForBanner(float x, float y, int bannerId, UgcRegistBanner banner, PlayerState self)
    {
        if (banner == null) return false;
        ClosePopup();
        if (self == null) return false;
        string name = banner.CharacterName ?? "";
        if (string.Equals(self.Name, name, StringComparison.Ordinal)) return false;
        ApplyMenuInfo(BannerMenuMode, BannerMenuType, "");
        MenuKind = BannerMenuKind;                                      // m_110 = 1 (:2266)
        bannerUploadUid = banner.UploadUid;                             // m_b8 (:2271)
        bannerUploadName = banner.UploadName ?? "";                     // m_c0 (:2272)
        bannerIndex = bannerId;                                         // m_c8 (:2273)
        bannerUrl = banner.Url ?? "";                                   // m_158 (:2274)
        if (!OpenFromCharName(x, y, banner.AccountId, banner.CharacterId, name, BannerMenuFlags, BannerTargetKind))
        {
            ResetState();
            return false;
        }
        return true;
    }

    /// <summary>
    /// FUN_141a8b460 (@0x141a8b460, uipartydialog.cpp:3866-3890) after a mesh of an MS2UccProp entity (model 0xc7f9dd65) was
    /// picked, its UccID (0x819a96c0, 0 when unset) given: PopUpMenuForBanner (@0x141a8b020, :3814-3827) opens the banner's
    /// popup (<see cref="OpenForBanner"/>) only in the field scene (0x620000c) and for a banner CUgcManager::GetRegistBanner
    /// has (<paramref name="banner"/>); else it does nothing and an open popup stays. The hit is taken either way (true), so
    /// OnRightMouseDown returns without its ClosePopupMenu (:3671-3672, :3690) or the cube pick after it.
    /// </summary>
    public bool PopUpMenuForBanner(int bannerId, float x, float y, bool inFieldScene, UgcRegistBanner banner, PlayerState self)
    {
        if (inFieldScene && banner != null) OpenForBanner(x, y, bannerId, banner, self);
        return true;
    }

    /// <summary>
    /// UIPopUpMenu::ReportUser (@0x141a85760, uipartydialog.cpp:3285-3368): builds the <see cref="UserReportData"/> for the
    /// open popup target: wall poster when m_b8 &gt; 0 (case 2, :3289-3303; CClientPlatformBase::vfunc_48 passes m_b8, m_c8,
    /// m_c0, m_90 to UIReportDialog::FUN_141ab9a10, ms2clientplatformbase.cpp:381), chat when m_110 is 4 or 6 (case 1), pet
    /// when m_110 is 0xf (case 7), else character (case 0). Returns null without a target name.
    /// </summary>
    public UserReportData BuildReport()
    {
        if (target == null || string.IsNullOrEmpty(target.Name)) return null;
        if (bannerUploadUid > 0) return UserReportData.WallPoster(bannerUploadUid, bannerIndex, bannerUploadName, target.Name);
        if (MenuKind is ChatUserMenuKind or GroupMemberMenuKind) return UserReportData.Chat(target.Name, ReportHistory);
        if (MenuKind == PetMenuKind && Pet != null) return UserReportData.Pet(Pet.OwnerName, target.Name);
        return UserReportData.Character(target.CharacterId, target.Name);
    }

    /// <summary>m_108 of the last <see cref="OpenForGroupMember"/>: the chat's last lines, newest first, the tags stripped.</summary>
    public string ReportHistory { get; private set; } = "";

    /// <summary>UIGameRankingDialog's onRankingMemberPopupMenu (uigamerankingdialog.cpp:278, vfunc_28): FUN_141a7f090 with the info
    /// (x, y, mode 3, flags 2, type 0, "") and the name, character and account with the menu type 0x11 (CUserReportData only).</summary>
    public void OpenForRankingMember(float x, float y, long accountId, long characterId, string name, PlayerState self)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        if (!OpenFromCharName(x, y, accountId, characterId, name, RankingMemberFlags)) ResetState();
    }

    /// <summary>UIMailListDialog::vfunc_28 "onRClickMailSender" (@0x1419e37d0, uimaillistdialog.cpp:989-993): FUN_141a7f090 with
    /// the info (x, y, mode 3, flags 0x50 = block + report, type 0, ""), sender name, character id 0, account 0, menu type 0.</summary>
    public void OpenForMailSender(float x, float y, string sender, PlayerState self)
    {
        ClosePopup();
        if (self == null) return;
        ApplyMenuInfo(PartySlotMode, 0, "");
        if (!OpenFromCharName(x, y, 0, 0, sender, MailSenderFlags)) ResetState();
    }

    /// <summary>OpenFromCharName (:2537) through FUN_141a834e0 (:2686) with nMode <paramref name="kind"/> (2 for user menus,
    /// 4 for wall-poster banners) and nDir 1: the header is the name only (no level, picture, trophy or job), the character
    /// counts as online, the buddy items read the list by the name. STILL-OPEN: the client returns 0 when the camera manager's
    /// FUN_140a18070() is 0 (uipartydialog.cpp:2540); that check is not modelled.</summary>
    bool OpenFromCharName(float x, float y, long accountId, long characterId, string name, int flags, int kind = 2)
    {
        if (Host?.Entity == null) return false;                         // m_30
        if (string.IsNullOrEmpty(name)) return false;
        entityKey = 0;
        AccountId = accountId;                                          // m_a0 (FUN_141a7f090)
        var t = new PopupMenuTarget { X = x, Y = y, Name = name, CharacterId = characterId, Alive = true, Online = true, ByName = true };
        ListItems(flags, kind, t);
        if (items.Count == 0) return false;
        if (forPad is { } pad) { FillPad(pad, t); return true; }
        var menu = new List<object>();
        foreach (int id in items)
            menu.Add(new Dictionary<string, object>
            {
                ["id"] = (uint)id,
                ["label"] = Label(id),
            });
        var obj = new Dictionary<string, object>
        {
            ["type"] = menuType, ["menu"] = menu, ["posx"] = x, ["posy"] = y, ["name"] = MenuName(name), ["dirx"] = 1.0f, ["diry"] = 1,
        };
        var result = Host.Invoke(Host.Entity, "open", obj);
        if (result is not Avm2.AsObject) return false;
        closed = false;
        keys.Take();   // vfunc_47(0) (uipartydialog.cpp:2526, :2576)
        target = t;
        list = result;
        Host.SetVisible(Host.Entity, true);
        return true;
    }

    /// <summary>PopUpMenuFromPartyMember (:2118): the target from the member's user record, Open with kind 2.</summary>
    void OpenForPartyMember(float x, float y, PartyMember m)
    {
        ClosePopup();
        var u = m.User;
        if (string.IsNullOrEmpty(u.Name)) return;
        ApplyMenuInfo(PartySlotMode, PartySlotType, PartySlotInfo);
        MenuKind = PartyMenuKind;                                       // m_110 = 2
        AccountId = u.AccountId;                                        // m_a0 (:2141)
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = u.Name, CharacterId = u.CharacterId, Level = (ushort)u.Level,
            Image = ProfileImagePath(u.CharacterId, u.Picture), Alive = u.Hp > 0, Online = !m.Offline,
            Trophy = u.Trophy.Item1 + u.Trophy.Item2 + u.Trophy.Item3, JobGroup = u.JobGroup, JobCode = u.Job,
        };
        if (!Open(t, PartySlotFlags, 2)) ResetState();
    }

    /// <summary>
    /// PopUpMenuFromGuildMember (:2150), the guild dialog's member right click at the movie position (x, y): the target from
    /// the member's data (its level, character id, profile picture, name, alive, online when f158 is 0, the trophy sum, the
    /// job group and job code), then Open with the guild member's flags, kind 1 for the own character and 2 for another.
    /// </summary>
    public void OpenForGuildMember(float x, float y, GuildMember m)
    {
        ClosePopup();
        if (string.IsNullOrEmpty(m.Name)) return;                       // "UIPopUpMenu::PopUpMenuFromGuildMember Empty Menu"
        ApplyMenuInfo(PartySlotMode, PartySlotType, "");
        MenuKind = GuildMenuKind;                                       // m_110 = 3
        AccountId = m.FirstId;                                          // m_a0 = f00 (:2173)
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = m.Name, CharacterId = m.CharId, Level = (ushort)m.Level,
            Image = ProfileImagePath(m.CharId, m.Code), Alive = true, Online = m.Offline == 0,
            Trophy = m.TrophyTotal, JobGroup = m.F14, JobCode = m.JobCode,
        };
        int kind = m.CharId != 0 && m.CharId == SelfCharacterId ? 1 : 2;
        if (!Open(t, GuildMemberFlags, kind)) ResetState();
    }

    /// <summary>
    /// PopUpMenuFromClubMember (@0x141a80210, uipartydialog.cpp:2280), the club dialog's member right click at the movie position
    /// (x, y), the info (mode 3, <see cref="GuildMemberFlags"/>, type 1, ""): the member's level, character id, profile picture,
    /// name, online when its offline flag is 0, the trophy sum, job code and job, then Open, kind 1 for the own character and 2
    /// for another. The menu type 0xe (m_110) is Visit House's kind (FUN_1418fd740 reads the club member's account).
    /// </summary>
    public void OpenForClubMember(float x, float y, Ms2.Net.Packets.ClubMember m)
    {
        ClosePopup();
        var info = m.Info;
        if (string.IsNullOrEmpty(info.Name)) return;                    // "UIPopUpMenu::PopUpMenuFromClubMember Empty Menu"
        ApplyMenuInfo(PartySlotMode, PartySlotType, "");
        MenuKind = ClubMenuKind;                                        // m_110 = 0xe
        AccountId = info.AccountId;                                     // m_a0 (:2306)
        var t = new PopupMenuTarget
        {
            X = x, Y = y, Name = info.Name, CharacterId = info.CharacterId, Level = (ushort)info.Level,
            Image = ProfileImagePath(info.CharacterId, info.Picture), Alive = true, Online = !m.IsOffline,
            Trophy = info.Trophy.Combat + info.Trophy.Adventure + info.Trophy.Life, JobGroup = info.JobCode, JobCode = info.Job,
        };
        int kind = info.CharacterId != 0 && info.CharacterId == SelfCharacterId ? 1 : 2;
        if (!Open(t, GuildMemberFlags, kind)) ResetState();
    }

    /// <summary>
    /// FUN_141a8ab90 (uipartydialog.cpp:3760) for a PC picked in the field, then PopUpMenu (:1973): nothing when the menu is
    /// already open in mode 1 on that PC (<paramref name="entityKey"/>, GetEntityIDValue); else the open menu closes, and
    /// with the target's kind (GetTargetKind: 1 the own PC or the own mount, 2 another PC) and a name the target is
    /// opened in mode 1 with <see cref="FieldPcFlags"/>. The target is the PC's: its position, level, character id,
    /// profile image, name, alive, online, job group, job code and trophy sum. The menu keeps the PC's account (m_a0) and the ids
    /// of its buddy entry (m_d0) and home block (m_d8), which Unfriend, Unblock, the memo items and Unblock Home read
    /// (uipartydialog.cpp:2010-2020).
    /// </summary>
    public void OpenOnFieldPc(long entityKey, int kind, PopupMenuTarget t)
    {
        if (mode == FieldPcMode && this.entityKey == entityKey && forPad == null) return;      // ResetState zeroes both
        ClosePopup();
        if (kind == 0 || kind == 3) return;
        if (string.IsNullOrEmpty(t?.Name)) return;                      // "UIPopUpMenu::PopUpMenu Empty Menu"
        ApplyMenuInfo(FieldPcMode, FieldPcType, "");
        MenuKind = FieldPcMenuKind;                                     // m_110 = 10 (FUN_141a8ab90, :3778)
        this.entityKey = entityKey;
        AccountId = t.AccountId;                                        // m_a0 (:2010)
        if (Buddies?.FindBuddy(0, t.CharacterId, t.Name) is { } buddy) BuddyId = buddy.Id;              // m_d0 (:2014-2017)
        if (HomeBlocks?.FindByCharacterId(t.CharacterId) is { } home) HomeBlockId = home.Id;             // m_d8 (:2018-2020)
        t.Online = true;
        if (!Open(t, FieldPcFlags, kind)) ResetState();
    }

    /// <summary>
    /// FUN_141a8ab90 (uipartydialog.cpp:3781-3808) for a pet picked in the field, then FUN_141a7e870 (:2025): nothing when the
    /// menu is already open in mode 1 on that pet (<paramref name="entityKey"/>); else the open menu closes and, with a name,
    /// the pet (GetTargetKind 5) opens in mode 1 with <see cref="OwnPetFlags"/> for the own summoned pet
    /// (MyPC::FUN_141676a10) or <see cref="OtherPetFlags"/>, keeping <paramref name="pet"/> (m_1a8). The target is the pet's:
    /// its position (vfunc_18), level (vfunc_78) and name (vfunc_77, GetTargetName), alive and online, no image.
    /// </summary>
    public void OpenOnFieldPet(long entityKey, bool own, PopupMenuTarget t, PopupPetInfo pet)
    {
        if (mode == FieldPcMode && this.entityKey == entityKey && forPad == null) return;
        ClosePopup();
        if (string.IsNullOrEmpty(t?.Name)) return;                      // "UIPopUpMenu::PopUpMenu Empty Menu"
        ApplyMenuInfo(FieldPcMode, FieldPetType, "");
        Pet = pet;                                                      // m_1a8 = info.m_infoA
        MenuKind = PetMenuKind;                                         // m_110
        this.entityKey = entityKey;
        t.Image = "";
        t.Alive = true;
        t.Online = true;
        if (!Open(t, own ? OwnPetFlags : OtherPetFlags, PetTargetKind)) ResetState();
    }

    /// <summary>m_110: the menu type its opener set (2 a party member, 3 a guild member, 7 a buddy or home block, 8 a nearby
    /// player, 0xe a club member, 0xf a pet, FUN_141a7f090's for the others), which ReportUser and Visit House read.</summary>
    public int MenuKind { get; private set; }

    /// <summary>ApplyMenuInfo (:2403): the info's mode (m_80), type (m_84) and string (m_88).</summary>
    void ApplyMenuInfo(int infoMode, int type, string infoString)
    {
        mode = infoMode;
        menuType = type;
        info = infoString;
        entityKey = 0;
        BuddyId = 0;                                                    // m_d0 = 0
        HomeBlockId = 0;                                                // m_d8 = 0
        AccountId = 0;                                                  // m_a0 = info.m_p (0 here)
        Pet = null;                                                     // m_1a8: the info's (empty but for a pet)
        ReportHistory = "";                                             // m_108
        MenuKind = 0;
        bannerUploadUid = 0;                                            // m_b8
        bannerUploadName = "";                                          // m_c0
        bannerIndex = 0;                                                // m_c8
        bannerUrl = "";                                                 // m_158
    }

    /// <summary>
    /// Open (:2454): the movie loaded, the field allowing popup menus (m_bPopupMenu); the items (none: "Empty Menu"); the
    /// position as given for mode 3; then "open" with the menu and the header. A returned object opens it (m_100 0).
    /// The camera test FUN_140a18070 (CameraMgr m_1b0) has no feed and passes.
    /// </summary>
    bool Open(PopupMenuTarget t, int flags, int kind)
    {
        if (Host?.Entity == null) return false;
        if (Field != null && !Field.PopupMenu) return false;
        ListItems(flags, kind, t);
        if (items.Count == 0) return false;
        float dirX = 1.0f, x = t.X, y = t.Y, offset = 0;
        int dirY = 1;
        if (mode == FieldPcMode)
        {
            // :2475-2489: beside the PC (CalcMenuPosition: + dir * OffsetPcPopupMenu on the world x axis), the other side
            // when that does not project; then the camera height offset
            dirY = 2;
            var at = WorldToMovie(t.World + new System.Numerics.Vector3(dirX * OffsetPcPopupMenu, 0, 0));
            if (at == null)
            {
                dirX = -1.0f;
                at = WorldToMovie(t.World + new System.Numerics.Vector3(dirX * OffsetPcPopupMenu, 0, 0));
            }
            if (at is not { } placed) return false;                     // !bPlaced
            (x, y) = placed;
            offset = MenuHeightOffset();
        }
        if (forPad is { } pad) { FillPad(pad, t); return true; }
        var menu = new List<object>();
        foreach (int id in items)                                       // BuildMenuItemArray (:2876)
            menu.Add(new Dictionary<string, object> { ["id"] = (uint)id, ["label"] = Label(id) });
        var obj = new Dictionary<string, object>
        {
            ["type"] = menuType, ["menu"] = menu, ["posx"] = x, ["posy"] = y - offset, ["name"] = MenuKind == PetMenuKind ? t.Name : MenuName(t.Name),
            ["dirx"] = dirX, ["diry"] = dirY, ["level"] = t.Level, ["imgpath"] = t.Image, ["trophy"] = t.Trophy, ["jobcode"] = t.JobCode,
        };
        var result = Host.Invoke(Host.Entity, "open", obj);
        if (result is not Avm2.AsObject) return false;
        closed = false;
        keys.Take();   // vfunc_47(0) (uipartydialog.cpp:2526, :2576)
        target = t;
        list = result;
        Host.SetVisible(Host.Entity, true);                             // vfunc_8(1)
        return true;
    }

    void ListItems(int flags, int kind, PopupMenuTarget t)
    {
        built = (flags, kind);
        items.Clear();
        BuildItems(flags, kind, t);
        if (info == PartySlotInfo)
        {
            var more = PartyButtonsInMenu();
            if ((more & PartyButtons.Recall) != 0) Add(SummonParty);
            if ((more & PartyButtons.CreateClub) != 0) Add(CreateClub);
        }
        if (t.ByName && !string.IsNullOrEmpty(copyLineText)) items.Add(CopyMessage);
    }

    /// <summary>
    /// Whether a line of the open menu would still be in it: the party, the friends, the guild, the club or the field may have changed since it
    /// was opened. The original does not ask (its menu closes on a disband, on getting the lead and with the player's proxy) and
    /// sends the line; the menu for fingers does (<see cref="PhoneMenuHost"/>).
    /// </summary>
    public bool StillOffers(int id)
    {
        if (closed || !items.Contains(id)) return false;
        if (target == null) return true;                                // the copy line's own menu
        bool? online = MenuKind switch
        {
            PartyMenuKind => Party.Find(target.CharacterId) is { } m ? !m.Offline : null,
            GuildMenuKind => Guild?.FindMemberByName(target.Name) is { } g ? g.Offline == 0 : null,
            CommunityMenuKind when BuddyId != 0 => Buddies?.FindById(BuddyId) is { } b ? b.Online : null,
            _ => null,
        };
        if (online is { } now) target.Online = now;
        var shown = items.ToArray();
        ListItems(built.Flags, built.Kind, target);
        bool still = items.Contains(id);
        items.Clear();
        items.AddRange(shown);
        return still;
    }

    /// <summary>A list of the pad that takes the menu's lines, and the word of its refusal.</summary>
    public readonly record struct PadList(Pad.PadMenu Lines, string No);
    [ThreadStatic] static PadList? forPad;

    /// <summary>Port extension, not in the client: a menu that <paramref name="open"/> opens goes into the pad's list instead of the movie.</summary>
    public static void ForPad(PadList into, Action open)
    {
        forPad = into;
        try { open(); }
        finally { forPad = null; }
    }

    // the menu itself stays closed: only the list knows of it, and what is "already open" for the mouse (its guards) is asked again here
    void FillPad(PadList pad, PopupMenuTarget t)
    {
        target = t;
        string name = MenuKind == PetMenuKind ? t.Name : MenuName(t.Name);
        if (pad.Lines.Title.Length == 0) pad.Lines.Title = name;
        foreach (int id in items)
        {
            string label = Label(id);
            if (string.IsNullOrWhiteSpace(label)) continue;     // a line the client's data has no words for
            if (AsksNothing(id)) pad.Lines.Add(label, () => pad.Lines.Ask($"{label}: {name}", pad.No, label, () => PickForPad(t, id)));
            else pad.Lines.Add(label, () => PickForPad(t, id));
        }
    }

    /// <summary>The lines that end or take away something at once, without a question of their own.</summary>
    static bool AsksNothing(int id) => id is LeaveParty or HomeSmite or HomeKick;

    void PickForPad(PopupMenuTarget t, int id)
    {
        if (target != t || !closed) return;     // another player's menu was opened since
        closed = false;
        try { if (!StillOffers(id)) return; }
        finally { closed = true; }
        if (Registered(id)) ItemClick(id);
        if (target == t && closed) ResetState();
    }

    string Localized(string key) => Host.Player.Translate?.Invoke(key) ?? key;

    string Label(int id) => id switch
    {
        SummonParty => Localized("$s_party_recall_button"),       // the buttons' own captions, which only the movies' texts have
        CreateClub => Localized("$s_party_createclub_button"),
        CopyMessage => CopyLabel,
        _ => Model.Tables.PopupMenuName(id),
    };

    /// <summary>
    /// FUN_141a83810 (:2723) for the party slot's (0x63fe) or guild member's (0x63de) flags: trade, the character items, the group chat, the house
    /// visit, the home invite, the buddy item, the party items, the guild invite, the furnishing rights, the block items
    /// and the report, in that order. The buddy and block items read the buddy list by the target's character id
    /// (CBuddyManager::FindByAccount, :2748 and :2759). The guild invite item reads <see cref="Guild"/> (CGuildManager).
    /// </summary>
    void BuildItems(int flags, int kind, PopupMenuTarget t)
    {
        if (string.IsNullOrEmpty(t.Name)) return;
        bool online = t.Online;
        long id = t.CharacterId;
        if ((flags & 0x20) != 0 && kind != 1 && online && id != 0 && PlayerInField(id)) Add(Trade);       // AddTradeMenu (:2996)
        if ((flags & 2) != 0)                                                                              // FUN_141a84520 (:2899)
        {
            if (kind == 1) Add(ViewOwnCharacter);
            else
            {
                if (id != 0) Add(ViewCharacter);
                if (online) Add(Whisper);
            }
        }
        if ((flags & 0x80) != 0 && kind == 2 && online) Add(InviteToGroupChat);                           // FUN_141a84980 (:3018)
        if ((flags & 0x100) != 0 && kind == 2 && OtherCharacter(id)) Add(VisitHouse);                     // FUN_141a849c0 (:3025)
        if ((flags & 0x200) != 0 && kind == 2 && OtherCharacter(id)) Add(InviteToMyHome);                 // AddRequestHomeMenu: FUN_1418fd5d0
        if ((flags & 0x10000) != 0 && WeddingEnabled() && kind == 2) Add(Propose);                        // AddProposeMenu (:2744-2745, :3090-3097)
        if ((flags & 8) != 0 && kind != 1 && (id != 0 || t.ByName)) AddBuddyItem(t.ByName ? Buddies.FindByName(t.Name) : Buddies.FindByAccount(id));             // FUN_141a847c0 (:2963)
        if ((flags & 4) != 0) AddPartyItems(kind, t.Name, online);
        if ((flags & 0x4000) != 0 && kind != 1 && Guild is { InGuild: true } g && g.FindMemberByName(t.Name) == null)
            Add(InviteToGuild);                                                                            // FUN_141a84b40 (:3075)
        if ((flags & 0x2000) != 0 && kind == 2 && OtherCharacter(id) && InOwnHome() && Registered(GrantFurnishingRights))
            Add(GrantFurnishingRights);                                                                    // AddRequestCubeMenu: FUN_1418fd670
        if ((flags & 0x10) != 0 && kind != 1 && (id != 0 || t.ByName)) AddBlockItems(t.ByName ? Buddies.FindByName(t.Name) : Buddies.FindByAccount(id));         // FUN_141a84860 (:2984)
        if ((flags & 0x20000) != 0 && kind != 1 && id != 0 && !IsGms2()) AddHomeBlockItems(HomeBlocks?.FindByCharacterId(id));       // FUN_141a84cb0 (:3100)
        if ((flags & 0x400) != 0 && kind == PetTargetKind) Add(ViewPet);                                   // AddRequestPetMenu (:3043)
        if ((flags & 0x800) != 0 && kind == PetTargetKind) Add(UnsummonPet);                               // FUN_141a84a90 (:3050)
        if ((flags & 0x8000) != 0 && kind != 1) Add(CoupleAction);                                         // AddCoupleActionMenu (:3066)
        if (Model != null && Model.IsFeatureEnabled(0x39) && (flags & 0x1000) != 0 && InOwnHome() && kind != 1)
        {                                                                                                  // :2773-2787, the visitor actions
            Add(t.Alive ? HomeSmite : HomeRevive);                                                         // m_b38: 600, else 0x259
            Add(HomeKick);
        }
        if ((flags & 0x40) != 0 && kind != 1 && online) Add(Report);                                       // AddReportMenu (:3011)
    }

    /// <summary>FUN_141a847c0 (:2963): no entry, 0x12d (add); a friend (IsFriend), 300 (remove); another entry, 0x12d unless
    /// it is blocked (FUN_1401cc5b0) or its request is waiting (FUN_1401cc660). (Its null local player test is
    /// FUN_141a83810's own.)</summary>
    void AddBuddyItem(BuddyInfo buddy)
    {
        if (buddy == null) Add(AddFriend);
        else if (!buddy.IsFriend)
        {
            if (buddy.Blocked || buddy.Waiting) return;
            Add(AddFriend);
        }
        else Add(Unfriend);
    }

    /// <summary>FUN_141a84860 (:2984): not blocked (or no entry), 400 (block); blocked, 0x191 (unblock) and 0x192 (the block
    /// memo).</summary>
    void AddBlockItems(BuddyInfo buddy)
    {
        if (buddy == null || !buddy.Blocked)
        {
            Add(Block);
            return;
        }
        Add(Unblock);
        Add(EditBlockReason);
    }

    /// <summary>FUN_141a84cb0 (:3100): a home block entry, 0x386 (unblock) and 0x387 (its memo); none, 0x385 (block) in the
    /// own home only (the house owner FUN_1410c3180 is the own account).</summary>
    void AddHomeBlockItems(HomeBlockEntry home)
    {
        if (home != null)
        {
            Add(HomeBlockRemove);
            Add(HomeBlockMemo);
        }
        else if (InOwnHome()) Add(HomeBlockAdd);
    }

    /// <summary>AddPartyMenus (:2915).</summary>
    void AddPartyItems(int kind, string name, bool online)
    {
        bool leader = Party.IsLeader(SelfCharacterId);
        if (kind == 1)
        {
            if (Party.IsInParty)
            {
                Add(LeaveParty);
                if (leader) Add(ReadyCheck);
            }
            return;
        }
        if (string.IsNullOrEmpty(name)) return;
        bool member = Party.FindByName(name) != null;
        bool voteKick = Model.IsFeatureEnabled(0xe0);                   // PartyVoteKick
        if (!Party.IsInParty) { if (online) Add(InviteToParty); }
        else if (leader)
        {
            if (member)
            {
                Add(KickFromParty);
                if (online) Add(MakePartyLeader);
                if (voteKick) Add(VoteToKick);
            }
            else if (online) Add(InviteToParty);
        }
        else if (member && voteKick) Add(VoteToKick);
    }

    /// <summary>IsOtherCharacter / FUN_1418fd5d0 (uicommon.cpp:427, :451): not the own character.</summary>
    bool OtherCharacter(long id) => id != SelfCharacterId;

    /// <summary>The ids RegisterMenuHandlers (:2417) gives a handler (m_160); 0x1fb only with feature 0x100.</summary>
    static readonly HashSet<int> Handled = new()
    {
        100, 0x65, 0x66, 200, 0xc9, 0xca, 0xcb, 0xcc, 0xcd, 300, 0x12d, 400, 0x191, 0x192, 500, 0x1f5, 0x1f6, 0x1f7, 0x1f8,
        0x1f9, 0x1fa, 0x1fb, 0x1fc, 600, 0x259, 0x25a, 0x2bd, 0x321, 0x385, 0x386, 0x387, CopyMessage,
        SummonParty, CreateClub,
    };
    bool Registered(int id) => Handled.Contains(id) && (id != GrantFurnishingRights || Model.IsFeatureEnabled(0x100));

    /// <summary>AddPopupMenu (:2890): only ids with a handler.</summary>
    void Add(int id) { if (Registered(id)) items.Add(id); }

    /// <summary>The open menu's list, a new one at each open; null while none is shown.</summary>
    public Avm2.Flash.AsDisplayObject ShownList =>
        !closed && list is Avm2.Flash.AsDisplayObject o && Avm2.Rt.ToBoolean(Host.Get(list, "visible")) ? o : null;

    /// <summary>ClosePopup (:2337): the list's close and the state reset.</summary>
    public void ClosePopup()
    {
        if (closed) return;
        keys.Give();   // vfunc_47(1) (:2341)
        if (list != null) Host.Invoke(list, "close");
        ResetState();
    }

    /// <summary>ResetState (:2587).</summary>
    void ResetState()
    {
        list = null;
        info = "";
        entityKey = 0;
        closed = true;
        mode = 0;
        menuType = 0;
        target = null;
        Pet = null;
        ReportHistory = "";
        MenuKind = 0;
        BuddyId = 0;
        HomeBlockId = 0;
        AccountId = 0;
        bannerUploadUid = 0;                                            // m_b8 = 0 (:2599)
        bannerUploadName = "";
        bannerIndex = 0;
        bannerUrl = "";
        copyLineText = null;
        items.Clear();
    }

    /// <summary>vfunc_15 (:1845), each frame: closed when the movie hid its list (a click, a click outside, a key, the wheel), and in
    /// mode 1 when the player or pet it is open on left the screen (<see cref="LeftScreen"/>).</summary>
    public void Update()
    {
        if (closed) return;
        if (list == null || !Avm2.Rt.ToBoolean(Host.Get(list, "visible"))) { ClosePopup(); return; }
        if (mode == FieldPcMode && ScreenPlace(entityKey) is { } at && LeftScreen(at.Shown, at.X, at.Y)) ClosePopup();
    }

    /// <summary>Where the player or pet of a mode 1 menu (its entity key) is on the screen: whether its place projects, and the
    /// place in parts of the screen, x from the left and y from the top; null when it is not found (FindObjectByKey(m_98),
    /// uipartydialog.cpp:1854).</summary>
    public Func<long, (bool Shown, float X, float Y)?> ScreenPlace = _ => null;

    /// <summary>vfunc_15's test (:1857): the place does not project and is more than a tenth of the screen past the right or the
    /// lower edge (the client measures y from below and tests 1 - y). A target past the left or the upper edge keeps its menu.</summary>
    public static bool LeftScreen(bool shown, float x, float y) => !shown && (1.1f < x || 1.1f < y);

    /// <summary>vfunc_o70_2 (:1864): the object the menu is open on was removed from the field.</summary>
    public void OnEntityRemoved(long entityKey)
    {
        if (!closed && this.entityKey != 0 && this.entityKey == entityKey) ClosePopup();
    }

    /// <summary>vfunc_4 (:1920): the proxy of a player went (ProxyGameObj command 4). A menu on that character closes, also one
    /// opened from the party, the guild or a list.</summary>
    public void OnProxyRemoved(long characterId)
    {
        if (!closed && characterId != 0 && target?.CharacterId == characterId) ClosePopup();
    }

    /// <summary>vfunc_13 (:1874): Esc with the list shown closes the menu and takes the key. The menu joins the key walk's
    /// layer 0 at its open (AddToLayer(this, 0), :2527), so it is asked before the dialogs (layer 4) and the field's Esc.
    /// Its ctor never sets m_5c, so a focused text field skips it (uiswfentitymanager.cpp:313).</summary>
    public override bool EscapeKey()
    {
        if (closed || list == null || !Avm2.Rt.ToBoolean(Host.Get(list, "visible"))) return false;
        ClosePopup();
        return true;
    }

    /// <summary>FUN_141a80a50 (:2385): an open menu closes on a disband (7), and on a leader change (8) that leaves the own
    /// character the leader.</summary>
    public void OnPartyMessage(PartyMessage message)
    {
        if (closed) return;
        if (message is PartyDisband) ClosePopup();
        else if (message is PartyLeaderChange && Party.IsLeader(SelfCharacterId)) ClosePopup();
    }

    /// <summary>vfunc_28 (:1830) "MenuItemClick"(id): the item's handler from m_160; the menu stays as it is (the movie hides
    /// its list, and <see cref="Update"/> closes it).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "MenuItemClick", StringComparison.OrdinalIgnoreCase)) return false;
        int id = args.Length > 0 ? (int)(uint)Avm2.Rt.ToNumber(args[0]) : 0;     // GetUInt
        if (Registered(id)) ItemClick(id);
        return false;
    }

    /// <summary>The handler of item <paramref name="id"/> (RegisterMenuHandlers, :2417) on the open target (m_90 its name,
    /// m_a8 its character id).</summary>
    public void ItemClick(int id)
    {
        string name = target?.Name ?? "";                               // m_90
        long charId = target?.CharacterId ?? 0;                         // m_a8
        switch (id)
        {
            case ViewOwnCharacter:                                      // FUN_141a84d40 (:3116)
                if (SelfCharacterId != 0 && SelfCharacterId == charId) OpenMyInfo?.Invoke();
                break;
            case ViewCharacter:                                         // SendCharacterInfo (:3135)
                ViewOtherCharacter(charId);
                break;
            case Trade:                                                 // SendTradeRequest (:3261)
                TradeBook?.RequestTrade(charId);
                break;
            case Whisper:                                               // FUN_141a84da0 (:3127): the state's browser (+0x48)
                Messenger?.Whisper(name);
                Whispered?.Invoke();
                break;
            case LeaveParty:                                            // SendPartyMode3 (:3160) -> CPartyManager (partymanager.cpp:819)
                Send(new PartyLeaveRequest());
                break;
            case InviteToParty:                                         // InviteToParty (:3166) -> SendPartyMode1 (partymanager.cpp:761)
                PartyBook.SendInvite(name, Send, PlaySound);
                break;
            case KickFromParty:                                         // ConfirmExpelPartyMember (:3173)
                if (name.Length != 0) Confirm("s_party_check_expel_member", "expelMember", name);
                break;
            case MakePartyLeader:                                       // ConfirmChangePartyChief (:3183)
                if (name.Length != 0) Confirm("s_party_check_change_chief", "changeChief", name);
                break;
            case VoteToKick:                                            // ShowVoteKickConfirm (:3193)
                if (charId != 0)
                {
                    // ShowYesNoMessageBox with FUN_14028dfa0 (the key's text formatted with the name); the box keeps the
                    // character id (Append<__int64>, read back by OnVoteKickMsgBox with FUN_141a02f10): captured here
                    string text = ClientFormat.Format(Model?.Tables.Common("s_party_vote_kick_user_confirm") ?? "", MenuName(name));
                    ShowBox(MessageBoxQueue.CreateWithCallback(text, 1, (button, _) => OnVoteKickAnswer(button, charId)));
                }
                break;
            case ReadyCheck:                                            // FUN_141a853a0 -> SendPartyMode46 (partymanager.cpp:810)
                Send(new PartyReadyCheckRequest());
                break;
            case InviteToMyHome:                                        // SendRequestHome (:3385): FUN_1418fd580, uicommon.cpp:439
                if (Model != null && Model.HasLocalPlayer && OtherCharacter(charId)) Send(new HomeInviteRequest(name));
                break;
            case GrantFurnishingRights:                                 // SendRequestCube (:3424): feature 0x100
                if (Model != null && Model.IsFeatureEnabled(0x100)) Send(new FurnishingRightsRequest(name));
                break;
            case Unfriend:                                              // FUN_141a853c0 (:3211)
                if (name.Length != 0) QueryBuddy(1, 6, name, charId);
                break;
            case AddFriend:                                             // FUN_141a85410 (:3217)
                if (name.Length != 0) QueryBuddy(0, 1, name, charId);
                break;
            case Block:                                                 // FUN_141a85460 (:3224)
                if (name.Length != 0) QueryBuddy(0, 2, name, charId);
                break;
            case Unblock:                                               // FUN_141a854b0 (:3231)
                if (name.Length != 0) QueryBuddy(1, 7, name, charId);
                break;
            case EditBlockReason:                                       // EditBuddyMemo (:3238)
                if (name.Length == 0) break;
                if (BuddyId != 0 && CommunityTab() == 3)
                    CommunityMessage("editMemo", BuddyId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                else QueryBuddy(0, 4, name, charId);
                break;
            case HomeBlockAdd:                                          // FUN_141a87100 (:3500)
                if (name.Length != 0) QueryHomeBlock(0, 3, name, charId);
                break;
            case HomeBlockRemove:                                       // FUN_141a87150 (:3507)
                if (name.Length != 0) QueryHomeBlock(1, 8, name, charId);
                break;
            case HomeBlockMemo:                                         // EditHomeBlockMemo (:3515)
                if (name.Length == 0) break;
                if (HomeBlockId != 0 && CommunityTab() == 4)
                    CommunityMessage("editMemoHomeBlock", HomeBlockId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                else QueryHomeBlock(0, 5, name, charId);
                break;
            case InviteToGroupChat:                                     // FUN_141a86920 (:3371): the state's m_50
                GroupMessenger()?.InviteOrCreate(name);
                break;
            case VisitHouse:                                            // FUN_141a86970 (:3378)
                HomeVisitGate.TryRequestVisit(VisitState(), AccountId, charId, MenuKind, MenuName(name), i => Model?.Tables.Common(i) ?? "",
                    VisitNotice, Visit.Move, ShowBox);
                break;
            case HomeSmite:                                             // RequestHomeActionMode1 (:3446): m_90 not empty
                if (name.Length != 0) Send(new HomeActionVisitorRequest(HomeActionVisitorRequest.Smite, name));
                break;
            case HomeRevive:                                            // RequestHomeActionMode3 (:3458)
                if (name.Length != 0) Send(new HomeActionVisitorRequest(HomeActionVisitorRequest.Revive, name));
                break;
            case HomeKick:                                              // RequestHomeActionMode2 (:3470)
                if (name.Length != 0) Send(new HomeActionVisitorRequest(HomeActionVisitorRequest.Kick, name));
                break;
            case InviteToGuild:                                         // InviteToGuild (:3482): FUN_1413b71c0(m_90)
                if (name.Length != 0) Guild?.Invite(name);
                break;
            case CoupleAction:                                          // OpenCoupleActionDialog (:3435)
                OpenCoupleAction?.Invoke(charId);
                break;
            case Propose:                                               // ShowProposeConfirm (@0x141a86f50, :3490-3498)
                if (name.Length != 0 && WeddingEnabled())
                {
                    var box = MessageBoxQueue.CreateWithCallback(Model?.Tables.Common("s_wedding_msg_box_propose_confirm") ?? "", 1, (button, d) =>
                    {
                        if (button == 0) ProposeTarget?.Invoke(d.ArgString(0, ""));
                        return true;
                    });
                    box.AddStringArg(name);
                    ShowBox(box);
                }
                break;
            case ViewPet:                                               // SendRequestPet (:3397)
                if (Pet == null) break;
                if (Pet.CharacterId == SelfCharacterId) OpenOwnPet?.Invoke();                       // m_1a8.m_08 == DAT_143ab2828
                else Send(new Ms2.Net.Packets.PetViewOtherRequest(Pet.CharacterId, Pet.PetUid));
                break;
            case UnsummonPet:                                           // FUN_141a86b80 (:3413)
                UnsummonOwnPet?.Invoke();
                break;
            case CopyMessage:
                if (!string.IsNullOrEmpty(copyLineText))
                {
                    if (CopyText != null) CopyText(copyLineText);
                    else (Host?.Player?.Clipboard ?? Avm2.Flash.Player.SharedClipboard)?.SetText(copyLineText);
                }
                break;
            case SummonParty:
                PartyButtonChosen?.Invoke(PartyButtons.Recall);
                break;
            case CreateClub:
                PartyButtonChosen?.Invoke(PartyButtons.CreateClub);
                break;
            default:
                ItemClicked?.Invoke(id, target);
                break;
        }
    }

    /// <summary>
    /// FUN_141a83ed0 (:2816): with a buddy id (m_d0), the entry FindBuddy(m_d0, m_a8, m_90) gives its own id, and an add query
    /// (kind 1) for an entry whose request was received (FUN_1401cc5d0) shows the 0x623 box
    /// (s_buddy_err_already_receive_from_this_char, FUN_140d73bc0) instead. Then UIMsg(query, kind, m_90, the buddy id and
    /// m_a8 as strings, FUN_140719530) to the 0x4e4e dialog's OnMessage.
    /// </summary>
    void QueryBuddy(int query, int kind, string name, long charId)
    {
        long buddyId = BuddyId;
        if (buddyId != 0 && Buddies.FindBuddy(BuddyId, charId, name) is { } buddy)
        {
            buddyId = buddy.Id;
            if (kind == 1 && buddy.Received)
            {
                ShowBox(MessageBoxQueue.Create(0, Model?.Tables.Common(0x623) ?? "", null, ""));
                return;
            }
        }
        BuddyQuery?.Invoke(query, kind, name, buddyId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            charId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// FUN_141a84130 (:2846): with a home block id (m_d8) the entry FindById gives (none, nothing) and its id; then UIMsg(query,
    /// kind, m_90, the home block id and m_a8 as strings) to the 0x4e4e dialog's OnMessage (<see cref="BuddyQuery"/>).
    /// </summary>
    void QueryHomeBlock(int query, int kind, string name, long charId)
    {
        long homeId = HomeBlockId;
        if (homeId != 0)
        {
            if (HomeBlocks?.FindById(homeId) is not { } home) return;
            homeId = home.Id;
        }
        BuddyQuery?.Invoke(query, kind, name, homeId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            charId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// SendCharacterInfo (:3135): with the 0x4ec8 dialog, nothing for no character (m_a8 0) or a closed menu (m_100);
    /// TryBeginRequest 1 shows ShowMessageBox(s_char_info_already_request, 0, none, ""), 2 does nothing, else the window
    /// is asked to close (RequestCloseDialog(0x4ec8)) and SendOp::CharacterInfo goes out with the id.
    /// </summary>
    void ViewOtherCharacter(long charId)
    {
        if (CharacterInfo == null) return;
        if (charId == 0 || closed) return;
        int state = CharacterInfo.TryBeginRequest(charId, CharacterInfoOpen());
        if (state == 1)
        {
            ShowBox(MessageBoxQueue.Create(0, Model?.Tables.Common("s_char_info_already_request") ?? "", null, ""));
            return;
        }
        if (state == 2) return;
        CloseCharacterInfo?.Invoke();
        Send(new CharacterInfoRequest(charId));
    }

    /// <summary>The player's name as the menu and its boxes draw it; the target and the box tags keep the name itself.</summary>
    string MenuName(string name) => ShownName(name, Model?.HasLocalPlayer == true && Model.Player.Name == name);

    /// <summary>ShowMessageBox(FormatStringId(id, name), 1, this, "<paramref name="tag"/>:name"); the ids 0x33f and 0x340
    /// are the common strings s_party_check_change_chief and s_party_check_expel_member (commonstringtable.cpp:2432-2433).</summary>
    void Confirm(string key, string tag, string name)
    {
        string text = ClientFormat.Format(Model?.Tables.Common(key) ?? "", MenuName(name));
        ShowBox(MessageBoxQueue.Create(1, text, this, $"{tag}:{name}"));
    }

    /// <summary>OnVoteKickMsgBox (:1946): yes sends SendPartyMode45 (partymanager.cpp:730), which needs the member
    /// (FindMemberByCharId); the box closes either way.</summary>
    bool OnVoteKickAnswer(int button, long charId)
    {
        if (button != 0) return true;
        if (Party.Find(charId) != null) Send(new PartyVoteKickRequest(charId));
        return true;
    }

    /// <summary>
    /// OnMessage (:1886) from the message box: on yes (0) the tag split on ":" into two: "changeChief" sends the leader
    /// change with the name, "expelMember" SendPartyMode4 (partymanager.cpp:717: the member by name, case-insensitive,
    /// and its character id; nothing without one). Then always FUN_14151f200, handled.
    /// </summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        if (button == 0)
        {
            var parts = (tag ?? "").Split(':', 2);                      // FUN_14028cd00(tag, args, ":", 2)
            if (parts.Length == 2)
            {
                if (parts[0] == "changeChief") Send(new PartyLeaderChangeRequest(parts[1]));
                else if (parts[0] == "expelMember" && Party.FindByName(parts[1]) is { } m) Send(new PartyKickRequest(m.CharacterId));
            }
        }
        NextBox();
        return true;
    }
}
